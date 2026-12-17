# Security policy

## Supported versions

Only the latest release receives fixes.

## Reporting a vulnerability

Please report vulnerabilities privately through GitHub's
[private vulnerability reporting](https://github.com/Audacity01/devkit/security/advisories/new) (Security tab, then
"Report a vulnerability"). Do not open a public issue for a security problem.

`devkit` reads only the paths it is given and makes no network calls. `replace --apply` and `config substitute` are
the only commands that modify files in place; `-o` writes only the file it names. `config substitute` reads every
environment variable, because it matches their names with keys, and never prints a value: its output and its error
messages name files, keys and variables only.
