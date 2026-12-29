using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using Microsoft.Data.SqlClient;

using Net.Code.ADONet.SourceGenerators.Sql;

namespace Net.Code.ADONet.Tool.Database;

/// <summary>
/// SQL Server. A query is described with <c>sp_describe_undeclared_parameters</c> and
/// <c>sp_describe_first_result_set</c>: they get the SQL as a string and only analyse it.
/// </summary>
internal sealed partial class SqlServerDatabase(ConnectionSettings settings) : IDatabase
{
    private const string ColumnsSql = """
        SELECT s.name AS [Schema], o.name AS [Table], CASE o.type WHEN 'V' THEN 'view' ELSE 'table' END AS Kind, c.name AS Name,
            CASE
                WHEN t.is_user_defined = 1 THEN SCHEMA_NAME(t.schema_id) + '.' + t.name
                WHEN t.name IN ('nvarchar', 'nchar') THEN t.name + '(' + CASE c.max_length WHEN -1 THEN 'max' ELSE CAST(c.max_length / 2 AS varchar(10)) END + ')'
                WHEN t.name IN ('varchar', 'char', 'varbinary', 'binary') THEN t.name + '(' + CASE c.max_length WHEN -1 THEN 'max' ELSE CAST(c.max_length AS varchar(10)) END + ')'
                WHEN t.name IN ('decimal', 'numeric') THEN t.name + '(' + CAST(c.precision AS varchar(10)) + ',' + CAST(c.scale AS varchar(10)) + ')'
                WHEN t.name IN ('datetime2', 'time', 'datetimeoffset') THEN t.name + '(' + CAST(c.scale AS varchar(10)) + ')'
                ELSE t.name
            END AS Type,
            c.is_nullable AS Nullable,
            CAST(CASE WHEN c.is_identity = 1 OR c.is_computed = 1 OR c.generated_always_type <> 0 OR t.name = 'timestamp'
                OR d.definition LIKE '%NEXT VALUE FOR%' THEN 1 ELSE 0 END AS bit) AS Generated,
            c.column_id AS Position
        FROM sys.objects o
        JOIN sys.schemas s ON s.schema_id = o.schema_id
        JOIN sys.columns c ON c.object_id = o.object_id
        JOIN sys.types t ON t.user_type_id = c.user_type_id
        LEFT JOIN sys.default_constraints d ON d.object_id = c.default_object_id
        WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0
        """;

    private const string KeysSql = """
        SELECT s.name AS [Schema], o.name AS [Table], c.name AS Name, CAST(k.key_ordinal AS int) AS Position
        FROM sys.indexes i
        JOIN sys.index_columns k ON k.object_id = i.object_id AND k.index_id = i.index_id AND k.key_ordinal > 0
        JOIN sys.columns c ON c.object_id = k.object_id AND c.column_id = k.column_id
        JOIN sys.objects o ON o.object_id = i.object_id
        JOIN sys.schemas s ON s.schema_id = o.schema_id
        WHERE i.is_primary_key = 1 AND o.type = 'U' AND o.is_ms_shipped = 0
        """;

    private const string ReferencesSql = """
        SELECT CAST(f.constraint_object_id AS varchar(20)) AS [Constraint], s.name AS [Schema], o.name AS [Table], c.name AS Name,
            rs.name AS ReferencedSchema, r.name AS ReferencedTable, rc.name AS ReferencedName, f.constraint_column_id AS Position
        FROM sys.foreign_key_columns f
        JOIN sys.objects o ON o.object_id = f.parent_object_id
        JOIN sys.schemas s ON s.schema_id = o.schema_id
        JOIN sys.columns c ON c.object_id = f.parent_object_id AND c.column_id = f.parent_column_id
        JOIN sys.objects r ON r.object_id = f.referenced_object_id
        JOIN sys.schemas rs ON rs.schema_id = r.schema_id
        JOIN sys.columns rc ON rc.object_id = f.referenced_object_id AND rc.column_id = f.referenced_column_id
        """;

    // sp_describe_*: the analysis itself is not possible, as opposed to an error in the SQL
    private const int FirstAnalysisError = 11500, LastAnalysisError = 11599;
    private const int UsedMoreThanOnce = 11508;
    private const int InvalidColumn = 207, InvalidObject = 208, UsesTempTable = 11525;
    private static readonly int[] PermissionErrors = [229, 230, 262, 297, 300];

