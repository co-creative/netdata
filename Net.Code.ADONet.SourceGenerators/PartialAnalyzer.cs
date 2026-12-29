using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Net.Code.ADONet.SourceGenerators;

/// <summary>
/// ADONET002: a type marked <c>[MapFromDataRecord]</c>, or a type that contains it, is not <c>partial</c>. Not reported by
/// <see cref="MappingGenerator"/>, which knows it too, because a diagnostic of a generator cannot have a code fix.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PartialAnalyzer : DiagnosticAnalyzer
{
    internal static readonly DiagnosticDescriptor NotPartial = new(
        id: "ADONET002",
        title: "Type is not partial",
        messageFormat: "'{0}' is not partial, so '{1}' does not implement IMapFromDataRecord<{1}> and cannot be used with AsEnumerable<T>() or the CRUD helpers; declare '{1}' and every type that contains it partial. {1}Mapper is still generated.",
        category: "Net.Code.ADONet",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [NotPartial];

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        // also in generated code, as the generator, which maps the types in it
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (!MappingGenerator.CanImplementInterface(start.Compilation)) return;
            start.RegisterSymbolAction(Analyze, SymbolKind.NamedType);
        });
    }

    private static void Analyze(SymbolAnalysisContext context)
    {
        // Reported for the type that is not partial, not for the mapped type in it: with the cursor on a type, an editor
        // only runs the analysis of that type.
        var type = (INamedTypeSymbol)context.Symbol;
        if (MapperInfo.IsPartial(type)) return;
        foreach (var mapped in SelfAndNestedTypes(type))
        {
            if (!mapped.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == MappingGenerator.AttributeName)) continue;
            // one diagnostic for each mapped type: for itself, or else the outermost type
            if (!SymbolEqualityComparer.Default.Equals(MapperInfo.SelfAndContainingTypes(mapped).First(t => !MapperInfo.IsPartial(t)), type)) continue;
            // otherwise no mapper is generated, and the generator reports why
            if (new MapperInfo(mapped).CanBeGenerated)
                context.ReportDiagnostic(Diagnostic.Create(NotPartial, type.Locations.FirstOrDefault(), type.Name, mapped.Name));
        }
    }

    private static IEnumerable<INamedTypeSymbol> SelfAndNestedTypes(INamedTypeSymbol type) => type.GetTypeMembers().SelectMany(SelfAndNestedTypes).Prepend(type);
}
