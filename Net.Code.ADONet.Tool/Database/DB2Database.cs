using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;

using Net.Code.ADONet.SourceGenerators.Sql;

namespace Net.Code.ADONet.Tool.Database;

/// <summary>
/// DB2. A query is described with <see cref="CommandBehavior.SchemaOnly"/>: IBM's driver prepares the statement and asks for its
/// columns. The transaction, which is rolled back, is a second barrier.
/// </summary>
internal sealed partial class DB2Database(ConnectionSettings settings) : IDatabase
{
    private const string TypeName = """
        LOWER(CASE
            WHEN c.TYPENAME IN ('CHARACTER', 'VARCHAR') AND c.CODEPAGE = 0 THEN CASE c.TYPENAME WHEN 'CHARACTER' THEN 'char' ELSE 'varchar' END || '(' || c.LENGTH || ') for bit data'
            WHEN c.TYPENAME = 'CHARACTER' THEN 'char(' || c.LENGTH || ')'
            WHEN c.TYPENAME IN ('VARCHAR', 'GRAPHIC', 'VARGRAPHIC', 'BINARY', 'VARBINARY') THEN c.TYPENAME || '(' || c.LENGTH || ')'
            WHEN c.TYPENAME = 'DECIMAL' THEN 'decimal(' || c.LENGTH || ',' || c.SCALE || ')'
            ELSE c.TYPENAME
        END)
        """;

    private const string ColumnsSql = $"""
        SELECT RTRIM(t.TABSCHEMA) AS "Schema", t.TABNAME AS "Table", CASE t.TYPE WHEN 'V' THEN 'view' ELSE 'table' END AS "Kind", c.COLNAME AS "Name", {TypeName} AS "Type",
            CASE WHEN t.TYPE = 'V' THEN CAST(NULL AS SMALLINT) WHEN c.NULLS = 'Y' THEN 1 ELSE 0 END AS "Nullable",
            CASE WHEN c.IDENTITY = 'Y' OR c.GENERATED <> '' THEN 1 ELSE 0 END AS "Generated", c.COLNO AS "Position"
        FROM SYSCAT.TABLES t
        JOIN SYSCAT.COLUMNS c ON c.TABSCHEMA = t.TABSCHEMA AND c.TABNAME = t.TABNAME
        WHERE t.TYPE IN ('T', 'S', 'V') AND t.TABSCHEMA NOT LIKE 'SYS%'
        """;

    private const string KeysSql = """
        SELECT RTRIM(p.TABSCHEMA) AS "Schema", p.TABNAME AS "Table", k.COLNAME AS "Name", k.COLSEQ AS "Position"
        FROM SYSCAT.TABCONST p
        JOIN SYSCAT.KEYCOLUSE k ON k.CONSTNAME = p.CONSTNAME AND k.TABSCHEMA = p.TABSCHEMA AND k.TABNAME = p.TABNAME
        WHERE p.TYPE = 'P' AND p.TABSCHEMA NOT LIKE 'SYS%'
        """;

    private const string ReferencesSql = """
        SELECT r.CONSTNAME AS "Constraint", RTRIM(r.TABSCHEMA) AS "Schema", r.TABNAME AS "Table", k.COLNAME AS "Name",
            RTRIM(r.REFTABSCHEMA) AS "ReferencedSchema", r.REFTABNAME AS "ReferencedTable", rk.COLNAME AS "ReferencedName", k.COLSEQ AS "Position"
        FROM SYSCAT.REFERENCES r
        JOIN SYSCAT.KEYCOLUSE k ON k.CONSTNAME = r.CONSTNAME AND k.TABSCHEMA = r.TABSCHEMA AND k.TABNAME = r.TABNAME
        JOIN SYSCAT.KEYCOLUSE rk ON rk.CONSTNAME = r.REFKEYNAME AND rk.TABSCHEMA = r.REFTABSCHEMA AND rk.TABNAME = r.REFTABNAME AND rk.COLSEQ = k.COLSEQ
        """;