    public async Task<IReadOnlyList<TableInfo>> GetTablesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var db = new Db(connection, DbConfig.FromProviderFactory(SqlClientFactory.Instance));
        try
        {
            return await Catalog.ReadAsync(db, ColumnsSql, KeysSql, ReferencesSql, cancellationToken);
        }
        catch (SqlException e)
        {
            throw new NetsqlException($"Reading the schema failed: {settings.Redact(e.Message)}");
        }
    }

    public string? ParameterType(string csharpType) => csharpType switch
    {
        "bool" => "bit",
        "byte" => "tinyint",
        "short" => "smallint",
        "int" => "int",
        "long" => "bigint",
        "float" => "real",
        "double" => "float",
        "decimal" => "decimal(38,10)",
        "string" => "nvarchar(4000)",
        "char" => "nvarchar(1)",
        "byte[]" => "varbinary(8000)",
        "Guid" => "uniqueidentifier",
        "DateTime" => "datetime2",
        "DateTimeOffset" => "datetimeoffset",
        "DateOnly" => "date",
        "TimeOnly" or "TimeSpan" => "time",
        _ => null,
    };

    public async Task<DbConnection> ConnectAsync(CancellationToken cancellationToken) => await OpenAsync(cancellationToken);

    public string Explain(Exception e) => settings.Redact(e is SqlException { Errors: [var first, ..] } ? first.Message : e.Message);

    public bool SplitsAtGo => true;

    public async Task<QueryDescription> DescribeAsync(string sql, IReadOnlyDictionary<string, string> parameterTypes, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        var types = new Dictionary<string, string>(parameterTypes, StringComparer.OrdinalIgnoreCase);
        List<QueryParameter> found;
        try
        {
            found = await UndeclaredAsync(connection, sql, types, cancellationToken);
        }
        catch (SqlException e) when (e.Errors.Cast<SqlError>().Any(x => x.Number == UsedMoreThanOnce))
        {
            found = await RepeatedAsync(connection, sql, types, cancellationToken);
        }
        catch (SqlException e)
        {
            throw Translate(e);
        }
        foreach (var parameter in found) types[parameter.Name] = parameter.Type;

        try
        {
            var columns = await FirstResultSetAsync(connection, sql, types, cancellationToken);
            return new QueryDescription(InOrder(sql, types, found), Nullability.Correct(SqlText.Parse(sql), columns));
        }
        catch (SqlException e)
        {
            throw Translate(e);
        }
    }

    /// <summary>
    /// SQL Server does not deduce the type of a parameter that occurs more than once. Give each occurrence its own name,
    /// and use the type when they agree. The renamed text is used for nothing else.
    /// </summary>
    private async Task<List<QueryParameter>> RepeatedAsync(SqlConnection connection, string sql, Dictionary<string, string> types, CancellationToken cancellationToken)
    {
        var occurrences = SqlText.Parse(sql).Parameters
            .Where(p => p.Prefix == '@' && !types.ContainsKey(p.Name))
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .ToList();
        var originals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var renamed = new StringBuilder(sql);
        foreach (var (p, number, name) in occurrences.SelectMany(g => g.Select((p, i) => (p, i + 1, g.First().Name))).OrderByDescending(o => o.p.Start))
        {
            var alias = $"{name}__{number.ToString(CultureInfo.InvariantCulture)}";
            originals.Add(alias, name);
            renamed.Remove(p.Start, p.Length).Insert(p.Start, "@" + alias);
        }
        var names = occurrences.Select(g => g.First().Name).ToList();

        List<QueryParameter> found;
        try
        {
            found = await UndeclaredAsync(connection, renamed.ToString(), types, cancellationToken);
        }
        catch (SqlException e)
        {
            // a renamed occurrence can make valid SQL invalid (GROUP BY @x + 1), but not a name unknown
            if (e.Errors.Cast<SqlError>().Any(x => x.Number is InvalidColumn or InvalidObject || PermissionErrors.Contains(x.Number))) throw Translate(e);
            var named = NamesIn(e).Select(n => originals.GetValueOrDefault(n, n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            throw new ParameterTypeException(named.Count > 0 ? named : names);
        }

        var result = found.Where(p => !originals.ContainsKey(p.Name)).ToList();
        foreach (var group in found.Where(p => originals.ContainsKey(p.Name)).GroupBy(p => originals[p.Name], StringComparer.OrdinalIgnoreCase))
        {
            result.Add(new QueryParameter(group.Key, CommonType([.. group.Select(p => p.Type)]) ?? throw new ParameterTypeException([group.Key])));
        }
        return result;
    }

    /// <summary>The type all occurrences agree on; the longest when only the length differs; else null.</summary>
    internal static string? CommonType(IReadOnlyList<string> types)
    {
        var distinct = types.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (distinct.Count == 1) return distinct[0];
        var lengths = distinct.Select(t => LengthType().Match(t)).ToList();
        if (lengths.Any(m => !m.Success) || lengths.Select(m => m.Groups["name"].Value).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1) return null;
        return lengths.MaxBy(m => m.Groups["length"].Value is "max" ? int.MaxValue : int.Parse(m.Groups["length"].Value, CultureInfo.InvariantCulture))!.Value;
    }

    [GeneratedRegex(@"^(?<name>n?varchar|n?char|varbinary|binary)\((?<length>max|\d+)\)$", RegexOptions.IgnoreCase)]
    private static partial Regex LengthType();

    [GeneratedRegex(@"'@(\w+)'")]
    private static partial Regex ParameterInMessage();

    private static List<string> NamesIn(SqlException e)
        => [.. ParameterInMessage().Matches(e.Errors[0].Message).Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static async Task<List<QueryParameter>> UndeclaredAsync(SqlConnection connection, string sql, Dictionary<string, string> types, CancellationToken cancellationToken)
    {
        var result = new List<QueryParameter>();
        await using var command = Describe(connection, "sys.sp_describe_undeclared_parameters", sql, types);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new QueryParameter(reader.GetString("name").TrimStart('@'), reader.GetString("suggested_system_type_name")));
        }
        return result;
    }

    private static async Task<List<QueryColumn>> FirstResultSetAsync(SqlConnection connection, string sql, Dictionary<string, string> types, CancellationToken cancellationToken)
    {
        var result = new List<QueryColumn>();
        await using var command = Describe(connection, "sys.sp_describe_first_result_set", sql, types);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (reader.GetBoolean("is_hidden")) continue;
            var type = reader.IsDBNull("system_type_name") ? reader.GetString("user_type_name") : reader.GetString("system_type_name");
            result.Add(new QueryColumn(reader.IsDBNull("name") ? "" : reader.GetString("name"), type, CSharpType(type), reader.GetBoolean("is_nullable")));
        }
        return result;
    }

    private static SqlCommand Describe(SqlConnection connection, string procedure, string sql, Dictionary<string, string> types)
    {
        var command = new SqlCommand(procedure, connection) { CommandType = CommandType.StoredProcedure };
        command.Parameters.Add("@tsql", SqlDbType.NVarChar, -1).Value = sql;
        if (types.Count > 0)
            command.Parameters.Add("@params", SqlDbType.NVarChar, -1).Value = string.Join(", ", types.Select(t => $"@{t.Key} {t.Value}"));
        return command;
    }

    /// <summary>The parameters in the order the SQL first uses them; the database gives them in its own.</summary>
    private static List<QueryParameter> InOrder(string sql, Dictionary<string, string> types, List<QueryParameter> found)
    {
        var order = SqlText.Parse(sql).ParameterNames.Select((name, i) => (name, i)).ToDictionary(p => p.name, p => p.i, StringComparer.OrdinalIgnoreCase);
        // a type can be supplied for a parameter that the SQL does not use
        var used = types.Where(t => order.ContainsKey(t.Key) || found.Any(p => p.Name == t.Key));
        return [.. used.OrderBy(t => order.GetValueOrDefault(t.Key, int.MaxValue)).Select(t => new QueryParameter(t.Key, t.Value))];
    }

    private NetsqlException Translate(SqlException e)
    {
        var errors = e.Errors.Cast<SqlError>().ToList();
        if (errors.Any(x => x.Class >= 20) || errors.Any(x => x.Number is -2)) return new NetsqlException($"The database did not answer: {settings.Redact(errors[0].Message)}");
        var message = settings.Redact(errors[0].Message);
        if (errors.Any(x => x.Number == UsesTempTable || (x.Number == InvalidObject && x.Message.Contains("'#", StringComparison.Ordinal))))
            return new SqlNotAnalyzedException($"The SQL uses a temporary table: {message}");
        if (errors.Any(x => PermissionErrors.Contains(x.Number)))
            return new SqlNotAnalyzedException($"The login has no permission: {message}");
        if (errors.Any(x => x.Number is < FirstAnalysisError or > LastAnalysisError)) return new SqlRejectedException(message);
        return NamesIn(e) is { Count: > 0 } names ? new ParameterTypeException(names) : new SqlNotAnalyzedException(message);
    }

    /// <summary>The C# type a generated mapper reads the database type into, or null.</summary>
    internal static string? CSharpType(string type)
    {
        var length = type.IndexOf('(', StringComparison.Ordinal);
        return (length < 0 ? type : type[..length]).ToLowerInvariant() switch
        {
            "bit" => "bool",
            "tinyint" => "byte",
            "smallint" => "short",
            "int" => "int",
            "bigint" => "long",
            "decimal" or "numeric" or "money" or "smallmoney" => "decimal",
            "real" => "float",
            "float" => "double",
            "char" or "varchar" or "nchar" or "nvarchar" or "text" or "ntext" or "xml" or "json" => "string",
            "binary" or "varbinary" or "image" or "timestamp" or "rowversion" => "byte[]",
            "date" => "DateOnly",
            "time" => "TimeOnly",
            "datetime" or "datetime2" or "smalldatetime" => "DateTime",
            "datetimeoffset" => "DateTimeOffset",
            "uniqueidentifier" => "Guid",
            _ => null,
        };
    }

    private async Task<SqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(settings.ConnectionString);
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
