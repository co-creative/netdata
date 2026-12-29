using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace Net.Code.ADONet.SourceGenerators.Sql;

/// <summary>
/// Recognises the fluent call chain from <c>IDb.Sql(…)</c> to the method that executes it: the parameters it supplies and
/// the type it reads into. Shared by <c>SqlLiteralAnalyzer</c> and <c>netsql check</c>, which links this file.
/// </summary>
internal static class SqlCallChain
{
    static readonly ImmutableHashSet<string> ExecutionMethods = ImmutableHashSet.Create(
        "AsEnumerable", "Single", "AsMultiResultSet", "AsScalar", "AsNonQuery", "AsReader",
        "AsEnumerableAsync", "SingleAsync", "AsMultiResultSetAsync", "AsScalarAsync", "AsNonQueryAsync", "AsReaderAsync");

    internal static readonly ImmutableHashSet<string> TypedReads = ImmutableHashSet.Create(
        "AsEnumerable", "Single", "AsEnumerableAsync", "SingleAsync");

    internal static readonly ImmutableHashSet<string> MultipleReads = ImmutableHashSet.Create("AsMultiResultSet", "AsMultiResultSetAsync");

    /// <summary>The library's symbols in a compilation that references it.</summary>
    internal sealed class Symbols(INamedTypeSymbol db, IMethodSymbol sql, INamedTypeSymbol builder, INamedTypeSymbol? mapFromDataRecord)
    {
        /// <summary>Null when the compilation does not reference Net.Code.ADONet.</summary>
        public static Symbols? Find(Compilation compilation)
        {
            var db = compilation.GetTypeByMetadataName("Net.Code.ADONet.IDb");
            var builder = compilation.GetTypeByMetadataName("Net.Code.ADONet.CommandBuilder");
            var sql = db?.GetMembers("Sql").OfType<IMethodSymbol>().FirstOrDefault();
            return db is null || builder is null || sql is null
                ? null
                : new Symbols(db, sql, builder, compilation.GetTypeByMetadataName("Net.Code.ADONet.MapFromDataRecordAttribute"));
        }

        public INamedTypeSymbol Builder { get; } = builder;
        public INamedTypeSymbol? MapFromDataRecord { get; } = mapFromDataRecord;

