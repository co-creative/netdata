using System.Data;
using System.Data.Common;
using System.Globalization;

using Net.Code.ADONet.SourceGenerators.Sql;

using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;

namespace Net.Code.ADONet.Tool.Database;

/// <summary>
/// Oracle. A query is described with <c>DBMS_SQL.PARSE</c> and <c>DBMS_SQL.DESCRIBE_COLUMNS3</c>, which do not run it.
/// But <c>PARSE</c> runs DDL, so only SQL that starts with a word of <see cref="Parsed"/> is sent.
/// </summary>
internal sealed class OracleDatabase(ConnectionSettings settings) : IDatabase
{
    private const string UserTables = """
        FROM all_tab_cols c
        JOIN all_users u ON u.username = c.owner AND (u.oracle_maintained = 'N' OR u.username = USER)
        LEFT JOIN all_views v ON v.owner = c.owner AND v.view_name = c.table_name
        WHERE c.hidden_column = 'NO' AND c.table_name NOT LIKE 'BIN$%'
        """;

    private const string ColumnsSql = $"""
        SELECT c.owner AS "Schema", c.table_name AS "Table", CASE WHEN v.view_name IS NULL THEN 'table' ELSE 'view' END AS "Kind", c.column_name AS "Name",
            LOWER(CASE
                WHEN c.data_type = 'NUMBER' AND c.data_precision IS NULL AND c.data_scale = 0 THEN 'integer'
                WHEN c.data_type = 'NUMBER' AND c.data_precision IS NOT NULL THEN 'number(' || c.data_precision || CASE WHEN c.data_scale <> 0 THEN ',' || c.data_scale END || ')'
                WHEN c.data_type IN ('VARCHAR2', 'CHAR', 'NVARCHAR2', 'NCHAR') THEN c.data_type || '(' || c.char_length || ')'
                WHEN c.data_type = 'RAW' THEN 'raw(' || c.data_length || ')'
                ELSE c.data_type
            END) AS "Type",
            CASE WHEN v.view_name IS NOT NULL THEN NULL WHEN c.nullable = 'Y' THEN 1 ELSE 0 END AS "Nullable",
            CASE WHEN c.virtual_column = 'YES' OR c.identity_column = 'YES' THEN 1 ELSE 0 END AS "Generated", c.column_id AS "Position"
        {UserTables}
        """;

    private const string KeysSql = """
        SELECT c.owner AS "Schema", c.table_name AS "Table", k.column_name AS "Name", k.position AS "Position"
        FROM all_constraints c
        JOIN all_users u ON u.username = c.owner AND (u.oracle_maintained = 'N' OR u.username = USER)
        JOIN all_cons_columns k ON k.owner = c.owner AND k.constraint_name = c.constraint_name
        WHERE c.constraint_type = 'P' AND c.table_name NOT LIKE 'BIN$%'
        """;

    private const string ReferencesSql = """
        SELECT c.constraint_name AS "Constraint", c.owner AS "Schema", c.table_name AS "Table", k.column_name AS "Name",
            r.owner AS "ReferencedSchema", r.table_name AS "ReferencedTable", r.column_name AS "ReferencedName", k.position AS "Position"
        FROM all_constraints c
        JOIN all_users u ON u.username = c.owner AND (u.oracle_maintained = 'N' OR u.username = USER)
        JOIN all_cons_columns k ON k.owner = c.owner AND k.constraint_name = c.constraint_name
        JOIN all_cons_columns r ON r.owner = c.r_owner AND r.constraint_name = c.r_constraint_name AND r.position = k.position
        WHERE c.constraint_type = 'R'
        """;

    // the SQL is a value here: it is not a part of this block
    private const string DescribeSql = """
        DECLARE
            c INTEGER := DBMS_SQL.OPEN_CURSOR;
            n INTEGER := 0;
            d DBMS_SQL.DESC_TAB3;
            r CLOB;
        BEGIN
            DBMS_SQL.PARSE(c, :sql, DBMS_SQL.NATIVE);
            IF :is_query = 1 THEN
                DBMS_SQL.DESCRIBE_COLUMNS3(c, n, d);
                FOR i IN 1 .. n LOOP
                    r := r || d(i).col_type || CHR(31) || d(i).col_max_len || CHR(31) || d(i).col_precision || CHR(31) || d(i).col_scale || CHR(31) || d(i).col_charsetform
                        || CHR(31) || CASE WHEN d(i).col_null_ok THEN 1 ELSE 0 END || CHR(31) || d(i).col_type_name || CHR(31) || d(i).col_name || CHR(30);
                END LOOP;
            END IF;
            DBMS_SQL.CLOSE_CURSOR(c);
            :result := r;
        EXCEPTION WHEN OTHERS THEN
            IF DBMS_SQL.IS_OPEN(c) THEN DBMS_SQL.CLOSE_CURSOR(c); END IF;
            RAISE;
        END;
        """;

