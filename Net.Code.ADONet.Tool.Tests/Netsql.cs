using System.Data.Common;

using Microsoft.Data.Sqlite;

using Net.Code.ADONet.Tool.Cli;
using Net.Code.ADONet.Tool.Database;

namespace Net.Code.ADONet.Tool.Tests;

/// <summary>The outcome of running netsql in-process.</summary>
public sealed record CliResult(int ExitCode, string Out, string Err);

/// <summary>Runs netsql in-process with a fake database and environment.</summary>
internal sealed class Netsql
{
    public const string Password = "S3cret!pw";

    public FakeDatabase Database { get; } = new();

    public Dictionary<string, string?> Variables { get; } = new()
    {
        ["NETSQL_CONNECTION"] = $"Server=dbhost.example;User Id=appuser;Password={Password}",
        ["NETSQL_PROVIDER"] = "sqlserver",
    };

    public string? Input { get; set; }

    public string Folder { get; set; } = Directory.GetCurrentDirectory();

    /// <summary>The settings the command opened the database with.</summary>
    public ConnectionSettings? Settings { get; private set; }

    /// <summary>Replaces the fake database with the real one for the settings.</summary>
    public bool RealDatabase { get; set; }

    public async Task<CliResult> RunAsync(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var environment = new ToolEnvironment(
            name => Variables.GetValueOrDefault(name),
            name => Variables.Remove(name),
            Input is null ? null : new StringReader(Input),
            Folder,
            settings =>
            {
                Settings = settings;
                return RealDatabase ? Databases.Create(settings) : Database;
            });
        var exitCode = await NetsqlCommandLine.RunAsync(args, stdout, stderr, environment);
        return new CliResult(exitCode, stdout.ToString(), stderr.ToString());
    }
}

/// <summary>A database with answers that the test sets.</summary>
internal sealed class FakeDatabase : IDatabase
{
    public List<TableInfo> Tables { get; set; } = [];

    /// <summary>The answer for a SQL text; throws to refuse it.</summary>
    public Func<string, QueryDescription> Answer { get; set; } = _ => new QueryDescription([], []);

    public List<(string Sql, IReadOnlyDictionary<string, string> Types)> Described { get; } = [];

    public Task<IReadOnlyList<TableInfo>> GetTablesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TableInfo>>(Tables);

    public Task<QueryDescription> DescribeAsync(string sql, IReadOnlyDictionary<string, string> parameterTypes, CancellationToken cancellationToken)
    {
        Described.Add((sql, parameterTypes));
        return Task.FromResult(Answer(sql));
    }

    /// <summary>The SQLite database that <c>netsql query</c> gets.</summary>
    public string Connection { get; set; } = "Data Source=:memory:";

    /// <summary>As SQL Server.</summary>
    public bool SplitsAtGo => true;

    public async Task<DbConnection> ConnectAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(Connection);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    public string Explain(Exception e) => e.Message;

    public string? ParameterType(string csharpType) => csharpType == "string" ? "nvarchar(4000)" : null;

    public static TableInfo Table(string name, string schema = "dbo")
        => new(schema, name, "table", [new ColumnInfo("Id", "int", false, true), new ColumnInfo("Name", "nvarchar(50)", true, false)], ["Id"], []);

    public static QueryDescription Columns(params QueryColumn[] columns) => new([], columns);
}
