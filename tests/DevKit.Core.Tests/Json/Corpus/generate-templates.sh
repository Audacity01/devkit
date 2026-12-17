#!/usr/bin/env bash
# Regenerates the template corpus that JsonConfigurationDifferentialTests reads: the appsettings*.json,
# launchSettings.json and *.jsonc files that `dotnet new` writes, copied byte for byte into templates/sdk<major>/<name>/
# for the major version of the SDK that runs the script. Run it with each SDK, for example in a container:
#
#   docker run --rm -v "$PWD:/src" -w /src mcr.microsoft.com/dotnet/sdk:10.0 \
#     bash tests/DevKit.Core.Tests/Json/Corpus/generate-templates.sh
#
# A template the SDK does not have is skipped and reported. The ports in launchSettings.json are random, so every run
# changes them; nothing else should change for a given SDK.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
major="$(dotnet --version | cut -d. -f1)"
out="$here/templates/sdk$major"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

# <directory name>|<dotnet new arguments>
variants=(
  "console|console"
  "web|web"
  "webapi|webapi"
  "webapi-controllers|webapi --use-controllers"
  "webapi-no-https|webapi --no-https"
  "webapi-auth-singleorg|webapi --auth SingleOrg"
  "webapi-auth-b2c|webapi --auth IndividualB2C"
  "webapiaot|webapiaot"
  "grpc|grpc"
  "mvc|mvc"
  "mvc-auth-individual|mvc --auth Individual"
  "mvc-auth-individual-localdb|mvc --auth Individual --use-local-db"
  "mvc-auth-singleorg|mvc --auth SingleOrg"
  "mvc-auth-multiorg|mvc --auth MultiOrg"
  "mvc-auth-windows|mvc --auth Windows"
  "mvc-auth-b2c|mvc --auth IndividualB2C"
  "webapp|webapp"
  "webapp-auth-individual|webapp --auth Individual"
  "webapp-auth-singleorg|webapp --auth SingleOrg"
  "blazor|blazor"
  "blazor-interactivity-none|blazor --interactivity None"
  "blazor-interactivity-webassembly|blazor --interactivity WebAssembly"
  "blazor-auth-individual|blazor --auth Individual"
  "blazor-interactivity-auto-auth-individual|blazor --interactivity Auto --auth Individual"
  "blazorwasm|blazorwasm"
  "blazorwasm-auth-individual|blazorwasm --auth Individual"
  "blazorwasm-auth-singleorg|blazorwasm --auth SingleOrg"
  "blazorwasm-auth-b2c|blazorwasm --auth IndividualB2C"
  "worker|worker"
  "web-fsharp|web --language F#"
  "webapi-fsharp|webapi --language F#"
  "mvc-fsharp|mvc --language F#"
  "worker-fsharp|worker --language F#"
)

rm -rf "$out"
mkdir -p "$out"
for variant in "${variants[@]}"; do
  name="${variant%%|*}"
  read -r -a args <<< "${variant#*|}"
  if ! dotnet new "${args[@]}" --output "$work/$name" --no-restore > "$work/$name.log" 2>&1; then
    echo "skipped $name: 'dotnet new ${args[*]}' failed with SDK $(dotnet --version)"
    continue
  fi

  (cd "$work/$name" && find . -type f \( -iname 'appsettings*.json' -o -iname 'launchSettings.json' -o -iname '*.jsonc' \)) |
    while read -r file; do
      mkdir -p "$out/$name/$(dirname "$file")"
      cp "$work/$name/$file" "$out/$name/$file"
    done
done

echo "SDK $(dotnet --version): $(find "$out" -type f | wc -l) files in $out"
