; Shipped analyzer releases
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

## Release 1.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|--------------------
TFP001 | FunctionalPatterns | Warning | Avoid throwing inside functional return types.
TFP002 | FunctionalPatterns | Warning | Log before returning Left from Match.
TFP003 | FunctionalPatterns | Warning | Avoid blocking on LanguageExt tasks.
TFT001 | Naming | Disabled | Test methods should use PascalCase without underscores (optional, off by default).
