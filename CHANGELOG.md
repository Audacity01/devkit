# Changelog

Notable changes to this project. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the
project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Changed

- CI builds the Native AOT binary for every release target, linux-x64, win-x64 and osx-arm64, and runs the same smoke
  test, `tests/smoke/native-aot.sh`, on each; before, it ran only the linux-x64 binary. Every action in the workflows
  is pinned to a commit SHA, the one the 1.3.0-rc.1 release ran, so a moved tag cannot change what runs, and
  Dependabot proposes a new action version only after it has been out for 7 days.

## [1.3.0-rc.1] - 2026-12-18

### Added

- `config substitute --files <globs>` sets keys that already exist in JSON and JSONC files, such as
  `appsettings.json`, from environment variables named after them, with the JSON rules of the archived
  `microsoft/variable-substitution` GitHub Action, whose JSON tests it passes: a name such as
  `ConnectionStrings.Default` is a path of keys (`__` and `:` separate keys too, so `ConnectionStrings__Default` works
  from any shell), array items are numbered keys (`Features.0.Enabled`), keys match case-sensitively, no key is ever
  added, and the value keeps the type the key has in the file (a number stays a number when the variable holds one).
  Unlike the action, only the replaced values change, so comments, formatting, key order, trailing commas, the
  byte-order mark and the encoding stay; values are never printed, not even in errors; and every file is read and
  substituted before any is written, so an invalid file, a pattern that matches nothing or a read-only file leaves all
  of them unchanged. `--files` takes paths and globs separated by commas, as the action's `files` input does, or by new
  lines; `--dry-run` lists the keys that would change. XML and YAML files are refused with exit code 2 and a link to
  the issues that track them (#16 and #17). The command exits with 1 when no key matches a variable, as the action
  fails, and with 3 when a pattern matches no file. `docs/config-substitute.md` has the rules, CI snippets and a
  table of differences from the action.
- `config check <patterns...>` checks JSON config files the way .NET reads them and reports every problem with its
  file, line and column (in characters), naming keys but never printing a value. Patterns are paths or globs relative
  to the current directory (`*`, `?`, `[...]` and `**` for any depth, case ignored); the search skips `.git`, `bin`,
  `obj` and `node_modules`, and with `--gitignore` whatever `.gitignore` files exclude. `appsettings*.json` files are
  checked as `json validate` checks them (JSONC, an object at the top level, no key set twice in any spelling); other
  files are checked as JSON, or as JSONC for `launchSettings.json`, `*.jsonc` or with `--jsonc`, and for a property
  name repeated in one object. `--env-layers` also reports each key that an `appsettings.{Environment}.json` sets but
  the `appsettings.json` beside it does not have (keys compared ignoring case and shown in full, such as
  `Loging:LogLevel:Default`), except new array items and keys below a `{}`, `[]` or `null` placeholder.
  `--format text|json|github|azure-pipelines` writes plain lines, one JSON report, GitHub Actions `::error`
  annotations or Azure Pipelines `##vso[task.logissue]` commands. Exit codes: 0 clean, 1 problems, 2 usage, 3 a
  pattern that matches no file (as in `config substitute`) or a file that could not be read. `docs/config-check.md`
  has the rules, CI snippets for GitHub Actions, Azure Pipelines and GitLab, and the output formats.
- JSON with comments (JSONC), read the way .NET reads `appsettings.json`. The `json` commands (`format`, `minify`,
  `validate`, `query` and `diff`) read files named `appsettings*.json`, `launchSettings.json` or `*.jsonc` as JSONC,
  and any input with `--jsonc`: `//` and `/* */` comments and trailing commas are accepted exactly where .NET's JSON
  configuration provider accepts them, and UTF-16 and UTF-32 text with a byte-order mark is read too. For
  `appsettings*.json` files, `validate` also reports what stops .NET from loading them as configuration: a top level
  that is not an object, a key set twice (keys are flattened to names such as `Logging:LogLevel:Default` and compared
  ignoring case, as .NET does), and a string with an unpaired surrogate escape. It lists every problem with its line
  and position, prints `valid JSONC (object)` for a good file, and exits with 1 otherwise; other JSONC files are
  checked for syntax only. `format` keeps the comments, `minify` leaves them out (its output is plain JSON), and
  trailing commas are dropped. Bytes that are not valid text are still rejected, where .NET would read them as
  U+FFFD replacement characters.
- When strict JSON fails only because of comments or trailing commas, the error says so and names `--jsonc`.
- `json format --check` writes nothing: it exits with 0 when the input is already exactly what `json format` would
  write (with the same `--indent` and `--jsonc`), and otherwise names the first line that differs and exits with 1, so
  CI can enforce the formatting. Text is compared, not bytes: a UTF-8 byte-order mark, UTF-16 or UTF-32 JSONC input
  and CRLF line endings do not count. `--check` with `-o` is a usage error.
- Differential tests check the JSONC reading against .NET's own `ConfigurationBuilder().AddJsonFile()` on the 192
  configuration files that `dotnet new` writes for 33 template variants with the .NET 10 and .NET 11 SDKs, and on
  over 120 edge cases; `DEVKIT_JSONC_CORPUS` adds a directory of files of your own.
- `docs/ci.md` has CI recipes: whole GitHub Actions, Azure Pipelines and GitLab workflows for `config check` and
  `config substitute`, version pinning, native binaries for runners without .NET, the exit codes, and how to keep
  secrets out of logs and artifacts. `docs/migrate-from-variable-substitution.md` says when moving from
  `microsoft/variable-substitution` is worth it (the archived action still works, and
  `devops-actions/variable-substitution` is a maintained fork), what the step change is and which behaviour changes.
- `llms.txt` summarises the commands and the CI recipes for coding assistants.
- A demo GIF at the top of the README, recorded with VHS from `docs/demo/demo.tape`: `docs/demo/render.sh` records it
  in Docker on any OS, and the "Demo GIF" workflow records it whenever `docs/demo` changes and keeps it as an artifact.
- Tests check the docs: every devkit command line in a CI snippet parses with the real command tree (a misspelt
  option included), relative links and their anchors resolve, the NuGet readme and `llms.txt` use absolute links
  only, the README stays within 150 lines and the GIF under 1 MB.

### Changed

- `json validate` reads a file named `appsettings*.json`, `launchSettings.json` or `*.jsonc` as JSONC, so it accepts
  comments and trailing commas there. An `appsettings*.json` file whose top level is not an object, or that sets a
  key twice, now fails, as it fails to load in .NET; `validate` used to accept it.
- Parser messages no longer end with "which is not supported in this mode": a trailing comma in strict JSON is
  "The JSON array contains a trailing comma at the end."
- The package is now published as `devkit-cli`; `Audacity01.DevKit` is deprecated and gets no new versions. The
  command is still `devkit`. Install it with `dotnet tool install -g devkit-cli`, run it without installing with
  `dnx devkit-cli -- <arguments>`, or pin it in a local tool manifest with `dotnet tool install devkit-cli`. Both
  packages install a `devkit` command, so uninstall `Audacity01.DevKit` first; the "Moving from Audacity01.DevKit"
  section of `docs/commands.md` has the commands.
- The package has an icon, and its description and tags lead with checking config files such as `appsettings.json`
  in CI; the other commands are listed as supporting utilities.
- The README is a short front door: what devkit is for, the ways to install it, copy-paste CI snippets for GitHub
  Actions, Azure Pipelines and GitLab, and how devkit compares with `sed -i`, `sha256sum`, `base64 -w0` and
  `date -d` across Linux, macOS and Windows. The full command reference moved to `docs/commands.md`, and the
  architecture, design decisions and testing notes to `docs/architecture.md`. The NuGet package readme has the same
  install table and CI snippets.
- CI snippets quote paths and globs in double quotes, which bash, PowerShell and cmd.exe all read the same way.
- CI installs the package it builds and runs it three ways (a tool path, `dnx` and a local tool manifest), and the
  release workflow refuses to publish a package with any other ID. Release notes start with install commands.

### Fixed

- An error about a misspelt `true`, `false` or `null`, such as `"Debug": tru`, no longer prints the rest of the file.
  .NET's parser quotes everything from the misspelt literal to the end of the input, so `json validate`, `json format`
  and the other `json` commands, `config substitute` and `config check` could print the values that followed it,
  connection strings and keys included. The message now quotes only the letters up to the first one that differs from
  the literal, such as `'tru,'`.
- `json format` and `json minify` no longer crash, after writing part of the output, on a string or property name
  with an unpaired surrogate escape such as `\ud800`. They report it and exit with 1, as `json query` does, and write
  nothing.
- On Linux and macOS, the temporary file that `-o` and `replace --apply` write before renaming it over the original
  now has the original file's permissions from the start. It used to be created with the default ones (readable by
  every user under the usual umask) and changed only just before the rename, so the new content of a file that only
  its owner may read was briefly readable by others, or for good if the run was killed in between.

