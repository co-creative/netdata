using System.Collections;
using System.Data.Common;
using System.Globalization;
using System.Reflection;

using MySqlConnector;

using Net.Code.ADONet.SourceGenerators.Sql;

namespace Net.Code.ADONet.Tool.Database;

/// <summary>
/// MySQL. A query is described by preparing it: the server answers <c>COM_STMT_PREPARE</c> with the parameters and columns,
/// and does not run anything until <c>COM_STMT_EXECUTE</c>, which the tool never sends.
/// </summary>
internal sealed class MySqlDatabase(ConnectionSettings settings) : IDatabase
{
    // the database of the connection, or all of them when it names none
    private const string UserTables = "t.table_schema = COALESCE(DATABASE(), t.table_schema) AND t.table_schema NOT IN ('mysql', 'information_schema', 'performance_schema', 'sys')";

    private const string ColumnsSql = $"""
        SELECT t.table_schema AS `Schema`, t.table_name AS `Table`, CASE WHEN t.table_type LIKE '%VIEW' THEN 'view' ELSE 'table' END AS `Kind`,
            c.column_name AS `Name`, CAST(c.column_type AS CHAR) AS `Type`, c.is_nullable = 'YES' AS `Nullable`,
            c.extra LIKE '%auto_increment%' OR c.extra LIKE '%VIRTUAL GENERATED%' OR c.extra LIKE '%STORED GENERATED%' AS `Generated`, c.ordinal_position AS `Position`
        FROM information_schema.tables t
        JOIN information_schema.columns c ON c.table_schema = t.table_schema AND c.table_name = t.table_name
        WHERE {UserTables}
        """;

    private const string KeysSql = $"""
        SELECT t.table_schema AS `Schema`, t.table_name AS `Table`, t.column_name AS `Name`, t.ordinal_position AS `Position`
        FROM information_schema.key_column_usage t
        WHERE t.constraint_name = 'PRIMARY' AND {UserTables}
        """;

    private const string ReferencesSql = $"""
        SELECT t.constraint_name AS `Constraint`, t.table_schema AS `Schema`, t.table_name AS `Table`, t.column_name AS `Name`,
            t.referenced_table_schema AS `ReferencedSchema`, t.referenced_table_name AS `ReferencedTable`, t.referenced_column_name AS `ReferencedName`, t.ordinal_position AS `Position`
        FROM information_schema.key_column_usage t
        WHERE t.referenced_table_name IS NOT NULL AND {UserTables}
        """;

    private static readonly HashSet<string> Creates = new(StringComparer.OrdinalIgnoreCase) { "CREATE" };

    private const int NotNullFlag = 1, UnsignedFlag = 32, EnumFlag = 256, SetFlag = 2048;

