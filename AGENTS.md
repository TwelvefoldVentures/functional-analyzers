# Agent guide

Roslyn analyzer package. Standalone repo: it is **not** part of any synced instruction kit, so this file is the whole agent guide.

- `src/Twelvefold.FunctionalAnalyzers`: netstandard2.0 analyzer + code fixes. Roslyn floor is 4.12 (`VersionOverride` in the csproj). Don't raise it without a release note: it sets the minimum compiler users need.
- `tests/Twelvefold.FunctionalAnalyzers.Tests`: xUnit v3 + Roslynator.Testing on Microsoft.Testing.Platform.
- Verify with `dotnet build -c Release` (warnings are errors) and `dotnet test -c Release`.
- New or changed rules: write the failing test first, update `AnalyzerReleases.Unshipped.md`, and add or update `docs/rules/<ID>.md`.
- Rule IDs are public API once released. Never renumber or reuse one.
- Code fixes must only emit code that compiles in a project with just LanguageExt (and Microsoft.Extensions.Logging where logging is involved). Never emit references to types from any specific application.
- The package must contain only `analyzers/dotnet/cs/*.dll`, README, icon and license, with no dependencies.