## [1.2.0] - 2026-12-17

### Added

- `json query <path> [input]` prints the values a JSONPath selects, one compact JSON value per line, from a file or
  standard input. The path is a subset of RFC 9535: the root `$`, `.name` and `['name']` (or `["name"]`, with JSON
  escapes), array indexes such as `[0]` and `[-1]` (from the end), the wildcard `.*` or `[*]`, and `..` before any of
  them for a search at any depth. `-r/--raw` prints strings without quotes or escapes, `--first` stops at the first
  match, and `-o` writes to a file. When nothing matches, the command says so on standard error and exits with 1, as
  `grep` does; an invalid path is a usage error (exit code 2) that names the column of the problem, and filters,
  slices and selector lists are reported as not supported.
- `json diff <left> <right>` compares two JSON documents by structure and value. Formatting and the order of object
  members are ignored, array items are compared by index, strings ordinally, and numbers by exact decimal value (`1`
  equals `1.0`, but `9007199254740993` does not equal `9007199254740992`). It prints one `+ path value`,
  `- path value` or `~ path old -> new` line per difference, sorted by path, with paths such as `$.items[0].name` and
  `$['café']` that `json query` accepts; `--json` prints an array of `{op, path, left, right}` objects instead. Either
  input can be `-` for standard input. Like `diff`, it exits with 0 when the documents are equal and 1 when they
  differ. Invalid JSON, and an object that repeats a property name, also exit with 1, and the error names the input.
