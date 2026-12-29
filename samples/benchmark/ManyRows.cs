using System.Data.Common;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Net.Code.ADONet;
using Npgsql;
using Perfolizer.Horology;

/// <summary>
/// Reads rows with a generated mapper. Compare this repository with a release by running both:
/// <code>
/// dotnet run -c Release --artifacts-path [folder 1] -- --filter *ManyRows*
/// dotnet run -c Release --artifacts-path [folder 2] -p:AdoNetVersion=8.0.0 -- --filter *ManyRows*
/// </code>
/// Set BENCHMARK_SQLSERVER and BENCHMARK_POSTGRESQL to a connection string to measure these too; the tables are temporary.
/// </summary>
[Config(typeof(InProcess))]
[MemoryDiagnoser]
public class ManyRows
{
    // in process: the project that BenchmarkDotNet generates otherwise does not know AdoNetVersion
    private sealed class InProcess : ManualConfig
    {
        public InProcess() => AddJob(Job.Default.WithToolchain(InProcessEmitToolchain.Instance)
            .WithWarmupCount(4).WithIterationCount(12).WithIterationTime(TimeInterval.FromMilliseconds(150)));
    }

    private Db _db = null!;
    private string _sql = "";

    public static IEnumerable<string> Databases()
    {
        yield return "Sqlite";
        if (Environment.GetEnvironmentVariable("BENCHMARK_SQLSERVER") is { Length: > 0 }) yield return "SqlServer";
        if (Environment.GetEnvironmentVariable("BENCHMARK_POSTGRESQL") is { Length: > 0 }) yield return "PostgreSql";
    }

    [ParamsSource(nameof(Databases))]
    public string Database { get; set; } = "";

    [Params(1, 1000)]
    public int Rows { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _db = Database switch
        {
            "SqlServer" => new Db(Environment.GetEnvironmentVariable("BENCHMARK_SQLSERVER")!, SqlClientFactory.Instance),
            "PostgreSql" => new Db(Environment.GetEnvironmentVariable("BENCHMARK_POSTGRESQL")!, NpgsqlFactory.Instance),
            _ => new Db("Data Source=:memory:", SqliteFactory.Instance)
        };
        _db.Connect();
        var (create, table) = Database == "SqlServer" ? ("CREATE TABLE", "#Item") : ("CREATE TEMP TABLE", "Item");
        var date = Database == "PostgreSql" ? "timestamp" : "datetime";
        _db.Execute($"{create} {table} (Id int PRIMARY KEY, Name varchar(100) NOT NULL, Created {date} NOT NULL, Changed {date} NOT NULL, "
            + "C1 int, C2 int, C3 int, C4 int, C5 int, C6 int, C7 int, C8 int, C9 int)");
        for (var i = 1; i <= Rows; i++)
            _db.Execute($"INSERT INTO {table} VALUES ({i}, 'item {i}', '2026-01-01 10:00:00', '2026-01-02 10:00:00', 1, NULL, 3, NULL, 5, NULL, 7, NULL, 9)");
        _sql = $"SELECT Id, Name, Created, Changed, C1, C2, C3, C4, C5, C6, C7, C8, C9 FROM {table}";
    }

    [GlobalCleanup]
    public void Cleanup() => _db.Dispose();

    [Benchmark]
    public List<Wide> Columns13() => _db.Sql(_sql).AsEnumerable<Wide>().ToList();

    [Benchmark]
    public List<Narrow> Columns2() => _db.Sql(_sql.Replace(", Created, Changed, C1, C2, C3, C4, C5, C6, C7, C8, C9", "", StringComparison.Ordinal)).AsEnumerable<Narrow>().ToList();
}

[MapFromDataRecord]
public partial record Narrow(int Id, string Name);

[MapFromDataRecord]
public partial record Wide(int Id, string Name, DateTime Created, DateTime Changed,
    int? C1, int? C2, int? C3, int? C4, int? C5, int? C6, int? C7, int? C8, int? C9);
