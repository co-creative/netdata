using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using Net.Code.ADONet.SourceGenerators.Sql;

using Npgsql;
using Npgsql.Schema;

namespace Net.Code.ADONet.Tool.Database;

/// <summary>
/// PostgreSQL. A query is described by preparing it: Npgsql sends Parse, Describe and Sync for
/// <see cref="NpgsqlCommandBuilder.DeriveParameters(NpgsqlCommand)"/> and <see cref="CommandBehavior.SchemaOnly"/>, never
/// Bind or Execute. The read-only transaction, which is rolled back, is a second barrier.
/// </summary>
internal sealed partial class PostgreSqlDatabase(ConnectionSettings settings) : IDatabase
{
    private const string UserTables = "n.nspname NOT IN ('pg_catalog', 'information_schema') AND n.nspname NOT LIKE 'pg_toast%' AND n.nspname NOT LIKE 'pg_temp%'";

    private const string ColumnsSql = $"""
        SELECT n.nspname::text AS "Schema", c.relname::text AS "Table", CASE WHEN c.relkind IN ('v', 'm') THEN 'view' ELSE 'table' END AS "Kind",
            a.attname::text AS "Name", format_type(a.atttypid, a.atttypmod) AS "Type",
            CASE WHEN c.relkind IN ('v', 'm') THEN NULL ELSE NOT a.attnotnull END AS "Nullable",
            (a.attidentity <> '' OR a.attgenerated <> '' OR COALESCE(pg_get_expr(d.adbin, d.adrelid) LIKE 'nextval(%', false)) AS "Generated",
            a.attnum::int AS "Position"
        FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
        LEFT JOIN pg_attrdef d ON d.adrelid = c.oid AND d.adnum = a.attnum
        WHERE c.relkind IN ('r', 'p', 'f', 'v', 'm') AND NOT c.relispartition AND {UserTables}
        """;

    private const string KeysSql = $"""
        SELECT n.nspname::text AS "Schema", c.relname::text AS "Table", a.attname::text AS "Name", k.position::int AS "Position"
        FROM pg_constraint p
        JOIN pg_class c ON c.oid = p.conrelid
        JOIN pg_namespace n ON n.oid = c.relnamespace
        CROSS JOIN LATERAL unnest(p.conkey) WITH ORDINALITY AS k(attnum, position)
        JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum = k.attnum
        WHERE p.contype = 'p' AND {UserTables}
        """;

    private const string ReferencesSql = $"""
        SELECT p.oid::bigint AS "Constraint", n.nspname::text AS "Schema", c.relname::text AS "Table", a.attname::text AS "Name",
            rn.nspname::text AS "ReferencedSchema", r.relname::text AS "ReferencedTable", ra.attname::text AS "ReferencedName", k.position::int AS "Position"
        FROM pg_constraint p
        JOIN pg_class c ON c.oid = p.conrelid
        JOIN pg_namespace n ON n.oid = c.relnamespace
        JOIN pg_class r ON r.oid = p.confrelid
        JOIN pg_namespace rn ON rn.oid = r.relnamespace
        CROSS JOIN LATERAL unnest(p.conkey, p.confkey) WITH ORDINALITY AS k(attnum, refnum, position)
        JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum = k.attnum
        JOIN pg_attribute ra ON ra.attrelid = r.oid AND ra.attnum = k.refnum
        WHERE p.contype = 'f' AND p.conparentid = 0 AND {UserTables}
        """;