    public async Task<IReadOnlyList<TableInfo>> GetTablesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var db = new Db(connection, Catalog.AnyNumber);
        try
        {
            return await Catalog.ReadAsync(db, ColumnsSql, KeysSql, ReferencesSql, cancellationToken);
        }
        catch (MySqlException e)
        {
            throw new NetsqlException($"Reading the schema failed: {settings.Redact(e.Message)}");
        }
    }

    /// <summary>MySQL never asks: where it cannot deduce a type, it takes text.</summary>
    public string? ParameterType(string csharpType) => null;

    public async Task<DbConnection> ConnectAsync(CancellationToken cancellationToken) => await OpenAsync(cancellationToken);

    public string Explain(Exception e) => settings.Redact(e.Message);

    public async Task<QueryDescription> DescribeAsync(string sql, IReadOnlyDictionary<string, string> parameterTypes, CancellationToken cancellationToken)
    {
        var text = SqlText.Parse(sql);
        // when it prepares, the driver makes a parameter of it
        if (!text.DeclaredVariables.IsEmpty) throw new SqlNotAnalyzedException($"The SQL uses a user variable (@{text.DeclaredVariables.Order(StringComparer.Ordinal).First()}).");
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new MySqlCommand(sql, connection);
        foreach (var name in text.ParameterNames) command.Parameters.AddWithValue("@" + name, DBNull.Value);
        try
        {
            await command.PrepareAsync(cancellationToken);
        }
        catch (MySqlException e)
        {
            throw Translate(e, text);
        }

        var prepared = Prepared.Read(command);
        var types = prepared.SelectMany(s => s.Parameters).Select(p => TypeOf(p, isParameter: true).Type).ToList();
        // the server does not know the names, but has them in the same order; ? has none
        var isNamed = types.Count == text.Parameters.Length;
        var parameters = text.ParametersWith(parameterTypes)
            .Select(p => p.Type == QueryColumn.Unknown && isNamed
                ? p with { Type = types[text.Parameters.ToList().FindIndex(o => o.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase))] }
                : p)
            .ToList();
        List<QueryColumn> columns = [.. (prepared.FirstOrDefault(s => s.Columns.Count > 0)?.Columns ?? []).Select(c =>
        {
            var (type, csharpType) = TypeOf(c, isParameter: false);
            return new QueryColumn(c.Name, type, csharpType, (c.Flags & NotNullFlag) == 0);
        })];
        // MySQL has escapes with a backslash in a string, which the reader of the select list does not know
        var hasEscapes = sql.Contains('\\', StringComparison.Ordinal);
        return new QueryDescription(parameters, hasEscapes ? [.. columns.Select(c => c with { Nullable = c.Nullable is false ? false : null })] : Nullability.CorrectOrUnknown(text, columns));
    }

    /// <summary>The name of the type, and the C# type that a mapper reads it into.</summary>
    private static (string Type, string? CSharpType) TypeOf(Prepared.Definition d, bool isParameter)
    {
        var unsigned = (d.Flags & UnsignedFlag) != 0;
        var suffix = unsigned ? " unsigned" : "";
        // the length is in bytes, of four for a character; that of a parameter means nothing
        var isText = d.CharacterSet.StartsWith("Utf8Mb4", StringComparison.Ordinal);
        string WithLength(string name) => isParameter ? name : string.Create(CultureInfo.InvariantCulture, $"{name}({(isText ? d.Length / 4 : d.Length)})");
        if ((d.Flags & EnumFlag) != 0) return ("enum", "string");
        if ((d.Flags & SetFlag) != 0) return ("set", "string");
        return d.Type switch
        {
            // MySQL's drivers read a tinyint(1) as bool
            "Tiny" when d.Length == 1 && !unsigned && !isParameter => ("tinyint(1)", "bool"),
            "Tiny" => ("tinyint" + suffix, unsigned ? "byte" : "short"),
            "Short" => ("smallint" + suffix, unsigned ? "int" : "short"),
            "Int24" => ("mediumint" + suffix, "int"),
            "Long" => ("int" + suffix, unsigned ? "long" : "int"),
            "Longlong" => ("bigint" + suffix, unsigned ? "decimal" : "long"),
            "Year" => ("year", "int"),
            "Float" => ("float", "float"),
            "Double" => ("double", "double"),
            "Decimal" or "NewDecimal" => (isParameter ? "decimal" : string.Create(CultureInfo.InvariantCulture, $"decimal({d.Length - (d.Decimals > 0 ? 1u : 0u) - (unsigned ? 0u : 1u)},{d.Decimals})") + suffix, "decimal"),
            "Date" or "NewDate" => ("date", "DateOnly"),
            "Time" => ("time", "TimeOnly"),
            "DateTime" => ("datetime", "DateTime"),
            "Timestamp" => ("timestamp", "DateTime"),
            "Bit" => ($"bit({d.Length})", d.Length == 1 ? "bool" : null),
            "Json" => ("json", "string"),
            // MySQL's drivers read a char(36) as Guid
            "String" when isText && d.Length == 36 * 4 => ("char(36)", "Guid"),
            "String" => isText ? (WithLength("char"), "string") : (WithLength("binary"), "byte[]"),
            "VarString" or "VarChar" => isText ? (WithLength("varchar"), "string") : (WithLength("varbinary"), "byte[]"),
            "TinyBlob" or "Blob" or "MediumBlob" or "LongBlob" => isText ? ("text", "string") : ("blob", "byte[]"),
            "Null" => ("null", null),
            _ => (d.Type.ToLowerInvariant(), null),
        };
    }

    private NetsqlException Translate(MySqlException e, SqlText sql)
    {
        var message = settings.Redact(e.Message);
        return e.ErrorCode switch
        {
            MySqlErrorCode.TableAccessDenied or MySqlErrorCode.ColumnAccessDenied or MySqlErrorCode.DatabaseAccessDenied
                or (MySqlErrorCode)1227 or (MySqlErrorCode)1370 => new SqlNotAnalyzedException($"The login has no permission: {message}"),
            // nothing is executed, so an earlier statement did not create it
            MySqlErrorCode.NoSuchTable when sql.StatementCount > 1 && sql.HasWord(Creates) => new SqlNotAnalyzedException($"The SQL creates a table before it uses it: {message}"),
            MySqlErrorCode.UnsupportedPreparedStatement => new SqlNotAnalyzedException(message),
            MySqlErrorCode.UnableToConnectToHost or MySqlErrorCode.CommandTimeoutExpired or MySqlErrorCode.ServerShutdown => new NetsqlException($"The database did not answer: {message}"),
            // an error of the server has a state
            _ => e.SqlState is null ? new NetsqlException($"The database did not answer: {message}") : new SqlRejectedException(message),
        };
    }

    private async Task<MySqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        // without these, the driver refuses a user variable, and does nothing to prepare
        var builder = new MySqlConnectionStringBuilder(settings.ConnectionString) { AllowUserVariables = true, IgnorePrepare = false, Pooling = false };
        var connection = new MySqlConnection(builder.ConnectionString);
        try
        {
            await Databases.OpenAsync(connection, settings, cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// What the server said about a prepared statement. MySqlConnector has no public way to it: the alternative, a reader with
    /// <c>CommandBehavior.SchemaOnly</c>, sends the statement for execution. The tool contains the driver, so this is always the
    /// version that the tests ran with.
    /// </summary>
    private sealed record Prepared(IReadOnlyList<Prepared.Definition> Parameters, IReadOnlyList<Prepared.Definition> Columns)
    {
        public sealed record Definition(string Name, string Type, int Flags, uint Length, string CharacterSet, int Decimals);

        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public static IReadOnlyList<Prepared> Read(MySqlCommand command)
        {
            var statements = typeof(MySqlCommand).GetMethods(Members).Single(m => m.Name.EndsWith("TryGetPreparedStatements", StringComparison.Ordinal)).Invoke(command, null)
                ?? throw new InvalidOperationException("The statement is not prepared.");
            return [.. ((IEnumerable)Get(statements, "Statements")!).Cast<object>().Select(s => new Prepared(Definitions(s, "Parameters"), Definitions(s, "Columns")))];
        }

        private static List<Definition> Definitions(object statement, string property)
            => [.. ((IEnumerable?)Get(statement, property) ?? Array.Empty<object>()).Cast<object>().Select(d => new Definition(
                (string)Get(d, "Name")!, Get(d, "ColumnType")!.ToString()!, Convert.ToInt32(Get(d, "ColumnFlags"), CultureInfo.InvariantCulture),
                Convert.ToUInt32(Get(d, "ColumnLength"), CultureInfo.InvariantCulture), Get(d, "CharacterSet")!.ToString()!, Convert.ToInt32(Get(d, "Decimals"), CultureInfo.InvariantCulture)))];

        private static object? Get(object target, string property)
            => (target.GetType().GetProperty(property, Members) ?? throw new MissingMemberException(target.GetType().Name, property)).GetValue(target);
    }
}
