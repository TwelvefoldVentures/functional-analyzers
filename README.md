# Twelvefold Functional Analyzers

Roslyn analyzers and code fixes for C# written with [LanguageExt](https://github.com/louthy/language-ext). They catch the places where functional code quietly stops being functional: a method that promises `Either` but throws, a `Left` passed along with no record of it, a task of `Fin` blocked on with `.Result`.

The rules came out of [Twelvefold Ventures](https://twelvefoldventures.com)' own codebase, where they run on every build. One package works with **LanguageExt v4 and v5**.

> **Status:** release candidate. `1.0.0-rc.1` is the first build on nuget.org, so the install command below carries `--prerelease` until 1.0.0 ships.

## Install

```bash
dotnet add package Twelvefold.FunctionalAnalyzers --prerelease
```

The package is a development dependency: it runs at build time and in the IDE, and it adds nothing to your app's output. It stays out of your own package's dependencies as long as the reference is private.

`dotnet add package` marks the reference private (`PrivateAssets="all"`), with or without central package management, and so does a `GlobalPackageReference`. If you write the reference by hand, for example in a `Directory.Build.props`, add that attribute yourself:

```xml
<PackageReference Include="Twelvefold.FunctionalAnalyzers" Version="1.0.0-rc.1" PrivateAssets="all" />
```

Without it, your packed library lists the analyzer as a dependency, and it runs on the code of every project that references yours.

**Requirements:** the .NET 9 SDK or later, or Visual Studio 2022 17.12 or later. The analyzers are built against Roslyn 4.12. An older compiler, such as the .NET 8 SDK's (Roslyn 4.11), reports warning CS9057 and skips the rules; with `TreatWarningsAsErrors` that warning fails the build. Your projects can target any framework.

**Generated code isn't analyzed.** That includes Razor `@code` blocks, which compile into generated files, and source-generator output. The rules see the code you write in `.cs` files.

## The rules

| Rule | What it flags | Default | Code fix |
|---|---|---|---|
| [TFP001](docs/rules/TFP001.md) | `throw` inside a method, lambda or other function that returns a LanguageExt type | Warning | Yes |
| [TFP002](docs/rules/TFP002.md) | A `Match` lambda that returns `Left` without logging | Warning | Yes, with a logger in scope |
| [TFP003](docs/rules/TFP003.md) | `.Result`, `.Wait()` or `.GetAwaiter().GetResult()` (with or without `ConfigureAwait`) on a task of a LanguageExt type | Warning | Yes, in `async` members |
| [TFT001](docs/rules/TFT001.md) | Underscores in test method names | **Off** | Yes |

### TFP001: return the failure instead of throwing

A method that returns `Either<Error, User>` tells callers that failures come back as `Left`. A `throw` skips that channel, and every `Match` the caller wrote.

```csharp
// Before: TFP001
public Either<Error, User> FindUser(int id) =>
    id > 0 ? _users.Get(id) : throw new ArgumentOutOfRangeException(nameof(id));

// After the code fix
public Either<Error, User> FindUser(int id) =>
    id > 0 ? _users.Get(id) : Left<Error, User>(Error.New(new ArgumentOutOfRangeException(nameof(id))));
```

A `throw` inside a lambda you pass to `Try(…)` (v4), `Try.lift(…)` or `liftEff(…)` (v5) is fine. That lambda returns a plain value and the monad catches the exception, so it isn't flagged.

### TFP002: log the Left you hand on

```csharp
// Before: TFP002
cart.Match(
    Left: error => Left<Error, Order>(error),
    Right: c => Right<Error, Order>(_orders.Create(c)));

// After the code fix (it uses the ILogger it finds in scope)
cart.Match(
    Left: error =>
    {
        _logger.LogWarning("Returning Left: {Left}", error);
        return Left<Error, Order>(error);
    },
    Right: c => Right<Error, Order>(_orders.Create(c)));
```

If the failure is logged somewhere else, say so with a `// TFP002: …` comment in the lambda, or on its own line directly in front of the argument (the argument has to start the next line).

### TFP003: await, don't block

```csharp
// Before: TFP003
public async Task<Either<Error, int>> RunAsync(Task<Either<Error, int>> input)
{
    return input.Result;
}

// After the code fix
public async Task<Either<Error, int>> RunAsync(Task<Either<Error, int>> input)
{
    return await input;
}
```

Only tasks of LanguageExt types are flagged, including a task of an array or collection of them, such as `Task.WhenAll(first, second).Result`. For blocking on plain tasks, use [VSTHRD002](https://microsoft.github.io/vs-threading/analyzers/VSTHRD002.html).

### TFT001: test names without underscores (optional)

Off by default. It's a house style, not a correctness rule. Turn it on in `.editorconfig`:

```ini
[*Tests.cs]
dotnet_diagnostic.TFT001.severity = warning
```

## LanguageExt v4 and v5

The analyzers recognize LanguageExt types by name and don't reference LanguageExt themselves, so the same package works on both versions. A type your version doesn't have just never matches.

| Rule | v4 (4.4.x) | v5 (5.0 beta) |
|---|---|---|
| TFP001 | `Either`, `Option`, `Fin`, `Validation`, `Try`, `Eff`, `Aff`, `TryAsync`, `TryOption`, `TryOptionAsync`, `EitherAsync`, `OptionAsync` | `Either`, `Option`, `Fin`, `Validation`, `Try`, `Eff`, `IO`, `EitherT`, `OptionT`, `FinT`, `TryT`, `ValidationT` |
| TFP001 code fix | `Either`, `Fin`, `Option` | `Either`, `Fin`, `Option` |
| TFP002 | `Left(…)` from LanguageExt | `Left(…)` from LanguageExt |
| TFP003 | `Task`/`ValueTask` of any LanguageExt type, or of an array, tuple or generic type built from one | `Task`/`ValueTask` of any LanguageExt type, or of an array, tuple or generic type built from one |

Every test runs against LanguageExt.Core 4.4.9 and 5.0.0-beta-78, on .NET 10 and .NET 11.

## Configuring the rules

Change a rule's severity in `.editorconfig`:

```ini
[*.cs]
dotnet_diagnostic.TFP001.severity = error    # fail the build
dotnet_diagnostic.TFP002.severity = suggestion
dotnet_diagnostic.TFP003.severity = none     # off
```

Suppress a single case with `#pragma warning disable TFP001` and `#pragma warning restore TFP001`. Each rule's page lists the cases where that's reasonable.

## Q&A

**Q: Does the package need LanguageExt to install?**
A: No. Without LanguageExt there is nothing for TFP001–003 to match, so they stay silent.

**Q: Why doesn't TFP001 offer a fix for my `Either<MyError, T>`?**
A: The fix would have to guess how to build `MyError` from an exception, and it would guess wrong more often than right. The diagnostic still reports, so you write the `Left` yourself.

**Q: I ran `dotnet format` and it changed my code. Why?**
A: TFP001, TFP002 and TFP003 are warnings with code fixes, and a plain `dotnet format` applies the fixes of every warning it finds, as it does for formatting rules. It will turn a `throw` into a returned `Left`, insert a `LogWarning` call and replace a blocking call with `await`, also in the places where a rule page tells you to look first. For the same reason `dotnet format --verify-no-changes` fails while these warnings are in the code. To format without applying them, run `dotnet format --exclude-diagnostics TFP001 TFP002 TFP003`, or only `dotnet format whitespace` and `dotnet format style`. To apply one rule's fixes on purpose, run `dotnet format analyzers --diagnostics TFP003`.

**Q: `dotnet format` left some TFP001 warnings unfixed. Why?**
A: It applies one kind of TFP001 fix per run (Left or Fin), so run it again for the other. It never applies the `Option` fix, which drops the exception: apply that one in your editor, where you see what it does. A run that starts from a `throw` without a fix changes nothing for TFP001. See [TFP001](docs/rules/TFP001.md#with-dotnet-format). For TFP002 and TFP003 a run fixes everything that has a fix.

**Q: Why is there no TFP002 fix in my static helper?**
A: The fix needs an `ILogger` it can reach from the lambda, and it only offers an edit that compiles. In a static method an instance `_logger` field isn't reachable. Pass the logger in as a parameter of the static method and the fix will use it. Inside a `static` lambda or static local function, only a static logger or one declared inside it will do, because nothing from outside can be captured.

**Q: Does TFP003 replace general async analyzers?**
A: No. It only covers tasks of LanguageExt types. Keep VSTHRD002 or a similar analyzer for everything else.

## Build from source

You need the .NET 10 SDK, version 10.0.400 or later (`global.json` asks for it). Add the .NET 11 SDK to run the net11.0 tests.

```bash
dotnet test -c Release                                  # LanguageExt v4, .NET 10
dotnet test -c Release -p:LanguageExtVersion=5          # LanguageExt v5
dotnet test -c Release -p:TestTargetFramework=net11.0   # .NET 11
dotnet pack src/Twelvefold.FunctionalAnalyzers -c Release -o artifacts
version=$(dotnet msbuild src/Twelvefold.FunctionalAnalyzers -getProperty:Version)
eng/check-package.sh "artifacts/Twelvefold.FunctionalAnalyzers.$version.nupkg"
eng/smoke.sh "$version"
```

See [AGENTS.md](AGENTS.md) for the conventions this repo follows and [CHANGELOG.md](CHANGELOG.md) for what's changed.

## Security

Report vulnerabilities to `security@twelvefoldventures.com`, not in a public issue. See [SECURITY.md](SECURITY.md).

## License

Apache-2.0. See [LICENSE](LICENSE) and [NOTICE](NOTICE).
