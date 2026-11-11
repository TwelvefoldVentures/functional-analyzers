namespace Xunit;

// Stand-in for xUnit's attribute so the smoke project needs no test framework.
[System.AttributeUsage(System.AttributeTargets.Method)]
public sealed class FactAttribute : System.Attribute { }
