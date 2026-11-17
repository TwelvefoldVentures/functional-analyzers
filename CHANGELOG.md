# Changelog

All notable changes to this package are recorded here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

For analyzers, a rule that reports in more places, or a change to a default severity, counts as a breaking change, because it can fail a build that passed before. Those changes only ship in a major version.

## [1.0.0] - Unreleased

First public release. One package works with LanguageExt v4 (4.4.x) and v5 (5.0 beta). The rule pages in [docs/rules](docs/rules) have the full detail.

### Added
- **TFP001** reports a `throw` in a function whose return type promises a failure value: `Either`, `Option`, `Fin`, `Validation`, `Try`, `Eff` and the other LanguageExt types with a failure channel, a `Task` or `ValueTask` of one, or a nullable form of either. The nearest enclosing method, local function, lambda, anonymous method, property, indexer or operator decides, and the message names it. A `throw` in a lambda that returns a plain value, such as one passed to `Try(…)`, isn't reported.
- **TFP001 fix:** returns the failure instead, for `Either`, `Fin` and `Option`, wrapped in `Task.FromResult` or a `ValueTask` where the member isn't `async`. "Return None" drops the exception, so it is never applied in bulk: it has no Fix All, and `dotnet format` skips it. There is no fix for a custom error type, a bare `throw;`, a `throw` inside a `try` that has `catch` clauses or inside a `finally` block, or a `throw` expression that isn't the returned value.
- **TFP002** reports a lambda or anonymous method passed to `Match` that returns a LanguageExt `Left` without logging. The `Left` can be the whole returned value or part of it: a branch of `?:` or `switch`, or one side of `??`. A call to a `Log…` method of Microsoft.Extensions.Logging or to a `[LoggerMessage]` method counts as logging. A `// TFP002` comment in the function or on the line above its argument says the failure is logged somewhere else.
- **TFP002 fix:** adds a `LogWarning` call before the `Left` is returned, using an `ILogger` in scope that the function can reach and that the compiler knows isn't null. It logs the parameter only in the failure handler (`Left:` or `Fail:`), adds the `using` when it's missing, and lays out the block it creates by your `.editorconfig`. There is no fix when the `Left` is only one branch of the returned value, or when no logger is in scope.
- **TFP003** reports blocking on a `Task` or `ValueTask` of a LanguageExt type: `.Result`, `.Wait()` and `.GetAwaiter().GetResult()`, also after `ConfigureAwait` or `?.`, in a property pattern, and on a `Task` subclass or a type parameter constrained to a task. Calls are matched by what they bind to. It doesn't report inside `nameof`, inside an expression tree (a query over `IQueryable` is one), or on a `ContinueWith` callback's own task parameter. A plain `Task<int>` is left to VSTHRD002.
- **TFP003 fix:** rewrites the call to `await`, inside `async` functions that return a task. It isn't offered where an `await` would change what the code does: in a `try` whose `catch` would match a different exception, in an async function that returns `void` or whose task the call drops (`Task.Factory.StartNew(async …)`), in a member that takes, releases or asks about a thread-bound lock (`lock`, `Monitor`, `Mutex`, `ReaderWriterLockSlim` and the like), opens a `TransactionScope` that doesn't flow or uses thread-local state, or in a function that holds a `Span<T>` or a `ref`. It can't see everything, and the rule page lists the limits: a `catch` in a caller, a caller that doesn't await the function's task, a lock held through methods this one calls, and a `ValueTask` backed by a source rather than a `Task` and read before it has finished (already a misuse; there the fix replaces an exception with a wait).
- **TFT001** (off by default) reports test method names that contain underscores, for xUnit, NUnit and MSTest, with a fix that renames the method. The fix isn't offered when the new name isn't a valid identifier or is already taken.
- **Every code fix** checks its result with the compiler and isn't offered when the edit would add an error. The TFP001, TFP002 and TFP003 fixes stay out of code with a preprocessor directive inside it or directly behind it (`#if`, `#pragma` and the rest), and the TFP001 and TFP003 fixes out of any member with an `#if` in it, because a fix only sees the build configuration it runs in. Fix All applies only the kind of fix it was started from.

### Changed since the internal version
These rules ran inside the Twelvefold Ventures codebase before this package. For anyone moving from that version:
- **TFP001** now covers `Fin`, `Validation`, `Try`, `Eff`, the remaining v4 async types and the v5 types. A `throw` inside a lambda that returns a plain value is no longer flagged.
- **TFP003** now only flags tasks whose result is a LanguageExt type. A plain `Task<int>` is out of scope; use VSTHRD002 for that.
- **TFT001** is off by default and in the `Naming` category.
- The code fixes produce LanguageExt code only. The internal version produced Twelvefold-specific helpers.
