using System.Linq;
using System.Runtime.CompilerServices;

namespace Net.Code.ADONet;

/// <summary>
/// The statements of the CRUD helpers for one type and mapping convention.
/// </summary>
/// <param name="Insert">INSERT statement for one row</param>
/// <param name="Update">UPDATE statement for one row, by key</param>
/// <param name="Delete">DELETE statement for one row, by key</param>
/// <param name="Select">SELECT statement for one row, by key</param>
/// <param name="SelectAll">SELECT statement for all rows</param>
/// <param name="Count">SELECT COUNT(*) statement</param>
public record Query(string Insert, string Update, string Delete, string Select, string SelectAll, string Count);

/// <summary>Writes the statements and the parameters of the CRUD helpers from the generated table mapping of a type.</summary>
internal static class QueryFactory<T> where T : IMapToTable<T>
{
    private static readonly TableMapping<T> Table = T.Table;
    internal static readonly TableColumn<T>[] WrittenColumns = [.. Table.Columns.Where(c => c.Get is not null)];
    private static readonly TableColumn<T>[] KeyColumns = [.. WrittenColumns.Where(c => c.IsKey)];
    private static readonly TableColumn<T>[] NonKeyColumns = [.. WrittenColumns.Where(c => !c.IsKey)];

    // the parameters each statement uses: binding parameters that are not used in the statement
    // (e.g. a database-generated key on INSERT) is rejected by some providers (Oracle with BindByName)
    private static readonly TableColumn<T>[] InsertColumns = [.. WrittenColumns.Where(c => !c.IsGenerated)];
    private static readonly TableColumn<T>[] UpdateColumns = [.. NonKeyColumns, .. KeyColumns];

    internal static IEnumerable<IEnumerable<(string name, object? value)>> InsertParameters(IEnumerable<T> items) => ParameterSets(items, InsertColumns);
    internal static IEnumerable<IEnumerable<(string name, object? value)>> UpdateParameters(IEnumerable<T> items) => ParameterSets(items, UpdateColumns);
    internal static IEnumerable<IEnumerable<(string name, object? value)>> DeleteParameters(IEnumerable<T> items) => ParameterSets(items, KeyColumns);

    private static IEnumerable<IEnumerable<(string name, object? value)>> ParameterSets(IEnumerable<T> items, TableColumn<T>[] columns)
        => items.Select(item => columns.Select(c => (c.Property, TypedNull.Of(c.Get!(item), c.Type))));

    /// <summary>The key parameters for a key value, or for a tuple with the values of a composite key.</summary>
    internal static (string name, object value)[] ToKey(object key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (KeyColumns is [var single])
        {
            if (single.Type.IsInstanceOfType(key))
                return [(single.Property, key)];
        }
        else if (key is ITuple tuple && tuple.Length == KeyColumns.Length)
        {
            var values = new (string, object)[KeyColumns.Length];
            var i = 0;
            for (; i < values.Length && KeyColumns[i].Type.IsInstanceOfType(tuple[i]); i++)
                values[i] = (KeyColumns[i].Property, tuple[i]!);
            if (i == values.Length)
                return values;
        }
        var expected = string.Join(", ", KeyColumns.Select(k => $"{k.Property} [{k.Type.Name}]"));
        var actual = key is ITuple t
            ? $"({string.Join(", ", Enumerable.Range(0, t.Length).Select(i => t[i]?.GetType().Name ?? "null"))})"
            : key.GetType().Name;
        throw new InvalidOperationException(
            $"Incompatible key value for {typeof(T).Name}. Expected: {expected} "
            + (KeyColumns.Length == 1 ? "(the key value itself)" : "(a tuple with these values, in this order)")
            + $" but was: {actual}");
    }

    internal static string SELECTALL(MappingConvention convention) => Get(convention).SelectAll;
    internal static string SELECTONE(MappingConvention convention) => WithKey(convention).Select;
    internal static string INSERT(MappingConvention convention) => Get(convention).Insert;
    internal static string UPDATE(MappingConvention convention) => NonKeyColumns.Length > 0
        ? WithKey(convention).Update
        : throw new InvalidOperationException($"{typeof(T).Name} has only key properties, so there is nothing to update.");
    internal static string DELETE(MappingConvention convention) => WithKey(convention).Delete;
    internal static string COUNT(MappingConvention convention) => Get(convention).Count;

    private static Query WithKey(MappingConvention convention) => KeyColumns.Length > 0
        ? Get(convention)
        : throw new InvalidOperationException($"{typeof(T).Name} has no key property. Mark a property that has a column [Key], or name it Id or {typeof(T).Name}Id.");

    private static readonly ConcurrentDictionary<MappingConvention, Query> cache = new();

    internal static Query Get(MappingConvention convention) => cache.GetOrAddBounded(convention, Create);
    internal static int CacheCount => cache.Count;

    // an explicit name is used as written: the convention is for names derived from .NET names
    internal static string TableName(MappingConvention convention) => Table.Name ?? convention.ToDb(typeof(T).Name);
    internal static string ColumnName(TableColumn<T> column, MappingConvention convention) => column.Name ?? convention.ToDb(column.Property);

    private static Query Create(MappingConvention convention)
    {
        string Name(TableColumn<T> c) => ColumnName(c, convention);
        string Assign(TableColumn<T> c) => $"{Name(c)} = {convention.Parameter(c.Property)}";

        var insertColumns = string.Join(", ", InsertColumns.Select(Name));
        var insertValues = string.Join(", ", InsertColumns.Select(c => convention.Parameter(c.Property)));
        var whereClause = string.Join(" AND ", KeyColumns.Select(Assign));
        var updateColumns = string.Join(", ", NonKeyColumns.Select(Assign));
        var allColumns = string.Join(", ", Table.Columns.Select(Selected));
        var tableName = TableName(convention);

        return new Query(
            $"INSERT INTO {tableName} ({insertColumns}) VALUES ({insertValues})",
            $"UPDATE {tableName} SET {updateColumns} WHERE {whereClause}",
            $"DELETE FROM {tableName} WHERE {whereClause}",
            $"SELECT {allColumns} FROM {tableName} WHERE {whereClause}",
            $"SELECT {allColumns} FROM {tableName}",
            $"SELECT COUNT(*) FROM {tableName}");

        // The mapper looks a column up by the name that ColumnNamingConvention of [MapFromDataRecord] gives it, ignoring
        // case. Where the database's convention gives another name, the alias makes the two meet.
        string Selected(TableColumn<T> c) => c.MappedName is null || string.Equals(c.MappedName, Name(c), StringComparison.OrdinalIgnoreCase)
            ? Name(c)
            : $"{Name(c)} AS {c.MappedName}";
    }
}
