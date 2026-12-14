# DevKit

[![CI](https://github.com/Audacity01/devkit/actions/workflows/ci.yml/badge.svg)](https://github.com/Audacity01/devkit/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4)](global.json)

One .NET command-line tool, `devkit`, for everyday developer chores: format and validate JSON, convert CSV and
JSON, Base64, file checksums, URL encoding and parsing, and a find-and-replace that previews before it writes.

> **Status:** v1.0.0, maintained. CI builds the NuGet package (`Audacity01.DevKit`) on every push, and the release
> workflow publishes each tagged version to nuget.org through NuGet trusted publishing (no stored API key).
>
> **Provenance:** started in March and April 2026 as six separate console apps in this repository (then named
> `cli-tools-dotnet`). In December 2026 I consolidated them into one tested tool on .NET 10 and fixed the bugs listed
> in the [changelog](CHANGELOG.md). That rework was done with an AI coding assistant.

## What it does

- **`devkit json`**: pretty-print, minify or validate JSON. Non-ASCII text stays readable (`é`, not `\u00e9`).
- **`devkit csv`**: convert RFC 4180 CSV to JSON and back (quoted commas, escaped quotes, multi-line fields), and
  print per-column statistics.
- **`devkit base64`**: encode and decode files of any size in a streaming way.
- **`devkit hash`**: SHA-256 (or MD5/SHA-1/SHA-384/SHA-512) checksums in `sha256sum` format; verify a download
  against a published digest; compare two files.
- **`devkit url`**: percent-encode and decode, parse a URL into parts, build a URL with encoded query parameters.
- **`devkit replace`**: find and replace in stdin, a file or a directory tree. It is a dry run unless `--apply` is
  given, skips `.git`/`bin`/`obj`/`node_modules` and binary files (and, with `--gitignore`, whatever `.gitignore`
  excludes), and keeps each file's encoding, BOM and line endings.

## Quick start

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) (a newer SDK also works). CI runs the same build
and tests, plus the checks listed under [Testing and quality](#testing-and-quality):

```bash
dotnet build DevKit.slnx -c Release
dotnet test --solution DevKit.slnx -c Release --no-build
dotnet run --project src/DevKit.Cli -c Release --no-build -- --help
```

### Install

```bash
# As a .NET global tool, built from this repository
dotnet pack src/DevKit.Cli -c Release -o artifacts
dotnet tool install --global --add-source ./artifacts Audacity01.DevKit

# From nuget.org, once a release has been published there
dotnet tool install --global Audacity01.DevKit
```

Each tagged [release](https://github.com/Audacity01/devkit/releases) also carries self-contained native binaries
(no .NET runtime needed) for `win-x64`, `linux-x64` and `osx-arm64`, plus a `SHA256SUMS` file:
`sha256sum -c SHA256SUMS --ignore-missing`. The binaries are not code-signed, so macOS asks for confirmation the first
time (or run `xattr -d com.apple.quarantine ./devkit`).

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
broken.json: invalid JSON at line 1, position 16: The JSON array contains a trailing comma at the end which is not supported in this mode.
```

`format` takes `--indent <spaces>` (0 to 16, default 2). `validate` accepts several files and exits with 1 if any is
invalid.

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
```

Whitespace and line breaks in the input are ignored when decoding; truncated input is an error.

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
| 1 | Invalid input data, a failed check (`json validate`, `hash verify`, `hash compare`) or a regex timeout |
| 2 | Usage error: unknown command, bad option value, empty search text, invalid regular expression |
| 3 | I/O error: a file or directory could not be read or written |
| 130 | Cancelled with Ctrl+C |

## Architecture

```mermaid
flowchart LR
    shell(["shell or script"]) -- "arguments, stdin" --> parse
    subgraph cli ["DevKit.Cli (the devkit executable)"]
        parse["System.CommandLine:<br/>parsing, help, validation"] --> commands["Commands:<br/>json, csv, base64, hash, url, replace"]
        commands --> io["CliIO and CliAction:<br/>stdin or file input, atomic -o output,<br/>exceptions to exit codes"]
    end
    subgraph core ["DevKit.Core (no console or file-system access)"]
        services["JsonTools, CsvReader/CsvWriter/CsvConverter,<br/>Base64Codec, Checksum, UrlTools,<br/>TextReplacer, TextFileCodec, GlobFilter,<br/>GitIgnoreMatcher"]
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
- **A small gitignore matcher instead of a library.** `Microsoft.Extensions.FileSystemGlobbing`, which handles
  `--include` and `--exclude`, cannot express `.gitignore` rules: an exclude always wins over an include, so there is
  no ordered `!` negation, and it has no `?`, no `[...]` sets and no directory-only patterns. `GitIgnoreMatcher` is a
  port of git's own `wildmatch` plus git's precedence rules, checked against git's wildmatch test cases. It stays in
  `DevKit.Core` without file-system access; the CLI finds and reads the `.gitignore` files as it walks.

## Testing and quality

```bash
dotnet test --solution DevKit.slnx -c Release                                    # about 600 tests
dotnet test --solution DevKit.slnx -c Release --coverlet --coverlet-threshold 85 # with the coverage gate
dotnet format DevKit.slnx --verify-no-changes                                    # formatting and code style
```

- xUnit v3 with Shouldly on Microsoft.Testing.Platform; table-driven cases cover RFC 4180 edge cases, RFC 4648 and
  FIPS 180 test vectors, git's wildmatch test suite, Unicode, BOMs and UTF-16/32 files.
- CLI tests run `devkit` in-process with in-memory standard streams and only write inside temporary directories. Every
  `--help` page is compared with an approved snapshot in `tests/DevKit.Cli.Tests/Snapshots`.
- Line coverage on Linux when this was written: 99.7% for `DevKit.Core` and 96.3% for the CLI. About half of the
  uncovered CLI lines bind the real console, which in-process tests cannot reach.

On every push and pull request, [CI](.github/workflows/ci.yml) runs on Linux, Windows and macOS and enforces:
formatting, analyzers with warnings as errors, all tests, at least 85% line coverage per assembly (summary on the
run page), no known-vulnerable packages (including transitive ones), no committed build output, and a native AOT
publish with a smoke test. Dependabot proposes NuGet and GitHub Actions updates weekly.

Releases come from [release.yml](.github/workflows/release.yml) when a `vX.Y.Z` tag is pushed.

## Configuration

`devkit` reads no configuration files or environment variables and needs no secrets.

| Name | Where | Purpose |
|---|---|---|
| Trusted publishing policy | nuget.org account settings | Lets `release.yml` push the package to nuget.org without a stored API key. The policy trusts owner `Audacity01`, repository `devkit` and workflow file `release.yml`. |
| `DEVKIT_UPDATE_SNAPSHOTS=1` | Local test runs | Accepts changed `--help` output as the new snapshot. |

## Limitations and roadmap

- CSV values are always strings (no type inference), the delimiter is a single character and the quote is always `"`.
  Legacy encodings such as Windows-1252 must be converted to UTF-8 first (see the `iconv` example above).
- JSON input must be UTF-8 and one document; comments and trailing commas are rejected. Large documents are held in
  memory.
- `replace` works on UTF-8, UTF-16 and UTF-32 files only (legacy code pages are skipped) and does not follow symbolic
  links. `--gitignore` does not read `.git/info/exclude`, the global excludes file or git's index.
- Base64 uses the standard alphabet only (no base64url) and does not wrap lines.
- Native binaries are not code-signed.
- Possible next steps: base64url.

## License and credits

[MIT](LICENSE), copyright 2026 Vaibhav Joshi.

Built on [System.CommandLine](https://github.com/dotnet/command-line-api) and
[Microsoft.Extensions.FileSystemGlobbing](https://www.nuget.org/packages/Microsoft.Extensions.FileSystemGlobbing).
Tested with [xUnit](https://xunit.net/), [Shouldly](https://github.com/shouldly/shouldly),
[coverlet](https://github.com/coverlet-coverage/coverlet) and
[ReportGenerator](https://github.com/danielpalme/ReportGenerator).
