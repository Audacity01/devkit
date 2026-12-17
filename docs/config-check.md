# Checking config files

`devkit config check <patterns...>` checks `appsettings.json` and other JSON config files the way .NET reads them, and
reports every problem with its file, line and column, for a person or for CI:

- **The same rules as .NET.** `appsettings*.json` files are read with .NET's own JSON options, comments and trailing
  commas included, and flattened into keys the way .NET's configuration provider does it, so a key set twice in any
  spelling is caught before the app fails to start with "A duplicate key ... was found".
- **Environment overrides.** With `--env-layers`, a key in `appsettings.Production.json` that `appsettings.json` does
  not have, such as a misspelt override, is reported: .NET would add it as a new setting and keep the base value.
- **Annotations in CI.** `--format github` turns each problem into an annotation on the file and line of a pull
  request, and `--format azure-pipelines` into an error of the run. `--format json` gives one report object.
- **Values are never printed.** Problems name keys and positions only, so the output is safe in public CI logs.
- **The same on every runner.** One .NET tool with the same rules, file matching and exit codes on Windows, Linux and
  macOS.

## Example

```console
$ cat src/Api/appsettings.json
{
  // shared by every environment
  "Logging": { "LogLevel": { "Default": "Information" } },
  "ConnectionStrings": { "Default": "" },
  "AllowedHosts": "*",
}
$ cat src/Api/appsettings.Production.json
{
  "Loging": { "LogLevel": { "Default": "Warning" } },
  "ConnectionStrings": { "Default": "Server=prod;Password=hunter2" },
  "allowedHosts": "example.com",
  "AllowedHosts": "contoso.com"
}
$ devkit config check "**/appsettings*.json" --env-layers
src/Api/appsettings.Production.json:2:29: env-key-not-in-base: The key 'Loging:LogLevel:Default' is not in appsettings.json: if it is meant to override a setting, check its spelling; if it adds a setting, declare it in appsettings.json too.
src/Api/appsettings.Production.json:5:3: duplicate-key: A duplicate key 'AllowedHosts' was found; it is already set at line 4 as 'allowedHosts' (keys ignore case).
Checked 2 files: 2 problems in 1 file.
$ echo $?
1
```

The connection string's password appears nowhere in the output, in any format.

## In CI

Run the check from the repository root, the default working directory on every CI system below, so that the paths it
reports are the repository's and annotations land on the right files. Double quotes keep the globs away from bash,
PowerShell and cmd.exe alike. `dnx devkit-cli@<version> -- ...` pins a version, as a local tool manifest does
(`dotnet tool restore`, then `dotnet devkit config check ...`). Every pattern must match a file, so leave out
`"**/launchSettings.json"` in a repository that has none (or ignores them). [ci.md](ci.md) has whole workflows and
more about each CI system.

### GitHub Actions

```yaml
- uses: actions/setup-dotnet@v6
  with:
    dotnet-version: 10.0.x
- name: Check config files
  run: dnx devkit-cli -- config check "**/appsettings*.json" "**/launchSettings.json" --gitignore --env-layers --format github
```

Each problem becomes an annotation, here on line 2 of the file:

```text
::error file=src/Api/appsettings.Production.json,line=2,col=29,title=devkit config check%3A env-key-not-in-base::The key 'Loging:LogLevel:Default' is not in appsettings.json: if it is meant to override a setting, check its spelling; if it adds a setting, declare it in appsettings.json too.
```

### Azure Pipelines

```yaml
- task: UseDotNet@2
  inputs:
    version: 10.0.x
- script: dnx devkit-cli -- config check "**/appsettings*.json" "**/launchSettings.json" --gitignore --env-layers --format azure-pipelines
  displayName: Check config files
```

Each problem becomes an error of the run, with its file, line and column:

```text
##vso[task.logissue type=error;sourcepath=src/Api/appsettings.Production.json;linenumber=2;columnnumber=29;code=env-key-not-in-base]The key 'Loging:LogLevel:Default' is not in appsettings.json: if it is meant to override a setting, check its spelling; if it adds a setting, declare it in appsettings.json too.
```

### GitLab CI

```yaml
config-check:
  image: mcr.microsoft.com/dotnet/sdk:10.0
  script:
    - dnx devkit-cli -- config check "**/appsettings*.json" --gitignore --env-layers
```

GitLab shows the text report in the job log, and the job fails on any problem.

## What is checked

| Rule | Reported when |
|---|---|
| `invalid-json` | The text is not valid JSON, or not valid JSONC where JSONC is read; the message is .NET's own |
| `invalid-encoding` | The bytes are not UTF-8, or not UTF-16 or UTF-32 after a byte-order mark (.NET would read them as `�`) |
| `not-an-object` | The top level of an `appsettings*.json` file is not an object, which .NET requires |
| `duplicate-key` | A key is set twice: in an `appsettings*.json` file, a configuration key in any spelling; in another file, a property name repeated in one object |
| `invalid-string` | A name or string in an `appsettings*.json` file has an unpaired surrogate escape such as `\ud800`, which .NET cannot read |
| `env-key-not-in-base` | With `--env-layers`: an `appsettings.{Environment}.json` sets a key that the `appsettings.json` beside it does not have |

