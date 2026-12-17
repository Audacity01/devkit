# Architecture, design and testing

How devkit is built and tested. The [command reference](commands.md) describes what each command does, and
[CONTRIBUTING.md](../CONTRIBUTING.md) has the commands to build, test and format a change.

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
  and on hand-written edge cases; see [JSON with comments](commands.md#json-with-comments-jsonc). Randomized tests
  check that formatting JSONC keeps every comment, keeps the document and gives the same result the second time.
- `config substitute` runs the JSON test suite of `microsoft/variable-substitution`, ported to C#
  (`tests/DevKit.Core.Tests/Config/JsonSubstitutionParityTests.cs`), and a CLI test runs every failure path with a
  secret in the environment and checks that no part of it reaches standard output or standard error.
- CLI tests run `devkit` in-process with in-memory standard streams and only write inside temporary directories. Every
  `--help` page is compared with an approved snapshot in `tests/DevKit.Cli.Tests/Snapshots`.
- The docs are tested too (`tests/DevKit.Cli.Tests/DocsTests.cs`): every `devkit` command line in a CI snippet parses
  with the real command tree, relative links and their `#anchors` resolve, the NuGet readme and `llms.txt` use
  absolute links only, the README stays within 150 lines, and the demo GIF stays under 1 MB.
- The demo GIF (`docs/demo/demo.gif`) is recorded from `docs/demo/demo.tape` with
  [VHS](https://github.com/charmbracelet/vhs) in Docker, running a native binary built from the same commit.
  `docs/demo/render.sh` renders it on any OS with Docker, and the "Demo GIF" workflow renders it whenever `docs/demo`
  changes (or on demand) and keeps the result as a run artifact; the GIF is never committed automatically.
- Line coverage on Linux when this was written: 99.8% for `DevKit.Core` and 97.2% for the CLI. About half of the
  uncovered CLI lines bind the real console, which in-process tests cannot reach.

On every push and pull request, [CI](../.github/workflows/ci.yml) runs on Linux, Windows and macOS and enforces:
formatting, analyzers with warnings as errors, all tests, at least 85% line coverage per assembly (summary on the
run page), no known-vulnerable packages (including transitive ones), no committed build output, and a native AOT
publish with a smoke test. Dependabot proposes NuGet and GitHub Actions updates weekly.

Releases come from [release.yml](../.github/workflows/release.yml) when a `vX.Y.Z` tag is pushed.

## Settings for maintainers

`devkit` itself reads no configuration (see [What devkit reads](commands.md#what-devkit-reads)). Releasing and
testing it use these:

| Name | Where | Purpose |
|---|---|---|
| Trusted publishing policy | nuget.org account settings | Lets `release.yml` push the `devkit-cli` package to nuget.org without a stored API key. The policy trusts owner `Audacity01`, repository `devkit` and workflow file `release.yml`. |
| `DEVKIT_UPDATE_SNAPSHOTS=1` | Local test runs | Accepts changed `--help` output as the new snapshot, and redraws the package icon after a change to its drawing code. |
| `DEVKIT_JSONC_CORPUS` | Local test runs | A directory of configuration files (`*.json`, `*.jsonc`) that the differential tests also compare with .NET's own parser. Unset, that test is skipped. |
