# devkit in CI

devkit does two jobs in a pipeline:

- **Check, on every pull request and push:** `config check` reads `appsettings.json` and its environment files the way
  .NET does and fails the step on a syntax error, a key set twice in any spelling or, with `--env-layers`, an override
  that `appsettings.json` does not have. Problems become annotations on GitHub Actions and errors with file and line
  on Azure Pipelines. [The rules](config-check.md).
- **Patch, at deploy time:** `config substitute` sets existing keys from environment variables and secrets, with the
  rules of `microsoft/variable-substitution`, keeps comments and formatting, and never prints a value.
  [The rules](config-substitute.md).

The command line, the output and the exit codes are the same on Linux, Windows and macOS runners, in bash, PowerShell
and cmd. Put globs in double quotes: that keeps them away from every one of those shells.

## Getting devkit onto the runner

| Way | Step | Notes |
|---|---|---|
| `dnx` | `dnx devkit-cli -- <arguments>` | Downloads the tool on first use; needs the .NET 10 SDK or newer. `dnx devkit-cli@<version> -- ...` pins a version |
| Local tool manifest | `dotnet tool restore`, then `dotnet devkit <arguments>` | The version is committed in `.config/dotnet-tools.json`, so every job and every clone runs the same one |
| Global tool | `dotnet tool install -g devkit-cli`, then `devkit <arguments>` | Add `--version <version>` to pin; the tools directory must be on `PATH` |
| Native binary | Download a release archive and check it against `SHA256SUMS` | No .NET at all; see [Runners without .NET](#runners-without-net) |
| GitHub Actions | `Audacity01/appsettings-validate` and `Audacity01/config-substitution` | Being published with v1.3.0; until they are listed, use the `run:` steps below |

`dnx` reads its own options, such as `--version`, anywhere on the line, so always put `--` between the package and
devkit's arguments.

**Pin a version in CI.** A pipeline that runs the latest release picks up new versions on its own; pinning keeps
builds reproducible and lets you upgrade on purpose. With a local tool manifest:

```bash
dotnet new tool-manifest          # once per repository; commit .config/dotnet-tools.json
dotnet tool install devkit-cli    # records the current version in the manifest
```

and then in the pipeline:

```yaml
- run: dotnet tool restore
- run: dotnet devkit config check "**/appsettings*.json" --gitignore --env-layers --format github
```

## GitHub Actions

A workflow that checks the config files on every pull request and push to `main`, on all three operating systems:

```yaml
name: Config

on:
  pull_request:
  push:
    branches: [main]

permissions:
  contents: read

jobs:
  check:
    strategy:
      matrix:
        os: [ubuntu-latest, windows-latest, macos-latest]
    runs-on: ${{ matrix.os }}
    steps:
      - uses: actions/checkout@v7
      - uses: actions/setup-dotnet@v6
        with:
          dotnet-version: 10.0.x
      - name: Check config files
        run: dnx devkit-cli -- config check "**/appsettings*.json" --gitignore --env-layers --format github
```

One operating system is enough for the check itself, since devkit gives the same answer on all three; the matrix only
shows that the step needs no changes. `--format github` writes one `::error file=...,line=...,col=...::` command per
problem, which GitHub shows on the file and line of the pull request. GitHub shows at most 10 error annotations per
step and 50 per job; the log lists every problem.

In the deploy job, substitute just before the files are deployed:

```yaml
- name: Substitute secrets
  run: dnx devkit-cli -- config substitute --files "publish/appsettings.json"
  env:
    ConnectionStrings__Default: ${{ secrets.DB_CONNECTION }}
    Logging__LogLevel__Default: Warning
```

`--files` takes paths and globs separated by commas, as the action's `files` input does. Names with dots, such as
`ConnectionStrings.Default`, also work in `env:`, because the runner passes them to the process unchanged.

## Azure Pipelines

```yaml
steps:
  - task: UseDotNet@2
    inputs:
      version: 10.0.x
  - script: dnx devkit-cli -- config check "**/appsettings*.json" --gitignore --env-layers --format azure-pipelines
    displayName: Check config files
```

`--format azure-pipelines` writes one
`##vso[task.logissue type=error;sourcepath=...;linenumber=...;columnnumber=...;code=<rule>]` logging command per
problem, so each one is listed as an error of the run with its file and line; the step fails because devkit exits
with 1.

To substitute in a deployment job:

```yaml
- script: dnx devkit-cli -- config substitute --files "$(Pipeline.Workspace)/drop/appsettings.json"
  displayName: Substitute secrets
  env:
    ConnectionStrings__Default: $(DbConnection) # secret variables reach a script only when mapped here
    Logging__LogLevel__Default: Warning
```

- **Map every variable under `env:`.** Azure Pipelines gives ordinary pipeline variables to scripts in upper case with
  `.` turned into `_` (`CONNECTIONSTRINGS_DEFAULT`), which matches no key, and secret variables not at all unless they
  are mapped. Name each one with the key's spelling, as above.
- **Windows agents run `script:` in cmd.exe**, where single quotes are ordinary characters: use double quotes, as in
  every snippet here. `dnx` is a batch file there (`dnx.cmd`), and cmd stops a script after a batch file that is not
  started with `call`, so in a script of several lines write `call dnx devkit-cli -- ...`, or give each `dnx` its own
  step. Bash on Linux and macOS agents has neither problem.

## GitLab CI

```yaml
config-check:
  image: mcr.microsoft.com/dotnet/sdk:10.0
  script:
    - dnx devkit-cli -- config check "**/appsettings*.json" --gitignore --env-layers

deploy:
  image: mcr.microsoft.com/dotnet/sdk:10.0
  script:
    - dnx devkit-cli -- config substitute --files "publish/appsettings.json"
    # ... then deploy publish/
```

GitLab shows the text report in the job log, and the job fails on any problem. Define `ConnectionStrings__Default` as
a masked CI/CD variable in the project settings; GitLab variable names cannot hold dots, so use `__`.

## Runners without .NET

Each [release](https://github.com/Audacity01/devkit/releases) carries self-contained native binaries for `win-x64`,
`linux-x64` and `osx-arm64` and a `SHA256SUMS` file. With the asset names that releases use today:

```bash
version=1.3.0
base="https://github.com/Audacity01/devkit/releases/download/v$version"
curl -fsSLO "$base/devkit-v$version-linux-x64.tar.gz"
curl -fsSLO "$base/SHA256SUMS"
sha256sum -c SHA256SUMS --ignore-missing
tar -xzf "devkit-v$version-linux-x64.tar.gz"
"./devkit-v$version-linux-x64/devkit" config check "**/appsettings*.json" --gitignore --env-layers
```

The binaries are not code-signed. The Linux binary needs glibc, so it does not run on Alpine.

## Exit codes

| Code | `config check` | `config substitute` |
|---|---|---|
| 0 | Every file is clean | Keys were substituted (with `--dry-run`, would be) |
| 1 | At least one problem | No key matches a variable, a file is not valid JSONC, or two variables name one key with different values |
| 2 | Usage error, such as a directory instead of a glob | Usage error, or an XML or YAML file (not supported yet) |
| 3 | A pattern matches no file, or a file cannot be read | A pattern matches no file, or a file cannot be read or written |

A pattern that matches no file fails the run on purpose: in CI, a wrong path is more likely than nothing to check. So
list only patterns that exist in the repository; `"**/launchSettings.json"`, for example, fails a repository that has
none or ignores them.

## Keeping secrets out of logs and artifacts

- devkit never prints a value: `config check` names keys, rules and positions, and `config substitute` names files,
  keys and variables, also when something fails. The tests run every output format and every failure path with a
  secret in the input and look for it in the output.
- Substitute at deploy time, in the job that deploys, and do not upload the substituted files as build artifacts:
  an artifact keeps the secret for as long as the run is kept.
- Pass secrets through `env:`, as the snippets do, rather than writing `${{ secrets.X }}` or `$(Secret)` into the
  command line: devkit reads them from the environment, and command lines show up in process listings and in shell
  tracing such as `set -x`.
- Pin third-party Actions to a full commit SHA, and devkit itself to a version, so that a new release reaches your
  pipelines only when you choose.