- `hash hmac` computes an HMAC-SHA256 (or, with `-a`, HMAC-SHA384 or HMAC-SHA512) of a file or standard input,
  streaming, and prints it as lowercase hex or, with `--base64`, as Base64. The key is never an argument:
  `--key-env <variable>` reads it from an environment variable and `--key-file <file>` from a file's raw bytes (`-`
  for standard input), dropping one trailing line break unless `--no-trim` is given; `--key-encoding hex|base64`
  decodes a key written that way. `--verify <signature>` checks a hex or Base64 signature, optionally prefixed like
  GitHub's `sha256=`, in constant time and exits with 0 on a match and 1 otherwise, without printing the computed
  HMAC. A missing, empty or malformed key is a usage error (exit code 2) and a key file that cannot be read is exit
  code 3; no message includes the key.
- `devkit time [value]` shows a time in UTC, in a time zone, as Unix seconds and milliseconds, and relative to now
  ("3 hours ago", "in 2 days"); with no value it shows the current time, and `-` reads the value from standard input.
  A number is Unix seconds below 100,000,000,000 and milliseconds from there up, unless `--unit s` or `--unit ms`
  says which; anything else must be an ISO 8601 / RFC 3339 date or date and time, and one without an offset is read
  as UTC. `--tz` takes an IANA ID (`Asia/Kolkata`) or a Windows ID (`India Standard Time`) on Windows, Linux and
  macOS alike, through the Unicode CLDR mapping that the tool now carries, since it runs without ICU; the default is
  the computer's time zone. The zone line marks daylight saving time, and `--json` prints one object. An invalid or
  out-of-range value exits with 1; an unknown zone, a bad `--unit`, or `--unit` without a Unix timestamp exits
  with 2.
- `THIRD-PARTY-NOTICES.md`, with the Unicode License v3 that covers the CLDR data, in the repository, the NuGet package
  and the release archives.

## [1.1.0] - 2026-12-14

### Added

- base64: `--url` on `base64 encode` and `base64 decode` for base64url (RFC 4648 §5), the URL- and filename-safe
  alphabet used in JWTs: `-` and `_` instead of `+` and `/`. Encoding leaves out the `=` padding; decoding accepts it
  or not, still streams, and rejects any character outside the base64url alphabet, such as `+`, `/` or `%`, with exit
  code 1.
- `jwt decode`: decodes a JSON Web Token from an argument or standard input (an optional `Bearer ` prefix and
  surrounding whitespace are ignored) and pretty-prints its header and payload. The `iat`, `nbf` and `exp` claims are
  shown in ISO 8601 UTC and relative to now ("expired 5 minutes ago", "expires in 2 hours"), with warnings for a time
  claim that is not a number and for duplicate names. `--json` prints everything as one object. The signature is not
  verified. A malformed token exits with 1.
