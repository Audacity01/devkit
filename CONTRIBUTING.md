# Contributing

Issues and pull requests are welcome.

**Prerequisites:** the .NET 10 SDK or newer (`global.json` rolls forward to newer SDKs).

**Build, test and format:**

```bash
dotnet build DevKit.slnx -c Release
dotnet test --solution DevKit.slnx -c Release --coverlet --coverlet-threshold 85
dotnet format DevKit.slnx   # CI runs this with --verify-no-changes
dotnet run --project src/DevKit.Cli -c Release --no-build -- --help
```

To install the tool you built instead of the published one:

```bash
dotnet pack src/DevKit.Cli -c Release -o artifacts
dotnet tool install -g --add-source ./artifacts devkit-cli
```

If you change a command's arguments, options or help text, accept the new help snapshots with
`DEVKIT_UPDATE_SNAPSHOTS=1 dotnet test --solution DevKit.slnx` and review the diff under
`tests/DevKit.Cli.Tests/Snapshots/`. The NuGet package icon, `src/DevKit.Cli/icon.png`, is drawn by
`tests/DevKit.Cli.Tests/PackageIcon.cs` and checked pixel by pixel; after changing the drawing, the same command
redraws it. If a change alters what the demo shows, re-record `docs/demo/demo.gif` with `docs/demo/render.sh` (it
needs Docker). [docs/architecture.md](docs/architecture.md) explains how the code is laid out and tested.

**Commits:** use [Conventional Commits](https://www.conventionalcommits.org/) titles: `feat`, `fix`, `docs`, `test`,
`refactor`, `build`, `ci` or `chore`, with `!` for a breaking change. Pull requests are squash-merged, so the PR title
becomes the commit title.

**Pull request checklist:**

- [ ] Tests added or updated, and `dotnet test` passes.
- [ ] `dotnet format DevKit.slnx --verify-no-changes` is clean, and the build has no warnings.
- [ ] Docs and CHANGELOG updated for any user-visible change: the README for what a first-time visitor needs, the
      pages under `docs/` for the details.
- [ ] New logic lives in `DevKit.Core` without console or file-system access; `DevKit.Cli` only does I/O.

## Release and integrity policy

> **Draft for the owner to decide.** Proposed in the growth plan (item 1.3); nothing here is in force until the owner
> edits it and removes this note.

devkit runs in other people's pipelines, so its version history and its download numbers have to be trustworthy.

- **Release cadence.** After v1.3.0, at most one release every 2 to 4 weeks. Fixes collect on `main` and ship with
  the next release; only a security fix, or a regression that breaks pipelines, justifies an earlier one. One
  pre-release at most per minor version (such as `v1.3.0-rc.1`). Every published version draws roughly 60 to 150
  downloads from scrapers and mirrors whatever its real use, so frequent releases look like growth when they are not.
- **No self-generated downloads.** Never run devkit from nuget.org in this repository's own CI, or in any pipeline the
  maintainers control, to raise the download count: no matrix runs, schedules or `--no-cache` tricks for that
  purpose. CI here installs only the package it has just built, from a local folder. The Actions and snippets that
  this project publishes install one pinned version and do not defeat runners' caches.
- **Real numbers, reported publicly.** When usage is quoted anywhere (README, release notes, posts), quote real-client
  downloads (NuGet clients in nuget.org's 6-week report by client, not the raw total) and the number of external
  repositories that run devkit in CI, and publish the series those numbers come from, including when they are small.
- **Stable for adopters.** Semantic versioning; exit codes, output formats and option names are part of the public
  interface. Anything deprecated keeps working for at least 90 days, with a note in the CHANGELOG.
