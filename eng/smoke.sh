#!/usr/bin/env bash
# Builds eng/smoke against the packed analyzer in artifacts/ and asserts which rules fire:
#   TFP001, TFP002, TFP003 exactly once each; TFT001 only when turned on.
# Runs once per LanguageExt.Core version pinned in Directory.Packages.props (the v4 and v5 test
# legs), so the smoke test can't drift from what the unit tests use.
# Usage: eng/smoke.sh <analyzer-version>
set -euo pipefail

version="${1:?usage: smoke.sh <analyzer-version>}"
here="$(cd "$(dirname "$0")" && pwd)"
packages="$here/smoke/.packages"
mapfile -t lext_versions < <(grep -oP 'Include="LanguageExt\.Core" Version="\K[^"]+' "$here/../Directory.Packages.props")
[[ ${#lext_versions[@]} -ge 2 ]] || { echo "smoke: FAIL: expected v4 and v5 LanguageExt.Core pins in Directory.Packages.props" >&2; exit 1; }

build() {
  dotnet build "$here/smoke/Smoke.csproj" -c Release --no-incremental \
    -p:AnalyzerVersion="$version" -p:SmokeLanguageExtVersion="$lext" \
    -p:RestorePackagesPath="$packages" "$@" 2>&1 || true
}

count() { { grep -oE "Samples\.cs\([0-9]+,[0-9]+\): warning $1" <<<"$2" || true; } | sort -u | wc -l; }

expect() {
  local id="$1" want="$2" got
  got=$(count "$id" "$3")
  if [[ "$got" != "$want" ]]; then
    echo "smoke: FAIL: $id fired $got time(s), expected $want ($4)" >&2
    echo "$3" | grep -E 'warning (TFP|TFT)|error' >&2 || true
    exit 1
  fi
  echo "smoke: $id x$got ($4)"
}

succeeded() {
  grep -q 'Build succeeded' <<<"$1" || { echo "$1" >&2; echo "smoke: FAIL: $2 build failed (LanguageExt $lext)" >&2; exit 1; }
}

for lext in "${lext_versions[@]}"; do
  rm -rf "$packages" "$here/smoke/bin" "$here/smoke/obj"

  default=$(build)
  succeeded "$default" "default"
  expect TFP001 1 "$default" "default"
  expect TFP002 1 "$default" "default"
  expect TFP003 1 "$default" "default: plain Task<int>.Result must not count"
  expect TFT001 0 "$default" "default: off"

  enabled=$(build -p:EnableTft001=true)
  succeeded "$enabled" "TFT001-enabled"
  expect TFT001 1 "$enabled" "turned on via .globalconfig"

  echo "smoke: OK (analyzer $version, LanguageExt $lext)"
done
