# Twelvefold Functional Analyzers

Roslyn analyzers and code fixes for functional C# with [LanguageExt](https://github.com/louthy/language-ext).

> **Status:** pre-release, not yet on NuGet. The full README (rules, before/after examples, install) lands before 1.0.0.

| Rule | What it flags |
|---|---|
| TFP001 | `throw` inside members that return `Either`, `Option` or `TryAsync` |
| TFP002 | A `Left` branch of `Match` that returns without logging |
| TFP003 | Blocking `.Result` / `.Wait()` on LanguageExt async types |
| TFT001 | Test method names with underscores (optional, off by default in 1.0) |

## Build

```bash
dotnet build -c Release
dotnet test -c Release
dotnet pack src/Twelvefold.FunctionalAnalyzers -c Release -o artifacts
```

## License

Apache-2.0. See [LICENSE](LICENSE) and [NOTICE](NOTICE).
