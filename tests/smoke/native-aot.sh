#!/usr/bin/env bash
# Smoke-tests a native devkit binary, the kind the release workflow publishes for each release target with
# `dotnet publish src/DevKit.Cli -c Release -r <rid> -p:PublishAot=true -o publish`. CI runs it on linux-x64,
# win-x64 and osx-arm64. It runs wherever bash does (Linux, macOS, Windows with Git Bash):
#
#   tests/smoke/native-aot.sh publish/devkit        # publish/devkit.exe on Windows
#
# It checks the repository's JSON files with the binary, then runs the commands below in a scratch directory, so the
# checkout is left as it was. devkit ends its lines with \n on every OS, so the exact-line greps hold on Windows too.
set -euo pipefail

if [[ $# -ne 1 || ! -f "$1" ]]; then
  echo "usage: tests/smoke/native-aot.sh <path to the devkit binary>" >&2
  exit 2
fi
devkit="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
work="$(mktemp -d)"
# The job log shows only this script's output, so name the check that failed (its files stay in $work).
trap 'echo "tests/smoke/native-aot.sh: line $LINENO failed: $BASH_COMMAND (files in $work)" >&2' ERR

# The repository's own JSON files. A problem shows up as an annotation on the file.
cd "$root"
"$devkit" config check "**/*.json" --gitignore --format github

# Run the binary.
mkdir "$work/run"
cd "$work/run"
"$devkit" --version
echo '{"name":"café","tags":["a","b"]}' | "$devkit" json format
printf 'id,city\n1,München\n' | "$devkit" csv stats --json
"$devkit" url parse 'https://example.com/search?q=a+b' --json
"$devkit" jwt decode --json \
  'eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIiwibmFtZSI6IkpvaG4gRG9lIiwiaWF0IjoxNTE2MjM5MDIyfQ.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c' \
  | grep '"utc": "2018-01-18T01:30:22Z"'
printf 'hello' | "$devkit" hash compute \
  | grep -qx '2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824  -'
printf 'what do ya want for nothing?' | DEVKIT_HMAC_KEY=Jefe "$devkit" hash hmac --key-env DEVKIT_HMAC_KEY \
  | grep -qx '5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843'
printf '<<???>>' | "$devkit" base64 encode --url | grep -qxF 'PDw_Pz8-Pg'
echo 'PDw_Pz8-Pg' | "$devkit" base64 decode --url | grep -qxF '<<???>>'
"$devkit" uuid --version 7 --count 3 \
  | grep -cE '^[0-9a-f]{8}-[0-9a-f]{4}-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$' | grep -qx 3
echo '{"store":{"books":[{"title":"Café"},{"title":"Zoë"}]}}' \
  | "$devkit" json query '$..books[-1].title' --raw | grep -qxF 'Zoë'
printf '{"a":1,"b":[1,2],"c":"x"}' > left.json
echo '{"c":"y","b":[1,2,3],"a":1.0}' | "$devkit" json diff left.json - > diff.txt && exit 1 || test $? -eq 1
printf '+ $.b[2] 3\n~ $.c "x" -> "y"\n' | cmp - diff.txt
printf '{\n  // comment\n  "Logging": {"LogLevel": {"Default": "Information",},},\n}\n' > appsettings.json
"$devkit" json validate appsettings.json | grep -qxF 'appsettings.json: valid JSONC (object)'
"$devkit" json format appsettings.json | grep -qxF '  // comment'
printf '{"Key": 1, "key": 2}' > appsettings.Production.json
"$devkit" json validate appsettings.Production.json 2> duplicate.txt && exit 1 || test $? -eq 1
grep -qF "A duplicate key 'key' was found" duplicate.txt
"$devkit" time 1797224400 --tz 'India Standard Time' --json \
  | grep -qF '"time": "2026-12-14T10:30:00+05:30"'
printf '{\n  "a": [\n    1\n  ]\n}\n' | "$devkit" json format --check | grep -qxF -- '-: formatted'
printf '{"a": [1]}\n' | "$devkit" json format --check 2> unformatted.txt && exit 1 || test $? -eq 1
grep -qxF -- '-: not formatted; first difference at line 1' unformatted.txt
# config substitute: a name with dots passes through bash, values never reach the output, comments stay.
mkdir deploy
printf '{\n  // set at deploy time\n  "ConnectionStrings": {"Default": "dev",},\n  "Logging": {"LogLevel": {"Default": "Information"}},\n  "Port": 1\n}\n' \
  > deploy/appsettings.json
# shellcheck disable=SC2016 # the inner bash expands "$1", the binary
env 'Logging.LogLevel.Default=Warning' ConnectionStrings__Default='Server=prod;Password=s3cr3t' Port=9090 \
  bash -c '"$1" config substitute --files "deploy/*.json"' bash "$devkit" > substitute.txt 2>&1
cat substitute.txt
if grep -qF 's3cr3t' substitute.txt; then echo '::error::A value reached the output.'; exit 1; fi
grep -qxF 'Substituted 3 keys in 1 file.' substitute.txt
grep -qxF '  // set at deploy time' deploy/appsettings.json
grep -qF '"ConnectionStrings": {"Default": "Server=prod;Password=s3cr3t",},' deploy/appsettings.json
grep -qF '"Logging": {"LogLevel": {"Default": "Warning"}},' deploy/appsettings.json
grep -qxF '  "Port": 9090' deploy/appsettings.json
printf '<configuration/>' > deploy/Web.config
"$devkit" config substitute --files deploy/Web.config 2> unsupported.txt && exit 1 || test $? -eq 2
grep -qF 'https://github.com/Audacity01/devkit/issues/16' unsupported.txt
ls -l "$devkit"

# Run config check on files with problems.
cfg="$work/config-check"
mkdir -p "$cfg/src/Api/bin/Debug"
printf '{\n  // comment\n  "Logging": {"LogLevel": {"Default": "Information",},},\n  "ApiKey": "base-secret",\n}\n' \
  > "$cfg/src/Api/appsettings.json"
printf '{\n  "Loging": {"LogLevel": {"Default": "Warning"}},\n  "apikey": "prod-secret",\n  "ApiKey": "other-secret"\n}\n' \
  > "$cfg/src/Api/appsettings.Production.json"
printf '{ broken' > "$cfg/src/Api/bin/Debug/appsettings.json" # build output is never searched
cd "$cfg"
"$devkit" config check src/Api/appsettings.json | grep -qxF 'Checked 1 file: no problems found.'
# The reports go to files: printed here, the annotations would land on this repository's pull requests.
for format in github azure-pipelines json; do
  "$devkit" config check "**/appsettings*.json" --env-layers --format "$format" > "$format.txt" && exit 1 || test $? -eq 1
done
grep -c '^::error file=src/Api/appsettings.Production.json,' github.txt | grep -qx 2
grep -qF 'line=2,col=27,title=devkit config check%3A env-key-not-in-base::The key '"'Loging:LogLevel:Default'"' is not in' github.txt
grep -qF 'task.logissue type=error;sourcepath=src/Api/appsettings.Production.json;linenumber=4;columnnumber=3;code=duplicate-key]' azure-pipelines.txt
[[ "$("$devkit" json query '$.problems[*].rule' json.txt --raw | paste -sd ' ' -)" == 'env-key-not-in-base duplicate-key' ]]
tail -n 1 github.txt | grep -qxF 'Checked 2 files: 2 problems in 1 file.'
if grep -E 'base-secret|prod-secret|other-secret' github.txt azure-pipelines.txt json.txt; then
  echo "::error::config check printed a value."
  exit 1
fi
# .NET's message for a misspelt literal quotes the rest of the file; devkit keeps only the misspelt letters.
mkdir literal
printf '{\n  "Debug": tru,\n  "ApiKey": "after-secret"\n}\n' > literal/appsettings.json
"$devkit" config check literal/appsettings.json > literal.txt && exit 1 || test $? -eq 1
grep -qxF "literal/appsettings.json:2:15: invalid-json: 'tru,' is an invalid JSON literal. Expected the literal 'true'." literal.txt
if grep -F after-secret literal.txt; then
  echo "::error::config check printed the value after a misspelt literal."
  exit 1
fi
"$devkit" config check "nothing/**/*.json" 2> unmatched.txt && exit 1 || test $? -eq 3
grep -qxF "error: No file matches 'nothing/**/*.json'." unmatched.txt

cd "$root"
rm -rf "$work"
echo "Smoke test passed: $devkit"
