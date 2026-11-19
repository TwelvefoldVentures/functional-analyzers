using System.Collections.Immutable;
using System.Composition;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using Twelvefold.FunctionalAnalyzers.Helpers;

namespace Twelvefold.FunctionalAnalyzers.CodeFixes;

/// <summary>
/// Adds <c>logger.LogWarning("Returning Left: {Left}", left);</c> before the Left is returned, using an
/// <c>ILogger</c> local, parameter, field or property that is in scope and that the lambda can use (the edit
/// must compile; see <see cref="CompileCheck"/>). A logger that may be null where any of the log lines goes isn't
/// used: LogWarning throws when it is null. With no such logger there is no fix: adding the "// TFP002"
/// acknowledgment comment would only silence the rule.
/// <para>
/// The parameter is logged only when the lambda is the failure handler (<c>Left:</c> or <c>Fail:</c>). In the
/// success handler it is the success value, which can hold data that doesn't belong in a log.
/// </para>
/// <para>
/// In a block body the edit adds one statement and touches nothing else: comments and preprocessor directives
/// before the <c>return</c> stay with it (copying them could run an inactive <c>#if</c> block twice), and new
/// lines use the project's line endings. An expression body has to become a block, which rebuilds the lambda,
/// so a lambda with a preprocessor directive inside it gets no fix (see <see cref="Directives"/>). The block is
/// laid out here, not by the formatter, from the project's <c>.editorconfig</c> (see <see cref="Layout"/>).
/// </para>
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(MatchWithoutLoggingCodeFixProvider))]
[Shared]
public sealed class MatchWithoutLoggingCodeFixProvider : CodeFixProvider
{
    private const string LoggingNamespace = "Microsoft.Extensions.Logging";

    private static readonly SyntaxAnnotation Inserted = new(nameof(MatchWithoutLoggingCodeFixProvider));

    /// <summary>Marks the inserted log statement, so the edited document can be asked what its call binds to.</summary>
    private static readonly SyntaxAnnotation LogCall = new(nameof(MatchWithoutLoggingCodeFixProvider) + "." + nameof(LogCall));

    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(RuleIdentifiers.MatchWithoutLogging);

    private static readonly FixAllProvider FixAll = new OneKindFixAll(nameof(MatchWithoutLoggingCodeFixProvider));