    /// <summary>The first words of statements that <c>DBMS_SQL.PARSE</c> only parses. DDL is what is not here.</summary>
    private static readonly HashSet<string> Parsed = new(StringComparer.OrdinalIgnoreCase)
        { "SELECT", "WITH", "INSERT", "UPDATE", "DELETE", "MERGE", "BEGIN", "DECLARE" };

    /// <summary>Oracle calls a grouped column not null, also in the rows with the totals.</summary>
    private static readonly HashSet<string> MakesNull = new(StringComparer.OrdinalIgnoreCase) { "ROLLUP", "CUBE", "GROUPING" };

    private const int NoPrivilege = 1031, MissingPrivilege = 41900;

    /// <summary>Oracle reports numbers by their precision, and its provider converts a value with an offset.</summary>
    public TypeRules TypeRules { get; } = new(Compares: true, AllowsNarrowing: true, ConvertsOffset: true);

    /// <summary>Oracle does not need the types of parameters.</summary>
    public string? ParameterType(string csharpType) => null;

    public async Task<IReadOnlyList<TableInfo>> GetTablesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var db = new Db(connection, Catalog.AnyNumber);
        try
        {
            return await Catalog.ReadAsync(db, ColumnsSql, KeysSql, ReferencesSql, cancellationToken);
        }
        catch (OracleException e)
        {
            throw new NetsqlException($"Reading the schema failed: {settings.Redact(Databases.FirstLine(e.Message))}");
        }
    }

    public async Task<DbConnection> ConnectAsync(CancellationToken cancellationToken) => await OpenAsync(cancellationToken);

    public string Explain(Exception e) => settings.Redact(Message(e));

    public async Task<QueryDescription> DescribeAsync(string sql, IReadOnlyDictionary<string, string> parameterTypes, CancellationToken cancellationToken)
    {
        if (FirstWord(sql) is not { } word || !Parsed.Contains(word))
            throw new SqlNotAnalyzedException("Oracle can run this statement while it analyses it; only queries, INSERT, UPDATE, DELETE, MERGE and PL/SQL blocks are analysed.");
        var isQuery = word.Equals("SELECT", StringComparison.OrdinalIgnoreCase) || word.Equals("WITH", StringComparison.OrdinalIgnoreCase);

        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new OracleCommand(DescribeSql, connection) { BindByName = true };
        string columns;
        try
        {
            command.Parameters.Add("sql", OracleDbType.Clob).Value = sql;
            command.Parameters.Add("is_query", OracleDbType.Int32).Value = isQuery ? 1 : 0;
            var result = command.Parameters.Add("result", OracleDbType.Clob, ParameterDirection.Output);
            await command.ExecuteNonQueryAsync(cancellationToken);
            using var clob = (OracleClob)result.Value;
            columns = clob.IsNull ? "" : clob.Value;
        }
        catch (OracleException e)
        {
            throw Translate(e);
        }

        var text = SqlText.Parse(sql);
        var mayBeNull = text.HasWord(MakesNull);
        // '' is NULL in Oracle, so COALESCE(x, '') can be NULL
        var hasEmptyText = sql.Contains("''", StringComparison.Ordinal);
        List<QueryColumn> found = [.. columns.Split('\u001e', StringSplitOptions.RemoveEmptyEntries).Select(c => Column(c.Split('\u001f'), mayBeNull))];
        return new QueryDescription(text.ParametersWith(parameterTypes),
            [.. Nullability.CorrectOrUnknown(text, found).Select((c, i) => hasEmptyText && c.Nullable is false && found[i].Nullable is true ? c with { Nullable = null } : c)]);
    }

    /// <summary>
    /// The first word of the SQL as Oracle reads it, or null when that is not certain. Not from <see cref="SqlText"/>: that lets
    /// block comments nest, and Oracle does not, so that a comment could hide DDL from this check.
    /// </summary>
    internal static string? FirstWord(string sql)
    {
        var i = 0;
        while (i < sql.Length)
        {
            if (sql[i] is ' ' or '\t' or '\r' or '\n' or '(')
            {
                i++;
            }
            else if (sql[i..].StartsWith("--", StringComparison.Ordinal))
            {
                var end = sql.IndexOfAny(['\r', '\n'], i);
                // a line that only ends with \r: does the comment go on?
                if (end < 0 || (sql[end] == '\r' && (end + 1 == sql.Length || sql[end + 1] != '\n'))) return null;
                i = end + 1;
            }
            else if (sql[i..].StartsWith("/*", StringComparison.Ordinal))
            {
                var end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) return null;
                i = end + 2;
            }
            else
            {
                var start = i;
                while (i < sql.Length && char.IsAsciiLetter(sql[i])) i++;
                // followed by something that can be a part of the word
                return i > start && (i == sql.Length || !(char.IsLetterOrDigit(sql[i]) || sql[i] is '_' or '$' or '#')) ? sql[start..i] : null;
            }
        }
        return null;
    }

    private static QueryColumn Column(string[] c, bool mayBeNull)
    {
        int Number(int i) => int.Parse(c[i], CultureInfo.InvariantCulture);
        var (length, precision, scale) = (Number(1), Number(2), Number(3));
        // DBMS_SQL's numbers for the types; the second form is the national character set
        var national = c[4] == "2" ? "n" : "";
        (string Type, string? CSharpType) type = Number(0) switch
        {
            1 => ($"{national}varchar2({length})", "string"),
            96 => ($"{national}char({length})", "string"),
            2 when precision == 0 => ("number", "decimal"),
            2 when scale == -127 => ("float", "decimal"),
            2 when scale != 0 => ($"number({precision},{scale})", "decimal"),
            2 => ($"number({precision})", precision switch { <= 4 => "short", <= 9 => "int", <= 18 => "long", _ => "decimal" }),
            8 => ("long", "string"),
            12 => ("date", "DateTime"),
            23 => ($"raw({length})", "byte[]"),
            24 => ("long raw", "byte[]"),
            11 or 208 => ("rowid", "string"),
            100 => ("binary_float", "float"),
            101 => ("binary_double", "double"),
            112 => ($"{national}clob", "string"),
            113 => ("blob", "byte[]"),
            119 => ("json", "string"),
            180 => ($"timestamp({scale})", "DateTime"),
            181 => ($"timestamp({scale}) with time zone", "DateTimeOffset"),
            231 => ($"timestamp({scale}) with local time zone", "DateTime"),
            182 => ("interval year to month", null),
            183 => ("interval day to second", "TimeSpan"),
            252 => ("boolean", "bool"),
            var other => (c[6].Length > 0 ? c[6].ToLowerInvariant() : string.Create(CultureInfo.InvariantCulture, $"type {other}"), null),
        };
        return new QueryColumn(c[7], type.Type, type.CSharpType, c[5] == "1" ? true : mayBeNull ? null : false);
    }

    private static string Message(Exception e)
    {
        // the first line of a PL/SQL error is only the position
        var lines = e.Message.Split('\n', StringSplitOptions.TrimEntries);
        return lines[0].StartsWith("ORA-06550", StringComparison.Ordinal) && lines.Length > 1 ? $"{lines[0]} {lines[1]}" : lines[0];
    }

    private NetsqlException Translate(OracleException e)
    {
        var message = settings.Redact(Message(e));
        return e.Number switch
        {
            NoPrivilege or MissingPrivilege => new SqlNotAnalyzedException($"The login has no permission: {message}"),
            // the session or the network
            28 or 600 or 1012 or 1013 or 1033 or 1034 or 1089 or 3113 or 3114 or 3135 or (>= 12150 and <= 12699) or >= 50000 => new NetsqlException($"The database did not answer: {message}"),
            _ => new SqlRejectedException(message),
        };
    }

    private async Task<OracleConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new OracleConnection(settings.ConnectionString);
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
