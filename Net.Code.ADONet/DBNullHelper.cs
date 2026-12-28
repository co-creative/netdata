using System.Globalization;

namespace Net.Code.ADONet;

/// <summary>Converts between null and <see cref="DBNull"/>.</summary>
public static class DBNullHelper
{
    /// <summary>Whether a value is null or <see cref="DBNull"/>.</summary>
    /// <param name="o">The value.</param>
    public static bool IsNull(object? o) => o == null || DBNull.Value.Equals(o);
    /// <summary>A value read from the database, with <see cref="DBNull"/> as null.</summary>
    /// <param name="o">The value read from the database.</param>
    public static object? FromDb(object? o) => IsNull(o) ? null : o;
    /// <summary>A value to send to the database, with null as <see cref="DBNull"/>.</summary>
    /// <param name="o">The value.</param>
    public static object ToDb(object? o) => IsNull(o) ? DBNull.Value : o!;
}

/// <summary>
/// A null whose type is known from the property it comes from. Providers infer the type of a parameter from its value;
/// for a null they guess text, which SQL Server does not convert to varbinary.
/// </summary>
internal static class TypedNull
{
    /// <summary>The parameter value for a null <c>byte[]</c> property.</summary>
    public static readonly object Binary = new();

    /// <summary>The value, or <see cref="Binary"/> when it is a null of type <c>byte[]</c>.</summary>
    public static object? Of(object? value, Type? type) => value is null && type == typeof(byte[]) ? Binary : value;

    /// <summary>Sets the value of a parameter, and the type of a typed null.</summary>
    public static void SetValue(IDataParameter parameter, object? value)
    {
        if (ReferenceEquals(value, Binary))
        {
            parameter.DbType = DbType.Binary;
            value = null;
        }
        parameter.Value = DBNullHelper.ToDb(ForProvider(parameter, value));
    }

    // MySql.Data and System.Data.SQLite do not know DateOnly and TimeOnly, and send the text that ToString gives in the
    // culture of the thread: '27/12/2026', and a time without its seconds. System.Data.SQLite does the same with a
    // DateTimeOffset, and sends a char as a number. Oracle's provider rejects a DateOnly, a TimeOnly, a Guid and an enum;
    // IBM's also a byte.
    private static object? ForProvider(IDataParameter parameter, object? value)
    {
        if (value is not (DateOnly or TimeOnly or DateTimeOffset or char or Guid or Enum or byte))
            return value;
        return (parameter.GetType().Namespace, value) switch
        {
            ("Oracle.ManagedDataAccess.Client", DateOnly date) => date.ToDateTime(TimeOnly.MinValue),
            ("Oracle.ManagedDataAccess.Client", TimeOnly time) => time.ToTimeSpan(),
            // for a RAW(16) column, as it is read
            ("Oracle.ManagedDataAccess.Client", Guid guid) => guid.ToByteArray(),
            ("Oracle.ManagedDataAccess.Client", Enum number) => Convert.ChangeType(number, number.GetTypeCode(), CultureInfo.InvariantCulture),
            ("MySql.Data.MySqlClient", DateOnly date) => date.ToDateTime(TimeOnly.MinValue),
            ("MySql.Data.MySqlClient", TimeOnly time) => time.ToTimeSpan(),
            // the formats of Microsoft.Data.Sqlite
            ("System.Data.SQLite", DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ("System.Data.SQLite", TimeOnly time) => time.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
            ("System.Data.SQLite", DateTimeOffset moment) => moment.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture),
            ("System.Data.SQLite", char character) => character.ToString(),
            // Net.IBM.Data.Db2, and the older IBM.Data.DB2.Core
            ("IBM.Data.Db2" or "IBM.Data.DB2.Core", _) => ForDB2(value),
            _ => value
        };
    }

    private static object ForDB2(object value) => value switch
    {
        DateOnly date => date.ToDateTime(TimeOnly.MinValue),
        TimeOnly time => time.ToTimeSpan(),
        // for a CHAR(16) FOR BIT DATA column, as it is read
        Guid guid => guid.ToByteArray(),
        Enum number => ForDB2(Convert.ChangeType(number, number.GetTypeCode(), CultureInfo.InvariantCulture)),
        byte small => (short)small,
        _ => value
    };
}
