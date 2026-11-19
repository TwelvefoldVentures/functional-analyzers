using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MatchWithoutLoggingAnalyzer : DiagnosticAnalyzer
{
    private const string LoggingNamespace = "Microsoft.Extensions.Logging";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DiagnosticDescriptors.MatchWithoutLogging);

    public override void Initialize(AnalysisContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterSyntaxNodeAction(AnalyzeMatchInvocation, SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeMatchInvocation(SyntaxNodeAnalysisContext context)
    {
        // The name as written first: every call in the compilation comes through here, and only a few are
        // called Match. A method's name can't be aliased, so the name written is the name bound.
        if (context.Node is not InvocationExpressionSyntax invocation || !IsMatchName(CalledName(invocation)))
        {
            return;
        }

        var symbol = context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol as IMethodSymbol;
        if (symbol is null || !IsMatchName(symbol.Name))
        {
            return;
        }

        foreach (var argument in invocation.ArgumentList.Arguments)
        {
            // A lambda, or an anonymous method ("delegate (Error e) { return Left(e); }"). Left: (e => …) and
            // Left: (Func<…>)(e => …) pass one too.
            if (WithoutParenthesesOrCasts(argument.Expression) is not AnonymousFunctionExpressionSyntax function)
            {
                continue;
            }

            if (TryGetLeftWithoutLogging(function, argument, context, out var offendingExpression))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DiagnosticDescriptors.MatchWithoutLogging,
                    offendingExpression?.GetLocation() ?? function.GetLocation()));
            }
        }
    }

    private static bool TryGetLeftWithoutLogging(
        AnonymousFunctionExpressionSyntax function,
        ArgumentSyntax argument,
        SyntaxNodeAnalysisContext context,
        out ExpressionSyntax? offendingExpression)
    {
        offendingExpression = null;

        if (!GetReturnExpressions(function).Any())
        {
            return false;
        }

        var semanticModel = context.SemanticModel;
        var cancellationToken = context.CancellationToken;

        if (semanticModel.GetSymbolInfo(function, cancellationToken).Symbol is IMethodSymbol { ReturnsVoid: true })
        {
            // Match has overloads that take Action handlers. A handler bound to one returns nothing, whatever its
            // expression body evaluates to: "e => _state = Left(e)" stores the Left, it doesn't hand it on.
            return false;
        }

        var leftExpressions = LeftReturns(function, semanticModel, cancellationToken);

        if (leftExpressions.Count == 0)
        {
            return false;
        }

        if (HasLogging(function, semanticModel, cancellationToken) || IsAcknowledged(function, argument))
        {
            return false;
        }

        offendingExpression = leftExpressions[0];
        return true;
    }

    /// <summary>
    /// Every LanguageExt Left the function can return, in source order: the whole returned value or a part of it
    /// (see <see cref="ReturnedValues"/>). The code fix logs before each of them.
    /// </summary>
    internal static IReadOnlyList<ExpressionSyntax> LeftReturns(
        AnonymousFunctionExpressionSyntax function,
        SemanticModel semanticModel,
        CancellationToken cancellationToken) =>
        GetReturnExpressions(function)
            .SelectMany(ReturnedValues)
            .Where(expression => IsLeftExpression(expression, semanticModel, cancellationToken))
            .ToList();

    /// <summary>
    /// What the function returns: its expression body, or the operand of every <c>return</c> in its block, also
    /// one inside an <c>if</c>, a <c>switch</c>, a loop or a <c>try</c>. A <c>return</c> inside a nested lambda or
    /// local function returns from that function and isn't counted.
    /// </summary>
    private static IEnumerable<ExpressionSyntax> GetReturnExpressions(AnonymousFunctionExpressionSyntax function) =>
        function.Body switch
        {
            ExpressionSyntax expression => new[] { expression },
            BlockSyntax block => OwnNodes(block)
                .OfType<ReturnStatementSyntax>()
                .Select(statement => statement.Expression)
                .OfType<ExpressionSyntax>(),
            _ => Enumerable.Empty<ExpressionSyntax>(),
        };

    /// <summary>The nodes of a function body, without the bodies of the lambdas and local functions in it.</summary>
    private static IEnumerable<SyntaxNode> OwnNodes(SyntaxNode body) =>
        body.DescendantNodes(node => node == body || node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax));

    /// <summary>
    /// The values an expression can return, looking through parentheses, casts, the null-forgiving <c>!</c>, the
    /// branches of <c>?:</c> and <c>switch</c> expressions, both sides of <c>??</c> and the right-hand side of
    /// <c>=</c> and <c>??=</c>: in <c>c ? Left(e) : Right(0)</c>, both calls.
    /// </summary>
    private static IEnumerable<ExpressionSyntax> ReturnedValues(ExpressionSyntax expression) =>
        expression switch
        {
            ParenthesizedExpressionSyntax parenthesized => ReturnedValues(parenthesized.Expression),
            CastExpressionSyntax cast => ReturnedValues(cast.Expression),
            PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression) =>
                ReturnedValues(postfix.Operand),
            BinaryExpressionSyntax coalesce when coalesce.IsKind(SyntaxKind.CoalesceExpression) =>
                ReturnedValues(coalesce.Left).Concat(ReturnedValues(coalesce.Right)),
            // "e => _last = Left(e)", "e => _cached ??= Left(e)": the value of an assignment is what was assigned.
            AssignmentExpressionSyntax assignment
                when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) || assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression) =>
                ReturnedValues(assignment.Right),
            ConditionalExpressionSyntax conditional => ReturnedValues(conditional.WhenTrue).Concat(ReturnedValues(conditional.WhenFalse)),
            SwitchExpressionSyntax switchExpression => switchExpression.Arms.SelectMany(arm => ReturnedValues(arm.Expression)),
            _ => new[] { expression },
        };

    /// <summary>
    /// A LanguageExt Left: a call to a method named Left declared in LanguageExt or a namespace below it
    /// (<c>Prelude.Left</c>, v4's <c>Either&lt;L, R&gt;.Left</c>, v5's <c>Either.Left</c>), or v5's
    /// <c>new Either&lt;L, R&gt;.Left(…)</c>, a nested type.
    /// </summary>
    private static bool IsLeftExpression(ExpressionSyntax expression, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        expression switch
        {
            InvocationExpressionSyntax invocation =>
                semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol { Name: "Left" } method
                && FunctionalTypeInspector.IsInLanguageExtNamespaceOrBelow(method),
            ObjectCreationExpressionSyntax creation =>
                semanticModel.GetTypeInfo(creation, cancellationToken).Type is INamedTypeSymbol { Name: "Left" } type
                && FunctionalTypeInspector.IsInLanguageExtNamespaceOrBelow(type),
            _ => false,
        };

    /// <summary>
    /// True when the function calls a logging method where it runs as part of the handler: in the handler itself,
    /// in a lambda the handler passes to a call (a nested Match handler, a callback) or invokes on the spot, or in
    /// a lambda it stores in a local, or a local function, that it then calls or passes to a call. A lambda or local
    /// function that is never called, or a returned lambda, may never run, so a log call in it doesn't count.
    /// </summary>
    private static bool HasLogging(AnonymousFunctionExpressionSyntax function, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        function.Body
            .DescendantNodesAndSelf()
            .OfType<InvocationExpressionSyntax>()
            .Where(invocation => RunsWithHandler(invocation, function, semanticModel, new HashSet<SyntaxNode>(), cancellationToken))
            .Select(invocation => semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol as IMethodSymbol)
            .Any(methodSymbol => methodSymbol is not null && IsLoggingMethod(methodSymbol));

    /// <param name="visited">The stored lambdas already followed, so a lambda that calls itself (code that doesn't
    /// compile, but is analyzed while it is written) ends the walk.</param>
    private static bool RunsWithHandler(
        SyntaxNode node,
        AnonymousFunctionExpressionSyntax function,
        SemanticModel semanticModel,
        HashSet<SyntaxNode> visited,
        CancellationToken cancellationToken) =>
        node.Ancestors()
            .TakeWhile(ancestor => ancestor != function)
            .All(ancestor => ancestor switch
            {
                AnonymousFunctionExpressionSyntax lambda => IsPassedToACall(lambda)
                    || IsInvokedOnTheSpot(lambda)
                    || (StoredIn(lambda, semanticModel, cancellationToken) is { } local
                        && IsUsedWhereItRuns(lambda, local, function, semanticModel, visited, cancellationToken)),
                LocalFunctionStatementSyntax localFunction =>
                    semanticModel.GetDeclaredSymbol(localFunction, cancellationToken) is { } method
                    && IsUsedWhereItRuns(localFunction, method, function, semanticModel, visited, cancellationToken),
                _ => true,
            });

    /// <summary>True when the lambda is an argument, through parentheses and casts.</summary>
    private static bool IsPassedToACall(AnonymousFunctionExpressionSyntax lambda) =>
        OutermostWrapper(lambda).Parent is ArgumentSyntax;

    /// <summary><c>((Action)(() => …))()</c> or <c>((Action)(() => …)).Invoke()</c>: called where it is written.</summary>
    private static bool IsInvokedOnTheSpot(AnonymousFunctionExpressionSyntax lambda)
    {
        var outer = OutermostWrapper(lambda);
        return outer.Parent switch
        {
            InvocationExpressionSyntax invocation => invocation.Expression == outer,
            MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Invoke" } invoke =>
                invoke.Expression == outer && invoke.Parent is InvocationExpressionSyntax call && call.Expression == invoke,
            _ => false,
        };
    }

    /// <summary>
    /// The local a lambda initializes (<c>Action log = () => …;</c>), or null. Only the local's own initializer is
    /// followed, not a later assignment or a copy.
    /// </summary>
    private static ILocalSymbol? StoredIn(AnonymousFunctionExpressionSyntax lambda, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        OutermostWrapper(lambda).Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator }
            ? semanticModel.GetDeclaredSymbol(declarator, cancellationToken) as ILocalSymbol
            : null;

    /// <summary>
    /// True when the handler calls <paramref name="target"/> (a local holding the lambda, or a local function)
    /// or passes it to a call, where that use itself runs with the handler: not inside another stored lambda or
    /// local function that is never called.
    /// </summary>
    /// <param name="function">The handler.</param>
    /// <param name="visited">The lambdas and local functions on the current path. One that is reached again through
    /// its own uses (it calls itself; for a lambda, code that doesn't compile but is analyzed while typed) ends that
    /// path; one reached again on another path is checked again.</param>
    private static bool IsUsedWhereItRuns(
        SyntaxNode declaration,
        ISymbol target,
        AnonymousFunctionExpressionSyntax function,
        SemanticModel semanticModel,
        HashSet<SyntaxNode> visited,
        CancellationToken cancellationToken)
    {
        if (!visited.Add(declaration))
        {
            return false;
        }

        try
        {
            return function.Body.DescendantNodes()
                .OfType<IdentifierNameSyntax>()
                .Where(name => name.Identifier.ValueText == target.Name)
                .Select(name => UseThatRuns(name, semanticModel, cancellationToken))
                .Any(use => use is not null
                    && SymbolEqualityComparer.Default.Equals(semanticModel.GetSymbolInfo(use.Value.Name, cancellationToken).Symbol, target)
                    && RunsWithHandler(use.Value.Node, function, semanticModel, visited, cancellationToken));
        }
        finally
        {
            visited.Remove(declaration);
        }
    }

    /// <summary>
    /// For a use of a delegate local or a local function that runs it, the node whose position says whether it runs
    /// with the handler: the call for <c>log()</c>, <c>log.Invoke()</c> and <c>log?.Invoke()</c>, the argument for
    /// <c>Retry(log)</c>, also through parentheses, casts and <c>!</c> (<c>(log).Invoke()</c>,
    /// <c>((Action)log)()</c>, <c>log!()</c>). Null for any other use:
    /// a copy, a comparison, or <c>nameof(log)</c>, which only names it.
    /// </summary>
    private static (IdentifierNameSyntax Name, SyntaxNode Node)? UseThatRuns(
        IdentifierNameSyntax name,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        var used = OutermostWrapper(name);
        SyntaxNode? node = used.Parent switch
        {
            InvocationExpressionSyntax invocation when invocation.Expression == used => invocation,
            MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Invoke" } access
                when access.Expression == used && access.Parent is InvocationExpressionSyntax call && call.Expression == access => call,
            ConditionalAccessExpressionSyntax { WhenNotNull: InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax { Name.Identifier.ValueText: "Invoke" } } } conditional
                when conditional.Expression == used => conditional,
            ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax call } argument
                when !IsNameof(call, semanticModel, cancellationToken) => argument,
            ArgumentSyntax { Parent.Parent: not InvocationExpressionSyntax } argument => argument,
            _ => null,
        };
        return node is null ? null : (name, node);
    }

    /// <summary><c>nameof(…)</c>: the operator, not a method of that name (which would bind to a symbol).</summary>
    private static bool IsNameof(InvocationExpressionSyntax invocation, SemanticModel semanticModel, CancellationToken cancellationToken) =>
        invocation.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" }
        && semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is null;

    /// <summary>The outermost expression that is still the same value: through parentheses, casts and <c>!</c>.</summary>
    private static SyntaxNode OutermostWrapper(SyntaxNode node)
    {
        while (node.Parent is ParenthesizedExpressionSyntax or CastExpressionSyntax
            || node.Parent is PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression })
        {
            node = node.Parent;
        }

        return node;
    }

    /// <summary>
    /// True when a <c>// TFP002</c> comment belongs to the argument: inside the function, or on the lines above the
    /// argument (also above a <c>Left:</c> name). A comment at the end of a line, behind a comma or the opening
    /// parenthesis, belongs to neither neighbor. Counting it for the argument after it would silence a handler
    /// the comment's author wasn't looking at, and a way to suppress can be added later but not taken away.
    /// <para>
    /// For the same reason a comment counts for the innermost handler it sits in. One inside the handler of a
    /// nested Match, or above that handler's argument, was written about that handler and says nothing about the
    /// one around it.
    /// </para>
    /// <para>
    /// "///" counts like "//": it is a plain comment where the parser doesn't read doc comments and
    /// documentation trivia where it does (GenerateDocumentationFile), and the same source has to give the same
    /// answer in both.
    /// </para>
    /// </summary>
    private static bool IsAcknowledged(AnonymousFunctionExpressionSyntax function, ArgumentSyntax argument) =>
        argument.GetLeadingTrivia()
            .Concat(function.DescendantTrivia().Where(trivia => !BelongsToNestedHandler(trivia, function)))
            .Any(trivia => (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
                && StartsWithRuleId(trivia.ToString()));

    /// <summary>
    /// True when the comment's text, after its slashes and white space, starts with the word "TFP002":
    /// "// TFP002", "//TFP002: logged upstream", "/// TFP002 - …". A comment that only mentions the rule further
    /// on ("// See TFP002.md", "// not TFP002-safe") or names another one ("// TFP0021") doesn't count.
    /// </summary>
    private static bool StartsWithRuleId(string comment)
    {
        const string ruleId = RuleIdentifiers.MatchWithoutLogging;
        var text = comment.TrimStart('/', ' ', '\t');
        return text.StartsWith(ruleId, StringComparison.Ordinal)
            && (text.Length == ruleId.Length || !(char.IsLetterOrDigit(text[ruleId.Length]) || text[ruleId.Length] == '_'));
    }

    /// <summary>
    /// True when the trivia sits in an argument of a Match call inside <paramref name="function"/> that passes a
    /// handler: inside that handler, or in front of its argument.
    /// </summary>
    private static bool BelongsToNestedHandler(SyntaxTrivia trivia, AnonymousFunctionExpressionSyntax function) =>
        trivia.Token.Parent is { } node
        && node.AncestorsAndSelf()
            .TakeWhile(ancestor => ancestor != function)
            .OfType<ArgumentSyntax>()
            .Any(IsHandlerArgument);

    private static bool IsHandlerArgument(ArgumentSyntax argument) =>
        WithoutParenthesesOrCasts(argument.Expression) is AnonymousFunctionExpressionSyntax
        && argument.Parent?.Parent is InvocationExpressionSyntax invocation
        && IsMatchName(CalledName(invocation));

    /// <summary>The name a call is written with: <c>Match</c> in <c>x.Match(…)</c>, <c>x?.Match(…)</c>, <c>Match(…)</c>.</summary>
    private static string? CalledName(InvocationExpressionSyntax invocation) =>
        WithoutParenthesesOrCasts(invocation.Expression) switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.ValueText,
            MemberBindingExpressionSyntax memberBinding => memberBinding.Name.Identifier.ValueText,
            SimpleNameSyntax name => name.Identifier.ValueText,
            _ => null,
        };

    private static ExpressionSyntax WithoutParenthesesOrCasts(ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    expression = parenthesized.Expression;
                    continue;
                case CastExpressionSyntax cast:
                    expression = cast.Expression;
                    continue;
                default:
                    return expression;
            }
        }
    }

    /// <summary>
    /// The calls whose handlers are checked: <c>Match</c>, and LanguageExt v4's other spellings of it,
    /// <c>MatchUnsafe</c> and Prelude's <c>match</c> and <c>matchUnsafe</c>. (<c>MatchAsync</c> isn't: its
    /// handlers can be async lambdas, which return a task of the Left.)
    /// </summary>
    private static bool IsMatchName(string? name) =>
        name is "Match" or "MatchUnsafe" or "match" or "matchUnsafe";

    /// <summary>
    /// A <c>Log…</c> method of Microsoft.Extensions.Logging, or a method the logging source generator implements:
    /// one marked <c>[LoggerMessage]</c>, whatever it is called and wherever it is declared.
    /// </summary>
    internal static bool IsLoggingMethod(IMethodSymbol methodSymbol)
    {
        // "logger.OrderFailed(e)" binds to the reduced form of an extension method; the attribute is on the declaration.
        var declared = methodSymbol.ReducedFrom ?? methodSymbol;
        if ((declared.PartialDefinitionPart ?? declared).GetAttributes().Any(IsLoggerMessageAttribute))
        {
            return true;
        }

        if (!methodSymbol.Name.StartsWith("Log", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var containingType = methodSymbol.ContainingType;
        if (containingType is null)
        {
            return false;
        }

        return FunctionalTypeInspector.IsNamespaceOrBelow(containingType.ContainingNamespace?.ToDisplayString(), LoggingNamespace);
    }

    private static bool IsLoggerMessageAttribute(AttributeData attribute) =>
        attribute.AttributeClass is { Name: "LoggerMessageAttribute" } attributeClass
        && attributeClass.ContainingNamespace?.ToDisplayString() == LoggingNamespace;
}
