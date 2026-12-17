# Migrating from microsoft/variable-substitution

[`microsoft/variable-substitution`](https://github.com/microsoft/variable-substitution) sets values in JSON, XML and
YAML files from a workflow's environment variables, typically a connection string in `appsettings.json` just before a
deployment. Microsoft archived it on 16 November 2023. This page says when moving to devkit is worth it, what changes
and what you give up.

## Do you need to move?

Not because of the archiving. The action's README says it "keeps working even after archiving this repo" and that
"existing workflows are not impacted", and in December 2026 it still ran on GitHub's hosted runners. It receives no
fixes or features, though.

If you want the same action, maintained, with nothing else changed, use
[`devops-actions/variable-substitution`](https://github.com/devops-actions/variable-substitution): a maintained fork
that runs on Node 24 (v3.1.0, November 2026), takes the same `files` input and still handles XML and YAML.

Move to devkit for what neither of them does:

- **Comments and formatting stay.** The action parses the file and writes it back with its own indentation, without
  the comments. devkit splices the new values into the original text, so only the replaced values change.
- **JSONC, as .NET reads it.** Comments and trailing commas, which .NET accepts in `appsettings.json`, are read the
  way .NET reads them. The action fails on a trailing comma in a file with comments. A file with a trailing comma
  and no comments fails its JSON parse and is read as YAML instead: when a key matches, the action writes the file
  back as YAML, which .NET cannot load, and the step succeeds.
- **Secret-safe logs.** The action logs each value it writes; GitHub masks only the values it knows are secrets.
  devkit lists files and key names, never values, also in errors.
- **A check on every pull request.** `devkit config check` finds keys set twice, a misspelt override in
  `appsettings.Production.json` and syntax errors before anything is deployed, and annotates the pull request.
  Substitution only runs at deploy time; the check runs on every change.
- **All or nothing.** Every file is read and substituted in memory before any is written, so one invalid file leaves
  all of them unchanged; the action may already have written the files before it.
- **The same tool everywhere.** The same command works in Azure Pipelines, GitLab CI, a shell script or on your own
  machine, with the same output on Linux, Windows and macOS.

## What you give up

- **XML and YAML.** devkit substitutes into JSON and JSONC only, and refuses `Web.config` and YAML files with exit code
  2 and a link to the issue that tracks them ([#16](https://github.com/Audacity01/devkit/issues/16) for XML,
  [#17](https://github.com/Audacity01/devkit/issues/17) for YAML). If you substitute into those, stay with the action
  or the fork for them.
- **A one-line `uses:` step, for now.** devkit runs from a `run:` step and needs the .NET 10 SDK or newer on the
  runner (`actions/setup-dotnet`), or one of its native binaries. A `config-substitution` Action that wraps it, with
  the same `files` input, is being published as
  [`Audacity01/config-substitution`](https://github.com/Audacity01/config-substitution).

## The change

The variables stay as they are; only the step changes:

```diff
+      - uses: actions/setup-dotnet@v6
+        with:
+          dotnet-version: 10.0.x
-      - uses: microsoft/variable-substitution@v1
-        with:
-          files: 'publish/appsettings.json'
+      - run: dnx devkit-cli -- config substitute --files "publish/appsettings.json"
         env:
           ConnectionStrings.Default: ${{ secrets.DB_CONNECTION }}
           Logging.LogLevel.Default: Warning
```

Then:

1. **Run it once with `--dry-run`** and read the list of keys. As in the action, every environment variable takes part,
   so on a Windows runner `Path` would replace a top-level key named `Path`; the list shows each key that matched.
2. **Prefer `__` in new variables** (`ConnectionStrings__Default`): it is how .NET names configuration keys in
   environment variables, and it works in shells and CI systems that do not allow dots in names. Dots keep working.
3. **Add the check** to the workflow that runs on pull requests:

   ```yaml
   - run: dnx devkit-cli -- config check "**/appsettings*.json" --gitignore --env-layers --format github
   ```

## Behaviour that changes

Most rules follow the action: names are `.`-separated paths of keys, array items are numbered keys, matching is
case-sensitive, only existing keys change, a value keeps the type of the value it replaces, CI variables in the
`runner`, `system` and `common` namespaces are ignored, and the run fails when no key matches a variable. devkit's
parity tests are a port of the action's own JSON tests. These differ, and can change the result of a workflow:

| Situation | microsoft/variable-substitution | devkit |
|---|---|---|
| A pattern that matches no file | Logged; the run goes on | The run fails (exit code 3) before any file is written |
| An invalid file among several | The files before it are already written | No file is written |
| A trailing comma and no comments | Read as YAML and, when a key matches, written back as YAML | Read as .NET reads it; only the values change |
| A number key and an empty variable, or one such as `0x10` | JavaScript's `Number()`: empty becomes `0`, `0x10` becomes `16` | Written as a string, such as `""` or `"0x10"` |
| Very large integers | Rounded to a JavaScript number | Written exactly as given |
| Globs start from | `GITHUB_WORKSPACE` | The current directory, which is the workspace in a `run` step |

[config-substitute.md](config-substitute.md#differences-from-microsoftvariable-substitution) has the full table, and
[ci.md](ci.md) has the Azure Pipelines and GitLab versions of the step.
