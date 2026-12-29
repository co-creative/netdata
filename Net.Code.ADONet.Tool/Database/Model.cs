using System.Data.Common;
using System.Text.Json.Serialization;

namespace Net.Code.ADONet.Tool.Database;

/// <summary>What the commands ask a database. Its own methods never execute SQL they are given; only <c>netsql query</c> does, on <see cref="ConnectAsync"/>.</summary>
internal interface IDatabase
{
    /// <summary>All tables and views, except the database's own.</summary>
    Task<IReadOnlyList<TableInfo>> GetTablesAsync(CancellationToken cancellationToken);

    /// <summary>The parameters and the columns of the first result set of <paramref name="sql"/>.</summary>
    /// <param name="sql">The SQL; it is analysed, not executed.</param>
    /// <param name="parameterTypes">Database types the user supplies, by parameter name without prefix.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="SqlRejectedException">The SQL is not valid.</exception>
    /// <exception cref="SqlNotAnalyzedException">The database cannot tell.</exception>
    Task<QueryDescription> DescribeAsync(string sql, IReadOnlyDictionary<string, string> parameterTypes, CancellationToken cancellationToken);

    /// <summary>The database type of a parameter whose value has this C# type (<c>int</c>, <c>DateOnly</c>), or null.</summary>
    string? ParameterType(string csharpType);

    /// <summary>An open connection for <c>netsql query</c>, which may write when the connection string allows it.</summary>
    Task<DbConnection> ConnectAsync(CancellationToken cancellationToken);

    /// <summary>The message of the driver's exception, without connection details.</summary>
    string Explain(Exception e);

    /// <summary>Whether <c>GO</c> separates the batches of a script.</summary>
    bool SplitsAtGo => false;

    /// <summary>How the library compares column types with this database.</summary>
    TypeRules TypeRules => TypeRules.Default;
}

/// <summary>What <c>DbConfig</c> of the library says about a database.</summary>
/// <param name="Compares">Whether it compares column types at all (<c>CheckColumnTypes</c>).</param>
/// <param name="AllowsNarrowing">Whether a number may be read into a smaller type (<c>AllowNarrowingConversions</c>).</param>
/// <param name="ConvertsOffset">Whether the provider converts a value with an offset to a <c>DateTime</c>.</param>
internal sealed record TypeRules(bool Compares, bool AllowsNarrowing = false, bool ConvertsOffset = false)
{
    public static readonly TypeRules Default = new(Compares: true);
}

/// <summary>A table or view. <paramref name="Kind"/> is <c>table</c> or <c>view</c>.</summary>
internal sealed record TableInfo(string Schema, string Name, string Kind, IReadOnlyList<ColumnInfo> Columns, IReadOnlyList<string> PrimaryKey, IReadOnlyList<ForeignKey> ForeignKeys);

/// <summary>A column; <paramref name="Nullable"/> is null when the database does not know it (a view column of PostgreSQL).</summary>
internal sealed record ColumnInfo(string Name, string Type, bool? Nullable, bool Generated);

/// <summary>A foreign key; <paramref name="References"/> is <c>schema.table</c>.</summary>
internal sealed record ForeignKey(IReadOnlyList<string> Columns, string References, IReadOnlyList<string> ReferencedColumns);

/// <summary>What a query takes and returns.</summary>
internal sealed record QueryDescription(IReadOnlyList<QueryParameter> Parameters, IReadOnlyList<QueryColumn> Columns);

/// <summary>A parameter: its name without prefix, and its database type.</summary>
internal sealed record QueryParameter(string Name, string Type);

/// <summary>
/// A result column. <paramref name="CSharpType"/> is null when a generated mapper cannot read the type;
/// <paramref name="Nullable"/> is null when the database does not guarantee either answer.
/// </summary>
internal sealed record QueryColumn(string Name, string Type, [property: JsonPropertyName("csharpType")] string? CSharpType, bool? Nullable)
{
    /// <summary>The type of a parameter or column when the database does not tell it.</summary>
    public const string Unknown = "unknown";
}