- **`appsettings*.json` files** are checked as .NET loads configuration, exactly as `json validate` checks them (see
  [JSON with comments](commands.md#json-with-comments-jsonc)): as JSONC, flattened into keys such as
  `Logging:LogLevel:Default` (array items become `:0`, `:1` and so on) and compared ignoring case. Objects named
  `Logging` and `logging` merge, but a value set twice in any spelling is a duplicate, and so is `{"a:b": 1, "a": {"b":
  2}}`. .NET stops at the first duplicate; the check lists them all, each with the line that set the key first.
- **Other files** are checked for their syntax: as JSONC if they are named `launchSettings.json` or `*.jsonc`, or with
  `--jsonc`, and as strict JSON otherwise, with a hint when strict JSON fails only because of comments or trailing
  commas. A property name that one object repeats is reported by its JSONPath, such as `$.profiles.web`, since JSON
  readers keep only one of the values; names that differ only in case are fine there, as in a `tsconfig.json`.

## Environment layers

.NET loads `appsettings.json` and then `appsettings.{Environment}.json`, whose keys override the base file's. A key in
the environment's file that the base file does not have adds a setting instead of overriding one, so a misspelt
override such as `Loging:LogLevel:Default` leaves the base value in effect without a word. `--env-layers` reports such
keys:

- Each file named `appsettings.{Environment}.json` that a pattern selects is compared with the `appsettings.json` in
  the same directory (found in any case). That file is checked too, even if no pattern selects it. An environment's
  file without one is noted on standard error and not compared.
- Keys are compared ignoring case, as .NET does, and reported in full with `:` between levels. A key counts as present
  when the base file sets it or has a section of that name, so an override may replace a whole section.
- Two kinds of key are not reported: a new item of an array that the base file has (`AllowedOrigins:2` when the base
  lists two origins, since an environment may list more), and a key below one that the base file sets to `{}`, `[]` or
  `null`, which is how a base file declares a placeholder for the environments to fill in. A new property of an
  existing array item, such as `Serilog:WriteTo:0:Args:formatter`, is reported.
- Nothing is compared when either file cannot be read as configuration (invalid JSON, or not an object); that file's
  own problem is reported instead.

The check is opt-in because a setting that only one environment needs is reported as well. On the 192 configuration
files that `dotnet new` templates write with the .NET 10 and .NET 11 SDKs, it reports one key: `DetailedErrors`, which
the Razor Pages (`webapp`) templates set in `appsettings.Development.json` only. Declaring the key in
`appsettings.json` too (`"DetailedErrors": false`) accepts it, and documents it for the other environments.

## Which files

- Patterns are paths or globs relative to the current directory; absolute paths work too, and `\` separates
  directories as `/` does on every operating system. A file that several patterns select is checked once, and files
  are reported in path order.
- A pattern with `*` or `?` is a glob, with git's wildmatch rules: `*` and `?` stay within a directory, `**` spans any
  number of directories (`**/appsettings*.json` also finds `./appsettings.json`), and `[...]` matches one character from
  a set. Globs ignore case on every operating system, so `**/appsettings*.json` finds `AppSettings.json` on Linux too
  and every runner checks the same files. (`config substitute`, which writes files, follows the file system instead.)
- The search never enters `.git`, `bin`, `obj` or `node_modules` directories, which hold copies of the config files,
  unless the pattern names one before its first wildcard, as in `src/Api/bin/**/appsettings.json`. Links to
  directories are not followed.
- `--gitignore` also skips what `.gitignore` files exclude, with the same rules as `replace --gitignore` (see
  [Find and replace](commands.md#find-and-replace)). A path without wildcards is always checked.
- A path that does not exist, or a glob that matches no file, fails the run (exit code 3) before anything is checked,
  as in `config substitute`: in CI, a wrong path is more likely than nothing to check. A directory given as a path is a
  usage error (exit code 2) that suggests a glob.

## Output and exit codes

| Format | Standard output |
|---|---|
| `text` (default) | One `path:line:column: rule: message` line per problem, then `Checked 2 files: 2 problems in 1 file.` |
| `json` | One object: `{"filesChecked": 2, "problems": [{"path", "line", "column", "rule", "key", "message"}]}`; `key` is left out when a problem has none |
| `github` | One `::error file=...,line=...,col=...,title=...::message` workflow command per problem, then the summary |
| `azure-pipelines` | One `##vso[task.logissue type=error;sourcepath=...;linenumber=...;columnnumber=...;code=<rule>]message` logging command per problem, then the summary |

Paths are relative to the current directory, with `/` separators. Columns count characters (UTF-16 code units, as
editors and CI annotations do), not bytes. Errors and notes go to standard error in every format, so standard output
stays one JSON document with `--format json`.

**No value is ever printed.** Problems name keys and positions only. A syntax error may quote the one character, or
the few letters of a misspelt `true`, `false` or `null`, where parsing stopped. (.NET's own message for a misspelt
literal quotes everything from it to the end of the file, values included; devkit keeps only those letters.) The text
of checked files cannot inject commands into a CI log: control characters in key names are written as escapes such as
`\n`, `##vso[` is broken up, and the `github` and `azure-pipelines` formats escape their properties and messages as
`@actions/core` and `azure-pipelines-task-lib` do. The test suite runs every format over files with secrets in them and
checks that none reaches the output.

| Code | Meaning |
|---|---|
| 0 | Every file is clean |
| 1 | At least one problem was found |
| 2 | Usage error: no pattern, an empty pattern, an unknown `--format`, or a directory instead of files |
| 3 | A path that does not exist, a glob that matches nothing, or a file or `.gitignore` that cannot be read |
| 130 | Cancelled with Ctrl+C |
