# Changelog

Notable changes to this project. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the
project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- `hash hmac` computes an HMAC-SHA256 (or, with `-a`, HMAC-SHA384 or HMAC-SHA512) of a file or standard input,
  streaming, and prints it as lowercase hex or, with `--base64`, as Base64. The key is never an argument:
  `--key-env <variable>` reads it from an environment variable and `--key-file <file>` from a file's raw bytes (`-`
  for standard input), dropping one trailing line break unless `--no-trim` is given; `--key-encoding hex|base64`
  decodes a key written that way. `--verify <signature>` checks a hex or Base64 signature, optionally prefixed like
  GitHub's `sha256=`, in constant time and exits with 0 on a match and 1 otherwise, without printing the computed
  HMAC. A missing, empty or malformed key is a usage error (exit code 2) and a key file that cannot be read is exit
  code 3; no message includes the key.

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

[Unreleased]: https://github.com/Audacity01/devkit/compare/v1.1.0...HEAD
[1.1.0]: https://github.com/Audacity01/devkit/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/Audacity01/devkit/releases/tag/v1.0.0
