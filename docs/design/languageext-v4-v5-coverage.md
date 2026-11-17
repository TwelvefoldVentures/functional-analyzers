# LanguageExt v4 and v5: what each rule covers

**Status:** accepted and implemented in 1.0. This is the decision record from 2026-11-11, kept as written: "today" in it means the internal version of the rules before this package, and details such as message texts have changed since. The rule pages in `docs/rules` describe what 1.0 does.
**Measured against:** LanguageExt.Core **4.4.9** and **5.0.0-beta-78**, by reading the public types in each assembly with `MetadataLoadContext`. No package code was executed.

## The types that matter

| Type | v4.4.9 | v5 beta-78 | Notes |
|---|---|---|---|
| `Either<L,R>` | ✅ | ✅ | |
| `Option<A>` | ✅ | ✅ | |
| `Fin<A>` | ✅ | ✅ | Error channel is `LanguageExt.Common.Error` |
| `Validation<F,A>` | ✅ | ✅ | |
| `Error` (`LanguageExt.Common`) | ✅ | ✅ | The common error type for code fixes |
| `Try<A>` | ✅ (delegate) | ✅ (type) | |
| `Eff<A>`, `Eff<RT,A>` | ✅ | ✅ | |
| `Aff<A>`, `Aff<RT,A>` | ✅ | ❌ removed | v5 folds async into `Eff`/`IO` |
| `TryAsync<A>`, `TryOption<A>`, `TryOptionAsync<A>` | ✅ (delegates) | ❌ removed | |
| `EitherAsync<L,R>`, `OptionAsync<A>` | ✅ | ❌ removed | |
| `IO<A>` | ❌ | ✅ | |
| `EitherT`, `OptionT`, `FinT`, `TryT`, `ValidationT` | ❌ | ✅ | Monad transformers |

All of these live in the `LanguageExt` namespace in both versions, and the analyzer matches by metadata name. **One analyzer DLL can cover both versions with no reference to LanguageExt.** Types that don't exist in a user's version simply never match.

## TFP001: no `throw` in members that return a functional type

**Today:** `Either`, `Option`, `TryAsync`, `EitherAsync`, `OptionAsync`, plus `Task`/`ValueTask` wrappers. That misses `Fin`, `Validation`, `Try`, `Eff`/`Aff` in v4, and everything new in v5.

**Proposed:** flag a `throw` whose nearest containing member or lambda returns any of these (or a `Task`/`ValueTask` of one):
- **Both versions:** `Either`, `Option`, `Fin`, `Validation`, `Try`, `Eff`.
- **v4 only:** `Aff`, `TryAsync`, `TryOption`, `TryOptionAsync`, `EitherAsync`, `OptionAsync`.
- **v5 only:** `IO`, `EitherT`, `OptionT`, `FinT`, `TryT`, `ValidationT`.

A `throw` inside a lambda passed to `Try(() => …)` or `Eff(() => …)` stays **allowed**. That lambda returns `A`, not the functional type, and the monad captures the exception, which is the idiomatic use. The rule targets the bug where a method that promises a functional result throws *before* building it.

**Code fix (rewritten; today it emits TFV-only types):**
- Error side is `Error` (`Either<Error,R>`, `Fin<A>`): replace with a failure built from `Error.New(...)` (exact construction per version, pinned by tests on both).
- `Option<A>`: replace with `None`. The fix title says the exception is dropped.
- Error side is any other type: **no code fix**. The diagnostic still reports. A fix that guesses how to build someone's custom error type would be wrong more often than right.

## TFP002: log before returning `Left` from `Match`

**Today:** inside a `Match` call, a lambda that returns `LanguageExt` `Left(...)` must call a `Log*` method from `Microsoft.Extensions.Logging`, or carry a `// TFP002` comment as an explicit acknowledgment. `Prelude.Left` exists in both versions, so detection already works on v5. Tests will confirm it.

**Proposed for 1.0:** keep it scoped to `Left`. Extending it to `Fin` failures and `Validation.Fail` is a reasonable 1.1 item, but it changes what the rule means, so it should be its own decision.

**Code fix (rewritten; today it emits TFV-only `FunctionalGuardrails.LogLeft`):**
- An `ILogger`/`ILogger<T>` field, property or parameter is in scope: insert `logger.LogWarning("… {Error}", left);` before the return.
- No logger in scope: **no code fix**. Inserting the `// TFP002` acknowledgment comment would just silence the rule, which isn't a fix.

## TFP003: no blocking on LanguageExt async work

**Today it is too broad.** The rule flags `.Result` and `.Wait()` on **every** `Task`/`ValueTask`, including plain `Task<int>`. It also flags any `LanguageExt` type with a `Result` property, which includes internal plumbing types such as `TrampolineCompleteF`. For a public package that's a false-positive generator, and other analyzers already cover general sync-over-async (`VSTHRD002` from Microsoft.VisualStudio.Threading.Analyzers).

**Proposed:** flag `.Result`, `.Wait()` and `.GetAwaiter().GetResult()` only when the task's result is a LanguageExt type, for example `Task<Either<L,R>>` or `ValueTask<Fin<A>>`. That covers v4's async types too: `TryAsync` invoked returns `Task<Result<A>>`, and `EitherAsync.ToEither()` returns `Task<Either<…>>`. v5 needs nothing extra: `IO.Run()` is the designed synchronous runner, not a blocking mistake.

**⚠️ Effect on TFV:** TFV treats TFP003 as an error and today gets general `Task.Result` coverage from it by accident. To keep that, add `Microsoft.VisualStudio.Threading.Analyzers` (VSTHRD002) to TFV in Phase 5.

**Code fix:** unchanged: rewrite to `await`.

## TFT001: test method naming (unchanged from the plan)

Off by default, category `Naming`. Add NUnit (`[Test]`, `[TestCase]`) and MSTest (`[TestMethod]`, `[DataTestMethod]`) next to xUnit, and add the tests it has never had.

## Testing both versions

The test project gets two legs, selected by an MSBuild property (`-p:LanguageExtVersion=4` / `5`) that swaps the `LanguageExt.Core` reference. Each test is shared, or marked v4-only / v5-only with a reason. CI runs both legs on .NET 10 and .NET 11.
