# DevKit

[![CI](https://github.com/Audacity01/devkit/actions/workflows/ci.yml/badge.svg)](https://github.com/Audacity01/devkit/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/devkit-cli)](https://www.nuget.org/packages/devkit-cli)
[![NuGet downloads](https://img.shields.io/nuget/dt/devkit-cli)](https://www.nuget.org/packages/devkit-cli)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4)](global.json)

One .NET command-line tool, `devkit`, for everyday developer chores: substitute environment variables and secrets into
`appsettings.json` in CI, format, validate, query and compare JSON, convert CSV and JSON, Base64, file checksums and
HMACs, URL encoding and parsing, JWT decoding, UUID generation, Unix time and time zone conversion, and a
find-and-replace that previews before it writes.

> **Status:** v1.2.0, maintained. From v1.3.0 the tool is published on nuget.org as
> [`devkit-cli`](https://www.nuget.org/packages/devkit-cli): `dotnet tool install -g devkit-cli`. v1.2.0 and earlier
> were published as [`Audacity01.DevKit`](https://www.nuget.org/packages/Audacity01.DevKit), which is deprecated (see
> [Moving from Audacity01.DevKit](#moving-from-audacity01devkit)). CI builds the package on every push, and the
> release workflow publishes each tagged version to nuget.org through NuGet trusted publishing (no stored API key).
>
> **Provenance:** started in March and April 2026 as six separate console apps in this repository (then named
> `cli-tools-dotnet`). In December 2026 I consolidated them into one tested tool on .NET 10 and fixed the bugs listed
> in the [changelog](CHANGELOG.md). That rework was done with an AI coding assistant.

## What it does

- **`devkit config check`**: check `appsettings.json` and other JSON config files in CI the way .NET reads them:
  syntax with comments, keys set twice in any spelling and, with `--env-layers`, keys in `appsettings.{Environment}.json`
  that `appsettings.json` does not have, such as a misspelt override. It reports each problem's file, line and column
  as text, JSON, GitHub Actions annotations or Azure Pipelines logging commands, and never prints a value (see
  [Checking config files](#checking-config-files)).
- **`devkit config substitute`**: set existing keys in `appsettings.json` and other JSON files from environment
  variables such as `ConnectionStrings__Default`, with the rules of the archived `microsoft/variable-substitution`
  GitHub Action. Comments and formatting stay, no key is added, and values never appear in the output (see
  [Config substitution](#config-substitution)).
- **`devkit json`**: pretty-print, minify or validate JSON, pick values out of it with a JSONPath such as
  `$.orders[*].id`, or compare two documents by structure, ignoring formatting and key order. `appsettings.json` and
  other files that .NET reads with comments are read the way .NET reads them, and `validate` reports the duplicate
  keys that would stop the app from starting (see [JSON with comments](#json-with-comments-jsonc)). Non-ASCII text stays
  readable (`é`, not `\u00e9`).
- **`devkit csv`**: convert RFC 4180 CSV to JSON and back (quoted commas, escaped quotes, multi-line fields), and
  print per-column statistics.
- **`devkit base64`**: encode and decode files of any size in a streaming way, as standard Base64 or as base64url
  (`--url`), the URL-safe form used in JWTs.
- **`devkit hash`**: SHA-256 (or MD5/SHA-1/SHA-384/SHA-512) checksums in `sha256sum` format; verify a download
  against a published digest; compare two files. `hash hmac` computes an HMAC-SHA256/384/512 with a key from an
  environment variable or a file, and checks a webhook signature in constant time.
- **`devkit url`**: percent-encode and decode, parse a URL into parts, build a URL with encoded query parameters.
- **`devkit jwt`**: decode a JSON Web Token's header and payload and show its `iat`, `nbf` and `exp` times in UTC and
  relative to now. It does **not** verify the signature.
- **`devkit uuid`**: generate random (version 4) or time-ordered (version 7) UUIDs, up to 10,000 at a time.
- **`devkit time`**: show a Unix timestamp (seconds or milliseconds) or an ISO 8601 time, or the current time, in UTC,
  in any time zone (IANA or Windows ID, on every OS), as Unix seconds and milliseconds, and relative to now.
- **`devkit replace`**: find and replace in stdin, a file or a directory tree. It is a dry run unless `--apply` is
  given, skips `.git`/`bin`/`obj`/`node_modules` and binary files (and, with `--gitignore`, whatever `.gitignore`
  excludes), and keeps each file's encoding, BOM and line endings.

## Quick start

`devkit` is a .NET tool, published on nuget.org as [`devkit-cli`](https://www.nuget.org/packages/devkit-cli). It
needs the [.NET 10 SDK](https://dotnet.microsoft.com/download) or newer, and the command is `devkit` whichever way you
install it:

| Way | Install with | Then run |
|---|---|---|
| Global tool, for your user | `dotnet tool install -g devkit-cli` | `devkit ...` |
| Without installing (`dnx` downloads it on first use) | nothing | `dnx devkit-cli -- ...` |
| Local tool manifest, pinned per repository (CI, teams) | `dotnet tool install devkit-cli` | `dotnet devkit ...` |

```bash
dotnet tool install -g devkit-cli
devkit --help
```

`dotnet tool update -g devkit-cli` upgrades it to the latest release, and `dotnet tool uninstall -g devkit-cli`
removes it.

`dnx` reads its own options, such as `--version`, `--help` and `-v`, anywhere on the line, so put `--` after the
package ID; everything after it goes to `devkit`: `dnx devkit-cli -- uuid --version 7`. Without the `--`, that
command would look for version 7 of the package. `dnx devkit-cli@<version> -- ...` runs a specific version.

A local tool manifest records the version in the repository, so every clone and every CI job runs the same one:

```bash
dotnet new tool-manifest          # once per repository; commit the manifest it creates
dotnet tool install devkit-cli    # adds devkit-cli, at the latest version, to the manifest
dotnet tool restore               # in a fresh clone or a CI job
dotnet devkit json validate appsettings.json
```

### Moving from Audacity01.DevKit

Up to v1.2.0 the package was published as `Audacity01.DevKit`. That ID is deprecated and gets no new versions; the
command is still `devkit` and works the same. Both packages install a `devkit` command, so remove the old one first:

```bash
dotnet tool uninstall -g Audacity01.DevKit
dotnet tool install -g devkit-cli
```

In a local tool manifest, run `dotnet tool uninstall Audacity01.DevKit` and then `dotnet tool install devkit-cli`, and
commit the manifest.

### Native binaries

Each tagged [release](https://github.com/Audacity01/devkit/releases) also carries self-contained native binaries
(no .NET runtime needed) for `win-x64`, `linux-x64` and `osx-arm64`, plus a `SHA256SUMS` file:
`sha256sum -c SHA256SUMS --ignore-missing`. The binaries are not code-signed, so macOS asks for confirmation the first
time (or run `xattr -d com.apple.quarantine ./devkit`).

### Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) (a newer SDK also works). CI runs the same build
and tests, plus the checks listed under [Testing and quality](#testing-and-quality):

```bash
dotnet build DevKit.slnx -c Release
dotnet test --solution DevKit.slnx -c Release --no-build
dotnet run --project src/DevKit.Cli -c Release --no-build -- --help
```

To install the tool you built instead of the published one:

```bash
dotnet pack src/DevKit.Cli -c Release -o artifacts
dotnet tool install -g --add-source ./artifacts devkit-cli
```

## Usage

Every command follows the same conventions:

- **Input:** a file path, or standard input when the path is omitted or `-`. Omitting it at an interactive terminal is
  a usage error rather than a silent wait.
- **Output:** standard output, or a file with `-o/--output`. Files are written to a temporary sibling and moved into
  place only on success, so a failed run never leaves a half-written file and `-o` may name the input file.
- **Text encoding:** text input must be UTF-8; `csv`, `url` and `replace` also accept UTF-16 or UTF-32 that starts
  with a byte-order mark. Anything else is rejected with exit code 1 instead of being quietly turned into `�`
  characters. (`base64 encode` and `hash` read any bytes.)
- **Errors** go to standard error, and **Ctrl+C** cancels.
- `devkit <command> --help` describes every argument and option.

### Checking config files

`config check <patterns...>` checks `appsettings.json` and other JSON config files the way .NET reads them and
reports every problem with its file, line and column. It exits with 1 if it finds any, and it never prints a value,
only key names and positions:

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
```

In a GitHub Actions workflow, `--format github` turns each problem into an annotation on the pull request
(`--format azure-pipelines` does the same for Azure Pipelines, and `--format json` writes one report object):

```yaml
- name: Check config files
  run: dnx devkit-cli -- config check "**/appsettings*.json" "**/launchSettings.json" --gitignore --env-layers --format github
```

- **What is checked:** `appsettings*.json` files as .NET loads configuration, as `json validate` checks them (JSONC,
  an object at the top level, no key set twice in any spelling); other files for their syntax (JSON, or JSONC for
  `launchSettings.json`, `*.jsonc` or with `--jsonc`) and for a property name repeated in one object.
- **`--env-layers`** also reports keys that an `appsettings.{Environment}.json` sets but the `appsettings.json` beside
  it does not have, such as a misspelt override, which .NET would add as a new setting while the base value stays in
  effect. New array items and keys below a `{}`, `[]` or `null` placeholder are not reported.
- **Files:** globs (`*`, `?`, `**`, `[...]`) relative to the current directory, ignoring case on every OS; `.git`,
  `bin`, `obj` and `node_modules` are never searched, and `--gitignore` skips what `.gitignore` excludes. A pattern that
  matches no file fails the run with exit code 3, as in `config substitute`.

[docs/config-check.md](docs/config-check.md) has the rules, CI snippets for GitHub Actions, Azure Pipelines and
GitLab, the output formats and the exit codes.

### Config substitution

`config substitute --files <globs>` sets keys that already exist in JSON and JSONC files from environment variables
named after them, as the archived
[`microsoft/variable-substitution`](https://github.com/microsoft/variable-substitution) GitHub Action does for JSON:

```console
$ cat publish/appsettings.json
{
  // Set at deploy time.
  "ConnectionStrings": { "Default": "Server=localhost;Database=app" },
  "Port": 8080
}
$ export ConnectionStrings__Default='Server=db.example.com;Database=app;Password=...' Port=9090
$ devkit config substitute --files 'publish/*.json'
publish/appsettings.json
  ConnectionStrings.Default (from ConnectionStrings__Default)
  Port
Substituted 2 keys in 1 file.
$ cat publish/appsettings.json
{
  // Set at deploy time.
  "ConnectionStrings": { "Default": "Server=db.example.com;Database=app;Password=..." },
  "Port": 9090
}
```

- **Names:** keys separated by `.` (as in the action), `__` (as .NET names environment variables) or `:`, matched
  case-sensitively; array items are numbered keys, as in `Features.0.Enabled`. Only existing keys change, and a value
  keeps the type it has in the file: `Port` stays a number.
- **Files:** `--files` takes paths and globs (`*`, `?`, `**`, `[...]`) separated by commas, like the action's `files`
  input. Every file is read and substituted before any is written, so an invalid file, a missing one or a pattern that
  matches nothing leaves all of them unchanged; `--dry-run` lists what would change. XML and YAML files are refused
  (exit code 2) with a link to the issue that tracks them.
- **Kept:** comments, whitespace, key order, trailing commas, line endings, byte-order mark and encoding. Only the
  replaced values change.
- **Never printed:** values. The output lists files and key names, also on errors, and a test checks every failure
  path for leaks. The action, by contrast, logs each value it writes.

[docs/config-substitute.md](docs/config-substitute.md) has the full rules, CI snippets for GitHub Actions, Azure
Pipelines and GitLab, the type table and every difference from the action.

### JSON

```console
$ devkit json format user.json
{
  "name": "Zoë",
  "tags": [
    "<b>",
    "café"
  ],
  "active": true
}
$ cat user.json | devkit json minify
{"name":"Zoë","tags":["<b>","café"],"active":true}
$ cat broken.json
{"tags": ["a", ]}
$ devkit json validate user.json broken.json
user.json: valid JSON (object)
broken.json: invalid JSON at line 1, position 16: The JSON array contains a trailing comma at the end. It is valid JSONC, though: --jsonc allows comments and trailing commas.
```

`format` takes `--indent <spaces>` (0 to 16, default 2). `validate` accepts several files and exits with 1 if any is
invalid.

`format --check` writes nothing. It exits with 0 if the input is already exactly what `format` would write (with the
same `--indent`), and otherwise names the first line that differs and exits with 1, so CI can enforce the formatting.
It compares text, so a UTF-8 byte-order mark and CRLF line endings do not count, and a Windows checkout with
`core.autocrlf` gets the same answer as Linux:

```console
$ devkit json format user.json -o user.json
$ devkit json format --check user.json
user.json: formatted
$ devkit json minify user.json | devkit json format --check
-: not formatted; first difference at line 1
```

#### JSON with comments (JSONC)

.NET reads `appsettings.json` and `launchSettings.json` with comments and trailing commas allowed, so every `json`
command reads files named like them the same way: `appsettings*.json` (such as `appsettings.Development.json`),
`launchSettings.json` and `*.jsonc`, in any case. For another file, or for standard input, pass `--jsonc`.

```console
$ cat appsettings.json
{
/*
The following identity settings need to be configured
before the project can be successfully executed.
*/
  "AzureAd": {
    "Instance": "https://login.microsoftonline.com/",
    "ClientId": "11111111-1111-1111-11111111111111111",
  },
  "AllowedHosts": "*" // any host
}
$ cat appsettings.Production.json
{
  "Logging": { "LogLevel": { "Default": "Warning" } },
  "logging": { "loglevel": { "default": "Error" } },
  "AllowedHosts": "example.com",
  "AllowedHosts": "contoso.com"
}
$ devkit json validate appsettings.json appsettings.Production.json
appsettings.json: valid JSONC (object)
appsettings.Production.json: invalid configuration at line 3, position 30: A duplicate key 'logging:loglevel:default' was found; it is already set at line 2 as 'Logging:LogLevel:Default' (keys ignore case).
appsettings.Production.json: invalid configuration at line 5, position 3: A duplicate key 'AllowedHosts' was found; it is already set at line 4.
$ echo $?
1
$ devkit json format appsettings.json
{
  /*
  The following identity settings need to be configured
  before the project can be successfully executed.
  */
  "AzureAd": {
    "Instance": "https://login.microsoftonline.com/",
    "ClientId": "11111111-1111-1111-11111111111111111"
  },
  "AllowedHosts": "*" // any host
}
$ devkit json minify appsettings.json
{"AzureAd":{"Instance":"https://login.microsoftonline.com/","ClientId":"11111111-1111-1111-11111111111111111"},"AllowedHosts":"*"}
```

- **What is accepted** is what .NET's JSON configuration provider (`Microsoft.Extensions.Configuration.Json`) and the
  SDK's `launchSettings.json` reader accept, because devkit parses with the same `System.Text.Json` options:
  `//` and `/* */` comments wherever whitespace may go, except between a name and its colon, and one trailing comma
  at the end of an object or array (`[1,,]` is still an error). The text may be UTF-8, with or without a byte-order
  mark, or UTF-16 or UTF-32 with one.
- **For `appsettings*.json`, `validate` reports what stops .NET from loading the file**, not only syntax errors
  (`invalid configuration` rather than `invalid JSONC`). The top-level value must be an object, and no key may be set
  twice. .NET flattens the file into keys such as `Logging:LogLevel:Default` (array items become `:0`, `:1` and so
  on) and compares them ignoring case: objects named `Logging` and `logging` merge, but a value set twice, in any
  spelling, fails with "A duplicate key '...' was found." So does `{"a:b": 1, "a": {"b": 2}}`, where `a:b` is set
  twice. .NET stops at the first duplicate; devkit lists them all, each with its line and the line that set the key
  first. A name or string with an escaped unpaired surrogate such as `\ud800` is reported too, since .NET cannot read
  it. Each problem is a line on standard error, and the exit code is 1.
- **Other JSONC files are checked for syntax only:** `launchSettings.json`, `*.jsonc` and anything read with
  `--jsonc` may have any top-level value and keys that differ only in case, as a `tsconfig`-style file may.
- **One deliberate difference:** bytes that are not valid UTF-8 (or not valid UTF-16 or UTF-32 after a byte-order
  mark) are an error. .NET would read them as `�` replacement characters and change the setting without a word.
- **`format` keeps comments.** A comment at the end of a line stays at the end of that line, after the comma; any
  other comment gets a line of its own at the indentation of the items around it, and a multi-line block comment
  moves with it. Trailing commas are removed. `minify` leaves comments out, so its output is plain JSON for tools
  such as `jq`. `query` and `diff` ignore comments.
- **Strict JSON that is valid JSONC says so**, as for `broken.json` above, so a file with another name is one
  `--jsonc` away.
- **How it is checked:** differential tests load each file through .NET's own `ConfigurationBuilder().AddJsonFile()`
  and through devkit, and require the same keys and values, or the same error at the same line and position. The
  files are the 192 configuration files that `dotnet new` writes for 33 template variants with the .NET 10 and .NET
  11 SDKs, and over 120 edge cases: comments at the end of the file, inside strings and nested, trailing commas,
  byte-order marks and UTF-16 and UTF-32, and duplicate keys in every spelling, including Unicode case folding.

#### Querying JSON

`json query <path> [input]` prints the values a JSONPath selects, each as compact JSON on its own line:

```console
$ cat orders.json
{
  "customer": { "name": "Zoë", "email": "zoe@example.com" },
  "orders": [
    { "id": 1041, "total": 18.50, "items": [{ "sku": "BK-1", "title": "Café Stories" }] },
    { "id": 1042, "total": 7, "items": [{ "sku": "MG-2", "title": "Mug" }, { "sku": "PN-3", "title": "Pen" }] }
  ],
  "content-type": "application/json"
}
$ devkit json query '$.orders[*].id' orders.json
1041
1042
$ devkit json query '$.orders[-1].items[0]' orders.json
{"sku":"MG-2","title":"Mug"}
$ devkit json query '$..title' orders.json --raw
Café Stories
Mug
Pen
$ cat orders.json | devkit json query '$["content-type"]' -r
application/json
$ devkit json query '$.orders[*].total' orders.json --first
18.50
$ devkit json query '$.customer.phone' orders.json
no match: $.customer.phone selects nothing in orders.json
$ echo $?
1
$ devkit json query '$.content-type' orders.json
error: invalid path '$.content-type' at column 10: expected . or [ to start the next step, found '-'; names with other characters go in brackets and quotes, as in ['content-type'].
Run 'devkit json query --help' for usage.
```

The path is a subset of JSONPath ([RFC 9535](https://www.rfc-editor.org/rfc/rfc9535)). In bash, zsh or PowerShell,
put it in single quotes, since `$` and `[` are special there; in cmd.exe, use double quotes:

| Syntax | Selects | Example |
|---|---|---|
| `$` | The whole document; every path starts with it | `$` |
| `.name` | The member `name` of an object. The name has letters, digits, `_` and non-ASCII characters, and does not start with a digit | `$.customer.name` |
| `['name']` or `["name"]` | The member with any name, written with JSON escapes such as `\\`, `\n` or `\u00e9`. A quote needs a backslash only inside the same kind of quote: `['it\'s']`, `["it's"]` | `$['content-type']` |
| `[n]` | Element `n` of an array, counting from 0; a negative index counts from the end, so `[-1]` is the last | `$.orders[-1]` |
| `.*` or `[*]` | Every member value of an object or element of an array | `$.orders[*].id` |
| `..` | The selector after it (`..name`, `..*`, `..[0]`, `..['name']`) applied at any depth | `$..sku` |

- **Output:** one value per line, in document order; with `..`, a value comes before the values inside it. Values are
  compact JSON with numbers as written (`18.50` stays `18.50`) and readable text, as with `json minify`. `-r/--raw`
  prints strings without quotes or escapes (a string with line breaks spans several lines); other values stay JSON.
  `--first` stops at the first match, and `-o` writes to a file.
- **No match** exits with 1 and says so on standard error, as `grep` does when no line matches, so a script can test
  for a value with `if devkit json query '$.error' response.json > /dev/null 2>&1; then ...`. A selector that does
  not apply, such as `.name` on an array or `[5]` on a shorter one, selects nothing rather than failing, and an `-o`
  file is left as it was.
- **An invalid path** is a usage error (exit code 2) that names the column of the problem. Filters (`[?...]`), slices
  (`[1:3]`), selector lists (`[0,1]`) and functions are not supported, and say so. Spaces are allowed inside
  brackets only.
- If a member name appears twice in one object, `.name` selects the last value, as JavaScript does; `.*` returns
  both.
- Like the other `json` commands, `query` reads the whole document into memory before it searches; the matches are
  then written as they are found.

#### Comparing JSON

`json diff <left> <right>` compares two documents by structure and value and prints one line per difference:
`+ path value` for an added value, `- path value` for a removed one and `~ path old -> new` for a change. Like the Unix
`diff`, it exits with 0 when the documents are equal and 1 when they differ:

```console
$ cat old.json
{"name": "devkit", "version": "1.1.0", "tags": ["json", "csv"], "owner": {"login": "ada", "id": 42}, "draft": true}
$ cat new.json
{
  "version": "1.2.0",
  "name": "devkit",
  "tags": ["json", "csv", "jwt"],
  "owner": {"id": 42.0, "login": "grace"},
  "license": null
}
$ devkit json diff old.json new.json
- $.draft true
+ $.license null
~ $.owner.login "ada" -> "grace"
+ $.tags[2] "jwt"
~ $.version "1.1.0" -> "1.2.0"
$ echo $?
1
$ devkit json minify new.json | devkit json diff - new.json && echo same
same
$ cat a.json
{"id": 9007199254740993, "café": {"prix": 1.50}}
$ cat b.json
{"café": {"prix": 1.5, "devise": "EUR"}, "id": 9007199254740992}
$ devkit json diff a.json b.json
+ $['café'].devise "EUR"
~ $.id 9007199254740993 -> 9007199254740992
$ devkit json diff a.json b.json --json
[
  {
    "op": "added",
    "path": "$['café'].devise",
    "right": "EUR"
  },
  {
    "op": "changed",
    "path": "$.id",
    "left": 9007199254740993,
    "right": 9007199254740992
  }
]
$ devkit json diff old.json broken.json
error: broken.json: invalid JSON at line 1, position 16: The JSON array contains a trailing comma at the end. It is valid JSONC, though: --jsonc allows comments and trailing commas.
```

- **What counts as equal:** whitespace and the order of an object's members never matter. Array items are compared by
  index, so an item inserted at the front shows up as a change to every item after it. Strings are compared
  ordinally after unescaping: `"\u00e9"` equals `"é"`, but there is no case folding or Unicode normalization.
  Numbers are compared by their exact decimal value: `1`, `1.0`, `1e0` and `10E-1` are equal, and so are `0` and
  `-0`, but `9007199254740993` and `9007199254740992` differ even though they round to the same `double`. A value
  whose type changes, such as `1` to `"1"` or an object to an array, is one `~` line for the whole value.
- **Paths** start at `$`. A member whose name is an ASCII identifier is written `.name`; any other name goes in
  brackets, as in `$['first name']` or `$['café']`, with `'`, `\` and control characters escaped as in RFC 9535
  normalized paths (`\'`, `\\`, `\n`, `\u001b`). Array items are `[0]`, `[1]` and so on. Lines are sorted by path:
  members by name in ordinal (UTF-16 code unit) order, items by index. Every path is also a `json query` path, so
  `devkit json query '$.owner.login' new.json` prints the new value, `"grace"`.
- **Inputs:** either one can be `-` for standard input, but not both (exit code 2). Invalid JSON exits with 1 and the
  error names the input, as above. So does valid JSON that cannot be compared: an object that has the same property
  name twice (the comparison would be ambiguous) or a string with an unpaired surrogate escape such as `\ud800`; the
  error says where, as in `error: data.json: The object at $.items[0] has the property name "id" more than once, so it
  cannot be compared.`
- **`--json`** prints an array of `{op, path, left, right}` objects, where `op` is `added`, `removed` or `changed`.
  `left` is left out for an added value and `right` for a removed one, so a `null` value is never confused with a
  missing one. Equal documents print `[]`.

### CSV

```console
$ devkit csv to-json people.csv
[
  {
    "id": "1",
    "name": "Ada",
    "note": "likes \"maths\", logic"
  },
  {
    "id": "2",
    "name": "Linus",
    "note": ""
  }
]
$ devkit csv to-json people.csv | devkit csv from-json
id,name,note
1,Ada,"likes ""maths"", logic"
2,Linus,
$ devkit csv stats people.csv
Rows:    2
Columns: 3

  #  Column     Empty   Longest
  1  id             0         1
  2  name           0         5
  3  note           1        20
$ devkit csv to-json excel-export.csv
error: the input is not UTF-8 text; convert it first, for example with iconv -f WINDOWS-1252 -t UTF-8
$ iconv -f WINDOWS-1252 -t UTF-8 excel-export.csv | devkit csv to-json --compact
[{"name":"José","city":"München"}]
```

Values stay strings. Empty or duplicate headers are renamed (`column3`, `name_2`) with a warning, and a record with
the wrong number of fields is an error that names its line. Options: `-d/--delimiter <char>` (or `tab`), `--compact`
for one-line JSON, and `stats --json`. `from-json` writes RFC 4180 CRLF line endings.

### Base64

```console
$ printf hello | devkit base64 encode
aGVsbG8=
$ echo aGVsbG8= | devkit base64 decode
hello
$ devkit base64 encode photo.jpg -o photo.b64 && devkit base64 decode photo.b64 -o copy.jpg
$ printf '<<???>>' | devkit base64 encode
PDw/Pz8+Pg==
$ printf '<<???>>' | devkit base64 encode --url
PDw_Pz8-Pg
$ echo eyJzdWIiOiIxMjM0NTY3ODkwIiwibmFtZSI6IkpvaG4gRG9lIn0 | devkit base64 decode --url
{"sub":"1234567890","name":"John Doe"}
```

Whitespace and line breaks in the input are ignored when decoding; truncated input is an error.

`--url` switches either command to base64url (RFC 4648 §5), the URL- and filename-safe alphabet used in JWTs and
URLs: `-` and `_` take the place of `+` and `/`. `encode --url` leaves out the `=` padding, and `decode --url` accepts
input with or without it. A `+` or `/` in base64url input, or a `-` or `_` in standard Base64, is invalid input
(exit code 1).

### Checksums

```console
$ devkit hash compute hello.txt copy.txt
5891b5b522d5df086d0ff0b110fbd9d21bb4fc7163af34d08286a2e846f6be03  hello.txt
5891b5b522d5df086d0ff0b110fbd9d21bb4fc7163af34d08286a2e846f6be03  copy.txt
$ devkit hash verify hello.txt 5891b5b522d5df086d0ff0b110fbd9d21bb4fc7163af34d08286a2e846f6be03
OK: hello.txt matches (SHA-256)
$ devkit hash verify hello.txt b1946ac92492d2347c6235b4d2611184
warning: MD5 is not collision-resistant; use it only to detect accidental corruption.
OK: hello.txt matches (MD5)
```

`compute` output can be saved and checked with `sha256sum -c`. `verify` infers the algorithm from the digest length
unless `-a` is given, and exits with 1 on a mismatch. `compare a b` exits with 0 when two files are identical.

### HMACs

```console
$ export WEBHOOK_SECRET="It's a Secret to Everybody"
$ printf 'Hello, World!' > payload.json
$ devkit hash hmac payload.json --key-env WEBHOOK_SECRET
757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17
$ SIGNATURE=sha256=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17
$ devkit hash hmac payload.json --key-env WEBHOOK_SECRET --verify "$SIGNATURE"
OK: payload.json matches the signature (HMAC-SHA256)
$ printf 'Hello, World?' | devkit hash hmac --key-env WEBHOOK_SECRET --verify "$SIGNATURE"
MISMATCH: - does not match the signature (HMAC-SHA256)
$ echo 4a656665 > jefe.hex
$ printf 'what do ya want for nothing?' | devkit hash hmac --key-file jefe.hex --key-encoding hex -a sha512 --base64
Fkt6e/z4GeLjlfvnO1bgo4e9ZCIugx/WECcM1+olBVSXWL91wFqZSm0DT2X48Ob9yuqxo01Ka0tjbgcKOLznNw==
$ devkit hash hmac payload.json --key "$WEBHOOK_SECRET"
error: the key cannot be an argument, where shell history and process lists would keep it; use --key-env <variable> or --key-file <file>.
```

The first example is the one in GitHub's guide to validating webhook deliveries, and the last HMAC is RFC 4231 test
case 2. The input is streamed, so it can be of any size.

The key is never a command-line argument, where shell history and process listings would keep it. `--key-env NAME`
reads it from an environment variable (pass the variable's name, not its value), and `--key-file <file>` reads a
file's bytes; `--key-file -` reads the key from standard input when the input is a file. One trailing line break is
dropped from a key file, as editors and `echo` add one, unless `--no-trim` is given. `--key-encoding` says how the
key is written: `utf8` (the default) takes the text or bytes as they are, `hex` and `base64` decode it. Error
messages never include the key, and a key file over 64 KiB is refused as probably the wrong file.

`-a/--algorithm` picks `sha256` (the default), `sha384` or `sha512`. The HMAC is printed as lowercase hex, or as
Base64 with `--base64`.

`--verify <signature>` compares in constant time and exits with 0 when the signature matches and 1 when it does not,
so a script can check a webhook delivery. The signature can be hex or Base64 (standard or URL-safe, padding
optional), with or without a prefix such as GitHub's `sha256=` or Slack's `v0=`. A prefix that names another
algorithm, a signature of the wrong length or one that is neither hex nor Base64 is also a mismatch, and the message
says why. On a mismatch the computed HMAC is not shown, since it would be a valid signature for whatever was sent.
A missing, empty or malformed key and a bad combination of options are usage errors (exit code 2), so a script can
tell a configuration problem from a forged delivery; a key file or input that cannot be read is exit code 3.

### URLs

```console
$ devkit url encode "café & crème"
caf%C3%A9%20%26%20cr%C3%A8me
$ devkit url parse "https://api.example.com:8443/v1/search?q=caf%C3%A9+au+lait&page=2#results"
Scheme:   https
Host:     api.example.com
Port:     8443
Path:     /v1/search
Query:    ?q=caf%C3%A9+au+lait&page=2
Fragment: #results

Query parameters:
  q = café au lait
  page = 2
$ devkit url build "https://api.example.com/search#top" "q=dotnet tools" "tag=c#"
https://api.example.com/search?q=dotnet%20tools&tag=c%23#top
```

`parse --json` prints the same parts as JSON.

### JWTs

```console
$ TOKEN=eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJ1c2VyLTQyIiwibmFtZSI6Ilpvw6siLCJzY29wZSI6Im9yZGVyczpyZWFkIiwiaWF0IjoxNzk3MjI0NDAwLCJleHAiOjE3OTcyMjgwMDB9.zJK3ymIrsRpQWYpj0VANpj4uvpjPaaPsWsL4PLo3TBs
$ devkit jwt decode "$TOKEN"
Header:
{
  "alg": "HS256",
  "typ": "JWT"
}

Payload:
{
  "sub": "user-42",
  "name": "Zoë",
  "scope": "orders:read",
  "iat": 1797224400,
  "exp": 1797228000
}

Times (UTC):
  iat  2026-12-14T05:00:00Z  issued 43 minutes ago
  exp  2026-12-14T06:00:00Z  expires in 16 minutes

Signature (not verified): zJK3ymIrsRpQWYpj0VANpj4uvpjPaaPsWsL4PLo3TBs
$ echo "Bearer $TOKEN" | devkit jwt decode --json
{
  "header": {
    "alg": "HS256",
    "typ": "JWT"
  },
  "payload": {
    "sub": "user-42",
    "name": "Zoë",
    "scope": "orders:read",
    "iat": 1797224400,
    "exp": 1797228000
  },
  "signature": "zJK3ymIrsRpQWYpj0VANpj4uvpjPaaPsWsL4PLo3TBs",
  "signatureVerified": false,
  "times": {
    "iat": {
      "utc": "2026-12-14T05:00:00Z",
      "relative": "issued 43 minutes ago"
    },
    "exp": {
      "utc": "2026-12-14T06:00:00Z",
      "relative": "expires in 16 minutes"
    }
  }
}
$ devkit jwt decode eyJhbGciOiJIUzI1NiJ9.e30
error: The input is not a JWT: it should have three parts separated by dots (header.payload.signature) but has 2.
```

**`jwt decode` does not verify the signature.** It shows what a token claims, not whether the token is genuine, so
never use its output to decide whether to trust one; verify tokens with your JWT library and the key.

The token can be an argument or standard input (piping it in, for example from the clipboard, keeps it out of your
shell history), with or without a `Bearer ` prefix and surrounding whitespace. The `iat`, `nbf` and `exp` claims are
shown in ISO 8601 UTC and relative to the current time, so the relative lines above depend on when you run it; a time
claim that is not a number, or a name that appears twice, gets a warning on standard error. `--json` prints the
header, payload, signature and times as one object. A malformed token exits with 1, and so does whitespace inside
the token (two tokens, or one wrapped across lines); encrypted tokens (JWE, five parts) are not supported.

### UUIDs

```console
$ devkit uuid
a2f890ff-6e72-42f3-a27a-f69a153fa838
$ devkit uuid --version 7 --count 3
01a27312-ee41-795d-834a-69cbdf3d2861
01a27312-ee41-7d18-9673-fc75aff3d225
01a27312-ee41-7e34-bb18-a6c9c12e1d85
$ devkit uuid -n 2 --upper --no-hyphens
DC1D8502B2BA419B9AF1B0C98CF63450
8591A32382B7431EA8E00AA826F719E3
$ devkit uuid --count 0
error: '0' is not a valid count: use a whole number from 1 to 10000.
Run 'devkit uuid --help' for usage.
```

`-v/--version 4` (the default) is 122 random bits. `--version 7` starts with a 48-bit Unix timestamp in milliseconds
(`01a27312-ee41` above), so the values sort by creation time; as database keys, new rows go to the end of an index
instead of a random page. The UUIDs of one run come out in ascending order, even when several share a millisecond.
`-n/--count` takes 1 to 10000, and the output is lowercase with hyphens unless `--upper` or `--no-hyphens` is given.
UUIDs are identifiers, not secrets: do not use them as access tokens, and note that a version 7 UUID shows when it
was made.

### Times

```console
$ devkit time
UTC:      2026-12-16T16:03:04.8558521Z
Zone:     2026-12-16T21:33:04.8558521+05:30 (Asia/Kolkata)
Unix s:   1797436984
Unix ms:  1797436984855
Relative: now
$ devkit time 1797224400 --tz America/New_York
UTC:      2026-12-14T05:00:00Z
Zone:     2026-12-14T00:00:00-05:00 (America/New_York)
Unix s:   1797224400
Unix ms:  1797224400000
Relative: 2 days ago
$ devkit time 1797224400123 --tz "India Standard Time"
UTC:      2026-12-14T05:00:00.123Z
Zone:     2026-12-14T10:30:00.123+05:30 (India Standard Time)
Unix s:   1797224400
Unix ms:  1797224400123
Relative: 2 days ago
$ devkit time 2026-12-14T05:00 --tz Asia/Kolkata
UTC:      2026-12-14T05:00:00Z
Zone:     2026-12-14T10:30:00+05:30 (Asia/Kolkata)
Unix s:   1797224400
Unix ms:  1797224400000
Relative: 2 days ago
$ devkit time 2026-11-01T01:30-04:00 --tz America/New_York --json
{
  "input": "iso8601",
  "utc": "2026-11-01T05:30:00Z",
  "zone": {
    "id": "America/New_York",
    "time": "2026-11-01T01:30:00-04:00",
    "utcOffset": "-04:00",
    "isDaylightSavingTime": true
  },
  "unixSeconds": 1793511000,
  "unixMilliseconds": 1793511000000,
  "relative": "45 days ago"
}
$ devkit time 2026-11-01T01:30-05:00 --tz America/New_York
UTC:      2026-11-01T06:30:00Z
Zone:     2026-11-01T01:30:00-05:00 (America/New_York)
Unix s:   1793514600
Unix ms:  1793514600000
Relative: 45 days ago
$ echo 1797224400 | devkit time - --unit ms --tz UTC
UTC:      1970-01-21T19:13:44.4Z
Zone:     1970-01-21T19:13:44.4+00:00 (UTC)
Unix s:   1797224
Unix ms:  1797224400
Relative: 56 years ago
$ devkit time 2026-12-14 --tz Europe/Atlantis
error: 'Europe/Atlantis' is not a time zone this system knows: use an IANA ID such as Europe/London, a Windows ID such as 'GMT Standard Time', or UTC.
Run 'devkit time --help' for usage.
```

With no value, `time` shows the current time; otherwise it reads one value from the argument, or from standard input
when the value is `-`. The relative lines above depend on when you run it, and the first example on the clock and the
computer's time zone.

- **Unix timestamps:** a number, optionally with a sign or a fraction (`-86400`, `1797224400.5`), is a Unix
  timestamp. Below 100,000,000,000 it is read as seconds and from there up as milliseconds: as seconds that number is
  in the year 5138, and as milliseconds it is 3 March 1973, so only milliseconds before then need `--unit ms`.
  `--unit s` or `--unit ms` sets the unit, and is a usage error for any other kind of value. Microsecond and nanosecond
  timestamps are rejected rather than misread.
- **ISO 8601 and RFC 3339:** anything else must be a date (`2026-12-14`, midnight) or a date and time in the extended
  format: `2026-12-14T05:00Z`, `2026-12-14 10:30:00.5+05:30`. The seconds and fraction are optional, a space or
  lowercase `t` may replace the `T`, and the offset may be `Z`, `±hh:mm`, `±hhmm` or `±hh`. **A time without an
  offset is read as UTC**, not as local time, so the result does not depend on the computer it runs on; add the offset
  to give a local time, which also picks the right one of the two `01:30`s when clocks go back (above).
- **Output:** the time in UTC and in the zone in ISO 8601 form, with fractions of a second only when there are any
  (digits beyond the seventh, 100 ns, are dropped); the zone line says when daylight saving time is in effect. The Unix
  values are whole numbers rounded down, and the relative time is `now` within a second, then whole seconds, minutes,
  hours, days or 365-day years. `--json` prints the same as one object, whose `input` says how the value was read:
  `now`, `unixSeconds`, `unixMilliseconds` or `iso8601`.
- **Time zones:** `--tz` takes an IANA ID such as `Asia/Kolkata`, a Windows ID such as `India Standard Time`, or
  `UTC`, ignoring case; without it, the computer's own time zone is used (on Linux and macOS, `TZ` when it is set).
  devkit is built without ICU (invariant globalization), so .NET on its own finds only IANA IDs on Linux and macOS and
  only Windows IDs on Windows. devkit carries the Unicode CLDR table that maps one to the other (142 Windows zones and
  594 IANA IDs, including former names such as `Asia/Calcutta`), so both kinds work everywhere. The zone rules come
  from the operating system: the tz database on Linux and macOS, the registry on Windows.

An unknown zone, a `--unit` other than `s` or `ms`, or `--unit` without a Unix timestamp exits with 2; a value that is
not a valid time, or is outside the years 0001 to 9999, exits with 1.

### Find and replace

```console
$ devkit replace OrderService CheckoutService .
README.md
  3: OrderService places orders.
src/OrderService.cs
  1: public class OrderService
  3:     // OrderService handles orders
Found 3 matches in 2 files. Dry run: nothing was written; add --apply to make the changes.
Skipped 1 binary file.
$ devkit replace OrderService CheckoutService . --include "*.cs" --apply
src/OrderService.cs
  1: public class OrderService
  3:     // OrderService handles orders
Replaced 2 matches in 1 file.
$ echo "v1.2 and v3.4" | devkit replace 'v(\d+)\.(\d+)' 'version $1.$2' --regex
version 1.2 and version 3.4
```

`--regex` uses .NET regular expressions in multiline mode with a 5-second timeout; `-i` ignores case. `--include` and
`--exclude` take globs: `*.cs` matches at any depth, `src/**/*.json` is anchored at the root, and excluding a name
such as `generated` skips that directory. With a single file, `-o` writes the result elsewhere and leaves the file
unchanged. `--apply` writes each changed file to a temporary file and renames it over the original, so Ctrl+C or a
crash never leaves a truncated file; symbolic links are written through, permissions are kept and read-only files are
refused.

`--gitignore` also skips what git would ignore, such as build output and logs:

```console
$ cat .gitignore
build/
*.log
!keep.log
$ devkit replace OrderService CheckoutService . --gitignore
keep.log
  1: OrderService: kept on purpose
src/OrderService.cs
  1: public class OrderService
  3:     // OrderService handles orders
Found 3 matches in 2 files. Dry run: nothing was written; add --apply to make the changes.
```

Without `--gitignore`, the same run also lists `app.log` and `build/OrderService.txt` (5 matches in 4 files).

It reads the `.gitignore` in every directory it walks, plus those in the directories above it up to the top of the git
work tree (the nearest directory with a `.git` entry), and follows gitignore(5):

- **Supported:** blank lines and `#` comments; `\` escapes such as `\#`, `\!` and an escaped trailing space; `!`
  negation, where the last matching pattern wins and a deeper `.gitignore` overrides a parent one; a trailing `/` to
  match directories only; a leading or inner `/` to anchor a pattern at its `.gitignore`'s directory (without one it
  matches a name at any depth); `*`, `?`, sets such as `[a-z]`, `[!a-z]` and `[[:digit:]]`; and `**` in `**/name`,
  `dir/**` and `a/**/b`. Files with CRLF line endings or a byte-order mark work.
- **As in git:** a file inside an ignored directory cannot be re-included; patterns ignore case on Windows and macOS
  (git's default `core.ignorecase` there) but not on Linux; a `.gitignore` that is a symbolic link is not read;
  `.git`, whether a directory or a file, is always skipped; and inside a nested repository or submodule (a directory
  with its own `.git`) only that repository's `.gitignore` files apply, as when git runs there.
- **One difference:** when patterns ignore case, an upper-case letter in a set or after `\`, as in `[A]` or `\A`,
  matches both `A` and `a`; git matches neither there.
- **Not read:** `.git/info/exclude`, the global `core.excludesFile`, and git's index, so a tracked file that matches
  a pattern is skipped although git keeps tracking it.
- The directory you name is always searched, even if a parent `.gitignore` ignores it, and `bin`, `obj` and
  `node_modules` stay skipped even if a pattern re-includes them. A `.gitignore` that cannot be read is reported and
  its directory is skipped, with exit code 3.

### Exit codes

| Code | Meaning |
|---|---|
| 0 | Success (also: `replace` found no matches) |
| 1 | Invalid input data (including a `time` value that is not a valid time), a failed check (`config check` found a problem; `json validate`, including a duplicate key in an `appsettings.json`; `json format --check` on input that is not formatted; `hash verify`, `hash compare`, `hash hmac --verify`), no match (`json query`; `config substitute` when no key matches a variable), documents that differ (`json diff`), two variables for one key with different values (`config substitute`) or a regex timeout |
| 2 | Usage error: unknown command, bad option value (including an unknown time zone), empty search text, invalid regular expression or JSONPath, missing or malformed `hash hmac` key, an XML or YAML file or a directory given to `config substitute --files`, a directory given to `config check` as a plain path |
| 3 | I/O error: a file or directory could not be read or written, or a `config check` or `config substitute --files` pattern matches no file |
| 130 | Cancelled with Ctrl+C |

## Architecture

```mermaid
flowchart LR
    shell(["shell or script"]) -- "arguments, stdin" --> parse
    subgraph cli ["DevKit.Cli (the devkit executable)"]
        parse["System.CommandLine:<br/>parsing, help, validation"] --> commands["Commands:<br/>config, json, csv, base64, hash, url, jwt, uuid, time, replace"]
        commands --> io["CliIO and CliAction:<br/>stdin or file input, atomic -o output,<br/>exceptions to exit codes"]
    end
    subgraph core ["DevKit.Core (no console or file-system access)"]
        services["ConfigChecker, ConfigReport,<br/>JsonSubstitution, SubstitutionVariables,<br/>JsonTools, JsonPath, JsonDiff,<br/>Jsonc, JsoncFormatter, JsonConfigurationFile,<br/>CsvReader/CsvWriter/CsvConverter,<br/>Base64Codec, Checksum, Hmac, UrlTools, JwtDecoder,<br/>UuidGenerator, TimeConverter, TimeZoneLookup,<br/>TextReplacer, TextFileCodec, GlobFilter, PathGlob, GitIgnoreMatcher"]
    end
    commands -- "Stream, TextReader, TextWriter" --> services
    io -- "stdout, stderr, exit code" --> shell
```

`DevKit.Core` holds the logic as plain services over streams and strings. `DevKit.Cli` owns everything that touches
the process: arguments, standard streams, files and exit codes. The two test projects mirror that split.

## Design decisions

- **One tool instead of six apps.** The original console apps each parsed arguments by hand and copied the same error
  handling. One `devkit` on System.CommandLine gives every command the same help, validation, stdin and `-o`
  conventions and exit codes, and one test suite covers them all.
- **Core on streams, the CLI does the I/O.** Because the services take `Stream`, `TextReader` and `TextWriter`, I can
  test them in memory, and the CLI tests run the whole tool in-process against temporary directories. Two projects is
  more structure than a small tool strictly needs, but it is what makes the edge cases cheap to test.
- **Stream where it matters.** Base64, hashing and CSV-to-JSON work in chunks, so a multi-gigabyte file does not need
  that much memory. JSON formatting and replace still load one document or file at a time; I kept that simpler code
  and put a 32 MB limit on files in directory-wide replaces instead.
- **Native AOT without reflection.** JSON output goes through `Utf8JsonWriter` and a source-generated
  `JsonSerializerContext`, and the projects build with the AOT analyzers on, so trimming problems fail the build. CI
  publishes and runs a native binary on every push. The NuGet tool stays framework-dependent and rolls forward to newer
  runtimes.
- **Safe by default for edits.** `replace` only lists matches until `--apply` is given, never enters VCS or build
  output directories, and refuses binary or non-UTF files rather than risk corrupting them. Files keep their
  encoding, byte-order mark and line endings, and are replaced with a write-then-rename so an interrupted run cannot
  truncate one. In the same spirit, text in an encoding the tool cannot be sure of is rejected, not guessed at.
- **Keys stay off the command line.** `hash hmac` reads its key only from an environment variable or a file, because
  arguments end up in shell history and in process listings that other users can read. A `--key` option is
  recognised only to refuse it without repeating the value, key buffers are zeroed after use, and a failed
  `--verify` does not print the HMAC it computed.
- **A small gitignore matcher instead of a library.** `Microsoft.Extensions.FileSystemGlobbing`, which handles
  `--include` and `--exclude`, cannot express `.gitignore` rules: an exclude always wins over an include, so there is
  no ordered `!` negation, and it has no `?`, no `[...]` sets and no directory-only patterns. `GitIgnoreMatcher` is a
  port of git's own `wildmatch` plus git's precedence rules, checked against git's wildmatch test cases. It stays in
  `DevKit.Core` without file-system access; the CLI finds and reads the `.gitignore` files as it walks.
- **JSONPath, not a jq clone.** `json query` follows the standard JSONPath syntax (RFC 9535) for the selectors people
  reach for most: names, indexes, wildcards and `..`. It is a small hand-written parser and evaluator over
  `JsonDocument` with no extra dependency, it evaluates lazily so `--first` stops early, and anything it does not
  support, such as filters and slices, is rejected with the column of the problem rather than quietly matching
  nothing. Exit code 1 for no match follows `grep`, so scripts can tell "absent" from "present" without parsing the
  output.
- **JSONC the way .NET reads it, checked against .NET.** A config check is only useful if it agrees with the app
  that loads the file, so there is no JSONC library or comment-stripping preprocessor: devkit parses with the same
  `System.Text.Json` options as .NET's `JsonConfigurationFileParser`, and `JsonConfigurationFile` repeats that
  parser's walk over the document (keys joined with `:`, compared ignoring case, the same rules for empty objects and
  arrays) with a reader instead of a `JsonDocument`, so that every key and every problem has a line number. Instead
  of trusting the reimplementation, differential tests run .NET's own provider beside it on every file. `format`
  keeps comments with a small token-level formatter rather than `Utf8JsonWriter`, which can only write block comments
  on lines of their own; for a file without comments, its output is byte for byte what the JSON formatter writes,
  which randomized tests check. The configuration rules apply to `appsettings*.json` only: JSONC is a syntax, and a
  `*.jsonc` file for another tool need not follow .NET's key rules. `JsonConfigurationFile` lives in `DevKit.Core` so
  that later config commands reuse it.
- **Config substitution as a splice, not a rewrite.** `config substitute` keeps the rules of
  `microsoft/variable-substitution`, which thousands of repositories still use, and ports its JSON tests, but it does
  not parse the file into objects and serialize them again, which is how the action loses every comment. It walks the
  document with `Utf8JsonReader`, records the byte range of each value to replace, and splices the new values in, so
  everything else keeps its bytes. All files are planned in memory before the first write, so a bad file in a glob
  cannot leave a deployment half configured. Values come from the process environment and may be secrets, so they
  appear in no message: errors name variables and keys, and a value with an unpaired surrogate is refused rather than
  written as `U+FFFD`, which `Utf8JsonWriter` would do without a word.
- **`config check` reports keys, never values.** It is meant to run on every pull request, where logs are often
  public and config files hold connection strings and keys, so the problems it reports carry a key name, a rule and a
  position and nothing read from a value; tests run every output format over files with secrets in them and look for
  the secrets. It reuses `JsonConfigurationFile`, so it agrees with `json validate` and with .NET, and writes CI
  annotations itself (a few escaping rules per CI system) rather than leaving them to a wrapper script. A pattern that
  matches nothing fails the run, because a check that silently checks nothing looks the same as one that passes.
- **Time zones without ICU.** The tool runs with invariant globalization, which keeps behaviour independent of the
  machine's culture and lets the Linux binaries run without libicu installed. Without ICU, though, .NET cannot
  translate between Windows and IANA time zone IDs, so `TimeZoneInfo` finds only Windows IDs on Windows and only
  IANA IDs elsewhere. Turning ICU on for one command would have changed those properties for the whole tool, so
  `time` carries CLDR's Windows zone mapping instead (about 14 KB of text in `WindowsTimeZones`) and asks the
  operating system for the zone under the ID it knows. The offsets still come from the operating system's own rules.

## Testing and quality

```bash
dotnet test --solution DevKit.slnx -c Release                                    # about 2,600 tests
dotnet test --solution DevKit.slnx -c Release --coverlet --coverlet-threshold 85 # with the coverage gate
dotnet format DevKit.slnx --verify-no-changes                                    # formatting and code style
```

- xUnit v3 with Shouldly on Microsoft.Testing.Platform; table-driven cases cover RFC 4180 edge cases, RFC 4648,
  FIPS 180 and RFC 4231 (HMAC) test vectors, git's wildmatch test suite, the RFC 9535 JSONPath examples, Unicode, BOMs
  and UTF-16/32 files.
- Differential tests compare JSONC reading with .NET's own JSON configuration provider, on the files that `dotnet new`
  templates write (`tests/DevKit.Core.Tests/Json/Corpus`, regenerated by the `generate-templates.sh` script there)
  and on hand-written edge cases; see [JSON with comments](#json-with-comments-jsonc). Randomized tests check that
  formatting JSONC keeps every comment, keeps the document and gives the same result the second time.
- `config substitute` runs the JSON test suite of `microsoft/variable-substitution`, ported to C#
  (`tests/DevKit.Core.Tests/Config/JsonSubstitutionParityTests.cs`), and a CLI test runs every failure path with a
  secret in the environment and checks that no part of it reaches standard output or standard error.
- CLI tests run `devkit` in-process with in-memory standard streams and only write inside temporary directories. Every
  `--help` page is compared with an approved snapshot in `tests/DevKit.Cli.Tests/Snapshots`.
- Line coverage on Linux when this was written: 99.8% for `DevKit.Core` and 97.2% for the CLI. About half of the
  uncovered CLI lines bind the real console, which in-process tests cannot reach.

On every push and pull request, [CI](.github/workflows/ci.yml) runs on Linux, Windows and macOS and enforces:
formatting, analyzers with warnings as errors, all tests, at least 85% line coverage per assembly (summary on the
run page), no known-vulnerable packages (including transitive ones), no committed build output, and a native AOT
publish with a smoke test. Dependabot proposes NuGet and GitHub Actions updates weekly.

Releases come from [release.yml](.github/workflows/release.yml) when a `vX.Y.Z` tag is pushed.

## Configuration

`devkit` reads no configuration files and needs no secrets of its own. The environment it reads is the variable you
name with `hash hmac --key-env`, every variable for `config substitute` (whose names it matches with keys; it never
prints a value), and the operating system's time zone, for `devkit time` without `--tz` (on Linux and macOS, `TZ`
when it is set).

| Name | Where | Purpose |
|---|---|---|
| Trusted publishing policy | nuget.org account settings | Lets `release.yml` push the `devkit-cli` package to nuget.org without a stored API key. The policy trusts owner `Audacity01`, repository `devkit` and workflow file `release.yml`. |
| `DEVKIT_UPDATE_SNAPSHOTS=1` | Local test runs | Accepts changed `--help` output as the new snapshot, and redraws the package icon after a change to its drawing code. |
| `DEVKIT_JSONC_CORPUS` | Local test runs | A directory of configuration files (`*.json`, `*.jsonc`) that the differential tests also compare with .NET's own parser. Unset, that test is skipped. |

## Limitations

- CSV values are always strings (no type inference), the delimiter is a single character and the quote is always `"`.
  Legacy encodings such as Windows-1252 must be converted to UTF-8 first (see the `iconv` example above).
- JSON input must be UTF-8 and one document; comments and trailing commas are rejected unless the input is read as
  JSONC, which also reads UTF-16 and UTF-32 with a byte-order mark. Large documents are held in memory, by
  `json query` as well (`json diff` holds both documents). `json query` supports a subset of JSONPath: no filters,
  slices, selector lists or functions.
- `json format` does not keep blank lines, and writes the lines inside a multi-line block comment as they are, apart
  from moving them with the comment. Its output is always UTF-8.
- `json validate` and `config check` check .NET's configuration rules (duplicate keys, an object at the top level)
  only in files named `appsettings*.json`; another file that an app loads with `AddJsonFile` is checked as JSONC
  syntax.
- `config check` reads JSON only (no XML or YAML config files) and does not validate against a JSON schema.
  `--env-layers` compares an environment's file only with the `appsettings.json` in its own directory, and reports
  every key that file lacks, including a setting that only one environment needs.
- `json diff` compares arrays by index; it does not detect items that were moved or inserted. It rejects objects that
  repeat a property name and strings with an unpaired surrogate escape, which `json validate` accepts for strict
  JSON. It compares property names exactly, also in JSONC files, although .NET configuration treats `Logging` and
  `logging` as one key.
- `config substitute` handles JSON and JSONC only: XML ([#16](https://github.com/Audacity01/devkit/issues/16)) and
  YAML ([#17](https://github.com/Audacity01/devkit/issues/17)) are refused. File names that contain a comma cannot be
  given to `--files`. Every environment variable takes part, as in the action (only CI's own `runner`, `system` and
  `common` names are left out), so a top-level key that shares a name with a variable such as `Path` changes too.
  Replaced objects and arrays are written on one line, without the comments that were inside them.
- `replace` works on UTF-8, UTF-16 and UTF-32 files only (legacy code pages are skipped) and does not follow symbolic
  links. `--gitignore` does not read `.git/info/exclude`, the global excludes file or git's index.
- `base64 encode` writes one line and has no option to wrap it.
- `jwt decode` reads signed JWTs (three parts) only, not encrypted ones (JWE). It never verifies signatures or
  enforces `exp`/`nbf`; it is for reading a token, not for deciding whether to trust it.
- `hash hmac` offers SHA-2 HMACs only (no HMAC-SHA1 or HMAC-MD5). `--verify` takes one signature: a header that
  carries several values, such as Stripe's `t=...,v1=...`, must be split first, and a provider's signed text, such
  as Slack's `v0:<timestamp>:<body>`, must be built before it is piped in.
- `uuid` creates versions 4 and 7 only; the name-based versions 3 and 5 and the older time-based versions 1 and 6
  are not offered.
- `time` reads Unix seconds and milliseconds (not microseconds or nanoseconds) and ISO 8601 in the extended format
  only: no basic format such as `20261214T050000Z`, week or ordinal dates, or leap seconds (`:60`), and only the years
  0001 to 9999. A fixed offset such as `+05:30` is not accepted as a `--tz` zone. Zone rules, including what counts as
  daylight saving time, are the operating system's, so they are as current as its updates, and Windows keeps less
  history than the tz database: past times can get a different offset there (New York in January 1974 or India in the
  1940s, for example). IANA zones that CLDR does not map to a Windows zone, such as `Antarctica/Troll`, work only on
  Linux and macOS, and on Linux only with the tz database's capitals.
- Native binaries are not code-signed.

## License and credits

[MIT](LICENSE), copyright 2026 Vaibhav Joshi.

Built on [System.CommandLine](https://github.com/dotnet/command-line-api) and
[Microsoft.Extensions.FileSystemGlobbing](https://www.nuget.org/packages/Microsoft.Extensions.FileSystemGlobbing).
The Windows and IANA time zone ID mapping that `devkit time` uses is derived from the
[Unicode CLDR](https://cldr.unicode.org/) under the Unicode License v3; see
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), which the package and the release archives include.
Tested with [xUnit](https://xunit.net/), [Shouldly](https://github.com/shouldly/shouldly),
[coverlet](https://github.com/coverlet-coverage/coverlet) and
[ReportGenerator](https://github.com/danielpalme/ReportGenerator).
