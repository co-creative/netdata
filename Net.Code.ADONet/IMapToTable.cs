namespace Net.Code.ADONet;

/// <summary>
/// Implemented by the source generator for types marked with <see cref="MapFromDataRecordAttribute"/> that are declared
/// <c>partial</c>: the table, key and columns of <typeparamref name="T"/>, for the CRUD helpers and bulk copy, without reflection.
/// </summary>
/// <typeparam name="T">the type itself</typeparam>
public interface IMapToTable<T> : IMapFromDataRecord<T> where T : IMapToTable<T>
{
    /// <summary>The table of the type. The library reads it once.</summary>
    static abstract TableMapping<T> Table { get; }
}

/// <summary>The table that a type is written to and read from.</summary>
/// <typeparam name="T">the mapped type</typeparam>
/// <param name="columns">the columns of the table</param>
public sealed class TableMapping<T>(IReadOnlyList<TableColumn<T>> columns)
{
    /// <summary>The name in <c>[Table]</c>, used as written; null when the naming convention of the database gives it.</summary>
    public string? Name { get; init; }

    /// <summary>The columns: first those of a record's constructor parameters, then the properties of a base class before the type's own. The key columns are in the order of the values of a composite key.</summary>
    public IReadOnlyList<TableColumn<T>> Columns { get; } = columns;
}

/// <summary>A column of a table, and the property that has its value.</summary>
/// <typeparam name="T">the mapped type</typeparam>
/// <param name="property">the name of the property</param>
/// <param name="type">the type of the property, without <see cref="System.Nullable{T}"/></param>
public sealed class TableColumn<T>(string property, Type type)
{
    /// <summary>The name of the property; also the name of its parameter.</summary>
    public string Property { get; } = property;

    /// <summary>The type of the property, without <see cref="System.Nullable{T}"/>.</summary>
    public Type Type { get; } = type;

    /// <summary>The name in <c>[Column]</c>, used as written; null when the naming convention of the database gives it.</summary>
    public string? Name { get; init; }

    /// <summary>The column name that <see cref="IMapFromDataRecord{T}.Map(IDataRecord)"/> reads; null when it does not read this column.</summary>
    public string? MappedName { get; init; }

    /// <summary>Whether the column is the key, or a part of it.</summary>
    public bool IsKey { get; init; }

    /// <summary>Whether the database generates the value, so that it is not written.</summary>
    public bool IsGenerated { get; init; }

    /// <summary>Reads the property; null when it has no getter, and the column is only read.</summary>
    public Func<T, object?>? Get { get; init; }
}
