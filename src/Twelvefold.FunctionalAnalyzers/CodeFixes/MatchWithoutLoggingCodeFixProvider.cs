using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.CodeFixes;

/// <summary>
/// Adds <c>logger.LogWarning("Returning Left: {Left}", left);</c> before the Left is returned, using an
/// <c>ILogger</c> local, parameter, field or property that is in scope and that the lambda can use (the edit
/// must compile; see <see cref="CompileCheck"/>). A logger declared nullable (<c>ILogger?</c>) isn't used:
/// LogWarning throws when it is null. With no such logger there is no fix: adding the "// TFP002"
/// acknowledgment comment would only silence the rule.
/// <para>
/// The parameter is logged only when the lambda is the failure handler (<c>Left:</c> or <c>Fail:</c>). In the
/// success handler it is the success value, which can hold data that doesn't belong in a log.
/// </para>
/// <para>
/// In a block body the edit adds one statement and touches nothing else: comments and preprocessor directives
/// before the <c>return</c> stay with it (copying them could run an inactive <c>#if</c> block twice), and new
/// lines use the document's line endings. An expression body has to become a block, which rebuilds the lambda,
/// so a lambda with a preprocessor directive inside it gets no fix (see <see cref="Directives"/>).
/// </para>
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(MatchWithoutLoggingCodeFixProvider))]
[Shared]
public sealed class MatchWithoutLoggingCodeFixProvider : CodeFixProvider
{
    private const string LoggingNamespace = "Microsoft.Extensions.Logging";

