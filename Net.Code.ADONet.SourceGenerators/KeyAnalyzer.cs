using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Net.Code.ADONet.SourceGenerators;

/// <summary>
/// ADONET008: a key passed to <c>SelectOne</c> that does not match the key of the type. Its parameter is an <c>object</c>,
/// so the compiler accepts anything. Silent when the static type of the argument does not say what the value is.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class KeyAnalyzer : DiagnosticAnalyzer
{
    internal static readonly DiagnosticDescriptor KeyDoesNotMatch = new(
        id: "ADONET008",
        title: "Key does not match the key of the type",
        messageFormat: "The key of '{0}' is {1}, but the call passes {2}",
        category: "Net.Code.ADONet",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [KeyDoesNotMatch];

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(Analyze, OperationKind.Invocation);
    }

    private static void Analyze(OperationAnalysisContext context)
    {
        var call = (IInvocationOperation)context.Operation;
        var method = call.TargetMethod;
        if (method.Name is not ("SelectOne" or "SelectOneAsync") || method.TypeArguments is not [INamedTypeSymbol type]
            || method.ContainingNamespace?.ToDisplayString() != "Net.Code.ADONet")
            return;
        // the key of a hand-written IMapToTable<T> is not known
        if (!type.GetAttributes().Any(a => a.AttributeClass is { Name: "MapFromDataRecordAttribute", ContainingNamespace.Name: "ADONet" })) return;
        if (call.Arguments.FirstOrDefault(a => a.Parameter?.Name == "key")?.Value is not { } argument) return;
        while (argument is IConversionOperation { IsImplicit: true } conversion) argument = conversion.Operand;
        if (argument.Type is not { } passed) return;

        var keys = new MapperInfo(type).TableColumns.Where(c => c is { IsKey: true, HasGetter: true }).ToList();
        if (keys.Count == 0) return;
        // the item itself, whose static type is enough although it can have derived types
        var isItem = SymbolEqualityComparer.Default.Equals(passed, type) && !keys.Any(k => SymbolEqualityComparer.Default.Equals(k.Type, type));
        if (!isItem && Matches(PropertyInfo.UnwrapNullable(passed), keys)) return;
        var expected = keys.Count == 1 ? Display(keys[0]) : $"({string.Join(", ", keys.Select(Display))})";
        context.ReportDiagnostic(Diagnostic.Create(KeyDoesNotMatch, argument.Syntax.GetLocation(), type.Name, expected,
            passed.IsAnonymousType ? "an anonymous object" : passed.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));

        static string Display(TableColumnInfo key) => $"{key.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)} {key.Name}";
    }

    private static bool Matches(ITypeSymbol passed, List<TableColumnInfo> keys)
    {
        if (passed.IsAnonymousType) return false;
        if (keys.Count == 1) return MayBe(passed, keys[0].Type);
        if (passed is not INamedTypeSymbol { IsTupleType: true, TupleElements: var elements })
            return !IsExact(passed);
        if (elements.Length != keys.Count) return false;
        for (var i = 0; i < keys.Count; i++)
        {
            if (!MayBe(PropertyInfo.UnwrapNullable(elements[i].Type), keys[i].Type)) return false;
        }
        // the names of the keys, all of them, in another order; other names say nothing
        var names = elements.Select(e => e.Name).ToList();
        var expected = keys.Select(k => k.Name).ToList();
        return names.SequenceEqual(expected, StringComparer.OrdinalIgnoreCase)
            || !names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).SequenceEqual(expected.OrderBy(n => n, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
    }

    private static bool MayBe(ITypeSymbol passed, ITypeSymbol key)
        => !IsExact(passed) || !IsExact(key) || SymbolEqualityComparer.Default.Equals(passed, key);

    // a value of the type has exactly that type
    private static bool IsExact(ITypeSymbol type) => type is IArrayTypeSymbol or INamedTypeSymbol { IsSealed: true } or { IsValueType: true, TypeKind: not TypeKind.TypeParameter };
}
