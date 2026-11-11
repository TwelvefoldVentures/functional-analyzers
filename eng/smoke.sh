#!/usr/bin/env bash
# Builds eng/smoke against the packed analyzer in artifacts/ and asserts which rules fire:
#   TFP001, TFP002, TFP003 exactly once each; TFT001 only when turned on.
# Usage: eng/smoke.sh <version> [languageext-version]
set -euo pipefail

version="${1:?usage: smoke.sh <analyzer-version> [languageext-version]}"
lext="${2:-4.4.9}"
here="$(cd "$(dirname "$0")" && pwd)"
packages="$here/smoke/.packages"
rm -rf "$packages" "$here/smoke/bin" "$here/smoke/obj"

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

default=$(build)
grep -q 'Build succeeded' <<<"$default" || { echo "$default" >&2; echo "smoke: FAIL: build failed" >&2; exit 1; }
expect TFP001 1 "$default" "default"
expect TFP002 1 "$default" "default"
expect TFP003 1 "$default" "default: plain Task<int>.Result must not count"
expect TFT001 0 "$default" "default: off"

enabled=$(build -p:EnableTft001=true)
expect TFT001 1 "$enabled" "turned on via .globalconfig"

echo "smoke: OK (analyzer $version, LanguageExt $lext)"
