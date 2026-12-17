#!/usr/bin/env bash
# Renders docs/demo/demo.gif from demo.tape with VHS in Docker. Runs wherever Docker and bash do (Linux, macOS,
# Windows with Git Bash).
#
#   docs/demo/render.sh [path/to/devkit]
#
# The argument is a linux-x64 native devkit binary, such as the one `dotnet publish src/DevKit.Cli -c Release
# -r linux-x64 -p:PublishAot=true` writes on Linux. Without it, the script publishes one first in the .NET SDK
# container. The GIF must stay under 1 MB, so the script fails rather than keep a larger one.
set -euo pipefail

vhs_image=ghcr.io/charmbracelet/vhs:v2.0.1
sdk_image=mcr.microsoft.com/dotnet/sdk:10.0
max_bytes=1000000

demo="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$(cd "$demo/../.." && pwd)"

# Docker Desktop on Windows needs Windows paths, and Git Bash must not rewrite the container paths.
export MSYS_NO_PATHCONV=1
host_path() {
  if pwd -W > /dev/null 2>&1; then (cd "$1" && pwd -W); else (cd "$1" && pwd); fi
}

if [[ $# -ge 1 ]]; then
  binary="$(host_path "$(dirname "$1")")/$(basename "$1")"
else
  out="$root/artifacts/demo"
  mkdir -p "$out"
  docker run --rm -v "$(host_path "$root"):/src:ro" -v "$(host_path "$out"):/out" "$sdk_image" bash -c '
    set -euo pipefail
    apt-get update -qq > /dev/null && apt-get install -y -qq clang zlib1g-dev > /dev/null
    mkdir /work
    tar -C /src --exclude=./.git --exclude=./artifacts --exclude="*/bin" --exclude="*/obj" -cf - . | tar -C /work -xf -
    dotnet publish /work/src/DevKit.Cli -c Release -r linux-x64 -p:PublishAot=true -o /out'
  binary="$(host_path "$out")/devkit"
fi

# VHS runs as root in its container, so it renders into the container's own file system and the GIF comes back on
# standard output: no root-owned files land in the working tree.
trap 'rm -f "$demo/demo.gif.tmp"' EXIT
docker run --rm --entrypoint bash \
  -v "$(host_path "$demo"):/demo:ro" -v "$binary:/usr/local/bin/devkit:ro" \
  "$vhs_image" -c 'cp -r /demo /tmp/demo && cd /tmp/demo && vhs --quiet demo.tape >&2 && cat demo.gif' \
  > "$demo/demo.gif.tmp"

size=$(wc -c < "$demo/demo.gif.tmp")
if ((size >= max_bytes)); then
  echo "error: the GIF is $size bytes; keep it under $max_bytes (a shorter run, fewer frames or a smaller window)." >&2
  exit 1
fi
mv "$demo/demo.gif.tmp" "$demo/demo.gif"
echo "docs/demo/demo.gif: $size bytes"
