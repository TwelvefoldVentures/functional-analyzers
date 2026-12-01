# Twelvefold Functional Analyzers

Roslyn analyzers and code fixes for C# written with [LanguageExt](https://github.com/louthy/language-ext). They catch a method that promises `Either` but throws, a `Left` passed along with no record of it, and a task of `Fin` blocked on with `.Result`. One package works with **LanguageExt v4 and v5**.

## Rules

| Rule | What it flags | Default | Code fix |
|---|---|---|---|
| [TFP001](https://github.com/TwelvefoldVentures/functional-analyzers/blob/main/docs/rules/TFP001.md) | `throw` inside a method, lambda or other function that returns a LanguageExt type | Warning | Yes |
| [TFP002](https://github.com/TwelvefoldVentures/functional-analyzers/blob/main/docs/rules/TFP002.md) | A `Match` lambda that returns `Left` without logging | Warning | Yes, with a logger in scope |
| [TFP003](https://github.com/TwelvefoldVentures/functional-analyzers/blob/main/docs/rules/TFP003.md) | `.Result`, `.Wait()` or `.GetAwaiter().GetResult()` (with or without `ConfigureAwait`) on a task of a LanguageExt type | Warning | Yes, in `async` members |
| [TFT001](https://github.com/TwelvefoldVentures/functional-analyzers/blob/main/docs/rules/TFT001.md) | Underscores in test method names | **Off** | Yes |

## Example

```csharp
// TFP001: the signature promises Left for failures, but this throws.
public Either<Error, User> FindUser(int id) =>
    id > 0 ? _users.Get(id) : throw new ArgumentOutOfRangeException(nameof(id));

// After the code fix:
public Either<Error, User> FindUser(int id) =>
    id > 0 ? _users.Get(id) : Left<Error, User>(Error.New(new ArgumentOutOfRangeException(nameof(id))));
```

## Requirements

The .NET 9 SDK or later, or Visual Studio 2022 17.12 or later (Roslyn 4.12). An older compiler, such as the .NET 8 SDK's, reports warning CS9057 and skips the rules. Your projects can target any framework. Generated code, including Razor `@code` blocks, isn't analyzed.

The package is a development dependency, so it adds nothing to your build output. `dotnet add package` marks the reference private (`PrivateAssets="all"`), with or without central package management, and so does a `GlobalPackageReference`. If you write the reference by hand, for example in a `Directory.Build.props`, add that attribute yourself:

```xml
<PackageReference Include="Twelvefold.FunctionalAnalyzers" Version="1.0.0-rc.1" PrivateAssets="all" />
```

Without it, your packed library lists the analyzer as a dependency, and it runs on the code of every project that references yours.

## Configuring

```ini
[*.cs]
dotnet_diagnostic.TFP001.severity = error      # fail the build
dotnet_diagnostic.TFT001.severity = warning    # turn on the optional naming rule
```

Full documentation, before/after examples for every rule and the LanguageExt v4/v5 coverage table: https://github.com/TwelvefoldVentures/functional-analyzers
