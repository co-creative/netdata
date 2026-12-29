using System.Data.Common;

using Microsoft.Data.Sqlite;

using Net.Code.ADONet.SourceGenerators.Sql;

using SQLitePCL;

namespace Net.Code.ADONet.Tool.Database;

/// <summary>
/// SQLite. A query is described by compiling it (<c>sqlite3_prepare_v2</c>); it is never stepped, which is what runs it.
/// The file is opened read-only.
/// </summary>
internal sealed class SqliteDatabase(ConnectionSettings settings) : IDatabase
{
    // an INTEGER PRIMARY KEY is the rowid: it is never NULL, and SQLite generates it
    private const string Tables = """
        FROM (
            SELECT m.name, m.type, t.wr AS without_rowid, (SELECT COUNT(*) FROM pragma_table_xinfo(m.name) k WHERE k.pk > 0) AS keys
            FROM sqlite_schema m
            JOIN pragma_table_list t ON t.schema = 'main' AND t.name = m.name AND t.type <> 'shadow'
            WHERE m.type IN ('table', 'view') AND m.name NOT LIKE 'sqlite\_%' ESCAPE '\'
        ) m
        """;

    private const string IsRowId = "(c.pk = 1 AND m.keys = 1 AND m.without_rowid = 0 AND UPPER(c.type) = 'INTEGER')";

    private const string ColumnsSql = $"""
        SELECT 'main' AS "Schema", m.name AS "Table", m.type AS "Kind", c.name AS "Name", c.type AS "Type",
            CASE WHEN m.type = 'view' THEN NULL WHEN c."notnull" = 1 OR {IsRowId} OR (c.pk > 0 AND m.without_rowid = 1) THEN 0 ELSE 1 END AS "Nullable",
            (c.hidden IN (2, 3) OR {IsRowId}) AS "Generated", c.cid AS "Position"
        {Tables}
        JOIN pragma_table_xinfo(m.name) c ON c.hidden <> 1
        """;

    private const string KeysSql = $"""
        SELECT 'main' AS "Schema", m.name AS "Table", c.name AS "Name", c.pk AS "Position"
        {Tables}
        JOIN pragma_table_xinfo(m.name) c ON c.pk > 0
        """;

    // without a column, a foreign key refers to the primary key
    private const string ReferencesSql = $"""
        SELECT CAST(f.id AS TEXT) AS "Constraint", 'main' AS "Schema", m.name AS "Table", f."from" AS "Name", 'main' AS "ReferencedSchema", f."table" AS "ReferencedTable",
            COALESCE(f."to", (SELECT k.name FROM pragma_table_xinfo(f."table") k WHERE k.pk = f.seq + 1), '') AS "ReferencedName", f.seq AS "Position"
        {Tables}
        JOIN pragma_foreign_key_list(m.name) f
        """;

    /// <summary>With one of these words, a column that is NOT NULL in its table can be NULL in the result.</summary>
    private static readonly HashSet<string> MakesNull = new(StringComparer.OrdinalIgnoreCase)
        { "LEFT", "RIGHT", "FULL", "UNION", "INTERSECT", "EXCEPT", "HAVING" };

    private static readonly HashSet<string> CreatesObjects = new(StringComparer.OrdinalIgnoreCase) { "CREATE", "ALTER", "ATTACH", "DROP" };

    /// <summary>The library does not compare types either: the type of a SQLite column does not say what is in it.</summary>
    public TypeRules TypeRules { get; } = new(Compares: false);

    /// <summary>A parameter has no type.</summary>
    public string? ParameterType(string csharpType) => null;

