#!/usr/bin/env bash
# Builds the unsigned .deb and .rpm packages. Signing happens where the repository is published.
set -Eeuo pipefail

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
repo_root="$(cd -- "$script_dir/../.." && pwd)"
output_dir="$repo_root/artifacts/linux"
version=""
gpg_public_key="$script_dir/openza-archive-keyring.asc"
export AVALONIA_TELEMETRY_OPTOUT=1

usage() {
  echo "Usage: build-linux-packages.sh [--output-dir <dir>] [--version <x.y.z>] [--gpg-public-key <path>]" >&2
  exit 2
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --output-dir) output_dir="$2"; shift 2 ;;
    --version) version="$2"; shift 2 ;;
    --gpg-public-key) gpg_public_key="$2"; shift 2 ;;
    *) usage ;;
  esac
done

project="$repo_root/src/Openza.Reader.Avalonia/Openza.Reader.Avalonia.csproj"
if [[ -z "$version" ]]; then
  version="$(sed -n 's|.*<Version>\([^<]*\)</Version>.*|\1|p' "$project" | head -n 1)"
fi
if [[ ! "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+([.-][0-9A-Za-z.-]+)?$ ]]; then
  echo "Invalid package version: $version" >&2
  exit 1
fi

for cmd in dotnet nfpm gpg; do
  command -v "$cmd" >/dev/null 2>&1 || { echo "Missing required tool: $cmd" >&2; exit 2; }
done

if command -v desktop-file-validate >/dev/null 2>&1; then
  desktop-file-validate "$script_dir/openza-reader.desktop"
fi

work_dir="$(mktemp -d "${TMPDIR:-/tmp}/openza-reader-pkg.XXXXXX")"
trap 'rm -rf -- "$work_dir"' EXIT

app_dir="$work_dir/stage/opt/openza-reader/app"
dotnet publish "$project" -c Release -r linux-x64 --self-contained true -o "$app_dir" \
  -p:Version="$version" -p:DebugType=None -p:DebugSymbols=false
find "$app_dir" -type d -exec chmod 0755 {} +
find "$app_dir" -type f -exec chmod 0644 {} +
chmod 0755 "$app_dir/Openza.Reader"
[[ ! -f "$app_dir/createdump" ]] || chmod 0755 "$app_dir/createdump"

gpg --batch --yes --dearmor -o "$work_dir/openza.gpg" "$gpg_public_key"

OPENZA_VERSION="$version" OPENZA_STAGE_DIR="$work_dir/stage" OPENZA_REPO_ROOT="$repo_root" \
  OPENZA_KEY_GPG="$work_dir/openza.gpg" OPENZA_KEY_ASC="$gpg_public_key" python3 - "$script_dir/nfpm.yaml" "$work_dir/nfpm.yaml" <<'PY'
import os, sys
text = open(sys.argv[1], encoding="utf-8").read()
for name in ("OPENZA_VERSION", "OPENZA_STAGE_DIR", "OPENZA_REPO_ROOT", "OPENZA_KEY_GPG", "OPENZA_KEY_ASC"):
    text = text.replace("${" + name + "}", os.environ[name])
open(sys.argv[2], "w", encoding="utf-8").write(text)
PY

mkdir -p "$output_dir"
output_dir="$(cd -- "$output_dir" && pwd)"
deb_name="openza-reader_${version}_amd64.deb"
rpm_name="openza-reader-${version}-1.x86_64.rpm"
nfpm package --config "$work_dir/nfpm.yaml" --packager deb --target "$output_dir/$deb_name"
nfpm package --config "$work_dir/nfpm.yaml" --packager rpm --target "$output_dir/$rpm_name"
(cd "$output_dir" && sha256sum "$deb_name" > "$deb_name.sha256" && sha256sum "$rpm_name" > "$rpm_name.sha256")