- `devkit uuid` generates random (version 4) or time-ordered (version 7) UUIDs, one per line. `-n/--count` prints
  up to 10,000 at once, `--upper` and `--no-hyphens` change the format, and the version 7 UUIDs of one run are printed
  in ascending order even when several share a millisecond.
- `replace --gitignore` skips the files and directories that `.gitignore` files exclude, following git's rules: the
  `.gitignore` in each directory walked and those above it up to the top of the work tree, `!` negation where the last
  match wins, directory-only and anchored patterns, `*`, `?`, `[...]` sets and `**`. A `.git` file, as used by
  worktrees and submodules, is skipped like the `.git` directory, and inside a nested repository or submodule only
  its own `.gitignore` files apply. The README lists what is and is not supported.

### Changed

- `url encode` and `url decode`: when the value is omitted at a terminal, the usage error now says to pass the value
  instead of a file path.
- With a single file or standard input, `--gitignore` is a usage error like `--include` and `--exclude`; the message
  is now `--include, --exclude and --gitignore apply only when the path is a directory.`

## [1.0.0] - 2026-12-12

The six console apps that made up this repository are replaced by one tool, `devkit`.

### Added

- The `devkit` .NET tool (NuGet package `Audacity01.DevKit`) with the `json`, `csv`, `base64`, `hash`, `url` and
  `replace` commands. Every command reads a file or standard input, writes standard output or `-o <file>`, reports
  errors on standard error and uses the exit codes documented in the README.
- `hash`, ported from the HashCalculator app on the unmerged `add-hash-calculator` branch, and `url`, ported from
  the UrlEncoder app in the unmerged pull request #5.
- `csv stats` per-column statistics, `--json` output for `csv stats` and `url parse`, `json validate` for several
  files at once, and `hash verify` that infers the algorithm from the digest length.
- Native AOT binaries for win-x64, linux-x64 and osx-arm64 with a `SHA256SUMS` file, built by the release workflow.
- Unit and in-process CLI tests, CI on Linux, Windows and macOS, and Dependabot.

### Changed

- Targets .NET 10. Nullable reference types, the recommended analyzers and the code style are enforced by the build.
- `replace` lists matches and changes nothing unless `--apply` is given. Commands were renamed: `CsvConverter to-csv`
  is `devkit csv from-json`; `Base64Tool encode-file`/`decode-file` are `devkit base64 encode`/`decode` with a path;
  `TextReplacer replace`/`regex`/`bulk`/`preview` are one `devkit replace` command.
- Checksums are printed with `Convert.ToHexStringLower` in `sha256sum` format, with a warning when MD5 or SHA-1 is
  used.

### Fixed

- replace: an empty search string looped forever; an invalid regular expression crashed the tool; bulk replace went
  into `.git`, `bin` and `obj`, rewrote binary files, and saved every file as UTF-8 without a byte-order mark.
  Files were rewritten in place, so an interrupted run could leave one truncated; they are now replaced atomically.
- csv: quoted fields containing escaped quotes or line breaks were split wrongly, values were trimmed, duplicate
  headers overwrote each other, and short rows were silently accepted.
- json: non-ASCII and HTML-sensitive characters were re-escaped as `\uXXXX` sequences, and the parsed document was
  never disposed.
- csv and json: input that is not UTF-8, such as a Windows-1252 export, had its accented characters silently
  replaced with `U+FFFD`; it is now rejected with exit code 1.
- base64: whole files were loaded into memory, and `check` decoded its input twice.
- url: `build` appended query parameters after a `#fragment`, and `parse` accepted local paths such as `/api/users`
  as `file:` URLs on Linux and macOS.

### Removed

- The standalone `tools/JsonFormatter`, `tools/CsvConverter`, `tools/Base64Tool` and `tools/TextReplacer` projects.

[Unreleased]: https://github.com/Audacity01/devkit/compare/v1.3.0-rc.1...HEAD
[1.3.0-rc.1]: https://github.com/Audacity01/devkit/compare/v1.2.0...v1.3.0-rc.1
[1.2.0]: https://github.com/Audacity01/devkit/compare/v1.1.0...v1.2.0
[1.1.0]: https://github.com/Audacity01/devkit/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/Audacity01/devkit/releases/tag/v1.0.0
