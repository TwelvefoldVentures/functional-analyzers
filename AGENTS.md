# Agent guide

Roslyn analyzer package. Standalone repo: it is **not** part of any synced instruction kit, so this file is the whole agent guide.

- `src/Twelvefold.FunctionalAnalyzers`: netstandard2.0 analyzer + code fixes. Roslyn floor is 4.12 (`VersionOverride` in the csproj). Don't raise it without a release note: it sets the minimum compiler users need.
- `tests/Twelvefold.FunctionalAnalyzers.Tests`: xUnit v3 + Roslynator.Testing on Microsoft.Testing.Platform.
- Verify with `dotnet build -c Release` (warnings are errors) and `dotnet test -c Release`.
- New or changed rules: write the failing test first, add or update `docs/rules/<ID>.md`, and add a `CHANGELOG.md` entry. Update `AnalyzerReleases.Unshipped.md` when a rule is added or removed, or its category, default severity or enabled-by-default flag changes; that file has no row for a rule that reports in more or fewer places, so record those in the CHANGELOG. Code examples in the docs must compile on LanguageExt v4 and v5, or say which version they are for.
- Rule IDs are public API once released. Never renumber or reuse one.
- Code fixes must only emit code that compiles in a project with just LanguageExt (and Microsoft.Extensions.Logging where logging is involved). Never emit references to types from any specific application.
- Every code fix runs its edit through `Helpers/CompileCheck` before registering and drops the fix if the edit adds an error. Don't hand-copy C# legality rules (where `await` is allowed, what a lambda can capture) into a fix; let the check decide, and add a test for the case. The check only sees semantic-model errors. Errors reported during emit (lowering), such as CS4007, still need an explicit guard in the fix and a test.
- The package must contain only `analyzers/dotnet/cs/*.dll`, README and icon, with no dependencies. The license is the `Apache-2.0` expression in the nuspec, not a file.
- Releasing: before tagging `vX.Y.Z`, move the rows from `AnalyzerReleases.Unshipped.md` to a `## Release X.Y.Z` section of `AnalyzerReleases.Shipped.md` and date the CHANGELOG entry. `release.yml` refuses a tag without that move. A release candidate is tagged `vX.Y.Z-rc.N` with `<Version>` set to `X.Y.Z-rc.N`. It uses the `## Release X.Y.Z` section too, because release tracking rejects a prerelease version in the header (RS2007), so make the move at the first candidate and leave the CHANGELOG entry undated until the final release. Each release also sets the version in the `PackageReference` snippets of `README.md` and `src/Twelvefold.FunctionalAnalyzers/README.md` (the package's README on nuget.org), updates the status line and the install command's `--prerelease` at the top of `README.md`, and rewrites `<PackageReleaseNotes>` in the analyzer's csproj, which nuget.org keeps with each version. Keep descriptors as `static readonly` fields in `DiagnosticDescriptors`: release tracking (RS2000-RS2008) only sees those.

## Code Review Rules

For automated PR reviewers (Codex, Claude). Report P0/P1 issues; skip style the build already enforces.

- **Analyzer correctness:** flag false positives (warnings on correct code), false negatives (missed cases the rule claims to cover), and any behavior that differs between LanguageExt v4 and v5 without a test on each.
- **Code fixes must compile:** a fix that can emit code that doesn't compile in a project with only LanguageExt (plus Microsoft.Extensions.Logging for TFP002) is a P1. So is any reference to an application-specific type.
- **Public API:** rule IDs, default severities, categories and enabled-by-default flags are public. A change to any of them without a matching `AnalyzerReleases.*.md` entry is a P1. Renumbering or reusing an ID is a P0.
- **Tests:** every behavior change needs a test that failed before it. Version-specific tests sit under `#if LANGUAGEEXT_V4` / `LANGUAGEEXT_V5`.
- **Package shape:** anything that adds files outside `analyzers/dotnet/cs`, README or icon, or adds a package dependency, is a P1. `eng/check-package.sh` enforces this, so a change to the script needs a reason.
- **Workflows:** actions stay SHA-pinned. `release.yml`'s publish job stays in the `nuget` environment, uses `NuGet/login` (no stored API key), and never runs on pull requests. A workflow that runs PR code with secrets is a P0.
