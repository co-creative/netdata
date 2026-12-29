using System.Collections.Immutable;
using System.Composition;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.CodeAnalysis.Text;

using Net.Code.ADONet.SourceGenerators;

namespace Net.Code.ADONet.CodeFixes;

/// <summary>
/// Gives a type its generated mapper: adds <c>[MapFromDataRecord]</c>, and <c>partial</c> to the type and the types that
/// contain it. For ADONET002, and for the compiler's CS0311 and CS0315 on <c>IMapFromDataRecord&lt;T&gt;</c> and
/// <c>IMapToTable&lt;T&gt;</c>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(MappedTypeCodeFix)), Shared]
public sealed class MappedTypeCodeFix : CodeFixProvider
{
    private const string Title = "Generate a mapper: add [MapFromDataRecord] and partial";
    private const string PartialTitle = "Declare the type, and the types that contain it, partial";

    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ["ADONET002", "CS0311", "CS0315"];

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => FixAll.Instance;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        foreach (var diagnostic in context.Diagnostics)
        {
            var edits = new Edits();
            await edits.AddAsync(context.Document, diagnostic, context.CancellationToken).ConfigureAwait(false);
            if (edits.IsEmpty) continue;
            var solution = context.Document.Project.Solution;
            context.RegisterCodeFix(CodeAction.Create(diagnostic.Id == "ADONET002" ? PartialTitle : Title,
                cancellationToken => edits.ApplyAsync(solution, cancellationToken), nameof(MappedTypeCodeFix)), diagnostic);
        }
    }

    /// <summary>
    /// Many calls can use one type. The batch fixer would edit its declaration for each of them, so collect the declarations
    /// first, and edit each once.
    /// </summary>
    private sealed class FixAll : FixAllProvider
    {
        public static readonly FixAll Instance = new();

        public override async Task<CodeAction?> GetFixAsync(FixAllContext context)
        {
            var edits = new Edits();
            var refused = false;
            var projects = context.Scope is FixAllScope.Solution ? context.Solution.Projects : [context.Project];
            foreach (var project in projects.Where(p => p.Language == LanguageNames.CSharp))
            {
                var diagnostics = context is { Scope: FixAllScope.Document, Document: { } only }
                    ? await context.GetDocumentDiagnosticsAsync(only).ConfigureAwait(false)
                    : await context.GetAllDiagnosticsAsync(project).ConfigureAwait(false);
                foreach (var diagnostic in diagnostics)
                {
                    if (project.GetDocument(diagnostic.Location.SourceTree) is { } document
                        && !await edits.AddAsync(document, diagnostic, context.CancellationToken).ConfigureAwait(false))
                        refused |= context.DiagnosticIds.Contains(diagnostic.Id);
                }
            }
            // dotnet format runs this for each ID, with the diagnostics of all IDs from before the first run: that one fixes them
            // all, and there is nothing to do in the others. It says that it cannot fix an ID when this returns null.
            return edits.IsEmpty && refused ? null : CodeAction.Create(Title, cancellationToken => edits.ApplyAsync(context.Solution, cancellationToken), nameof(MappedTypeCodeFix));
        }
    }

    /// <summary>The declarations to edit, each once.</summary>
    private sealed class Edits
    {
        // whether the declaration gets the attribute; it gets partial when it does not have it
        private readonly Dictionary<(DocumentId Document, TextSpan Declaration), bool> _declarations = [];

        public bool IsEmpty => _declarations.Count == 0;

        /// <summary>False when a type lacks a mapper and this fix cannot give it one.</summary>
        public async Task<bool> AddAsync(Document document, Diagnostic diagnostic, CancellationToken cancellationToken)
        {
            if (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root
                || await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is not { } model) return false;
            var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            if (diagnostic.Id == "ADONET002")
            {
                // The location can be a containing type; the mapped types in it say which other types need partial.
                foreach (var declaration in node.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().Take(1).SelectMany(d => d.DescendantNodesAndSelf().OfType<TypeDeclarationSyntax>()))
                {
                    if (model.GetDeclaredSymbol(declaration, cancellationToken) is { } declared && IsMapped(declared))
                        Add(document.Project, declared, cancellationToken);
                }
                return true;
            }
            var added = true;
            foreach (var type in TypesWithoutMapper(model, node, cancellationToken))
                added &= Add(document.Project, type, cancellationToken);
            return added;
        }

        private bool Add(Project user, INamedTypeSymbol type, CancellationToken cancellationToken)
        {
            // otherwise the edit gives another error, ADONET001 or ADONET006
            if (!new MapperInfo(type).CanBeGenerated) return false;
            var edits = new List<((DocumentId, TextSpan) Key, bool Attribute)>();
            foreach (var t in MapperInfo.SelfAndContainingTypes(type))
            {
                var addAttribute = SymbolEqualityComparer.Default.Equals(t, type) && !IsMapped(type);
                if (!addAttribute && MapperInfo.IsPartial(t)) continue;
                var found = false;
                foreach (var reference in t.DeclaringSyntaxReferences)
                {
                    // null for the output of a generator, and for a type that is not in the solution
                    if (user.Solution.GetDocument(reference.SyntaxTree) is not { } declaring || declaring is SourceGeneratedDocument) continue;
                    if (reference.GetSyntax(cancellationToken) is not TypeDeclarationSyntax || !HasGenerator(declaring.Project, user)) continue;
                    edits.Add(((declaring.Id, reference.Span), addAttribute));
                    found = true;
                    break;
                }
                if (!found) return false;
            }
            foreach (var (key, attribute) in edits)
                _declarations[key] = attribute || (_declarations.TryGetValue(key, out var other) && other);
            return true;
        }

        // A project can see the attribute through a project reference, without the generator of the package.
        private static bool HasGenerator(Project declaring, Project user) => declaring.Id == user.Id
            || declaring.AnalyzerReferences.Any(r => r.GetGenerators(LanguageNames.CSharp).Any(g => g.GetGeneratorType().FullName == typeof(MappingGenerator).FullName));

        public async Task<Solution> ApplyAsync(Solution solution, CancellationToken cancellationToken)
        {
            foreach (var document in _declarations.GroupBy(d => d.Key.Document))
            {
                if (await solution.GetDocument(document.Key)!.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root) continue;
                var attributes = document.ToDictionary(d => d.Key.Declaration, d => d.Value);
                var declarations = root.DescendantNodes().OfType<TypeDeclarationSyntax>().Where(d => attributes.ContainsKey(d.Span)).ToList();
                var newLine = root.DescendantTrivia().FirstOrDefault(t => t.IsKind(SyntaxKind.EndOfLineTrivia));
                if (newLine == default) newLine = SyntaxFactory.LineFeed;
                // nested declarations: 'edited' has the edits inside it
                root = root.ReplaceNodes(declarations, (original, edited) => Edit(edited, attributes[original.Span], newLine));
                solution = solution.WithDocumentSyntaxRoot(document.Key, root);
                if (attributes.ContainsValue(true))
                    solution = (await ImportAdder.AddImportsAsync(solution.GetDocument(document.Key)!, Simplifier.AddImportsAnnotation, cancellationToken: cancellationToken).ConfigureAwait(false)).Project.Solution;
            }
            return solution;
        }
    }

    private static TypeDeclarationSyntax Edit(TypeDeclarationSyntax declaration, bool addAttribute, SyntaxTrivia newLine)
    {
        var leading = declaration.GetLeadingTrivia();
        declaration = declaration.WithoutLeadingTrivia();
        if (!declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
        {
            // without modifiers, the keyword is first: after the attributes it has the indentation
            var before = declaration.Modifiers.Count == 0 ? declaration.Keyword.LeadingTrivia : default;
            if (declaration.Modifiers.Count == 0) declaration = declaration.WithKeyword(declaration.Keyword.WithLeadingTrivia());
            declaration = declaration.AddModifiers(SyntaxFactory.Token(before, SyntaxKind.PartialKeyword, [SyntaxFactory.Space]));
        }
        if (addAttribute)
        {
            var indentation = leading.LastOrDefault() is { RawKind: (int)SyntaxKind.WhitespaceTrivia } space ? SyntaxFactory.TriviaList(space) : default;
            // ApplyAsync adds the using, and the code action shortens the name.
            var name = SyntaxFactory.ParseName("global::" + MappingGenerator.AttributeName).WithAdditionalAnnotations(Simplifier.AddImportsAnnotation, Simplifier.Annotation);
            var attribute = SyntaxFactory.AttributeList([SyntaxFactory.Attribute(name)]).WithTrailingTrivia(newLine);
            declaration = declaration.WithLeadingTrivia(indentation);
            declaration = declaration.WithAttributeLists(declaration.AttributeLists.Insert(0, attribute));
        }
        return declaration.WithLeadingTrivia(leading);
    }

    private static bool IsMapped(INamedTypeSymbol type) => type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == MappingGenerator.AttributeName);

    /// <summary>The type arguments that lack one of the two interfaces of a generated mapper.</summary>
    private static IEnumerable<INamedTypeSymbol> TypesWithoutMapper(SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
    {
        // for a generic type, the error is on the type argument
        if (node.Parent is TypeArgumentListSyntax { Parent: GenericNameSyntax generic }) node = generic;
        var info = model.GetSymbolInfo(node, cancellationToken);
        if (info.Symbol is null && info.CandidateSymbols.IsEmpty && node.FirstAncestorOrSelf<InvocationExpressionSyntax>() is { } call)
            info = model.GetSymbolInfo(call, cancellationToken);
        var symbols = info.Symbol is { } symbol ? [symbol] : info.CandidateSymbols;
        return symbols.SelectMany(s => s switch
        {
            IMethodSymbol method => Violations(method.TypeParameters, method.TypeArguments),
            INamedTypeSymbol type => Violations(type.TypeParameters, type.TypeArguments),
            _ => []
        }).Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default);
    }

    private static IEnumerable<INamedTypeSymbol> Violations(ImmutableArray<ITypeParameterSymbol> parameters, ImmutableArray<ITypeSymbol> arguments)
    {
        for (var i = 0; i < parameters.Length; i++)
        {
            if (arguments[i] is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } type
                && parameters[i].ConstraintTypes.OfType<INamedTypeSymbol>().FirstOrDefault(IsMapperInterface) is { } constraint
                && !type.AllInterfaces.Any(x => SymbolEqualityComparer.Default.Equals(x.OriginalDefinition, constraint.OriginalDefinition)))
                yield return type;
        }
    }

    private static bool IsMapperInterface(INamedTypeSymbol type)
        => type is { Name: "IMapFromDataRecord" or "IMapToTable", Arity: 1 } && type.ContainingNamespace.ToDisplayString() == "Net.Code.ADONet";
}
