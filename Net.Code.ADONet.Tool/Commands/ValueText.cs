using System.Collections;
using System.Data.Common;
using System.Globalization;

using Oracle.ManagedDataAccess.Types;

namespace Net.Code.ADONet.Tool.Commands;

/// <summary>Turns the values of a row into text that is the same in every culture.</summary>
internal static class ValueText
{
    /// <summary>The value of a column as text, and whether it is a number; null for <c>NULL</c>.</summary>
    public static (string? Text, bool IsNumber) Read(DbDataReader reader, int column)
    {
        if (reader.IsDBNull(column)) return (null, false);
        object value;
        try
        {
            value = reader.GetValue(column);
        }
        catch (Exception e) when (e is not (DbException or OperationCanceledException))
        {
            // a number of Oracle with more digits than a decimal, or a type of the database that needs another package
            return ProviderText(reader, column);
        }
        if (value is DateTime date && IsDate(reader, column)) value = DateOnly.FromDateTime(date);
        return (Format(value), value is byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal);
    }

    private static (string Text, bool IsNumber) ProviderText(DbDataReader reader, int column)
    {
        try
        {
            var value = reader.GetProviderSpecificValue(column);
            // it has the decimal comma of the machine, whatever the culture is, and no other separators
            if (value is OracleDecimal number) return (number.ToString().Replace(',', '.'), true);
            if (value.ToString() is { } text) return (text, false);
        }
        catch (Exception e) when (e is not (DbException or OperationCanceledException))
        {
            // the message below says it for both attempts
        }
        throw new NetsqlException($"netsql cannot show the values of column '{reader.GetName(column)}'; convert them to text in the SQL.");
    }

    // most drivers give a date as a DateTime; the DATE of Oracle has a time
    private static bool IsDate(DbDataReader reader, int column)
        => reader.GetDataTypeName(column).Equals("date", StringComparison.OrdinalIgnoreCase) && !reader.GetType().Name.StartsWith("Oracle", StringComparison.Ordinal);

    internal static string Format(object value) => value switch
    {
        string s => s,
        bool b => b ? "true" : "false",
        byte[] bytes => "0x" + Convert.ToHexString(bytes),
        DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        DateTimeOffset d => d.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly t => t.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        // an array of PostgreSQL
        IEnumerable items => $"{{{string.Join(",", items.Cast<object?>().Select(i => i is null or DBNull ? "NULL" : Format(i)))}}}",
        _ => value.ToString() ?? "",
    };
}
