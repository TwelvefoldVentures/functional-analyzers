# Changelog

All notable changes to this package are recorded here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

For analyzers, a rule that reports in more places, or a change to a default severity, counts as a breaking change, because it can fail a build that passed before. Those changes only ship in a major version.

## [1.0.0] - Unreleased

First public release.

### Added
- **TFP001**: avoid `throw` inside members that return a LanguageExt type, with a code fix for `Either`, `Fin` and `Option`.
- **TFP002**: log before returning `Left` from `Match`, with a code fix that uses an `ILogger` in scope.
- **TFP003**: avoid `.Result`, `.Wait()` and `.GetAwaiter().GetResult()` (including after `ConfigureAwait(…)`) on tasks of LanguageExt types, with an `await` code fix inside `async` members.
- The code fixes check their result with the compiler and aren't offered when the edit would add a compile error.
- **TFP003** fix: not offered in a function that uses a ref struct (such as `Span<T>` or `.AsSpan()`), a `ref` local or a member that returns by `ref`, since the compiler only reports those across an `await` when it builds.
- The code fixes don't change what your code does. **TFP001**: no fix for a `throw` inside a `try` block with `catch` clauses (a `return` would skip the catch). **TFP003**: no fix inside a `try` whose `catch` names a type other than `Exception`, has a filter, or uses the caught exception (`await` throws the inner exception, so the catch would match differently), or in a function that takes a thread-bound lock such as `Monitor.Enter`. **TFP002**: the fix adds only the log line and copies no comments or `#if` blocks. It logs the lambda's parameter only in the `Left:`/`Fail:` handler, and doesn't use a logger declared nullable.
- The code fixes stay out of code with a preprocessor directive inside it (`#if`, `#pragma`, `#nullable`, `#line`, `#region`): a `throw` (**TFP001**), an expression lambda that would become a block (**TFP002**) and a blocking call (**TFP003**). A fix only compiles the build configuration it runs in, so it can't tell what its edit does to the others. A directive on the lines before that code doesn't count.
- **TFP003** fix: not offered in an async function that returns `void` (an `async` lambda passed as an `Action`, an `async void` method or local function), where nothing can wait for the code after the `await`. Not offered in a member that creates a `Mutex` it already owns (`new Mutex(true)`), calls `mutex?.WaitOne()`, takes a thread-bound lock in one of its lambdas or local functions, or uses a `[ThreadStatic]` field or `ThreadLocal<T>.Value`. It keeps the task as written, with a comment between the task and the blocking member.
- Fix All applies only the kind of fix it was started from. For **TFP001**, "Return Left" no longer also turns `Option` throws into `None`.
- **TFP001** fix: "Return None" drops the exception, so it is never applied in bulk. It has no Fix All in the editor, and `dotnet format --diagnostics TFP001` never applies it (a run that starts from an `Option` throw changes nothing). `dotnet format` applies one kind, Left or Fin, per run.
- **TFP001** fix: offered when another `using static` also has a `Left`; it writes `Prelude.Left<…>(…)` there.
- **TFP002** fix: the block it creates follows `.editorconfig` (`indent_style`, `indent_size`, `end_of_line`, `csharp_new_line_before_open_brace`) and otherwise the file's own indentation and line endings, so the result passes IDE0055 and `dotnet format --verify-no-changes`. In a file with no usings, the new `using` follows `csharp_using_directive_placement`.
- **TFP002** fix: uses a `var logger = …` local with nullable analysis on, and any logger the compiler knows isn't null where the lambda is written. A logger named with a keyword (`@event`) stays escaped in the call.
- **TFP003** fix: not offered in a member that only releases a thread-bound lock (`Monitor.Exit`, `ReleaseMutex`, `ExitWriteLock` and the like), or that uses a lock method as a delegate.
- **TFP003** fix: not offered beside a ref conditional (`c ? ref a : ref b`), which the compiler only rejects when it builds.
- **TFT001** fix: not offered when the new name isn't a valid identifier (`_404_X`, `_`). A verbatim `@` is dropped before converting.
- **TFT001** fix: not offered when the new name is already taken in the type.
- **TFP003** matches calls by the symbol they bind to. It also reports `?.Result`, `?.Wait()`, `?.GetAwaiter().GetResult()`, `Result` in a property pattern, a `Task` subclass and a nullable result type (`Task<Option<int>?>`). It no longer reports inside `nameof`, inside an expression tree, on a `ContinueWith` callback's own task, or on a method of your own named `Wait`. The squiggle covers only the blocking part.
- **TFP002** reports a `Left` returned through `?:`, `switch`, parentheses or a cast, a lambda passed in parentheses or behind a cast, and v5's `new Either<L, R>.Left(…)`. A namespace like `LanguageExtras` no longer counts as LanguageExt, nor `Microsoft.Extensions.LoggingX` as logging. The fix isn't offered when the `Left` is only one branch of the returned value.
- **TFP001** reports nullable LanguageExt return types (`Option<int>?`, `Task<Option<int>?>`), the same on v4 and v5.
- **TFP003** reports `Wait` and `GetResult` only when they're called, not as a method group. `GetResult` on a task's awaiter is reported wherever the awaiter comes from, including inside a custom awaiter, where the docs show the pragma to use.
- **TFP001** fix: offered for a non-`async` member returning `Task<Option<int>?>`.
- **TFP001** message names the kind of function that decides (method, lambda, local function, property, operator) instead of "member". **TFT001** title and message say "should not contain underscores": the rule checks underscores, not casing.
- **TFT001** recognizes generic test attributes (`[TestCase<T>]`) and attributes derived from the listed ones (`[SkippableFact]`). Its message names the method without a verbatim `@`. Fix All can still give two methods the same name (`Adds_item` and `Adds_Item` both become `AddsItem`); the build then reports CS0111 and one of them needs renaming by hand.
- **TFT001**: test method names without underscores, for xUnit, NUnit and MSTest. Off by default.
- Support for LanguageExt v4 (4.4.x) and v5 (5.0 beta) from one package.

### Changed since the internal version
These rules ran inside the Twelvefold Ventures codebase before this package. For anyone moving from that version:
- **TFP001** now covers `Fin`, `Validation`, `Try`, `Eff`, the remaining v4 async types and the v5 types. A `throw` inside a lambda that returns a plain value is no longer flagged.
- **TFP003** now only flags tasks whose result is a LanguageExt type. A plain `Task<int>` is out of scope; use VSTHRD002 for that.
- **TFT001** is off by default and in the `Naming` category.
- The code fixes produce LanguageExt code only. The internal version produced Twelvefold-specific helpers.
