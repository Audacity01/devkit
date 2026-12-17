# Contributing

Issues and pull requests are welcome.

**Prerequisites:** the .NET 10 SDK or newer (`global.json` rolls forward to newer SDKs).

**Build, test and format:**

```bash
dotnet build DevKit.slnx -c Release
dotnet test --solution DevKit.slnx -c Release --coverlet --coverlet-threshold 85
dotnet format DevKit.slnx   # CI runs this with --verify-no-changes
```

If you change a command's arguments, options or help text, accept the new help snapshots with
`DEVKIT_UPDATE_SNAPSHOTS=1 dotnet test --solution DevKit.slnx` and review the diff under
`tests/DevKit.Cli.Tests/Snapshots/`. The NuGet package icon, `src/DevKit.Cli/icon.png`, is drawn by
`tests/DevKit.Cli.Tests/PackageIcon.cs` and checked pixel by pixel; after changing the drawing, the same command
redraws it.

**Commits:** use [Conventional Commits](https://www.conventionalcommits.org/) titles: `feat`, `fix`, `docs`, `test`,
`refactor`, `build`, `ci` or `chore`, with `!` for a breaking change. Pull requests are squash-merged, so the PR title
becomes the commit title.

**Pull request checklist:**

- [ ] Tests added or updated, and `dotnet test` passes.
- [ ] `dotnet format DevKit.slnx --verify-no-changes` is clean, and the build has no warnings.
- [ ] README and CHANGELOG updated for any user-visible change.
- [ ] New logic lives in `DevKit.Core` without console or file-system access; `DevKit.Cli` only does I/O.
