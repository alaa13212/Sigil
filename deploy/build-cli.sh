#!/usr/bin/env bash
# Builds the archives of the sigil command, with their checksums.
# Usage: deploy/build-cli.sh <version> <output folder> [runtime...]
set -euo pipefail

version=$1
mkdir -p "$2"
output=$(cd "$2" && pwd)
shift 2
if [ $# -gt 0 ]; then runtimes=("$@"); else runtimes=(linux-x64 linux-arm64 osx-x64 osx-arm64 win-x64 win-arm64); fi

cd "$(dirname "$0")/.."
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

for runtime in "${runtimes[@]}"; do
  folder="$work/$runtime"
  dotnet publish src/Sigil.Cli/Sigil.Cli.csproj -c Release -r "$runtime" -p:Version="$version" -o "$folder" --nologo
  cp LICENSE THIRD-PARTY-NOTICES.md "$folder"

  case $runtime in
    win-*) (cd "$folder" && zip -q "$output/sigil-cli-$runtime.zip" sigil.exe LICENSE THIRD-PARTY-NOTICES.md) ;;
    *)
      chmod 755 "$folder/sigil"
      tar -czf "$output/sigil-cli-$runtime.tar.gz" -C "$folder" sigil LICENSE THIRD-PARTY-NOTICES.md
      ;;
  esac
done

(cd "$output" && find . -name "sigil-cli-*.*" ! -name "*.txt" -printf "%f\n" | sort | xargs sha256sum > sigil-cli-checksums.txt)
