#!/usr/bin/env bash
# Builds eng/smoke against the packed analyzer in artifacts/ and asserts which rules fire:
#   TFP001, TFP002, TFP003 exactly once each; TFT001 only when turned on.
# Also builds once with the oldest compiler the package supports (the Roslyn VersionOverride in the
# analyzer's csproj), where the rules must still fire and the analyzer must not get CS9057.
# Runs once per LanguageExt.Core version pinned in Directory.Packages.props (the v4 and v5 test
# legs), so the smoke test can't drift from what the unit tests use.
# Usage: eng/smoke.sh <analyzer-version>
set -euo pipefail

version="${1:?usage: smoke.sh <analyzer-version>}"
here="$(cd "$(dirname "$0")" && pwd)"
packages="$here/smoke/.packages"
mapfile -t lext_versions < <(grep -oP 'Include="LanguageExt\.Core" Version="\K[^"]+' "$here/../Directory.Packages.props")
[[ ${#lext_versions[@]} -ge 2 ]] || { echo "smoke: FAIL: expected v4 and v5 LanguageExt.Core pins in Directory.Packages.props" >&2; exit 1; }
roslyn_floor=$(grep -oP 'Include="Microsoft\.CodeAnalysis\.CSharp" VersionOverride="\K[^"]+' "$here/../src/Twelvefold.FunctionalAnalyzers/Twelvefold.FunctionalAnalyzers.csproj")
[[ -n "$roslyn_floor" ]] || { echo "smoke: FAIL: no Microsoft.CodeAnalysis.CSharp VersionOverride in the analyzer's csproj" >&2; exit 1; }

# The SDK's Csc task can't start a .dll, so the floor compiler runs through this script (see Smoke.csproj). It
# leaves a mark each time it runs, so the leg can prove the floor compiler built the sample: if the override
# stopped working, the SDK's own compiler would build it and every other check would still pass.
csc_dir=$(mktemp -d)
trap 'rm -rf "$csc_dir"' EXIT
printf '#!/usr/bin/env bash\necho ran >> "%s"\nexec dotnet "%s" "$@"\n' \
  "$csc_dir/ran" "$packages/microsoft.net.compilers.toolset/$roslyn_floor/tasks/netcore/bincore/csc.dll" > "$csc_dir/csc"
chmod +x "$csc_dir/csc"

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

  rm -f "$csc_dir/ran"
  floor=$(build -p:SmokeCompilerVersion="$roslyn_floor" -p:CscToolPath="$csc_dir/" -p:CscToolExe=csc)
  succeeded "$floor" "Roslyn $roslyn_floor"
  if [[ ! -s "$csc_dir/ran" ]]; then
    echo "smoke: FAIL: the Roslyn $roslyn_floor build didn't run the floor compiler (CscToolPath ignored?)" >&2
    exit 1
  fi
  if grep -q "CS9057: The analyzer assembly '[^']*Twelvefold\.FunctionalAnalyzers\.dll'" <<<"$floor"; then
    echo "smoke: FAIL: Roslyn $roslyn_floor can't load the analyzer (CS9057): it needs a newer compiler than the documented floor" >&2
    exit 1
  fi
  expect TFP001 1 "$floor" "Roslyn $roslyn_floor"
  expect TFP002 1 "$floor" "Roslyn $roslyn_floor"
  expect TFP003 1 "$floor" "Roslyn $roslyn_floor"

  echo "smoke: OK (analyzer $version, LanguageExt $lext)"
done
