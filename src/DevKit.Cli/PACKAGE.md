# DevKit

**devkit is the .NET-aware way to check and patch `appsettings.json` and other config files in CI.** It understands
comments, `:` and `__` keys, environment overrides and secrets, and it behaves the same on Windows, Linux and macOS
runners. The package is `devkit-cli` and the command is `devkit`.

- **`devkit config check`**, on every pull request: parses JSONC exactly as .NET does, finds keys set twice in any
  spelling and, with `--env-layers`, keys in `appsettings.{Environment}.json` that `appsettings.json` lacks, such as a
  misspelt override. Problems become GitHub Actions annotations or Azure Pipelines errors. No value is ever printed.
- **`devkit config substitute`**, at deploy time: sets existing keys from environment variables such as
  `ConnectionStrings__Default`, with the rules of `microsoft/variable-substitution`. Comments and formatting stay,
  every file is checked before any is written, and no value is ever printed.

## Install

| Way | How |
|---|---|
| Global tool | `dotnet tool install -g devkit-cli`, then `devkit ...` |
| Without installing (.NET 10 SDK or newer) | `dnx devkit-cli -- ...`; `dnx devkit-cli@<version> -- ...` pins a version |
| Local tool manifest, pinned per repository | `dotnet tool install devkit-cli` once; then `dotnet tool restore` and `dotnet devkit ...` |
| Native binaries, no .NET needed | `win-x64`, `linux-x64` and `osx-arm64` on the [releases page](https://github.com/Audacity01/devkit/releases), with `SHA256SUMS` |

Up to v1.2.0 this package was published as `Audacity01.DevKit`, which is deprecated. Both install a `devkit` command,
so run `dotnet tool uninstall -g Audacity01.DevKit` before installing `devkit-cli`.

## Use in CI

GitHub Actions (problems become annotations on the pull request):

```yaml
- uses: actions/setup-dotnet@v6
  with:
    dotnet-version: 10.0.x
- run: dnx devkit-cli -- config check "**/appsettings*.json" --gitignore --env-layers --format github
- run: dnx devkit-cli -- config substitute --files "publish/appsettings.json"
  env:
    ConnectionStrings__Default: ${{ secrets.DB_CONNECTION }}
```

Azure Pipelines (problems become `##vso[task.logissue]` errors with file and line):

```yaml
- script: dnx devkit-cli -- config check "**/appsettings*.json" --gitignore --env-layers --format azure-pipelines
```

GitLab CI, with the `mcr.microsoft.com/dotnet/sdk:10.0` image:

```yaml
script:
  - dnx devkit-cli -- config check "**/appsettings*.json" --gitignore --env-layers
```

The [CI recipes](https://github.com/Audacity01/devkit/blob/main/docs/ci.md) have whole workflows, and the
[migration guide](https://github.com/Audacity01/devkit/blob/main/docs/migrate-from-variable-substitution.md) covers
moving from `microsoft/variable-substitution`.

## All commands

| Command | What it does |
|---|---|
| `devkit config check <patterns...>` | Check `appsettings*.json` and other JSON config files as .NET reads them; report file, line and column as text, JSON, GitHub Actions annotations or Azure Pipelines logging commands |
| `devkit config substitute --files <globs>` | Set existing keys in JSON and JSONC files from environment variables; `--dry-run` lists the keys |
| `devkit json format\|minify\|validate\|query\|diff` | Pretty-print, minify or validate JSON (`format --check` checks the formatting), select values with a JSONPath, or compare two documents; `appsettings*.json`, `launchSettings.json` and `*.jsonc` are read as .NET reads them |
| `devkit csv to-json\|from-json\|stats` | Convert between RFC 4180 CSV and JSON; per-column statistics |
| `devkit base64 encode\|decode` | Streaming Base64 for files of any size, or base64url with `--url` |
| `devkit hash compute\|verify\|compare\|hmac` | SHA-256 (and others) checksums in `sha256sum` format; HMACs with constant-time `--verify` for webhook signatures |
| `devkit url encode\|decode\|parse\|build` | Percent-encoding, URL parsing and query building |
| `devkit jwt decode` | Show a JWT's header, payload and times; does not verify the signature |
| `devkit uuid` | Random (version 4) or time-ordered (version 7) UUIDs |
| `devkit time` | A Unix timestamp, an ISO 8601 time or now, in UTC, any IANA or Windows time zone, and relative to now |
| `devkit replace` | Find and replace in stdin, a file or a directory tree; a dry run unless `--apply` |

Every command exits with 0 (ok), 1 (a problem found, invalid data, no match or documents that differ), 2 (usage
error) or 3 (I/O error, or a pattern that matches no file).

Documentation and source: <https://github.com/Audacity01/devkit> (the
[command reference](https://github.com/Audacity01/devkit/blob/main/docs/commands.md) has every option). MIT licensed;
the time zone ID mapping is derived from the Unicode CLDR under the Unicode License v3 (see `THIRD-PARTY-NOTICES.md`
in the package).