        public bool IsSql(IMethodSymbol method)
        {
            if (method.Name != "Sql" || method.Parameters.Length != 1 || !SymbolEqualityComparer.Default.Equals(method.ReturnType, Builder))
                return false;
            if (SymbolEqualityComparer.Default.Equals(method, sql)) return true;
            // a call on Db (or another IDb implementation) binds to the class method
            return method.ContainingType is { } type && type.AllInterfaces.Contains(db, SymbolEqualityComparer.Default)
                && SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(sql), method);
        }
    }

    internal readonly record struct Supplied(string Name, string Written, Location Location, ITypeSymbol? Type);

    /// <summary>
    /// Follows the chain from <c>Sql(…)</c> up to the execution method. False when the chain is not a single
    /// expression of known calls ending in an execution method, or when a parameter call has an unknown name.
    /// </summary>
    internal static bool TryCollectChain(IInvocationOperation sql, Symbols symbols, out List<Supplied> supplied, out IInvocationOperation execute)
    {
        supplied = [];
        execute = null!;
        IOperation current = sql;
        while (true)
        {
            if (Next(current) is not { } call) return false;
            var method = call.TargetMethod;
            var onBuilder = SymbolEqualityComparer.Default.Equals(method.ContainingType, symbols.Builder);
            if (onBuilder && ExecutionMethods.Contains(method.Name))
            {
                execute = call;
                return true;
            }
            switch (method.Name)
            {
                case "WithTimeout" or "InTransaction" when onBuilder:
                    break;
                case "WithParameter":
                    // any overload with a name: (name, value), (name, value, dbType, size), (name, values, udtTypeName)
                    var name = call.Arguments.FirstOrDefault(a => a.Parameter is { Name: "name", Type.SpecialType: SpecialType.System_String });
                    if (name?.Value.ConstantValue is not { HasValue: true, Value: string written }) return false;
                    var value = call.Arguments.FirstOrDefault(a => a.Parameter?.Name == "value")?.Value;
                    while (value is IConversionOperation { IsImplicit: true } conversion) value = conversion.Operand;
                    supplied.Add(new(Normalize(written), written, CallLocation(call), value?.Type));
                    break;
                case "WithParameters" when onBuilder && method.TypeArguments.Length == 1:
                    if (Properties(method.TypeArguments[0]) is not { } properties) return false;
                    var location = CallLocation(call);
                    supplied.AddRange(properties.Select(p => new Supplied(p.Key, p.Key, location, p.Value)));
                    break;
                default:
                    return false;
            }
            current = call;
        }
    }

    /// <summary>The <c>Sql(…)</c> call at the start of the chain that <paramref name="execute"/> ends, or null when it is
    /// not an execution method on such a chain.</summary>
    internal static IInvocationOperation? FindSql(IInvocationOperation execute, Symbols symbols)
    {
        if (!ExecutionMethods.Contains(execute.TargetMethod.Name) || !SymbolEqualityComparer.Default.Equals(execute.TargetMethod.ContainingType, symbols.Builder)) return null;
        var call = execute;
        while (!symbols.IsSql(call.TargetMethod))
        {
            // the first argument of an extension method
            var receiver = call.Instance ?? (call.TargetMethod.IsExtensionMethod && call.Arguments.Length > 0 ? call.Arguments[0].Value : null);
            while (receiver is IConversionOperation { IsImplicit: true } conversion) receiver = conversion.Operand;
            if (receiver is not IInvocationOperation next) return null;
            call = next;
        }
        return call;
    }

    /// <summary>The invocation that has <paramref name="receiver"/> as its receiver: the instance, or the first
    /// argument of an extension method.</summary>
    static IInvocationOperation? Next(IOperation receiver)
    {
        var parent = receiver.Parent;
        while (parent is IConversionOperation { IsImplicit: true }) { receiver = parent; parent = parent.Parent; }
        if (parent is IInvocationOperation call && call.Instance == receiver) return call;
        if (parent is IArgumentOperation { Parent: IInvocationOperation extension } argument
            && extension.Arguments.Length > 0 && extension.Arguments[0] == argument
            && extension.TargetMethod.IsStatic && extension.Syntax is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access }
            && access.Expression == receiver.Syntax)
            return extension;
        return null;
    }

    static string Normalize(string name) => name.Length > 0 && name[0] is '@' or ':' or '?' ? name.Substring(1) : name;

    /// <summary>From the method name to the closing parenthesis, so that the location is one line in a chain that
    /// spans several.</summary>
    static Location CallLocation(IInvocationOperation call)
    {
        var syntax = call.Syntax;
        if (syntax is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access })
            return Location.Create(syntax.SyntaxTree, TextSpan.FromBounds(access.Name.SpanStart, syntax.Span.End));
        return syntax.GetLocation();
    }

    /// <summary>
    /// The parameters <c>WithParameters</c> binds for the static type, with their types: its public readable instance properties,
    /// inherited ones included. Null unless the runtime type is the static type: an anonymous type, a struct or a
    /// sealed class.
    /// </summary>
    static IReadOnlyDictionary<string, ITypeSymbol>? Properties(ITypeSymbol type)
    {
        var known = type switch
        {
            { IsAnonymousType: true } => true,
            INamedTypeSymbol { TypeKind: TypeKind.Struct, OriginalDefinition.SpecialType: not SpecialType.System_Nullable_T } => true,
            INamedTypeSymbol { TypeKind: TypeKind.Class, IsSealed: true } => true,
            _ => false,
        };
        if (!known) return null;
        var properties = new Dictionary<string, ITypeSymbol>(StringComparer.Ordinal);
        for (var t = type; t is not null; t = t.BaseType)
        {
            foreach (var p in t.GetMembers().OfType<IPropertySymbol>())
            {
                if (!p.IsStatic && !p.IsIndexer && p.GetMethod is { DeclaredAccessibility: Accessibility.Public } && !properties.ContainsKey(p.Name))
                    properties.Add(p.Name, p.Type);
            }
        }
        return properties;
    }

    /// <summary>The <c>[MapFromDataRecord]</c> type the chain reads the given result set into, or null.</summary>
    internal static ITypeSymbol? MappedType(IInvocationOperation execute, int resultSet, Symbols symbols)
    {
        var method = execute.TargetMethod;
        if (symbols.MapFromDataRecord is null || resultSet >= method.TypeArguments.Length) return null;
        var type = method.TypeArguments[resultSet];

        // AsEnumerable(selector), AsMultiResultSet(map1, map2, …)
        var selector = execute.Arguments.FirstOrDefault(a => a.Parameter?.Name is "selector" || a.Parameter?.Name == "map" + (resultSet + 1));
        if (selector is not null)
        {
            // only the generated To<Type> method, passed as a method group
            if (selector.Value is not IDelegateCreationOperation { Target: IMethodReferenceOperation { Method: var target } }
                || !target.IsStatic || target.Name != "To" + type.Name || !MapperInfo.IsMapperName(target.ContainingType?.Name, type)
                || !SymbolEqualityComparer.Default.Equals(target.ReturnType, type))
                return null;
        }

        var mapped = type.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, symbols.MapFromDataRecord));
        return mapped && type.TypeKind is TypeKind.Class or TypeKind.Struct ? type : null;
    }
}
