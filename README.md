# DevKit

[![CI](https://github.com/Audacity01/devkit/actions/workflows/ci.yml/badge.svg)](https://github.com/Audacity01/devkit/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/devkit-cli)](https://www.nuget.org/packages/devkit-cli)
[![NuGet downloads](https://img.shields.io/nuget/dt/devkit-cli)](https://www.nuget.org/packages/devkit-cli)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4)](global.json)

**devkit is the .NET-aware way to check and patch `appsettings.json` and other config files in CI.** It understands
comments, `:` and `__` keys, environment overrides and secrets, and it behaves the same on Windows, Linux and macOS
runners.

![devkit config check turns a misspelt override and a duplicate key into GitHub Actions annotations; a config substitute dry run lists the key it would set but not the value](docs/demo/demo.gif)

- **`devkit config check`**, on every pull request: parses JSONC exactly as .NET does, finds keys set twice in any
  spelling and, with `--env-layers`, keys in `appsettings.{Environment}.json` that `appsettings.json` lacks, such as a
  misspelt override. Problems become annotations in GitHub Actions and Azure Pipelines. [Details](docs/config-check.md)
- **`devkit config substitute`**, at deploy time: sets existing keys from environment variables such as
  `ConnectionStrings__Default`, with the rules of `microsoft/variable-substitution`. Comments and formatting stay, and
  no value is ever printed. [Details](docs/config-substitute.md)
- **Supporting commands** for pipelines and terminals: `json` (format, validate, query, diff), `csv`, `base64`, `hash`
  (checksums and HMACs), `url`, `jwt decode`, `uuid`, `time` and `replace`. [Command reference](docs/commands.md)

> **Status:** maintained. v1.3.0-rc.1, a pre-release of v1.3.0, is the first version published as
> [`devkit-cli`](https://www.nuget.org/packages/devkit-cli) and the first with `config check`, `config substitute` and
> JSONC. NuGet skips pre-releases unless asked, so until v1.3.0 is out, name the version in the commands below
> (`dnx devkit-cli@1.3.0-rc.1 -- <arguments>`) or add `--prerelease` to `dotnet tool install`. The latest stable
> release, v1.2.0, was published as `Audacity01.DevKit`. Releases are published by CI through NuGet trusted publishing.
>
> **Provenance:** started in March and April 2026 as six separate console apps in this repository (then named
> `cli-tools-dotnet`). In December 2026 I consolidated them into one tested tool on .NET 10 and fixed the bugs listed
> in the [changelog](CHANGELOG.md). That rework was done with an AI coding assistant.

## Use in CI

Each snippet runs devkit with `dnx`, part of the .NET SDK from version 10, and the same command line works in bash,
PowerShell and cmd. The step fails when the check finds a problem (exit code 1), and also when a pattern matches no
file (exit code 3), so a wrong path cannot pass as a clean check.

**GitHub Actions** (problems become annotations on the pull request's files):

```yaml
steps:
  - uses: actions/checkout@v7
  - uses: actions/setup-dotnet@v6
    with:
      dotnet-version: 10.0.x
  - name: Check config files
    run: dnx devkit-cli -- config check "**/appsettings*.json" --gitignore --env-layers --format github
  # In the deploy job: set existing keys from secrets. Values never reach the log.
  - name: Substitute secrets
    run: dnx devkit-cli -- config substitute --files "publish/appsettings.json"
    env:
      ConnectionStrings__Default: ${{ secrets.DB_CONNECTION }}
```

**Azure Pipelines** (problems become `##vso[task.logissue]` errors with file and line):

```yaml
steps:
  - task: UseDotNet@2
    inputs:
      version: 10.0.x
  - script: dnx devkit-cli -- config check "**/appsettings*.json" --gitignore --env-layers --format azure-pipelines
    displayName: Check config files
  - script: dnx devkit-cli -- config substitute --files "$(Pipeline.Workspace)/drop/appsettings.json"
    displayName: Substitute secrets
    env:
      ConnectionStrings__Default: $(DbConnection) # secret variables reach a script only through env
```

**GitLab CI** (problems are listed in the job log):

```yaml
config-check:
  image: mcr.microsoft.com/dotnet/sdk:10.0
  script:
    - dnx devkit-cli -- config check "**/appsettings*.json" --gitignore --env-layers
```

[docs/ci.md](docs/ci.md) has whole workflows, version pinning, binaries for runners without .NET, the Windows `cmd`
pitfall and how to keep secrets out of logs and artifacts. Replacing `microsoft/variable-substitution`? See the
[migration guide](docs/migrate-from-variable-substitution.md).

## Install

The package is `devkit-cli` and the command is `devkit`. The .NET tool needs the
[.NET 10 SDK](https://dotnet.microsoft.com/download) or newer; the native binaries need nothing.

| Way | How | Best for |
|---|---|---|
| Global tool | `dotnet tool install -g devkit-cli`, then `devkit ...` | Your own machine |
| Without installing | `dnx devkit-cli -- ...` | CI steps and one-off runs |
| Local tool manifest | `dotnet new tool-manifest` and `dotnet tool install devkit-cli` once; then `dotnet tool restore` and `dotnet devkit ...` | One pinned version per repository |
| Native binaries | `win-x64`, `linux-x64` and `osx-arm64` archives plus `SHA256SUMS` on each [release](https://github.com/Audacity01/devkit/releases) | Runners and containers without .NET |
| GitHub Actions | [`Audacity01/appsettings-validate`](https://github.com/Audacity01/appsettings-validate) (check) and [`Audacity01/config-substitution`](https://github.com/Audacity01/config-substitution) (substitute) | `uses:` steps; being published with v1.3.0 |

`dnx` reads options such as `--version` itself, so put `--` before devkit's arguments; `dnx devkit-cli@<version> -- ...`
pins a version. Coming from `Audacity01.DevKit`? Both packages install a `devkit` command, so uninstall the old one
first: [Moving from Audacity01.DevKit](docs/commands.md#moving-from-audacity01devkit).

## Same on every OS

The usual one-liners change from runner to runner; devkit's command line, output and exit codes do not.

| Task | GNU (Linux) | BSD (macOS) | PowerShell (Windows) | devkit (all three) |
|---|---|---|---|---|
| Set a key in an `appsettings.json` with comments | `jq` rejects the comments; `sed -i` edits text, not JSON | the same | a `ConvertFrom-Json`/`ConvertTo-Json` round trip loses the comments and nests 2 levels deep unless given `-Depth` | `devkit config substitute --files appsettings.json` keeps comments and formatting |
| Replace text in a file | `sed -i 's/a/b/' f` | `sed -i '' 's/a/b/' f` | `(Get-Content f) -replace 'a','b' \| Set-Content f` rewrites line endings and, in Windows PowerShell 5.1, the encoding | `devkit replace a b f --apply` keeps encoding, BOM and line endings |
| SHA-256 of a file | `sha256sum f` | `shasum -a 256 f` (older macOS has no `sha256sum`) | `Get-FileHash f` (upper case, a table) | `devkit hash compute f`, in `sha256sum` format |
| Base64 on one line | `base64 -w0 f` | `base64 -i f` (no `-w`) | `[Convert]::ToBase64String([IO.File]::ReadAllBytes('f'))` | `devkit base64 encode f` |
| A Unix time as a date | `date -u -d @1797224400` | `date -u -r 1797224400` | `[DateTimeOffset]::FromUnixTimeSeconds(1797224400)` | `devkit time 1797224400 --tz UTC` |

## Documentation

- [CI recipes](docs/ci.md): GitHub Actions, Azure Pipelines and GitLab, pinning, native binaries, secrets.
- [`config check`](docs/config-check.md) and [`config substitute`](docs/config-substitute.md): the rules, output
  formats and exit codes.
- [Migrating from microsoft/variable-substitution](docs/migrate-from-variable-substitution.md): what changes and what
  you get.
- [Command reference](docs/commands.md): every command with examples, the exit codes and the limitations.
- [Architecture, design and testing](docs/architecture.md).
- [Changelog](CHANGELOG.md), [contributing](CONTRIBUTING.md) (with the release and integrity policy) and
  [security policy](SECURITY.md). [llms.txt](llms.txt) summarises the commands and CI recipes for coding assistants.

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
