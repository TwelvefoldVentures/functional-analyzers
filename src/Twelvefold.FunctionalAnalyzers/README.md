# Twelvefold Functional Analyzers

This package enforces the functional programming guardrails adopted by Twelvefold Ventures. The initial release ships
three LanguageExt-oriented rules:

- **TFP001** – Prevents `throw` statements inside members that return `Either<,>`, `Option<T>`, `TryAsync`, or their `Task`/`ValueTask` wrappers.
- **TFP002** – Requires logging before returning `Left` branches inside `Match` workflows.
- **TFP003** – Blocks synchronous `.Result`/`.Wait()` calls against async LanguageExt tasks.

Each rule provides a corresponding code fix with guidance for converting the offending construct into Twelvefold's
`ApplicationError` helpers (TFP001), scaffolding logging TODOs for branches awaiting instrumentation (TFP002), or
rewriting to `await` (TFP003). Refer to `docs/architecture/coding-standards.md` for canonical usage examples.