    private static readonly SyntaxAnnotation Inserted = new(nameof(MatchWithoutLoggingCodeFixProvider));

    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(RuleIdentifiers.MatchWithoutLogging);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var semanticModel = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || semanticModel is null)
        {
            return;
        }

        var leftExpression = root.FindNode(context.Span, getInnermostNodeForTie: true) as ExpressionSyntax;
        var lambda = leftExpression?.FirstAncestorOrSelf<LambdaExpressionSyntax>();
        if (leftExpression is null || lambda is null)
        {
            return;
        }

        if (!IsWholeReturnedValue(leftExpression, lambda))
        {
            return; // "c ? Left(e) : Right(0)": a log line before it would also run when Right is returned
        }

        if (lambda.Body is ExpressionSyntax && Directives.Inside(lambda))
        {
            return; // the lambda is rebuilt as a block, and an #if, #pragma, #nullable or #line in it can't be moved safely
        }

        // Try each logger in scope, nearest first, and offer the first one whose edit compiles. What a lambda can
        // capture depends on static contexts, structs, initializers, ref kinds and declaration order, so the
        // compiler decides rather than a copy of those rules.
        foreach (var logger in FindLoggers(semanticModel, lambda))
        {
            var changed = AddLogging(context.Document, root, semanticModel, lambda, leftExpression, logger);
            if (await CompileCheck.AddsErrorsAsync(context.Document, changed, context.CancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create(
                    title: $"Log with '{logger.Name}' before returning Left",
                    createChangedDocument: _ => Task.FromResult(changed),
                    equivalenceKey: nameof(MatchWithoutLoggingCodeFixProvider)),
                context.Diagnostics);
            return;
        }
    }

    private static Document AddLogging(
        Document document,
        SyntaxNode root,
        SemanticModel semanticModel,
        LambdaExpressionSyntax lambda,
        ExpressionSyntax leftExpression,
        ISymbol logger)
    {
        var parameter = IsFailureHandler(semanticModel, lambda)
            ? lambda switch
            {
                SimpleLambdaExpressionSyntax simple => simple.Parameter.Identifier,
                ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1 } parenthesized =>
                    parenthesized.ParameterList.Parameters[0].Identifier,
                _ => default(SyntaxToken?),
            }
            : null;

        // Text, not ValueText: a parameter named @event must stay escaped in the call.
        var logCall = parameter is { } name
            ? $"{logger.Name}.LogWarning(\"Returning Left: {{Left}}\", {name.Text});"
            : $"{logger.Name}.LogWarning(\"Returning Left\");";
        var newLine = NewLine(root);
        var logStatement = SyntaxFactory.ParseStatement(logCall);

        SyntaxNode newRoot;
        if (lambda.Body is ExpressionSyntax body)
        {
            // Keep a comment after "=>"; the block starts on the next line.
            var arrowTrailing = lambda.ArrowToken.TrailingTrivia;
            var lastComment = LastIndexOfComment(arrowTrailing);
            var arrowTrivia = lastComment < 0
                ? SyntaxFactory.TriviaList(SyntaxFactory.EndOfLine(newLine))
                : SyntaxFactory.TriviaList(arrowTrailing.Take(lastComment + 1)).Add(SyntaxFactory.EndOfLine(newLine));

            // The block is laid out here rather than by the formatter, so every host produces the same text:
            // braces at the indentation of the line the lambda starts on, statements one level in.
            var (indent, unit) = LineIndentation(root, lambda.SpanStart);
            var inner = indent + unit;
            var endOfLine = SyntaxFactory.EndOfLine(newLine);
            var block = SyntaxFactory.Block(
                SyntaxFactory.Token(SyntaxKind.OpenBraceToken)
                    .WithLeadingTrivia(SyntaxFactory.Whitespace(indent))
                    .WithTrailingTrivia(endOfLine),
                SyntaxFactory.List(new StatementSyntax[]
                {
                    logStatement.WithLeadingTrivia(SyntaxFactory.Whitespace(inner)).WithTrailingTrivia(endOfLine),
                    SyntaxFactory.ReturnStatement(body.WithoutTrivia())
                        .WithReturnKeyword(SyntaxFactory.Token(SyntaxKind.ReturnKeyword).WithTrailingTrivia(SyntaxFactory.Space))
                        .WithLeadingTrivia(CommentLines(body.GetLeadingTrivia(), inner, endOfLine).Add(SyntaxFactory.Whitespace(inner)))
                        .WithTrailingTrivia(endOfLine),
                }),
                SyntaxFactory.Token(SyntaxKind.CloseBraceToken)
                    .WithLeadingTrivia(SyntaxFactory.Whitespace(indent))
                    .WithTrailingTrivia(body.GetTrailingTrivia()));
            var newLambda = lambda
                .WithExpressionBody(null)
                .WithBlock(block)
                .WithArrowToken(lambda.ArrowToken.WithTrailingTrivia(arrowTrivia))
                .WithAdditionalAnnotations(Inserted);
            newRoot = root.ReplaceNode(lambda, newLambda);
        }
        else
        {
            var statement = leftExpression.FirstAncestorOrSelf<StatementSyntax>();
            if (statement is null)
            {
                return document;
            }

            // Nothing before the return is copied. Preprocessor lines in its leading trivia (an #endif closing an
            // active block, or a whole inactive block) move in front of the log call, so the call is never inside
            // an #if; comments after them stay on the return. When the return shares its line with code before it
            // ("{ Count++; return …; }"), the log call goes on that line too.
            var leading = statement.GetLeadingTrivia();
            var afterDirectives = LastIndexOfDirective(leading) + 1;
            var startsLine = string.IsNullOrWhiteSpace(LineTextBefore(root, statement.SpanStart));
            var log = startsLine
                ? logStatement
                    .WithLeadingTrivia(SyntaxFactory.TriviaList(leading.Take(afterDirectives)).AddRange(Indentation(statement)))
                    .WithTrailingTrivia(SyntaxFactory.EndOfLine(newLine))
                : logStatement.WithTrailingTrivia(SyntaxFactory.Space);
            newRoot = root.ReplaceNode(statement, new SyntaxNode[]
            {
                log.WithAdditionalAnnotations(Inserted),
                startsLine ? statement.WithLeadingTrivia(leading.Skip(afterDirectives)) : statement,
            });
        }

        if (!LoggingExtensionsInScope(semanticModel, lambda.SpanStart, logger))
        {
            newRoot = AddLoggingUsing(newRoot, newLine);
        }

        return document.WithSyntaxRoot(newRoot);
    }

    /// <summary>
    /// True when the lambda is passed as the failure handler of Match: the parameter named Left (Either) or Fail
    /// (Fin, Validation). Positional arguments are mapped through the method's parameters, since v4 and v5 order
    /// them differently.
    /// </summary>
    private static bool IsFailureHandler(SemanticModel semanticModel, LambdaExpressionSyntax lambda) =>
        WalkUpParenthesesAndCasts(lambda).Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax invocation } argument
        && semanticModel.GetOperation(invocation) is IInvocationOperation operation
        // An argument operation's syntax is the ArgumentSyntax, or for "(e => …)" the lambda inside it; a default
        // argument's syntax is the whole call, which is never inside one argument.
        && operation.Arguments.Any(candidate =>
            argument.Span.Contains(candidate.Syntax.Span) && candidate.Parameter?.Name is "Left" or "Fail");

    /// <summary>
    /// True when the Left is everything the lambda returns at that point, apart from parentheses and casts: the
    /// expression body, or a return statement's whole expression. Not when it is one branch of a <c>?:</c> or
    /// <c>switch</c>, where the log line would run on the other branches too.
    /// </summary>
    private static bool IsWholeReturnedValue(ExpressionSyntax leftExpression, LambdaExpressionSyntax lambda)
    {
        var top = WalkUpParenthesesAndCasts(leftExpression);
        return top == lambda.Body || top.Parent is ReturnStatementSyntax;
    }

    private static SyntaxNode WalkUpParenthesesAndCasts(SyntaxNode node)
    {
        while (node.Parent is ParenthesizedExpressionSyntax or CastExpressionSyntax)
        {
            node = node.Parent;
        }

        return node;
    }

    /// <summary>The whitespace after the last line break (or directive) in the statement's leading trivia.</summary>
    private static SyntaxTriviaList Indentation(SyntaxNode statement)
    {
        var leading = statement.GetLeadingTrivia();
        var start = leading.Count;
        while (start > 0 && leading[start - 1].IsKind(SyntaxKind.WhitespaceTrivia))
        {
            start--;
        }

        return SyntaxFactory.TriviaList(leading.Skip(start));
    }

    /// <summary>
    /// The leading whitespace of the line that contains <paramref name="position"/>, and one indentation level:
    /// a tab when that line is indented with tabs, otherwise four spaces.
    /// </summary>
    private static (string Indent, string Unit) LineIndentation(SyntaxNode root, int position)
    {
        var text = root.GetText();
        var line = text.ToString(text.Lines.GetLineFromPosition(position).Span);
        var indent = line.Substring(0, line.Length - line.TrimStart(' ', '\t').Length);
        return (indent, indent.StartsWith("\t", StringComparison.Ordinal) ? "\t" : "    ");
    }

    private static string LineTextBefore(SyntaxNode root, int position)
    {
        var text = root.GetText();
        var line = text.Lines.GetLineFromPosition(position);
        return text.ToString(Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(line.Start, position));
    }

    /// <summary>Each comment in <paramref name="trivia"/> on its own line at <paramref name="indent"/>.</summary>
    private static SyntaxTriviaList CommentLines(SyntaxTriviaList trivia, string indent, SyntaxTrivia endOfLine) =>
        SyntaxFactory.TriviaList(trivia
            .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
            .SelectMany(comment => new[] { SyntaxFactory.Whitespace(indent), comment, endOfLine }));

    private static int LastIndexOfDirective(SyntaxTriviaList trivia)
    {
        for (var i = trivia.Count - 1; i >= 0; i--)
        {
            if (trivia[i].IsDirective || trivia[i].IsKind(SyntaxKind.DisabledTextTrivia))
            {
                return i;
            }
        }

        return -1;
    }

    private static int LastIndexOfComment(SyntaxTriviaList trivia)
    {
        for (var i = trivia.Count - 1; i >= 0; i--)
        {
            if (trivia[i].IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia[i].IsKind(SyntaxKind.MultiLineCommentTrivia))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The document's line ending, taken from its first line break.</summary>
    private static string NewLine(SyntaxNode root)
    {
        var endOfLine = root.DescendantTrivia(descendIntoTrivia: true).FirstOrDefault(trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia));
        return endOfLine.IsKind(SyntaxKind.EndOfLineTrivia) ? endOfLine.ToString() : "\n"; // a one-line file: any choice is consistent with it
    }

    /// <summary>
    /// Adds <c>using Microsoft.Extensions.Logging;</c> where the file keeps its usings: after the file's usings,
    /// or, when the file has none, after the usings of the innermost namespace around the fix that has some.
    /// It goes after the last of those usings that sits outside every <c>#if</c> group, so it applies in every
    /// build configuration; when they are all conditional, there is no safe place and the using isn't added (the
    /// compile check then drops that logger). In a file with no usings at all it goes at the top, below the file
    /// header: the comments before the first doc comment or directive.
    /// </summary>
    private static SyntaxNode AddLoggingUsing(SyntaxNode root, string newLine)
    {
        if (root is not CompilationUnitSyntax unit)
        {
            return root;
        }

        var directive = SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(LoggingNamespace))
            .WithUsingKeyword(SyntaxFactory.Token(SyntaxKind.UsingKeyword).WithTrailingTrivia(SyntaxFactory.Space))
            .WithTrailingTrivia(SyntaxFactory.EndOfLine(newLine));

        if (unit.Usings.Count > 0)
        {
            return InsertAfterUnconditionalUsing(unit, unit.Usings, directive) is { } usings ? unit.WithUsings(usings) : unit;
        }

        var inserted = unit.GetAnnotatedNodes(Inserted).FirstOrDefault();
        var namespaceWithUsings = inserted?.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault(ns => ns.Usings.Count > 0);
        if (namespaceWithUsings is not null)
        {
            return InsertAfterUnconditionalUsing(unit, namespaceWithUsings.Usings, directive) is { } usings
                ? unit.ReplaceNode(namespaceWithUsings, namespaceWithUsings.WithUsings(usings))
                : unit;
        }

        // No usings anywhere: the file header stays first, then the using and a blank line. A doc comment or a
        // directive (#if, #nullable) belongs to what follows, so the header ends before the first of those.
        var firstToken = unit.GetFirstToken(includeZeroWidth: true);
        var leading = firstToken.LeadingTrivia;
        var headerEnd = 0;
        while (headerEnd < leading.Count && !IsDocCommentOrDirective(leading[headerEnd]))
        {
            headerEnd++;
        }

        while (headerEnd > 0 && leading[headerEnd - 1].IsKind(SyntaxKind.WhitespaceTrivia))
        {
            headerEnd--;
        }

        var rest = SyntaxFactory.TriviaList(SyntaxFactory.EndOfLine(newLine)).AddRange(leading.Skip(headerEnd));
        unit = unit.ReplaceToken(firstToken, firstToken.WithLeadingTrivia(rest));
        return unit.WithUsings(unit.Usings.Add(directive.WithLeadingTrivia(leading.Take(headerEnd))));
    }

    private static SyntaxList<UsingDirectiveSyntax>? InsertAfterUnconditionalUsing(
        CompilationUnitSyntax unit,
        SyntaxList<UsingDirectiveSyntax> usings,
        UsingDirectiveSyntax directive)
    {
        var conditionals = unit.DescendantTrivia()
            .Where(trivia => trivia.IsDirective)
            .Select(trivia => (DirectiveTriviaSyntax)trivia.GetStructure()!)
            .ToList();
        for (var i = usings.Count - 1; i >= 0; i--)
        {
            if (OpenConditionals(conditionals, usings[i].SpanStart) == 0)
            {
                return usings.Insert(i + 1, directive.WithLeadingTrivia(Indentation(usings[i])));
            }
        }

        return null;
    }

    /// <summary>How many <c>#if</c> groups are open at <paramref name="position"/>.</summary>
    private static int OpenConditionals(IList<DirectiveTriviaSyntax> directives, int position) =>
        directives.Where(d => d.SpanStart < position).Sum(d => d switch
        {
            IfDirectiveTriviaSyntax => 1,
            EndIfDirectiveTriviaSyntax => -1,
            _ => 0,
        });

    private static bool IsDocCommentOrDirective(SyntaxTrivia trivia) =>
        trivia.IsDirective
        || trivia.IsKind(SyntaxKind.DisabledTextTrivia)
        || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
        || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    /// <summary>
    /// The ILogger locals, parameters, fields and properties in scope at the lambda, in the order the fix prefers
    /// them: locals and parameters, then fields, then properties.
    /// </summary>
    private static IEnumerable<ISymbol> FindLoggers(SemanticModel semanticModel, LambdaExpressionSyntax lambda) =>
        semanticModel.LookupSymbols(lambda.SpanStart)
            .Select(symbol => symbol switch
            {
                ILocalSymbol local => (symbol, type: local.Type, rank: 0),
                IParameterSymbol parameter => (symbol, type: parameter.Type, rank: 0),
                IFieldSymbol field => (symbol, type: field.Type, rank: 1),
                IPropertySymbol property => (symbol, type: property.Type, rank: 2),
                _ => (symbol, type: (ITypeSymbol?)null, rank: int.MaxValue),
            })
            .Where(candidate => candidate.type is not null
                && candidate.type.NullableAnnotation != NullableAnnotation.Annotated
                && IsLogger(candidate.type))
            .OrderBy(candidate => candidate.rank)
            .Select(candidate => candidate.symbol);

    private static bool IsLogger(ITypeSymbol type) =>
        IsLoggerInterface(type) || type.AllInterfaces.Any(IsLoggerInterface);

    private static bool IsLoggerInterface(ITypeSymbol type) =>
        type is INamedTypeSymbol { Name: "ILogger" } named
        && named.ContainingNamespace?.ToDisplayString() == LoggingNamespace;

    private static bool LoggingExtensionsInScope(SemanticModel semanticModel, int position, ISymbol logger)
    {
        var loggerType = logger switch
        {
            ILocalSymbol local => local.Type,
            IParameterSymbol parameter => parameter.Type,
            IFieldSymbol field => field.Type,
            IPropertySymbol property => property.Type,
            _ => null,
        };

        return loggerType is not null
            && !semanticModel.LookupSymbols(position, loggerType, "LogWarning", includeReducedExtensionMethods: true).IsEmpty;
    }
}