    /// <summary>The batch fixer; a request without an equivalence key gets this provider's one kind of fix
    /// (see <see cref="OneKindFixAll"/>).</summary>
    public override FixAllProvider GetFixAllProvider() => FixAll;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var semanticModel = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || semanticModel is null)
        {
            return;
        }

        var leftExpression = root.FindNode(context.Span, getInnermostNodeForTie: true) as ExpressionSyntax;
        // The function the Left is returned from: a lambda, or an anonymous method ("delegate (Error e) { … }").
        var function = leftExpression?.FirstAncestorOrSelf<AnonymousFunctionExpressionSyntax>();
        if (leftExpression is null || function is null)
        {
            return;
        }

        // Every Left the handler returns gets a log line: any log call silences the rule for the whole handler,
        // so logging only the reported one would leave the others unlogged and unreported. When one of them
        // can't get a line of its own, there is no fix.
        var lefts = Analyzers.MatchWithoutLoggingAnalyzer.LeftReturns(function, semanticModel, context.CancellationToken);
        if (!lefts.All(left => IsWholeReturnedValue(left, function)))
        {
            return; // "c ? Left(e) : Right(0)": a log line before it would also run when Right is returned
        }

        if (function.Body is ExpressionSyntax && (Directives.Inside(function) || Directives.After(function)))
        {
            // The lambda is rebuilt as a block, and an #if, #pragma, #nullable or #line in it can't be moved safely.
            // Directly behind it, an inactive block can continue the expression ("e => Left(e) #if X .MapLeft(…) #endif"),
            // which a block can't take.
            return;
        }

        // Try each logger in scope, nearest first, and offer the first one whose edit compiles. What a lambda can
        // capture depends on static contexts, structs, initializers, ref kinds and declaration order, so the
        // compiler decides rather than a copy of those rules.
        var layout = Layout.Read(context.Document, root, function.SpanStart);
        foreach (var logger in FindLoggers(semanticModel, function, lefts))
        {
            var changed = AddLogging(context.Document, root, semanticModel, function, lefts, logger, layout);
            if (changed is null
                || await CompileCheck.AddsErrorsAsync(context.Document, changed, context.CancellationToken).ConfigureAwait(false)
                || !await LogCallCountsAsLoggingAsync(changed, context.CancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create(
                    title: $"Log with '{NameWriter.Identifier(logger.Name)}' before returning Left",
                    createChangedDocument: _ => Task.FromResult(changed),
                    equivalenceKey: nameof(MatchWithoutLoggingCodeFixProvider)),
                context.Diagnostics);
            return;
        }
    }

    /// <summary>
    /// True when the inserted call is one the rule counts as logging. "logger.LogWarning(…)" can bind to a method
    /// of the project's own: an extension in the code's namespace when Microsoft.Extensions.Logging isn't
    /// imported, or a method on its own logger type. The rule doesn't count those, so the fixed code would still
    /// be reported, and every further run would add another line. The analyzer's own test decides.
    /// </summary>
    private static async Task<bool> LogCallCountsAsLoggingAsync(Document changed, CancellationToken cancellationToken)
    {
        var root = await changed.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var semanticModel = await changed.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        return root?.GetAnnotatedNodes(LogCall).FirstOrDefault() is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax call }
            && semanticModel?.GetSymbolInfo(call, cancellationToken).Symbol is IMethodSymbol method
            && Analyzers.MatchWithoutLoggingAnalyzer.IsLoggingMethod(method);
    }

    /// <returns>The edited document, or null when the log call can't be written for this logger.</returns>
    private static Document? AddLogging(
        Document document,
        SyntaxNode root,
        SemanticModel semanticModel,
        AnonymousFunctionExpressionSyntax function,
        IReadOnlyList<ExpressionSyntax> lefts,
        ISymbol logger,
        Layout layout)
    {
        var parameter = IsFailureHandler(semanticModel, function)
            ? function switch
            {
                SimpleLambdaExpressionSyntax simple => simple.Parameter.Identifier,
                ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 1 } parenthesized =>
                    parenthesized.ParameterList.Parameters[0].Identifier,
                AnonymousMethodExpressionSyntax { ParameterList.Parameters.Count: 1 } anonymousMethod =>
                    anonymousMethod.ParameterList.Parameters[0].Identifier,
                _ => default(SyntaxToken?), // also "delegate { … }", which names no parameter
            }
            : null;

        // Text, not ValueText: a parameter named @event must stay escaped in the call. So must the logger.
        var loggerName = NameWriter.Identifier(logger.Name);
        var logCall = parameter is { } name
            ? $"{loggerName}.LogWarning(\"Returning Left: {{Left}}\", {name.Text});"
            : $"{loggerName}.LogWarning(\"Returning Left\");";
        var newLine = layout.NewLine;
        var logStatement = SyntaxFactory.ParseStatement(logCall).WithAdditionalAnnotations(LogCall);
        if (logStatement.ContainsDiagnostics)
        {
            // A call that doesn't parse ends up as skipped text that the trivia changes below throw away, and the
            // fix would add an empty line that still compiles. No statement, no fix.
            return null;
        }

        SyntaxNode newRoot;
        if (function is LambdaExpressionSyntax { Body: ExpressionSyntax body } lambda)
        {
            // A comment after "=>" stays on that line: before the line break when the brace gets its own line,
            // behind the brace when the brace shares the line ("e => { // why").
            var arrowTrailing = lambda.ArrowToken.TrailingTrivia;
            var arrowComments = SyntaxFactory.TriviaList(arrowTrailing.Take(LastIndexOfComment(arrowTrailing) + 1));
            var endOfLine = SyntaxFactory.EndOfLine(newLine);

            // The block is laid out here rather than by the formatter, so every host produces the same text:
            // the closing brace (and an opening brace on its own line) at the indentation of the line the lambda
            // starts on, statements one level in. No token keeps the elastic trivia SyntaxFactory gives by
            // default: a host's clean-up pass rewrites the white space around those with its own settings.
            var indent = LineIndentation(root, lambda.SpanStart);
            var inner = layout.OneLevelDeeper(indent);
            var openBrace = layout.BraceOnNewLine
                ? SyntaxFactory.Token(SyntaxFactory.TriviaList(SyntaxFactory.Whitespace(indent)), SyntaxKind.OpenBraceToken, SyntaxFactory.TriviaList(endOfLine))
                : SyntaxFactory.Token(SyntaxFactory.TriviaList(), SyntaxKind.OpenBraceToken, arrowComments.Add(endOfLine));
            var arrowTrivia = layout.BraceOnNewLine ? arrowComments.Add(endOfLine) : SyntaxFactory.TriviaList(SyntaxFactory.Space);
            var block = SyntaxFactory.Block(
                openBrace,
                SyntaxFactory.List(new StatementSyntax[]
                {
                    logStatement.WithLeadingTrivia(SyntaxFactory.Whitespace(inner)).WithTrailingTrivia(endOfLine),
                    SyntaxFactory.ReturnStatement(
                        attributeLists: default,
                        returnKeyword: SyntaxFactory.Token(
                            CommentLines(body.GetLeadingTrivia(), inner, endOfLine).Add(SyntaxFactory.Whitespace(inner)),
                            SyntaxKind.ReturnKeyword,
                            SyntaxFactory.TriviaList(SyntaxFactory.Space)),
                        expression: body.WithoutTrivia(),
                        semicolonToken: SyntaxFactory.Token(SyntaxFactory.TriviaList(), SyntaxKind.SemicolonToken, SyntaxFactory.TriviaList(endOfLine))),
                }),
                SyntaxFactory.Token(SyntaxFactory.TriviaList(SyntaxFactory.Whitespace(indent)), SyntaxKind.CloseBraceToken, body.GetTrailingTrivia()));
            var newLambda = lambda
                .WithExpressionBody(null)
                .WithBlock(block)
                .WithArrowToken(lambda.ArrowToken.WithTrailingTrivia(arrowTrivia))
                .WithAdditionalAnnotations(Inserted);
            newRoot = root.ReplaceNode(lambda, newLambda);
        }
        else
        {
            // One log line in front of each return that hands on a Left. Each return has to sit in a list of
            // statements (a block or a switch section) to get one; "if (c) return Left(e);" has none, and the fix
            // doesn't build a block around it.
            var statements = lefts
                .Select(left => left.FirstAncestorOrSelf<StatementSyntax>())
                .Distinct()
                .ToList();
            if (statements.Count == 0 || statements.Any(statement => statement?.Parent is not (BlockSyntax or SwitchSectionSyntax)))
            {
                return null;
            }

            // Where each line goes is read from the original text, before any insertion moves it.
            var placements = statements.ToDictionary(
                statement => statement!,
                statement => string.IsNullOrWhiteSpace(LineTextBefore(root, statement!.SpanStart)));
            newRoot = root.TrackNodes(placements.Keys);
            foreach (var pair in placements)
            {
                var statement = newRoot.GetCurrentNode(pair.Key)!;
                newRoot = newRoot.ReplaceNode(statement, LogThenReturn(statement, logStatement, newLine, startsLine: pair.Value));
            }
        }

        if (!LoggingExtensionsInScope(semanticModel, function.SpanStart, logger))
        {
            newRoot = AddLoggingUsing(newRoot, layout);
        }

        return document.WithSyntaxRoot(newRoot);
    }

    /// <summary>
    /// The log statement and the return after it. Nothing before the return is copied. Preprocessor lines in its
    /// leading trivia (an #endif closing an active block, or a whole inactive block) and blank lines move in front
    /// of the log call, so the call is never inside an #if; comments after them stay on the return. When the return shares its line
    /// with code before it ("{ Count++; return …; }"), the log call goes on that line too.
    /// </summary>
    private static SyntaxNode[] LogThenReturn(StatementSyntax statement, StatementSyntax logStatement, string newLine, bool startsLine)
    {
        var leading = statement.GetLeadingTrivia();

        // Blank lines in front of the return stay in front of the pair, so the log line sits right above its
        // return: everything up to the last line break before the return's own indentation or first comment.
        var start = LastIndexOfDirective(leading) + 1;
        var blankEnd = start;
        for (var i = start; i < leading.Count && (leading[i].IsKind(SyntaxKind.EndOfLineTrivia) || leading[i].IsKind(SyntaxKind.WhitespaceTrivia)); i++)
        {
            if (leading[i].IsKind(SyntaxKind.EndOfLineTrivia))
            {
                blankEnd = i + 1;
            }
        }

        var log = startsLine
            ? logStatement
                .WithLeadingTrivia(SyntaxFactory.TriviaList(leading.Take(blankEnd)).AddRange(Indentation(statement)))
                .WithTrailingTrivia(SyntaxFactory.EndOfLine(newLine))
            : logStatement.WithTrailingTrivia(SyntaxFactory.Space);
        return new SyntaxNode[]
        {
            log.WithAdditionalAnnotations(Inserted),
            startsLine ? statement.WithLeadingTrivia(leading.Skip(blankEnd)) : statement,
        };
    }

    /// <summary>
    /// True when the lambda is passed as the failure handler of Match: the parameter named Left (Either) or Fail
    /// (Fin, Validation). Positional arguments are mapped through the method's parameters, since v4 and v5 order
    /// them differently.
    /// </summary>
    private static bool IsFailureHandler(SemanticModel semanticModel, AnonymousFunctionExpressionSyntax function) =>
        WalkUpWrappers(function).Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax invocation } argument
        && semanticModel.GetOperation(invocation) is IInvocationOperation operation
        // An argument operation's syntax is the ArgumentSyntax, or for "(e => …)" the lambda inside it; a default
        // argument's syntax is the whole call, which is never inside one argument.
        && operation.Arguments.Any(candidate =>
            argument.Span.Contains(candidate.Syntax.Span) && candidate.Parameter?.Name is "Left" or "Fail");

    /// <summary>
    /// True when the Left is everything the lambda returns at that point, apart from parentheses, casts and
    /// <c>!</c>: the expression body, or a return statement's whole expression. Not when it is one branch of a
    /// <c>?:</c> or <c>switch</c> or one side of <c>??</c>, where the log line would run on the other branches too.
    /// </summary>
    private static bool IsWholeReturnedValue(ExpressionSyntax leftExpression, AnonymousFunctionExpressionSyntax function)
    {
        var top = WalkUpWrappers(leftExpression);
        return top == function.Body || top.Parent is ReturnStatementSyntax;
    }

    /// <summary>The outermost expression that is still the same value: through parentheses, casts and <c>!</c>.</summary>
    private static SyntaxNode WalkUpWrappers(SyntaxNode node)
    {
        while (node.Parent is ParenthesizedExpressionSyntax or CastExpressionSyntax
            || node.Parent is PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression })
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

    /// <summary>The leading whitespace of the line that contains <paramref name="position"/>.</summary>
    private static string LineIndentation(SyntaxNode root, int position)
    {
        var text = root.GetText();
        var line = text.ToString(text.Lines.GetLineFromPosition(position).Span);
        return line.Substring(0, line.Length - line.TrimStart(' ', '\t').Length);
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
            .Where(SyntaxShapes.IsComment)
            .SelectMany(comment => comment.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                ? new[] { SyntaxFactory.Whitespace(indent), comment } // "/// …" ends with its own line break
                : new[] { SyntaxFactory.Whitespace(indent), comment, endOfLine }));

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
            if (SyntaxShapes.IsComment(trivia[i]))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// How the fix lays out the lines it adds. The fix writes its own white space (no formatter, so every host
    /// gives the same text), which means it has to read the project's settings itself. From <c>.editorconfig</c>:
    /// <c>end_of_line</c>, <c>indent_style</c>, <c>indent_size</c>, <c>csharp_new_line_before_open_brace</c>
    /// and <c>csharp_using_directive_placement</c>. What isn't set comes from the document: its first line
    /// break, and the step its own lines are indented by.
    /// </summary>
    private readonly struct Layout
    {
        private readonly string _indentUnit;
        private readonly (int IndentSize, int TabWidth)? _tabColumns;

        private Layout(string newLine, string indentUnit, (int IndentSize, int TabWidth)? tabColumns, bool braceOnNewLine, bool usingsInsideNamespace, bool systemUsingsFirst, bool separateImportGroups)
        {
            SeparateImportGroups = separateImportGroups;
            NewLine = newLine;
            _indentUnit = indentUnit;
            _tabColumns = tabColumns;
            BraceOnNewLine = braceOnNewLine;
            UsingsInsideNamespace = usingsInsideNamespace;
            SystemUsingsFirst = systemUsingsFirst;
        }

        public string NewLine { get; }

        /// <summary>
        /// <paramref name="indent"/> one level deeper: a tab or a run of spaces more. With tabs whose width isn't
        /// the indent size (<c>indent_size = 4</c>, <c>tab_width = 8</c>) a level is <c>indent_size</c> columns,
        /// written as the formatter writes it: a tab for every <c>tab_width</c> columns, spaces for the rest.
        /// </summary>
        public string OneLevelDeeper(string indent)
        {
            if (_tabColumns is not var (indentSize, tabWidth))
            {
                return indent + _indentUnit;
            }

            var column = 0;
            foreach (var character in indent)
            {
                column = character == '\t' ? ((column / tabWidth) + 1) * tabWidth : column + 1;
            }

            column += indentSize;
            return new string('\t', column / tabWidth) + new string(' ', column % tabWidth);
        }

        /// <summary>False when <c>dotnet_sort_system_directives_first = false</c>.</summary>
        public bool SystemUsingsFirst { get; }

        /// <summary>True when <c>dotnet_separate_import_directive_groups = true</c>: a blank line between usings
        /// whose first name part differs.</summary>
        public bool SeparateImportGroups { get; }

        /// <summary>False when the lambda's opening brace stays on the line of the <c>=></c>.</summary>
        public bool BraceOnNewLine { get; }

        public bool UsingsInsideNamespace { get; }

        /// <summary>
        /// The largest <c>indent_size</c> that is taken as written. The value is the user's text and becomes a
        /// string of that many spaces, so it needs a bound; anything above it is treated as not set.
        /// </summary>
        private const int MaxIndentSize = 64;

        /// <param name="position">A position on the line the edit starts on, for the tabs-or-spaces fallback.</param>
        public static Layout Read(Document document, SyntaxNode root, int position)
        {
            var options = document.Project.AnalyzerOptions.AnalyzerConfigOptionsProvider.GetOptions(root.SyntaxTree);
            string? Value(string key) => options.TryGetValue(key, out var value) ? value.Trim() : null;
            int? Size(string key) =>
                int.TryParse(Value(key), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is > 0 and <= MaxIndentSize
                    ? number
                    : null;

            var newLine = Value("end_of_line") switch
            {
                var value when Is(value, "lf") => "\n",
                var value when Is(value, "crlf") => "\r\n",
                var value when Is(value, "cr") => "\r",
                _ => DocumentNewLine(root),
            };

            var text = root.GetText();
            var style = Value("indent_style");
            var size = Size("indent_size");
            string indentUnit;
            (int IndentSize, int TabWidth)? tabColumns = null;
            if (Is(style, "tab"))
            {
                // tab_width defaults to indent_size and indent_size to tab_width ("indent_size = tab" says so
                // outright). Only when both are set and differ is a level something other than one tab.
                indentUnit = "\t";
                if (size is { } indentSize && Size("tab_width") is { } tabWidth && indentSize != tabWidth)
                {
                    tabColumns = (indentSize, tabWidth);
                }
            }
            else if (size is not null)
            {
                indentUnit = new string(' ', size.Value);
            }
            else if (!Is(style, "space") && LineIndentation(root, position).StartsWith("\t", StringComparison.Ordinal))
            {
                indentUnit = "\t";
            }
            else
            {
                indentUnit = new string(' ', DocumentIndentStep(root, text));
            }

            // The option lists the constructs whose brace goes on a new line, or says "all" or "none". Unset
            // means "all", the C# default, and "all" wins wherever it stands in the list ("none, all"), as in
            // Roslyn's own formatter.
            var braces = Value("csharp_new_line_before_open_brace")?.Split(',').Select(kind => kind.Trim()).ToList();
            var braceOnNewLine = braces is null || braces.Any(kind => Is(kind, "all") || Is(kind, "lambdas"));

            // "inside_namespace" or "inside_namespace:warning".
            var placement = Value("csharp_using_directive_placement")?.Split(':')[0].Trim();

            return new Layout(
                newLine,
                indentUnit,
                tabColumns,
                braceOnNewLine,
                usingsInsideNamespace: Is(placement, "inside_namespace"),
                systemUsingsFirst: !Is(Value("dotnet_sort_system_directives_first"), "false"),
                separateImportGroups: Is(Value("dotnet_separate_import_directive_groups"), "true"));
        }

        private static bool Is(string? value, string expected) => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The step the document's own blocks are indented by: the most common increase in leading spaces from
        /// a line that ends with an opening brace to the line after it (the smaller one on a tie), or four when
        /// there is none. Other increases say nothing about the step: a continuation line is often indented
        /// further, and a preprocessor line stands in column 0 whatever surrounds it. The brace has to be a
        /// brace token: a "{" at the end of a line inside a string literal (JSON in a raw string) opens no block.
        /// </summary>
        private static int DocumentIndentStep(SyntaxNode root, SourceText text)
        {
            var steps = new Dictionary<int, int>();
            var previous = -1;
            var previousOpensBlock = false;
            foreach (var line in text.Lines)
            {
                var content = text.ToString(line.Span);
                if (string.IsNullOrWhiteSpace(content) || content.TrimStart().StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                var indent = content.Length - content.TrimStart(' ').Length;
                if (content[indent] == '\t')
                {
                    previous = -1; // a tab-indented line says nothing about the space step
                    continue;
                }

                if (previous >= 0 && previousOpensBlock && indent > previous)
                {
                    steps[indent - previous] = steps.TryGetValue(indent - previous, out var count) ? count + 1 : 1;
                }

                previous = indent;
                var lastCharacter = line.Start + content.TrimEnd().Length - 1;
                previousOpensBlock = content.TrimEnd().EndsWith("{", StringComparison.Ordinal)
                    && root.FindToken(lastCharacter) is var token
                    && token.IsKind(SyntaxKind.OpenBraceToken)
                    && token.SpanStart == lastCharacter;
            }

            return steps.Count == 0 ? 4 : steps.OrderByDescending(step => step.Value).ThenBy(step => step.Key).First().Key;
        }
    }

    /// <summary>The document's line ending, taken from its first line break.</summary>
    private static string DocumentNewLine(SyntaxNode root)
    {
        var endOfLine = root.DescendantTrivia(descendIntoTrivia: true).FirstOrDefault(trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia));
        return endOfLine.IsKind(SyntaxKind.EndOfLineTrivia) ? endOfLine.ToString() : "\n"; // a one-line file: any choice is consistent with it
    }

    /// <summary>
    /// Adds <c>using Microsoft.Extensions.Logging;</c> where the file keeps its usings: after the file's usings,
    /// or, when the file has none, after the usings of the innermost namespace around the fix that has some.
    /// It goes after the last of those usings that sits outside every <c>#if</c> group, so it applies in every
    /// build configuration; when they are all conditional, there is no safe place and the using isn't added (the
    /// compile check then drops that logger). In a file with no usings at all there is nothing to follow, so
    /// <c>csharp_using_directive_placement</c> decides: inside the outermost namespace around the fix when it says
    /// <c>inside_namespace</c>, otherwise at the top, below the file header (the comments before the first doc
    /// comment or directive).
    /// </summary>
    private static SyntaxNode AddLoggingUsing(SyntaxNode root, Layout layout)
    {
        var newLine = layout.NewLine;
        if (root is not CompilationUnitSyntax unit)
        {
            return root;
        }

        // Both tokens get their trivia spelled out. Tokens made with SyntaxFactory.Token(kind) carry elastic trivia,
        // and a host's clean-up pass rewrites the white space around those with its own settings: the line ending
        // behind the using and the indentation of the lines after it.
        var none = SyntaxFactory.TriviaList();
        var directive = SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(LoggingNamespace))
            .WithUsingKeyword(SyntaxFactory.Token(none, SyntaxKind.UsingKeyword, SyntaxFactory.TriviaList(SyntaxFactory.Space)))
            .WithSemicolonToken(SyntaxFactory.Token(none, SyntaxKind.SemicolonToken, SyntaxFactory.TriviaList(SyntaxFactory.EndOfLine(newLine))));

        if (unit.Usings.Count > 0)
        {
            return InsertUsing(unit, unit.Usings, directive, layout) is { } usings ? unit.WithUsings(usings) : unit;
        }

        var inserted = unit.GetAnnotatedNodes(Inserted).FirstOrDefault();
        var namespaceWithUsings = inserted?.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault(ns => ns.Usings.Count > 0);
        if (namespaceWithUsings is not null)
        {
            return InsertUsing(unit, namespaceWithUsings.Usings, directive, layout) is { } usings
                ? unit.ReplaceNode(namespaceWithUsings, namespaceWithUsings.WithUsings(usings))
                : unit;
        }

        var outerNamespace = inserted?.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().LastOrDefault();
        if (layout.UsingsInsideNamespace && outerNamespace is { Members.Count: > 0 })
        {
            // First thing in the namespace, at its members' indentation, then a blank line. After "namespace X;"
            // a blank line goes in front as well.
            var endOfLine = SyntaxFactory.EndOfLine(newLine);
            var first = outerNamespace.Members[0];
            var memberLeading = first.GetLeadingTrivia();
            var separated = memberLeading.Count > 0 && memberLeading[0].IsKind(SyntaxKind.EndOfLineTrivia)
                ? first
                : first.WithLeadingTrivia(memberLeading.Insert(0, endOfLine));
            var usingLeading = outerNamespace is FileScopedNamespaceDeclarationSyntax
                ? SyntaxFactory.TriviaList(endOfLine)
                : Indentation(first);
            return unit.ReplaceNode(
                outerNamespace,
                outerNamespace.ReplaceNode(first, separated).WithUsings(SyntaxFactory.SingletonList(directive.WithLeadingTrivia(usingLeading))));
        }

        // No usings anywhere, so the using goes to the top of the file: behind what has to stand above every using
        // (extern alias, #define, #undef) and in front of everything else. An #if group up there can hold either
        // kind for another configuration, as an alias or #define that is on now or as text that is switched off,
        // and no single place is then right in all of them (CS0439, CS1032, or a using that is missing). With
        // any conditional directive above the first declaration, there is no using, and the compile check drops
        // the logger.
        var firstDeclaration = unit.Externs.Count > 0
            ? unit.Externs.Last().GetLastToken().GetNextToken(includeZeroWidth: true)
            : unit.GetFirstToken(includeZeroWidth: true);
        if (unit.DescendantTrivia()
            .TakeWhile(trivia => trivia.SpanStart < firstDeclaration.SpanStart)
            .Any(trivia => trivia.GetStructure() is ConditionalDirectiveTriviaSyntax or ElseDirectiveTriviaSyntax or EndIfDirectiveTriviaSyntax))
        {
            return unit;
        }

        if (unit.Externs.Count > 0)
        {
            // "extern alias" comes before every using, and whatever stands above it (a file header) stays there.
            // The using goes right behind the last one, with a blank line after it.
            var next = firstDeclaration;
            var nextLeading = next.LeadingTrivia;
            if (nextLeading.Count == 0 || !nextLeading[0].IsKind(SyntaxKind.EndOfLineTrivia))
            {
                unit = unit.ReplaceToken(next, next.WithLeadingTrivia(nextLeading.Insert(0, SyntaxFactory.EndOfLine(newLine))));
            }

            return unit.WithUsings(SyntaxFactory.SingletonList(directive));
        }

        // No usings anywhere: the file header stays first, then the using and a blank line. A doc comment or a
        // directive (#if, #nullable) belongs to what follows, so the header ends before the first of those.
        // #define and #undef are the exception: they have to come before any other code (CS1032), so the ones
        // at the top of the file stay above the using.
        var firstToken = firstDeclaration;
        var leading = firstToken.LeadingTrivia;
        var headerEnd = 0;
        for (var i = 0; i < leading.Count && (IsDefine(leading[i]) || !IsDocCommentOrDirective(leading[i])); i++)
        {
            if (IsDefine(leading[i]))
            {
                headerEnd = i + 1;
            }
        }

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

    /// <summary>Every directive in the file, in order; <see cref="OpenConditionals"/> picks out the #if groups.</summary>
    private static List<DirectiveTriviaSyntax> DirectivesIn(CompilationUnitSyntax unit) =>
        unit.DescendantTrivia()
            .Where(trivia => trivia.IsDirective)
            .Select(trivia => (DirectiveTriviaSyntax)trivia.GetStructure()!)
            .ToList();

    private static bool IsDefine(SyntaxTrivia trivia) =>
        trivia.IsKind(SyntaxKind.DefineDirectiveTrivia) || trivia.IsKind(SyntaxKind.UndefDirectiveTrivia);

    /// <summary>
    /// Where the new using goes among <paramref name="usings"/>. When the plain ones (no alias, no
    /// <c>static</c>, no <c>global</c>) are in order and none of them is conditional, it takes its place in that
    /// order, so an import-order check (IDE's "sort usings", <c>dotnet format</c>'s IMPORTS) stays clean.
    /// Otherwise it goes after the last using that sits outside every <c>#if</c> group.
    /// </summary>
    private static SyntaxList<UsingDirectiveSyntax>? InsertUsing(
        CompilationUnitSyntax unit,
        SyntaxList<UsingDirectiveSyntax> usings,
        UsingDirectiveSyntax directive,
        Layout layout)
    {
        var directives = DirectivesIn(unit);

        int Order(string left, string right)
        {
            if (layout.SystemUsingsFirst && IsSystem(left) != IsSystem(right))
            {
                return IsSystem(left) ? -1 : 1;
            }

            return string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
        }

        var plain = usings
            .Where(candidate => candidate is { Alias: null, Name: not null } && candidate.StaticKeyword == default && candidate.GlobalKeyword == default)
            .ToList();
        var sorted = plain.Count > 0
            && plain.All(candidate => OpenConditionals(directives, candidate.SpanStart) == 0)
            && plain.Zip(plain.Skip(1), (first, second) => Order(first.Name!.ToString(), second.Name!.ToString()) <= 0).All(inOrder => inOrder);
        if (sorted)
        {
            // With dotnet_separate_import_directive_groups, a blank line stands between usings whose first name
            // part differs. The new using gets one on each side where its neighbour belongs to another group.
            var endOfLine = SyntaxFactory.EndOfLine(layout.NewLine);
            SyntaxTriviaList BlankLine(UsingDirectiveSyntax? neighbour) =>
                layout.SeparateImportGroups && neighbour is not null && FirstPart(neighbour.Name!.ToString()) != FirstPart(LoggingNamespace)
                    ? SyntaxFactory.TriviaList(endOfLine)
                    : SyntaxFactory.TriviaList();

            var next = plain.FirstOrDefault(candidate => Order(LoggingNamespace, candidate.Name!.ToString()) < 0);
            if (next is null)
            {
                var last = plain[plain.Count - 1];
                return usings.Insert(usings.IndexOf(last) + 1, directive.WithLeadingTrivia(BlankLine(last).AddRange(Indentation(last))));
            }

            var index = usings.IndexOf(next);
            if (index == 0)
            {
                // In front of the first using: what stands above the usings (a file header) stays on top.
                return usings
                    .Replace(next, next.WithLeadingTrivia(BlankLine(next).AddRange(Indentation(next))))
                    .Insert(0, directive.WithLeadingTrivia(next.GetLeadingTrivia()));
            }

            // The new using lands in front of the next one's leading trivia. When an #if group is still open
            // there ("#if X / using static Y; / #endif / using Z;"), that place is inside the group; the using
            // then goes to the end, as for unsorted usings.
            if (OpenConditionals(directives, next.FullSpan.Start) == 0)
            {
                if (!layout.SeparateImportGroups)
                {
                    return usings.Insert(index, directive.WithLeadingTrivia(Indentation(next)));
                }

                // The blank lines that stood in front of the next using are replaced by what the groups ask for.
                var previous = plain.LastOrDefault(candidate => candidate.SpanStart < next.SpanStart);
                var withoutBlankLines = next.GetLeadingTrivia().SkipWhile(trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia));
                return usings
                    .Replace(next, next.WithLeadingTrivia(BlankLine(next).AddRange(withoutBlankLines)))
                    .Insert(index, directive.WithLeadingTrivia(BlankLine(previous).AddRange(Indentation(next))));
            }
        }

        for (var i = usings.Count - 1; i >= 0; i--)
        {
            if (OpenConditionals(directives, usings[i].SpanStart) == 0)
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

    private static string FirstPart(string name) => name.Split('.')[0];

    private static bool IsSystem(string name) =>
        name == "System" || name.StartsWith("System.", StringComparison.Ordinal);

    private static bool IsDocCommentOrDirective(SyntaxTrivia trivia) =>
        trivia.IsDirective
        || trivia.IsKind(SyntaxKind.DisabledTextTrivia)
        || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
        || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    /// <summary>
    /// The ILogger locals, parameters, fields and properties in scope at the lambda, in the order the fix prefers
    /// them: locals and parameters, then fields, then properties. A logger that may be null at any of
    /// <paramref name="lefts"/> is left out: the fix writes a log call in front of each of them, and a null check
    /// before one return says nothing about another.
    /// </summary>
    private static IEnumerable<ISymbol> FindLoggers(SemanticModel semanticModel, AnonymousFunctionExpressionSyntax function, IReadOnlyList<ExpressionSyntax> lefts) =>
        semanticModel.LookupSymbols(function.SpanStart)
            .Select(symbol => symbol switch
            {
                ILocalSymbol local => (symbol, type: local.Type, rank: 0),
                IParameterSymbol parameter => (symbol, type: parameter.Type, rank: 0),
                IFieldSymbol field => (symbol, type: field.Type, rank: 1),
                IPropertySymbol property => (symbol, type: property.Type, rank: 2),
                _ => (symbol, type: (ITypeSymbol?)null, rank: int.MaxValue),
            })
            .Where(candidate => candidate.type is not null
                && IsLogger(candidate.type)
                && !lefts.Any(left => MayBeNull(semanticModel, left.SpanStart, candidate.symbol, candidate.type!)))
            .OrderBy(candidate => candidate.rank)
            .Select(candidate => candidate.symbol);

    /// <summary>
    /// Asks the compiler whether the logger can be null where the log call will go. The declared type doesn't
    /// say: with nullable analysis on, every <c>var</c> local has an annotated type ("ILogger?") even when it
    /// was just assigned a logger, and a parameter declared <c>ILogger?</c> is safe after a null check. Where no
    /// analysis runs (nullable warnings off), the declaration is all there is.
    /// </summary>
    private static bool MayBeNull(SemanticModel semanticModel, int position, ISymbol logger, ITypeSymbol type)
    {
        var name = SyntaxFactory.IdentifierName(SyntaxFactory.Identifier(logger.Name));
        var flowState = semanticModel.GetSpeculativeTypeInfo(position, name, SpeculativeBindingOption.BindAsExpression).Nullability.FlowState;
        return flowState switch
        {
            NullableFlowState.NotNull => false,
            NullableFlowState.MaybeNull => true,
            _ => type.NullableAnnotation == NullableAnnotation.Annotated,
        };
    }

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