    public async Task<IReadOnlyList<TableInfo>> GetTablesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var db = new Db(connection, DbConfig.SQLite);
        try
        {
            return await Catalog.ReadAsync(db, ColumnsSql, KeysSql, ReferencesSql, cancellationToken);
        }
        catch (SqliteException e)
        {
            throw new NetsqlException($"Reading the schema failed: {settings.Redact(e.Message)}");
        }
    }

    public async Task<DbConnection> ConnectAsync(CancellationToken cancellationToken) => await OpenAsync(cancellationToken, write: true);

    public string Explain(Exception e) => settings.Redact(Databases.FirstLine(e.Message));

    public async Task<QueryDescription> DescribeAsync(string sql, IReadOnlyDictionary<string, string> parameterTypes, CancellationToken cancellationToken)
    {
        var text = SqlText.Parse(sql);
        await using var connection = await OpenAsync(cancellationToken);
        var views = await ViewsAsync(connection, cancellationToken);
        // some pragmas run while they are compiled
        raw.sqlite3_set_authorizer(connection.Handle!, Authorize, null);

        var parameters = new List<string>();
        List<QueryColumn>? columns = null;
        var remaining = sql;
        var changesSchema = false;
        while (!string.IsNullOrWhiteSpace(remaining))
        {
            var statementText = remaining;
            var result = raw.sqlite3_prepare_v2(connection.Handle!, statementText, out var statement, out remaining);
            using (statement)
            {
                if (result != raw.SQLITE_OK) throw Translate(result, raw.sqlite3_errmsg(connection.Handle!).utf8_to_string(), changesSchema);
                // a comment
                if (statement.IsInvalid) continue;
                for (var i = 1; i <= raw.sqlite3_bind_parameter_count(statement); i++)
                {
                    // the name has its prefix; ? has no name
                    if (raw.sqlite3_bind_parameter_name(statement, i).utf8_to_string() is { Length: > 1 } name && !parameters.Contains(name[1..], StringComparer.OrdinalIgnoreCase)) parameters.Add(name[1..]);
                }
                if (columns is null && raw.sqlite3_column_count(statement) is > 0 and var count) columns = Columns(connection.Handle!, statement, count, text, views);
            }
            changesSchema |= SqlText.Parse(statementText[..^remaining.Length]).HasWord(CreatesObjects);
        }
        return new QueryDescription([.. parameters.Select(p => new QueryParameter(p, parameterTypes.GetValueOrDefault(p) ?? QueryColumn.Unknown))], columns ?? []);
    }

    private static readonly strdelegate_authorizer Authorize = static (_, action, _, _, _, _) => action is raw.SQLITE_PRAGMA or raw.SQLITE_ATTACH ? raw.SQLITE_DENY : raw.SQLITE_OK;

    private static List<QueryColumn> Columns(sqlite3 database, sqlite3_stmt statement, int count, SqlText sql, IReadOnlySet<string> views)
    {
        var expressions = Nullability.Expressions(sql, count);
        var isCertain = IsCertain(sql, views, expressions);
        var isPlain = new bool[count];
        var columns = new List<QueryColumn>();
        for (var i = 0; i < count; i++)
        {
            var name = raw.sqlite3_column_name(statement, i).utf8_to_string();
            var type = raw.sqlite3_column_decltype(statement, i).utf8_to_string();
            bool? nullable = true;
            if (raw.sqlite3_column_table_name(statement, i).utf8_to_string() is { } table)
            {
                isPlain[i] = true;
                raw.sqlite3_table_column_metadata(database, raw.sqlite3_column_database_name(statement, i).utf8_to_string(), table,
                    raw.sqlite3_column_origin_name(statement, i).utf8_to_string(), out var declared, out _, out var notNull, out var primaryKey, out _);
                // SQLite accepts NULL in a primary key, except in the rowid, but it is not what anyone means
                if (notNull != 0 || primaryKey != 0)
                    nullable = isCertain && (notNull != 0 || declared.Equals("INTEGER", StringComparison.OrdinalIgnoreCase)) ? false : null;
            }
            else if (string.IsNullOrEmpty(type))
            {
                type = i < expressions.Count && expressions[i] is { } expression ? TypeOf(expression) : null;
            }
            columns.Add(new QueryColumn(name, string.IsNullOrEmpty(type) ? QueryColumn.Unknown : type, CSharpType(type), nullable));
        }
        return [.. Nullability.CorrectOrUnknown(sql, columns).Select((c, i) => isPlain[i] && columns[i].Nullable is true ? c with { Nullable = true } : c)];
    }

    /// <summary>
    /// Whether a column that is NOT NULL in its table is not null in the result too. SQLite gives the origin of a column
    /// through a set operation, a view and a subquery, and each can add a NULL; so can an aggregate without GROUP BY.
    /// </summary>
    private static bool IsCertain(SqlText sql, IReadOnlySet<string> views, IReadOnlyList<List<SqlToken>?> expressions)
        => sql.IsWellFormed && !sql.HasWord(MakesNull) && sql.Tokens.Count(t => t.IsKeyword("SELECT")) <= 1
            && !sql.Tokens.Any(t => t.Kind is SqlTokenKind.Identifier or SqlTokenKind.QuotedIdentifier or SqlTokenKind.String && views.Contains(t.Value))
            && (!sql.Tokens.Any(t => t.IsKeyword("SELECT")) || Nullability.HasGroupBy(sql) || (expressions.Count > 0 && expressions.All(e => e is null || SelectList.IsDottedName(e))));

    /// <summary>The type of an expression, which SQLite does not tell, when the text shows it.</summary>
    private static string? TypeOf(List<SqlToken> expression)
    {
        if (expression is [var only])
        {
            return only.Kind switch
            {
                SqlTokenKind.Number => only.Text.All(char.IsAsciiDigit) ? "INTEGER" : "REAL",
                SqlTokenKind.String => "TEXT",
                _ => null
            };
        }
        if (expression is not [{ Kind: SqlTokenKind.Identifier } function, var open, ..] || !open.IsOperator("(")) return null;
        var close = Nullability.CloseOf(expression, 1);
        var isWhole = close == expression.Count - 1;
        if (function.IsKeyword("CAST"))
        {
            var last = expression.FindLastIndex(t => t.IsKeyword("AS"));
            return isWhole && last > 0 ? string.Join(' ', expression[(last + 1)..close].TakeWhile(t => t.Kind == SqlTokenKind.Identifier).Select(t => t.Text.ToUpperInvariant())) : null;
        }
        // f(…), or f(…) OVER (…)
        if (!isWhole && !(close > 0 && expression[close + 1].IsKeyword("OVER") && expression[close + 2].IsOperator("(") && Nullability.CloseOf(expression, close + 2) == expression.Count - 1)) return null;
        return function.Text.ToUpperInvariant() switch
        {
            "COUNT" or "ROW_NUMBER" or "RANK" or "DENSE_RANK" or "NTILE" or "LENGTH" or "INSTR" => "INTEGER",
            "AVG" or "TOTAL" => "REAL",
            "LOWER" or "UPPER" or "TRIM" or "SUBSTR" or "REPLACE" or "GROUP_CONCAT" or "STRING_AGG" or "STRFTIME" or "DATE" or "TIME" or "DATETIME" => "TEXT",
            _ => null
        };
    }

    /// <summary>The C# type for a declared type. SQLite accepts any name; these are the usual ones.</summary>
    internal static string? CSharpType(string? type)
    {
        if (type is null) return null;
        var length = type.IndexOf('(', StringComparison.Ordinal);
        var name = (length < 0 ? type : type[..length]).Trim().ToUpperInvariant();
        return name switch
        {
            "BOOLEAN" or "BOOL" or "BIT" => "bool",
            "TINYINT" => "byte",
            "SMALLINT" or "INT2" => "short",
            "INT" or "INT4" or "MEDIUMINT" => "int",
            "DECIMAL" or "NUMERIC" or "MONEY" => "decimal",
            "DATE" => "DateOnly",
            "TIME" => "TimeOnly",
            "DATETIME" or "DATETIME2" or "TIMESTAMP" => "DateTime",
            "DATETIMEOFFSET" => "DateTimeOffset",
            "GUID" or "UUID" or "UNIQUEIDENTIFIER" => "Guid",
            // the rules by which SQLite itself reads a declared type
            _ when name.Contains("INT", StringComparison.Ordinal) => "long",
            _ when name.Contains("CHAR", StringComparison.Ordinal) || name.Contains("CLOB", StringComparison.Ordinal) || name.Contains("TEXT", StringComparison.Ordinal) || name is "JSON" => "string",
            _ when name.Contains("BLOB", StringComparison.Ordinal) || name.Contains("BINARY", StringComparison.Ordinal) => "byte[]",
            _ when name.Contains("REAL", StringComparison.Ordinal) || name.Contains("FLOA", StringComparison.Ordinal) || name.Contains("DOUB", StringComparison.Ordinal) => "double",
            _ => null,
        };
    }

    private NetsqlException Translate(int result, string message, bool afterChange)
    {
        message = settings.Redact(message);
        return result switch
        {
            raw.SQLITE_AUTH => new SqlNotAnalyzedException("SQLite can run a PRAGMA or ATTACH while it analyses it."),
            raw.SQLITE_ERROR when afterChange => new SqlNotAnalyzedException($"The SQL changes the schema before it uses it: {message}"),
            // the application can register them
            raw.SQLITE_ERROR when message.StartsWith("no such function", StringComparison.Ordinal) || message.StartsWith("no such collation", StringComparison.Ordinal)
                || message.StartsWith("no such module", StringComparison.Ordinal) => new SqlNotAnalyzedException($"The application may define it: {message}"),
            raw.SQLITE_ERROR => new SqlRejectedException(message),
            _ => new NetsqlException($"The database did not answer: {message}"),
        };
    }

    private static async Task<IReadOnlySet<string>> ViewsAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_schema WHERE type = 'view'";
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) result.Add(reader.GetString(0));
        }
        catch (SqliteException e)
        {
            // the first time that the file is read
            throw new NetsqlException($"Reading the database failed: {Databases.FirstLine(e.Message)}");
        }
        return result;
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken, bool write = false)
    {
        var builder = new SqliteConnectionStringBuilder(settings.ConnectionString) { Pooling = false };
        // never create a file, which a wrong path would do
        if (builder.Mode != SqliteOpenMode.Memory) builder.Mode = write && builder.Mode != SqliteOpenMode.ReadOnly ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly;
        var connection = new SqliteConnection(builder.ConnectionString);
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