    public async Task<IReadOnlyList<TableInfo>> GetTablesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var db = new Db(connection, Catalog.AnyNumber);
        try
        {
            return await Catalog.ReadAsync(db, ColumnsSql, KeysSql, ReferencesSql, cancellationToken);
        }
        catch (DbException e)
        {
            throw new NetsqlException($"Reading the schema failed: {settings.Redact(Message(e))}");
        }
    }

    public string? ParameterType(string csharpType) => csharpType switch
    {
        "bool" => "boolean",
        "byte" or "short" => "smallint",
        "int" => "integer",
        "long" => "bigint",
        "float" => "real",
        "double" => "double",
        "decimal" => "decimal(31,10)",
        "string" => "varchar(4000)",
        "char" => "varchar(1)",
        "byte[]" => "varbinary(8000)",
        "Guid" => "char(16) for bit data",
        "DateTime" or "DateTimeOffset" => "timestamp",
        "DateOnly" => "date",
        "TimeOnly" or "TimeSpan" => "time",
        _ => null,
    };

    public async Task<DbConnection> ConnectAsync(CancellationToken cancellationToken) => await OpenAsync(cancellationToken);

    public string Explain(Exception e) => settings.Redact(WithoutPrefix(Databases.FirstLine(e.Message)));

    public async Task<QueryDescription> DescribeAsync(string sql, IReadOnlyDictionary<string, string> parameterTypes, CancellationToken cancellationToken)
    {
        var text = SqlText.Parse(sql);
        if (text.StatementCount > 1) throw new SqlNotAnalyzedException("DB2 analyses one statement at a time.");
        var types = new Dictionary<string, string>(parameterTypes, StringComparer.OrdinalIgnoreCase);

        await using var connection = await OpenAsync(cancellationToken);
        try
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = text.WithTypes(types);
            foreach (var name in text.ParameterNames)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = "@" + name;
                parameter.Value = DBNull.Value;
                command.Parameters.Add(parameter);
            }
            List<QueryColumn> columns = [];
            await using (var reader = await command.ExecuteReaderAsync(CommandBehavior.SchemaOnly, cancellationToken))
            {
                if (reader.FieldCount > 0 && await reader.GetSchemaTableAsync(cancellationToken) is { } schema)
                    columns = [.. schema.Rows.Cast<DataRow>().Select((row, i) => Column(row, reader.GetDataTypeName(i)))];
            }
            await transaction.RollbackAsync(cancellationToken);
            return new QueryDescription(text.ParametersWith(types), Nullability.CorrectOrUnknown(text, columns));
        }
        catch (DbException e)
        {
            throw Translate(e, text, types);
        }
    }

    private static QueryColumn Column(DataRow row, string typeName)
    {
        var name = typeName.ToLowerInvariant();
        var size = Convert.ToInt32(row["ColumnSize"], CultureInfo.InvariantCulture);
        var type = name switch
        {
            // the driver writes "CHAR () FOR BIT DATA"
            _ when name.Contains("()", StringComparison.Ordinal) => EmptyLength().Replace(name, string.Create(CultureInfo.InvariantCulture, $"({size})")),
            "char" or "varchar" or "graphic" or "vargraphic" or "binary" or "varbinary" => string.Create(CultureInfo.InvariantCulture, $"{name}({size})"),
            "decimal" => $"decimal({row["NumericPrecision"]},{row["NumericScale"]})",
            _ => name,
        };
        return new QueryColumn((string)row["ColumnName"], type, CSharpType(name, row["DataType"] as Type), row["AllowDBNull"] is not false);
    }

    [GeneratedRegex(@"\s*\(\)")]
    private static partial Regex EmptyLength();

    // the driver reads a date and a time as DateTime and TimeSpan
    private static string? CSharpType(string name, Type? type) => name switch
    {
        "date" => "DateOnly",
        "time" => "TimeOnly",
        _ when name.StartsWith("timestamp", StringComparison.Ordinal) => "DateTime",
        _ => PostgreSqlDatabase.CSharpType(type),
    };

    private NetsqlException Translate(DbException e, SqlText sql, Dictionary<string, string> types)
    {
        var message = settings.Redact(Message(e));
        var state = State().Match(e.Message).Groups[1].Value;
        // an untyped parameter, where DB2 needs its type
        if (state == "42610" && sql.ParameterNames.Where(n => !types.ContainsKey(n)).ToList() is { Count: > 0 } names) return new ParameterTypeException(names);
        if (state == "42501") return new SqlNotAnalyzedException($"The login has no permission: {message}");
        return state.Length < 2 || state[..2] is "08" or "40" or "57" or "58" ? new NetsqlException($"The database did not answer: {message}") : new SqlRejectedException(message);
    }

    /// <summary>The message without <c>ERROR [42704] [IBM][DB2/LINUXX8664]</c>.</summary>
    internal static string WithoutPrefix(string message) => Prefix().Replace(message, "").Trim();

    private static string Message(DbException e) => WithoutPrefix(Databases.FirstLine(e.Message));

    [GeneratedRegex(@"^ERROR\s*(\[[^\]]*\]\s*)+")]
    private static partial Regex Prefix();

    [GeneratedRegex(@"^ERROR\s*\[(\w{5})\]")]
    private static partial Regex State();

    private async Task<DbConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = DB2DriverFile.Load(settings.DB2Driver).CreateConnection()!;
        try
        {
            try
            {
                connection.ConnectionString = settings.ConnectionString;
            }
            catch (Exception e) when (e is ArgumentException or DbException or FormatException)
            {
                throw new NetsqlException("The connection string is not valid for db2.");
            }
            await Databases.OpenAsync(connection, settings, cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }
}
