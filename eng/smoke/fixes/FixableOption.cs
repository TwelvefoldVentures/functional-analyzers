using System;
using LanguageExt;

namespace Smoke;

// TFP001 on an Option: stays. "Return None" drops the exception, so its fix has no Fix All and dotnet format skips it.
// eng/smoke.sh adds this file only after the first dotnet format run, so it holds the only TFP001 in the second run.
// dotnet format starts TFP001's Fix All from whichever throw it picks, not the first in source order: next to the
// Either throw in Fixable.cs, a run that picked this one would fix neither, and the smoke test would fail at random.
public sealed class FixableOption
{
    public Option<int> ThrowsOption() => throw new InvalidOperationException();
}
