#!/usr/bin/env bash
# Builds eng/smoke against the packed analyzer in artifacts/ and asserts which rules fire:
#   TFP001, TFP002, TFP003 exactly once each; TFT001 only when turned on.
# Also builds once with the oldest compiler the package supports (the Roslyn VersionOverride in the
# analyzer's csproj), where the rules must still fire and the analyzer must not get CS9057.
# Then checks the code fixes in a real host: "dotnet format analyzers" has to load the fix providers from
# the package and fix one case per rule (eng/smoke/fixes/Fixable.cs), and the result has to compile. The
# unit tests pin the exact text each fix writes; this only asks that the warnings are gone. A second run checks
# the TFP001 throw in an Option member (eng/smoke/fixes/FixableOption.cs) on its own: "Return None" drops the
# exception, so dotnet format must leave it.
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
# The code-fix leg works on a copy of the smoke project: dotnet format edits files in place, and the tracked
# sample must not change. The copy's nuget.config names the local feed by its full path.
fix_dir=$(mktemp -d)
trap 'rm -rf "$csc_dir" "$fix_dir"' EXIT
printf '#!/usr/bin/env bash\necho ran >> "%s"\nexec dotnet "%s" "$@"\n' \
  "$csc_dir/ran" "$packages/microsoft.net.compilers.toolset/$roslyn_floor/tasks/netcore/bincore/csc.dll" > "$csc_dir/csc"
chmod +x "$csc_dir/csc"

build() {
  dotnet build "$here/smoke/Smoke.csproj" -c Release --no-incremental \
    -p:AnalyzerVersion="$version" -p:SmokeLanguageExtVersion="$lext" \
    -p:RestorePackagesPath="$packages" "$@" 2>&1 || true
}

build_fixable() {
  dotnet build "$fix_dir/Smoke.csproj" -c Release --no-incremental \
    -p:AnalyzerVersion="$version" -p:SmokeLanguageExtVersion="$lext" -p:EnableTft001=true \
    -p:RestorePackagesPath="$packages" 2>&1 || true
}

# format_fixable <id>...: runs dotnet format analyzers on the code-fix copy and prints its output.
format_fixable() {
  local out
  # dotnet format takes no -p: options; MSBuild reads the same properties from the environment.
  if ! out=$(AnalyzerVersion="$version" SmokeLanguageExtVersion="$lext" EnableTft001=true RestorePackagesPath="$packages" \
      dotnet format analyzers "$fix_dir/Smoke.csproj" --diagnostics "$@" --severity warn --no-restore 2>&1); then
    echo "$out" >&2
    echo "smoke: FAIL: dotnet format analyzers failed (LanguageExt $lext)" >&2
    exit 1
  fi
  echo "$out"
}

# count <id> <build output> [file name without .cs, default Samples]
count() { { grep -oE "${3:-Samples}\.cs\([0-9]+,[0-9]+\): warning $1" <<<"$2" || true; } | sort -u | wc -l; }

# expect <id> <times> <build output> <what was built> [file name without .cs, default Samples]
expect() {
  local id="$1" want="$2" got
  got=$(count "$id" "$3" "${5:-Samples}")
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

  rm -rf "$fix_dir" && mkdir -p "$fix_dir"
  cp "$here"/smoke/{Smoke.csproj,Directory.Build.props,Directory.Packages.props,XunitStub.cs,tft001-on.globalconfig} "$fix_dir/"
  cp "$here/smoke/fixes/Fixable.cs" "$fix_dir/"
  # Outside the repository no global.json applies, and dotnet would pick the newest SDK on the machine
  # (a runner preinstalls several) instead of the one this run was pinned to.
  cp "$here/../global.json" "$fix_dir/"
  sed "s#\.\./\.\./artifacts#$here/../artifacts#" "$here/smoke/nuget.config" > "$fix_dir/nuget.config"

  before=$(build_fixable)
  succeeded "$before" "code-fix sample"
  for id in TFP001 TFP002 TFP003 TFT001; do
    expect "$id" 1 "$before" "code-fix sample, before dotnet format" Fixable
  done

  format_fixable TFP001 TFP002 TFP003 TFT001 >/dev/null
  after=$(build_fixable)
  succeeded "$after" "code-fix sample after dotnet format"
  for id in TFP001 TFP002 TFP003 TFT001; do
    expect "$id" 0 "$after" "fixed by dotnet format" Fixable
  done

  # The Option throw gets a run of its own. dotnet format starts TFP001's Fix All from whichever throw it picks;
  # with the Either throw still there, a run that picked this one would fix neither, at random.
  cp "$here/smoke/fixes/FixableOption.cs" "$fix_dir/"
  before=$(build_fixable)
  succeeded "$before" "Option sample"
  expect TFP001 1 "$before" "Option sample, before dotnet format" FixableOption
  formatted=$(format_fixable TFP001)
  after=$(build_fixable)
  succeeded "$after" "Option sample after dotnet format"
  expect TFP001 1 "$after" "dotnet format left the Option throw" FixableOption
  # A "Return None" applied in bulk would drop the exception.
  if ! grep -q 'ThrowsOption() => throw new InvalidOperationException();' "$fix_dir/FixableOption.cs"; then
    echo "smoke: FAIL: dotnet format changed the Option throw; \"Return None\" must never be applied in bulk (LanguageExt $lext)" >&2
    exit 1
  fi
  # dotnet format names each provider it can't run Fix All for; this one has none, so it was loaded and skipped.
  if ! grep -q 'ThrowInOptionReturnCodeFixProvider' <<<"$formatted"; then
    echo "$formatted" >&2
    echo "smoke: FAIL: dotnet format didn't load the TFP001 Option fix (ThrowInOptionReturnCodeFixProvider) (LanguageExt $lext)" >&2
    exit 1
  fi
  # The main TFP001 provider has no action for an Option throw, so dotnet format gets no key and KeyedFixesOnly
  # refuses; docs/rules/TFP001.md quotes this line to users.
  if ! grep -q "Code fix ThrowInFunctionalReturnCodeFixProvider didn't return a Fix All action" <<<"$formatted"; then
    echo "$formatted" >&2
    echo "smoke: FAIL: dotnet format didn't report the main TFP001 fix as having no Fix All action for an Option throw (LanguageExt $lext)" >&2
    exit 1
  fi
  echo "smoke: TFP001 Option throw left alone; ThrowInOptionReturnCodeFixProvider skipped, ThrowInFunctionalReturnCodeFixProvider had no action"

  echo "smoke: OK (analyzer $version, LanguageExt $lext)"
done
