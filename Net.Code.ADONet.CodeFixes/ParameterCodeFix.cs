using System.Collections.Immutable;
using System.Composition;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using Net.Code.ADONet.SourceGenerators;
using Net.Code.ADONet.SourceGenerators.Sql;

namespace Net.Code.ADONet.CodeFixes;

/// <summary>
/// ADONET003: supplies the parameter from a value with its name, when there is one in scope. ADONET004: removes the
/// parameter that the SQL does not use.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ParameterCodeFix)), Shared]
public sealed class ParameterCodeFix : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ["ADONET003", "ADONET004"];

    /// <summary>None: the mistake can also be in the SQL, so somebody has to look at each of them.</summary>
    public override FixAllProvider? GetFixAllProvider() => null;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        if (await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false) is not { } root
            || await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false) is not { } model) return;
        foreach (var diagnostic in context.Diagnostics)
        {
            if (!diagnostic.Properties.TryGetValue(SqlLiteralAnalyzer.NameProperty, out var name) || name is null) continue;
            var (title, original, replacement) = diagnostic.Id == "ADONET003"
                ? Supply(root, model, diagnostic, name)
                : Remove(root, diagnostic, name);
            if (original is null || replacement is null) continue;
            var document = context.Document;
            context.RegisterCodeFix(CodeAction.Create(title,
                _ => Task.FromResult(document.WithSyntaxRoot(root.ReplaceNode(original, replacement))), diagnostic.Id + name), diagnostic);
        }
    }

    private static (string Title, SyntaxNode? Original, SyntaxNode? Replacement) Supply(SyntaxNode root, SemanticModel model, Diagnostic diagnostic, string name)
    {
        // the argument of Sql(...)
        var sql = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true).FirstAncestorOrSelf<ArgumentSyntax>()?.Parent?.Parent as InvocationExpressionSyntax;
        if (sql is null || ValueInScope(model, sql, name) is not { } value) return default;

        // after the last parameter in the chain, or else after Sql(...)
        var last = sql;
        for (var call = sql; call.Parent is MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax next } access; call = next)
        {
            if (access.Name.Identifier.ValueText is "WithParameter" or "WithParameters") last = next;
        }

        var dot = SyntaxFactory.Token(SyntaxKind.DotToken);
        // a chain with a call on each line: put this one on its own line too
        if (last.GetTrailingTrivia().Any(SyntaxKind.EndOfLineTrivia) && last.Parent is MemberAccessExpressionSyntax following)
            dot = dot.WithLeadingTrivia(following.OperatorToken.LeadingTrivia.Where(t => t.IsKind(SyntaxKind.WhitespaceTrivia)));
        else
            dot = dot.WithLeadingTrivia();
        var ownLine = dot.HasLeadingTrivia;
        var added = SyntaxFactory.InvocationExpression(
            SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, ownLine ? last : last.WithoutTrailingTrivia(), dot, SyntaxFactory.IdentifierName("WithParameter")),
            SyntaxFactory.ParseArgumentList($"({SymbolDisplay.FormatLiteral(name, quote: true)}, {value})"));
        var trailing = last.GetTrailingTrivia();
        return ($"Add .WithParameter(\"{name}\", {value})", last,
            added.WithTrailingTrivia(ownLine ? trailing.Where(t => t.IsKind(SyntaxKind.EndOfLineTrivia)) : trailing));
    }

    /// <summary>The name, as code, of a local, parameter, field or property that can be the value; the exact name first.</summary>
    private static string? ValueInScope(SemanticModel model, SyntaxNode call, string name)
    {
        var position = call.SpanStart;
        return model.LookupSymbols(position)
            .Where(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase) && IsValue(s))
            .OrderBy(s => s.Name != name).ThenBy(s => s is not (ILocalSymbol or IParameterSymbol)).ThenBy(s => s.Name, StringComparer.Ordinal)
            .Select(s => SyntaxFacts.GetKeywordKind(s.Name) is SyntaxKind.None ? s.Name : "@" + s.Name)
            .FirstOrDefault(text => model.GetSpeculativeSymbolInfo(position, SyntaxFactory.ParseExpression(text), SpeculativeBindingOption.BindAsExpression).Symbol is { } bound && IsValue(bound));

        bool IsValue(ISymbol symbol) => symbol switch
        {
            // not one that is declared later, or by this statement
            ILocalSymbol local => IsColumnType(local.Type) && local.DeclaringSyntaxReferences.All(r => r.Span.End <= position),
            IParameterSymbol { RefKind: not RefKind.Out } parameter => IsColumnType(parameter.Type),
            IFieldSymbol field => IsColumnType(field.Type) && IsUsable(field),
            IPropertySymbol { IsIndexer: false, GetMethod: not null } property => IsColumnType(property.Type) && IsUsable(property),
            _ => false
        };

        // An instance member needs an instance: not in a static method, a field initializer or a nested type.
        bool IsUsable(ISymbol member)
        {
            if (member.IsStatic) return true;
            var enclosing = model.GetEnclosingSymbol(position);
            for (; enclosing is IMethodSymbol method; enclosing = enclosing.ContainingSymbol)
            {
                if (method.IsStatic) return false;
            }
            for (var type = enclosing as INamedTypeSymbol; type is not null; type = type.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(type, member.ContainingType)) return true;
            }
            return false;
        }

        // the types a mapper reads are those a parameter can have
        static bool IsColumnType(ITypeSymbol type) => PropertyInfo.GetGetter(PropertyInfo.UnwrapNullable(type)) is not null;
    }

    private static (string Title, SyntaxNode? Original, SyntaxNode? Replacement) Remove(SyntaxNode root, Diagnostic diagnostic, string name)
    {
        // the location runs from the method name to the closing parenthesis
        var start = diagnostic.Location.SourceSpan.Start;
        var call = root.FindToken(start).Parent?.AncestorsAndSelf().OfType<InvocationExpressionSyntax>()
            .FirstOrDefault(i => i.Expression is MemberAccessExpressionSyntax access && access.Name.SpanStart == start);
        if (call?.Expression is not MemberAccessExpressionSyntax { Expression: var receiver, Name.Identifier.ValueText: var method }) return default;
        var title = $"Remove the parameter '{name}'";

        if (method == "WithParameters")
        {
            // the properties of another type can be in use elsewhere
            if (call.ArgumentList.Arguments is not [{ Expression: AnonymousObjectCreationExpressionSyntax values }]) return default;
            var index = values.Initializers.IndexOf(i => NameOf(i) == name);
            if (index < 0) return default;
            if (values.Initializers.Count > 1)
            {
                var removed = values.Initializers[index];
                var remaining = values.Initializers.RemoveAt(index);
                // the space or line before the closing brace
                if (index == remaining.Count && remaining.SeparatorCount < remaining.Count)
                    remaining = remaining.Replace(remaining[index - 1], remaining[index - 1].WithTrailingTrivia(removed.GetTrailingTrivia()));
                return (title, values, values.WithInitializers(remaining));
            }
        }

        var hasComment = receiver.GetTrailingTrivia().Any(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia));
        return (title, call, hasComment ? receiver : receiver.WithTrailingTrivia(call.GetTrailingTrivia()));
    }

    private static string? NameOf(AnonymousObjectMemberDeclaratorSyntax member) => member.NameEquals?.Name.Identifier.ValueText ?? member.Expression switch
    {
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        ConditionalAccessExpressionSyntax { WhenNotNull: MemberBindingExpressionSyntax binding } => binding.Name.Identifier.ValueText,
        _ => null
    };
}