    /// <summary>
    /// With one of these words, a column that is NOT NULL in its table can be NULL in the result: an outer join, a grouping
    /// set, or the old row of an insert. The word can also be something else (the function left); then the answer is unknown.
    /// </summary>
    private static readonly ImmutableHashSet<string> MakesNull = ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase,
        "LEFT", "RIGHT", "FULL", "GROUPING", "ROLLUP", "CUBE", "OLD", "NEW");

    public async Task<IReadOnlyList<TableInfo>> GetTablesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        // the default convention: the catalog queries name their columns as the properties
        await using var db = new Db(connection, DbConfig.Default);
        try
        {
            return await Catalog.ReadAsync(db, ColumnsSql, KeysSql, ReferencesSql, cancellationToken);
        }
        catch (NpgsqlException e)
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
        "double" => "double precision",
        "decimal" => "numeric",
        "string" or "char" => "text",
        "byte[]" => "bytea",
        "Guid" => "uuid",
        "DateTime" => "timestamp",
        "DateTimeOffset" => "timestamptz",
        "DateOnly" => "date",
        "TimeOnly" => "time",
        "TimeSpan" => "interval",
        _ => null,
    };

    public async Task<QueryDescription> DescribeAsync(string sql, IReadOnlyDictionary<string, string> parameterTypes, CancellationToken cancellationToken)
    {
        var text = SqlText.Parse(sql);
        if (text.Tokens.Any(t => t.Kind == SqlTokenKind.PositionalParameter && t.Text[0] == '$'))
            throw new SqlNotAnalyzedException("The SQL uses positional parameters ($1); use named parameters (@name).");
        var types = new Dictionary<string, string>(parameterTypes, StringComparer.OrdinalIgnoreCase);

        await using var connection = await OpenAsync(cancellationToken);
        try
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await ExecuteAsync(connection, "SET TRANSACTION READ ONLY", cancellationToken);
            await using var command = new NpgsqlCommand(WithTypes(text, types), connection);
            // no asynchronous form; it only prepares the text
            NpgsqlCommandBuilder.DeriveParameters(command);
            var parameters = command.Parameters
                .Select(p => new QueryParameter(p.ParameterName, types.GetValueOrDefault(p.ParameterName) ?? p.DataTypeName ?? "unknown"))
                .ToList();
            foreach (NpgsqlParameter p in command.Parameters) p.Value = DBNull.Value;

            List<NpgsqlColumn> columns = [];
            await using (var reader = await command.ExecuteReaderAsync(CommandBehavior.SchemaOnly, cancellationToken))
            {
                if (reader.FieldCount > 0)
                {
                    var schema = await reader.GetColumnSchemaAsync(cancellationToken);
                    columns = [.. schema.Cast<NpgsqlDbColumn>().Select(c => new NpgsqlColumn(c.ColumnName, c.DataTypeName ?? "unknown", c.DataType, c.TableOID, c.ColumnAttributeNumber ?? 0))];
                }
            }
            var origins = await OriginsAsync(connection, columns, cancellationToken);
            await transaction.RollbackAsync(cancellationToken);

            var mayBeNull = text.Tokens.Any(t => t.Kind == SqlTokenKind.Identifier && MakesNull.Contains(t.Text));
            return new QueryDescription(parameters, [.. columns.Select(c =>
            {
                var origin = origins.GetValueOrDefault((c.Table, c.Attribute));
                bool? nullable = origin switch
                {
                    { IsTable: true, NotNull: false } => true,
                    { IsTable: true, NotNull: true } when !mayBeNull => false,
                    _ => null,
                };
                return new QueryColumn(c.Name, origin?.Type ?? c.Type, CSharpType(c.ClrType), nullable);
            })]);
        }
        catch (PostgresException e)
        {
            throw Translate(e, text);
        }
        catch (NpgsqlException e) when (e.InnerException is null)
        {
            // Npgsql finds other parameters in the text than the server does
            throw new SqlNotAnalyzedException("The parameters of the SQL cannot be determined.");
        }
        catch (NpgsqlException e)
        {
            throw new NetsqlException($"The database did not answer: {settings.Redact(Message(e))}");
        }
    }

    private sealed record NpgsqlColumn(string Name, string Type, Type? ClrType, uint Table, short Attribute);

    private sealed record Origin(string Type, bool NotNull, bool IsTable);

    /// <summary>The table columns that the result columns come from.</summary>
    private static async Task<Dictionary<(uint, short), Origin>> OriginsAsync(NpgsqlConnection connection, List<NpgsqlColumn> columns, CancellationToken cancellationToken)
    {
        var result = new Dictionary<(uint, short), Origin>();
        var tables = columns.Where(c => c.Table != 0).Select(c => (long)c.Table).Distinct().ToArray();
        if (tables.Length == 0) return result;
        await using var command = new NpgsqlCommand("""
            SELECT a.attrelid::bigint, a.attnum, format_type(a.atttypid, a.atttypmod), a.attnotnull, c.relkind IN ('r', 'p')
            FROM pg_attribute a JOIN pg_class c ON c.oid = a.attrelid
            WHERE a.attrelid::bigint = ANY(@tables) AND a.attnum > 0
            """, connection);
        command.Parameters.AddWithValue("tables", tables);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result[((uint)reader.GetInt64(0), reader.GetInt16(1))] = new Origin(reader.GetString(2), reader.GetBoolean(3), reader.GetBoolean(4));
        }
        return result;
    }

    /// <summary>The SQL with a cast around each parameter whose type the user supplies.</summary>
    private static string WithTypes(SqlText sql, Dictionary<string, string> types)
    {
        var result = new StringBuilder(sql.Sql);
        foreach (var p in sql.Parameters.Reverse())
        {
            if (types.TryGetValue(p.Name, out var type))
                result.Remove(p.Start, p.Length).Insert(p.Start, $"CAST({p} AS {type})");
        }
        return result.ToString();
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string fixedSql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(fixedSql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    [GeneratedRegex(@"\$(\d+)")]
    private static partial Regex PositionInMessage();

    private NetsqlException Translate(PostgresException e, SqlText sql)
    {
        var message = settings.Redact(e.MessageText);
        switch (e.SqlState)
        {
            case PostgresErrorCodes.IndeterminateDatatype or PostgresErrorCodes.AmbiguousParameter:
                var match = PositionInMessage().Match(e.MessageText);
                var index = match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) - 1 : -1;
                return new ParameterTypeException(index >= 0 && index < sql.ParameterNames.Length ? [sql.ParameterNames[index]] : sql.ParameterNames);
            case PostgresErrorCodes.AmbiguousFunction when sql.ParameterNames.Length > 0:
                return new ParameterTypeException(sql.ParameterNames);
            case PostgresErrorCodes.InsufficientPrivilege:
                return new SqlNotAnalyzedException($"The login has no permission: {message}");
            default:
                // 08, 53, 57, 58: the connection or the server, not the SQL
                return e.SqlState[..2] is "08" or "53" or "57" or "58"
                    ? new NetsqlException($"The database did not answer: {message}")
                    : new SqlRejectedException(message);
        }
    }

    private static string Message(NpgsqlException e) => e is PostgresException p ? p.MessageText : e.InnerException is { } inner ? inner.GetType().Name : e.Message;

    /// <summary>The C# type a generated mapper reads Npgsql's type into, or null.</summary>
    internal static string? CSharpType(Type? type) => type switch
    {
        null => null,
        _ when type == typeof(bool) => "bool",
        _ when type == typeof(short) => "short",
        _ when type == typeof(int) => "int",
        _ when type == typeof(long) => "long",
        _ when type == typeof(float) => "float",
        _ when type == typeof(double) => "double",
        _ when type == typeof(decimal) => "decimal",
        _ when type == typeof(string) => "string",
        _ when type == typeof(Guid) => "Guid",
        _ when type == typeof(byte[]) => "byte[]",
        _ when type == typeof(DateOnly) => "DateOnly",
        _ when type == typeof(TimeOnly) => "TimeOnly",
        _ when type == typeof(TimeSpan) => "TimeSpan",
        _ when type == typeof(DateTime) => "DateTime",
        _ when type == typeof(DateTimeOffset) => "DateTimeOffset",
        _ => null,
    };

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(settings.ConnectionString);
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
}
