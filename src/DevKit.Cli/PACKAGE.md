# DevKit

A cross-platform CLI for config files such as `appsettings.json` in CI pipelines, installed as `devkit`: substitute
environment variables and secrets into existing keys (the rules of `microsoft/variable-substitution`, with comments
kept and values never printed), validate, format, query and compare JSON, and find and replace across files, with the
same behaviour and exit codes on Windows, Linux and macOS runners. Supporting commands cover CSV, Base64, checksums,
HMACs, URLs, JWTs, UUIDs and times.

```bash
dotnet tool install -g devkit-cli     # a global tool: run devkit
dnx devkit-cli -- --help              # run without installing (.NET 10 SDK or newer)
dotnet tool install devkit-cli        # into a local tool manifest: run dotnet devkit
```

Up to v1.2.0 this package was published as `Audacity01.DevKit`, which is deprecated. Both install a `devkit` command,
so run `dotnet tool uninstall -g Audacity01.DevKit` before installing `devkit-cli`.

| Command | What it does |
|---|---|
| `devkit config check <patterns...>` | Check `appsettings*.json` and other JSON config files as .NET reads them (comments, keys set twice in any spelling and, with `--env-layers`, environment overrides that `appsettings.json` does not have); report file, line and column as text, JSON, GitHub Actions annotations (`--format github`) or Azure Pipelines logging commands (`--format azure-pipelines`). Values are never printed |
| `devkit config substitute --files <globs>` | Set existing keys in JSON and JSONC files from environment variables such as `ConnectionStrings__Default` or `Logging.LogLevel.Default`, as `microsoft/variable-substitution` does for JSON. Comments and formatting stay, no key is added, values are never printed, and every file is checked before any is written; `--dry-run` lists the keys |
| `devkit json format\|minify\|validate\|query\|diff` | Pretty-print, minify or validate JSON (`format --check` checks the formatting without writing), select values with a JSONPath such as `$.items[*].id`, or compare two documents ignoring formatting and key order; non-ASCII text is kept readable. `appsettings*.json`, `launchSettings.json` and `*.jsonc` (or any file, with `--jsonc`) are read as .NET reads them, comments and trailing commas included, and `validate` reports the duplicate keys that would stop the app from starting |
| `devkit csv to-json\|from-json\|stats` | Convert between RFC 4180 CSV and JSON; per-column statistics |
| `devkit base64 encode\|decode` | Streaming Base64 for files of any size, or base64url with `--url` |
| `devkit hash compute\|verify\|compare` | SHA-256 (and others) checksums in `sha256sum` format |
| `devkit hash hmac` | HMAC-SHA256/384/512 with the key from an environment variable or file; constant-time `--verify` for webhook signatures |
| `devkit url encode\|decode\|parse\|build` | Percent-encoding, URL parsing and query building |
| `devkit jwt decode` | Show a JWT's header, payload and `iat`/`nbf`/`exp` times; does not verify the signature |
| `devkit uuid` | Random (version 4) or time-ordered (version 7) UUIDs, up to 10,000 at a time |
| `devkit time` | A Unix timestamp (s or ms), an ISO 8601 time or now, in UTC, any IANA or Windows time zone, and relative to now |
| `devkit replace` | Find and replace in stdin, a file or a directory tree; a dry run unless `--apply`; `--gitignore` skips ignored files |

In CI: `dnx devkit-cli -- config check "**/appsettings*.json" --gitignore --env-layers --format github` annotates the pull request.

Commands that take one input read standard input when it is omitted or `-`, and write standard output unless `-o` is
given. Every command exits with 0 (ok), 1 (invalid data, a failed check, no match or documents that differ), 2 (usage
error) or 3 (I/O error).

Documentation, examples and source: <https://github.com/Audacity01/devkit>. MIT licensed; the time zone ID mapping
is derived from the Unicode CLDR under the Unicode License v3 (see `THIRD-PARTY-NOTICES.md` in the package).
