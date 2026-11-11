#!/usr/bin/env bash
# Asserts the analyzer package has exactly the expected shape:
#   - payload: the analyzer DLL under analyzers/dotnet/cs, the README, the icon (once added)
#   - no lib/ or ref/ folder, no package dependencies
#   - license expression, repository metadata, developmentDependency
# Usage: eng/check-package.sh artifacts/Twelvefold.FunctionalAnalyzers.<version>.nupkg
set -euo pipefail

nupkg="${1:?usage: check-package.sh <path-to-nupkg>}"
fail() { echo "check-package: FAIL: $*" >&2; exit 1; }

# Payload files, ignoring the OPC/NuGet plumbing every package carries.
mapfile -t files < <(unzip -Z1 "$nupkg" \
  | grep -vE '^(_rels/|package/services/|\[Content_Types\]\.xml$|[^/]+\.nuspec$)' | sort)

expected=("README.md" "analyzers/dotnet/cs/Twelvefold.FunctionalAnalyzers.dll")
if unzip -Z1 "$nupkg" | grep -qx 'icon.png'; then expected+=("icon.png"); fi
mapfile -t expected < <(printf '%s\n' "${expected[@]}" | sort)

if [[ "${files[*]}" != "${expected[*]}" ]]; then
  echo "expected: ${expected[*]}" >&2
  echo "actual:   ${files[*]}" >&2
  fail "unexpected package contents"
fi

nuspec=$(unzip -p "$nupkg" '*.nuspec')
grep -q '<license type="expression">Apache-2.0</license>' <<<"$nuspec" || fail "license expression is not Apache-2.0"
grep -q '<developmentDependency>true</developmentDependency>' <<<"$nuspec" || fail "not marked developmentDependency"
grep -q '<repository type="git" url="https://github.com/TwelvefoldVentures/functional-analyzers"' <<<"$nuspec" || fail "repository metadata missing"
grep -q '<readme>README.md</readme>' <<<"$nuspec" || fail "readme not declared"
if grep -q '<dependency ' <<<"$nuspec"; then fail "package declares dependencies"; fi

echo "check-package: OK ($(basename "$nupkg"): ${files[*]})"
