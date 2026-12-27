using Microsoft.CodeAnalysis;

namespace Net.Code.ADONet.SourceGenerators.Sql;

/// <summary>The column names a generated mapper reads, from the generator's own model (<see cref="MapperInfo"/>), so the
/// analyzer and the generated <c>GetOrdinal</c> calls cannot disagree.</summary>
internal static class MappedColumns
{
    /// <summary>The column names, or null when the generator generates no mapper for the type: an unsupported property
    /// (ADONET001), or a record that cannot be created through its constructor (ADONET006).</summary>
    public static IReadOnlyList<string>? Of(ITypeSymbol type)
    {
        if (new MapperInfo(type).Properties is not { } properties || properties.Any(p => p.Getter is null)) return null;
        // ColumnName already has [Column] and the naming convention applied
        return properties.Select(p => p.ColumnName).ToList();
    }
}
