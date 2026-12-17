# Substituting variables into config files

`devkit config substitute --files <globs>` sets the values of keys that already exist in JSON and JSONC files, such as
`appsettings.json`, from environment variables named after those keys. It follows the JSON rules of the archived
[`microsoft/variable-substitution`](https://github.com/microsoft/variable-substitution) GitHub Action, so a workflow can
switch with a small change, and it adds what that action lacks:

- **Comments and formatting stay.** Only the replaced values change; comments, whitespace, line endings, key order,
  trailing commas, the byte-order mark and the encoding stay as they were.
- **Values are never printed.** The output lists files and key names, never a value, also when something fails.
- **Nothing is half done.** Every file is read and substituted in memory before any is written, so an invalid file
  stops the run with all files unchanged. `--dry-run` shows what would change.
- **`__` and `:` work too.** `ConnectionStrings__Default`, the way .NET names environment variables, can be set from any
  shell; the action only knew `ConnectionStrings.Default`.
- **The same on every runner.** One .NET tool with the same rules and exit codes on Windows, Linux and macOS.

JSON and JSONC only for now: XML (`Web.config`) and YAML files are refused with a link to the issue that tracks them,
[#16](https://github.com/Audacity01/devkit/issues/16) for XML and [#17](https://github.com/Audacity01/devkit/issues/17)
for YAML.

## Example

```console
$ cat publish/appsettings.json
{
  // Set at deploy time.
  "ConnectionStrings": {
    "Default": "Server=localhost;Database=app",
  },
  "Logging": { "LogLevel": { "Default": "Information" } },
  "Port": 8080,
  "Features": [ { "Name": "search", "Enabled": false } ]
}
$ export ConnectionStrings__Default='Server=db.example.com;Database=app;Password=...'
$ export Port=9090
$ env 'Logging.LogLevel.Default=Warning' 'Features.0.Enabled=true' devkit config substitute --files 'publish/*.json'
publish/appsettings.json
  ConnectionStrings.Default (from ConnectionStrings__Default)
  Logging.LogLevel.Default
  Port
  Features.0.Enabled
Substituted 4 keys in 1 file.
$ cat publish/appsettings.json
{
  // Set at deploy time.
  "ConnectionStrings": {
    "Default": "Server=db.example.com;Database=app;Password=...",
  },
  "Logging": { "LogLevel": { "Default": "Warning" } },
  "Port": 9090,
  "Features": [ { "Name": "search", "Enabled": true } ]
}
```

`Port` stayed a number and `Enabled` a boolean, because they were a number and a boolean in the file. With
`--dry-run`, the same list ends with `Dry run: 4 keys in 1 file would be substituted; no file was changed.`

## In CI

### GitHub Actions

Replacing `microsoft/variable-substitution` changes the step, not the variables:

```yaml
# Before
- uses: microsoft/variable-substitution@v1
  with:
    files: 'publish/appsettings.json'
  env:
    ConnectionStrings.Default: ${{ secrets.DB_CONNECTION }}
    Logging.LogLevel.Default: Warning

# After (devkit needs the .NET 10 SDK or newer: actions/setup-dotnet with dotnet-version: 10.0.x)
- run: dnx devkit-cli -- config substitute --files "publish/appsettings.json"
  env:
    ConnectionStrings.Default: ${{ secrets.DB_CONNECTION }}
    Logging.LogLevel.Default: Warning
```

`dnx devkit-cli@<version> -- ...` pins a version, as a local tool manifest does (`dotnet tool restore`, then
`dotnet devkit config substitute ...`). Names with dots work in `env:`, because the runner passes them to the process
as they are; in a shell script, where `export` only takes names without dots, use `ConnectionStrings__Default`.

### Azure Pipelines

```yaml
- script: dnx devkit-cli -- config substitute --files "$(Build.ArtifactStagingDirectory)/publish/appsettings.json"
  env:
    ConnectionStrings__Default: $(DbConnection)   # secret variables reach a script only when mapped here
    Logging__LogLevel__Default: Warning
```

Azure Pipelines exposes ordinary pipeline variables to scripts in upper case with `.` turned into `_`
(`CONNECTIONSTRINGS_DEFAULT`), which matches no key: list the variables to substitute under `env:` with the key's
spelling, as above. Keep the path in double quotes: on Windows agents `script:` runs in cmd.exe, where single quotes
are ordinary characters and would become part of the path.

### GitLab CI

```yaml
deploy:
  script:
    - dnx devkit-cli -- config substitute --files "publish/appsettings.json"
```

Define `ConnectionStrings__Default` as a CI/CD variable in the project settings, or under `variables:`. GitLab variable
names cannot hold dots, so use `__` there.

## How variable names match keys

- **A name is a path of keys,** separated by `.`, `__` or `:`. `ConnectionStrings.Default`,
  `ConnectionStrings__Default` and `ConnectionStrings:Default` all name `Default` inside `ConnectionStrings`.
- **Array items are keys numbered from 0:** `Features.0.Enabled`, or `Features.0` for the whole first item.
- **Keys in the file are split the same way,** so a flat key such as `"Logging:LogLevel:Default"` or
  `"ConnectionStrings.Default"` matches as well as the nested form. If the file has both, both change.
- **Matching is case-sensitive,** as in the action: `connectionstrings__default` does not match `ConnectionStrings`.
  (.NET itself reads configuration keys without regard to case.)
- **Only existing keys change.** A variable for a key the file lacks, or for an array item past the end, is ignored; no
  key is ever added.
- **A variable that names an object or an array replaces it whole,** and variables for keys inside it are then not used.
- **A key set twice in the file** is replaced in both places and listed once.
- **Variables that CI systems set for themselves are ignored,** as in the action: names in the `runner`, `system` or
  `common` namespace (such as `system.debug` or `Runner__Temp`), and names that start with `azure_http_user_agent`.
- **Every other environment variable takes part,** as in the action. On a Windows runner, for example, `Path` would
  replace a top-level key named `Path`. The output lists every key that matched, so read it once when you adopt the
  command.
- **Two variables that name one key with different values,** such as `A.B` and `A__B`, are an error (exit code 1) that
  names both. With the same value they are fine.

## Types

A value takes the type of the value it replaces, as in the action:

| Value in the file | Variable | Written as |
|---|---|---|
| string | anything | a string |
| number | a JSON number, such as `42`, `-1.5e3` or ` 7 ` (spaces are trimmed) | that number, as written |
| number | anything else, such as `abc`, `0x10`, `+5`, `007` or an empty value | a string |
| `true` or `false` | exactly `true` or `false` | a boolean |
| `true` or `false` | anything else, such as `True` or `yes` | a string |
| `null`, object or array | any JSON value, such as `{"a": 1}`, `[1, 2]`, `5` or `"text"` | that value, on one line |
| `null`, object or array | anything that is not JSON | a string |

Strings are written as JSON strings: `"`, `\`, control characters and emoji are escaped, and other text, such as `é`,
`東京` and `<`, is written as it is. .NET configuration reads every value as a string anyway, so a number written as a
string still binds to an `int` property.

## What stays the same

- Only the replaced values change. Everything else in the file keeps its bytes: comments, blank lines, indentation,
  line endings, key order, trailing commas, a UTF-8 byte-order mark, and UTF-16 or UTF-32 encoding.
- A replaced object or array is written on one line, and comments inside it are lost; comments around it stay.
- A file whose matched values already hold the variables' values is not rewritten.
- Files are written to a temporary file and renamed over the original, so an interrupted run never leaves a truncated
  file. Read-only files are refused before any file is written, symbolic links are written through, and Linux and macOS
  permissions are kept. The temporary file has them from the start, so a file that only its owner may read (mode
  0600) is never readable by other users, not even for a moment.

## Which files

- `--files` takes paths and globs separated by commas (as the action's `files` input) or new lines, and may be given
  more than once. They are relative to the current directory; absolute paths work too, and `\` separates directories
  as `/` does on every operating system. A file that several patterns select is processed once.
- A pattern with `*` or `?` is a glob, with git's wildmatch rules: `*` and `?` stay within a directory, `**` spans any
  number of directories (`**/appsettings*.json` also finds `./appsettings.json`), and `[...]` matches one character
  from a set. Globs ignore case on Windows and macOS, whose file systems do, but not on Linux. Hidden files are found;
  `.git` directories and links to directories are not searched.
- A path that does not exist, or a glob that matches no file, fails the run (exit code 3) before anything is written. A
  directory is a usage error (exit code 2): name the files, or use a glob such as `config/*.json`.
- The content decides the format, as in the action: any file that parses as JSONC (comments and trailing commas as
  .NET's configuration reader accepts them) is substituted, whatever its name. A file that does not parse is reported
  as XML or YAML when it is named `*.xml`, `*.config`, `*.yml` or `*.yaml` or starts with `<` (exit code 2, with the
  link to the issue), and as invalid JSONC with its line and position otherwise (exit code 1).
- Text must be UTF-8, with or without a byte-order mark, or UTF-16 or UTF-32 with one.

## Output and exit codes

Standard output lists each file, then the keys substituted in it as the file spells them, with `(from <variable>)`
when the variable's name is spelled differently, or `no key matches a variable`. The last line is the summary.
Errors go to standard error.

**No value is ever printed:** not in the list, and not in errors. A conflict names the variables, not their values,
and a parse error quotes only the file's original text. The test suite runs every failure path with a secret in the
environment and checks that no part of it reaches standard output or standard error.

| Code | Meaning |
|---|---|
| 0 | Keys were substituted (with `--dry-run`, would be) |
| 1 | No key in the files matches a variable (the action fails here too); a file is not valid JSONC or not text; two variables name one key with different values; a value is not valid Unicode |
| 2 | Usage error: `--files` missing or empty, a directory instead of files, or an XML or YAML file |
| 3 | A path that does not exist, a glob that matches nothing, or a file that cannot be read or written |
| 130 | Cancelled with Ctrl+C |

## Differences from microsoft/variable-substitution

| | microsoft/variable-substitution | devkit config substitute |
|---|---|---|
| Comments and formatting | Comments removed; the whole file rewritten with four-space indentation | Kept; only the values change |
| Values in the log | Each substituted value is logged (GitHub masks only the values it knows are secrets) | Never logged |
| Names | `.` only | `.`, `__` and `:` |
| Numbers | JavaScript's `Number()`: an empty value becomes `0`, `0x10` becomes `16`, `Infinity` becomes `null`, and large integers are rounded | JSON numbers as written; anything else becomes a string |
| Trailing commas | A parse error in a file with comments; a file without comments is read as YAML and, when a key matches, written back as YAML | Accepted, as .NET accepts them |
| A pattern that matches no file | Logged as an error; the run goes on | Fails the run before any file is written |
| An invalid file among several | Files before it are already written | No file is written |
| XML and YAML | Supported | Refused, with exit code 2 ([#16](https://github.com/Audacity01/devkit/issues/16), [#17](https://github.com/Audacity01/devkit/issues/17)) |
| Encodings | UTF-8 and UTF-16LE, with or without a byte-order mark | UTF-8 (byte-order mark optional), UTF-16 and UTF-32 with a byte-order mark |
| Globs start from | `GITHUB_WORKSPACE` | The current directory, which is the workspace in a `run` step |
| Runs on | GitHub Actions only (a JavaScript action, archived) | Any shell or CI system with .NET 10 or newer, or as a native binary |

The type rules for strings, booleans, objects, arrays and `null`, the `.`-separated key paths (including keys that
contain dots), case-sensitive matching, ignoring CI variables and failing when nothing matches all follow the action.
`tests/DevKit.Core.Tests/Config/JsonSubstitutionParityTests.cs` is a port of its JSON test suite.
