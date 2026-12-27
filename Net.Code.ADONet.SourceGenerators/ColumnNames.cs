using Microsoft.CodeAnalysis;

namespace Net.Code.ADONet.SourceGenerators
{
    // this one, also in netsql, which links this file and sees Net.Code.ADONet.NamingConvention too
    using NamingConvention = global::NamingConvention;

    /// <summary>
    /// The column names a generated mapper looks up. Pure functions of the symbols, shared by the generator
    /// (GetOrdinal calls and IMapFromDataRecord&lt;T&gt;.Columns) and analyzers that check SQL against a mapped type.
    /// </summary>
    internal static class ColumnNames
    {
        /// <summary>
        /// The column name for <paramref name="property"/>: the name in its <c>[Column]</c> attribute as written, or
        /// else the property name, transformed by <paramref name="convention"/>.
        /// </summary>
        internal static string GetColumnName(IPropertySymbol property, NamingConvention convention)
            => GetExplicitName(property) ?? property.Name.Transform(convention);

        /// <summary>
        /// The <c>ColumnNamingConvention</c> of the type's <c>[MapFromDataRecord]</c> attribute; PascalCase (no
        /// transformation) when it is not set.
        /// </summary>
        internal static NamingConvention GetNamingConvention(ITypeSymbol type) => (
                from a in type.GetAttributes()
                where a.AttributeClass?.Name == "MapFromDataRecordAttribute"
                let columnNamingConvention = (from n in a.NamedArguments
                                              where n.Key == "ColumnNamingConvention"
                                              select n.Value.Value).FirstOrDefault()
                select (NamingConvention?)((int?)columnNamingConvention)
                ).SingleOrDefault() ?? NamingConvention.PascalCase;

        /// <summary>The name in the <c>[Column]</c> attribute; null when there is none.</summary>
        internal static string? GetExplicitName(IPropertySymbol property) =>
            GetAttribute(property, "ColumnAttribute") is { ConstructorArguments: [{ Value: string name }] } ? name : null;

        /// <summary>The attribute with this name on the property, or else on the property that it overrides.</summary>
        internal static AttributeData? GetAttribute(IPropertySymbol property, string name)
        {
            for (var p = property; p is not null; p = p.OverriddenProperty)
            {
                if (p.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == name) is { } attribute) return attribute;
            }
            return null;
        }
    }
}
