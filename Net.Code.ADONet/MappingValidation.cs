namespace Net.Code.ADONet;

/// <summary>
/// Checks a result's columns against the columns a type maps, before the first row. Uses only the reader's
/// names and field types and the given column metadata: no reflection, so it is AOT-safe.
/// </summary>
internal static partial class MappingValidation
{
    /// <summary>
    /// Throws <see cref="MappingException"/> when a column in <paramref name="columns"/> is not in the result, or
    /// (when <paramref name="checkTypes"/> is set) its field type cannot be read into the property type.
    /// A reader without a result set (<c>FieldCount</c> 0) is not checked: there are no rows to read.
    /// </summary>
    /// <param name="reader">the reader, positioned before the first row of the result set</param>
    /// <param name="targetType">the type the rows are read into</param>
    /// <param name="columns">the columns the type maps</param>
    /// <param name="checkTypes">whether field types are checked (not for SQLite)</param>
    /// <param name="commandText">the command text, for the message</param>
    /// <param name="allowNarrowing">
    /// whether a numeric column that does not always fit the property is accepted: for Oracle
    /// </param>
    internal static void Check(IDataRecord reader, Type targetType, IReadOnlyList<MappedColumn> columns, bool checkTypes, string? commandText, bool allowNarrowing)
    {
        var fieldCount = reader.FieldCount;
        if (fieldCount == 0)
            return;

        // first occurrence wins, as with GetOrdinal; results can repeat names (joins) or have empty ones
        var names = new string[fieldCount];
        var exact = new Dictionary<string, int>(fieldCount, StringComparer.Ordinal);
        var ignoreCase = new Dictionary<string, int>(fieldCount, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < fieldCount; i++)
        {
            names[i] = reader.GetName(i) ?? string.Empty;
            exact.TryAdd(names[i], i);
            ignoreCase.TryAdd(names[i], i);
        }

        var mapped = new bool[fieldCount];
        List<string>? missing = null;
        List<ColumnTypeMismatch>? mismatches = null;
        foreach (var column in columns)
        {
            var ordinal = Find(column.Name);
            if (ordinal < 0)
            {
                (missing ??= []).Add(column.Name);
                continue;
            }
            mapped[ordinal] = true;
            if (checkTypes && FieldType(reader, ordinal) is { } fieldType && !(IsCompatible(fieldType, column.Type) && (allowNarrowing || !IsNarrowing(fieldType, column.Type))
                    && IsReadableDate(fieldType, column.Type, DataRecordGetterExtensions.ConvertsValues(reader))))
                (mismatches ??= []).Add(new(names[ordinal], fieldType, Nullable.GetUnderlyingType(column.Type) ?? column.Type));
        }

        if (missing is null && mismatches is null)
            return;

        var unmapped = names.Where((name, i) => !mapped[i] && name.Length > 0).ToList();
        throw new MappingException(targetType, missing ?? [], mismatches ?? [], unmapped, commandText);

        int Find(string name) => exact.TryGetValue(name, out var i) || ignoreCase.TryGetValue(name, out i) ? i : -1;
    }

    // Some providers might not report a field type before the first row: then the type is unknown, and compatible.
    private static Type? FieldType(IDataRecord reader, int ordinal)
    {
        try
        {
            return reader.GetFieldType(ordinal);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
