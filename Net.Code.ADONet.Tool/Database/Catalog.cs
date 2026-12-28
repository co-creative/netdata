namespace Net.Code.ADONet.Tool.Database;

/// <summary>A column of a table or view, as the catalog queries return it.</summary>
[MapFromDataRecord]
internal sealed partial record CatalogColumn(string Schema, string Table, string Kind, string Name, string Type, bool? Nullable, bool Generated, int Position);

/// <summary>A column of a primary key.</summary>
[MapFromDataRecord]
internal sealed partial record CatalogKeyColumn(string Schema, string Table, string Name, int Position);

/// <summary>A column of a foreign key.</summary>
[MapFromDataRecord]
internal sealed partial record CatalogReference(string Constraint, string Schema, string Table, string Name, string ReferencedSchema, string ReferencedTable, string ReferencedName, int Position);

internal static class Catalog
{
    /// <summary>For a database whose catalog has other numeric types than the records above; their mappers know the names of the columns.</summary>
    public static readonly DbConfig AnyNumber = new(_ => { }, new MappingConvention(name => name, '@')) { AllowNarrowingConversions = true };

    /// <summary>
    /// Runs the provider's three catalog queries and puts the rows together. The order does not depend on the database's
    /// collation, and foreign keys have no name: SQL Server makes up a different one in every database.
    /// </summary>
    public static async Task<IReadOnlyList<TableInfo>> ReadAsync(IDb db, string columnsSql, string keysSql, string referencesSql, CancellationToken cancellationToken)
    {
        var columns = await db.Sql(columnsSql).AsEnumerableAsync<CatalogColumn>(cancellationToken).ToListAsync(cancellationToken);
        var keys = (await db.Sql(keysSql).AsEnumerableAsync<CatalogKeyColumn>(cancellationToken).ToListAsync(cancellationToken))
            .ToLookup(k => (k.Schema, k.Table));
        var references = (await db.Sql(referencesSql).AsEnumerableAsync<CatalogReference>(cancellationToken).ToListAsync(cancellationToken))
            .ToLookup(r => (r.Schema, r.Table));

        return [.. columns
            .GroupBy(c => (c.Schema, c.Table, c.Kind))
            .OrderBy(t => t.Key.Schema, StringComparer.Ordinal).ThenBy(t => t.Key.Table, StringComparer.Ordinal)
            .Select(t => new TableInfo(t.Key.Schema, t.Key.Table, t.Key.Kind,
                [.. t.OrderBy(c => c.Position).Select(c => new ColumnInfo(c.Name, c.Type, c.Nullable, c.Generated))],
                [.. keys[(t.Key.Schema, t.Key.Table)].OrderBy(k => k.Position).Select(k => k.Name)],
                ForeignKeys(references[(t.Key.Schema, t.Key.Table)])))];
    }

    private static List<ForeignKey> ForeignKeys(IEnumerable<CatalogReference> references) =>
        [.. references
            .GroupBy(r => r.Constraint)
            .Select(k => k.OrderBy(r => r.Position).ToList())
            .Select(k => new ForeignKey([.. k.Select(r => r.Name)], $"{k[0].ReferencedSchema}.{k[0].ReferencedTable}", [.. k.Select(r => r.ReferencedName)]))
            .OrderBy(k => string.Join(",", k.Columns), StringComparer.Ordinal).ThenBy(k => k.References, StringComparer.Ordinal)
            .ThenBy(k => string.Join(",", k.ReferencedColumns), StringComparer.Ordinal)];
}
