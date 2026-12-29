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
        var type = (INamedTypeSymbol)context.Symbol;
        if (!type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == MappingGenerator.AttributeName)) return;
        var mapper = new MapperInfo(type);
        // no mapper is generated then, and the generator reports why
        if (!mapper.CanBeGenerated || mapper.NotPartial is not [var (name, location), ..]) return;
        context.ReportDiagnostic(Diagnostic.Create(NotPartial, location, name, mapper.Name));
    }
}
