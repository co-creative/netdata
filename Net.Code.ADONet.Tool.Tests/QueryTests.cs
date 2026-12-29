using System.Globalization;

using Microsoft.Data.Sqlite;

using Net.Code.ADONet.Tool.Commands;

namespace Net.Code.ADONet.Tool.Tests;

/// <summary><c>netsql query</c>, on a SQLite file.</summary>
public sealed class QueryTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"netsql-{Guid.NewGuid():N}.db");
    private readonly Netsql _netsql = new() { RealDatabase = true };

    public QueryTests()
    {
        using var connection = new SqliteConnection($"Data Source={_file};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE Person (Id INTEGER PRIMARY KEY, Name TEXT); INSERT INTO Person VALUES (1, 'Ann'), (12, NULL)";
        command.ExecuteNonQuery();
    }

    public void Dispose() => File.Delete(_file);

    private async Task<CliResult> QueryAsync(params string[] args)
    {
        _netsql.Variables["NETSQL_PROVIDER"] = "sqlite";
        // a command removes the variable
        if (!_netsql.Variables.TryGetValue("NETSQL_CONNECTION", out var value) || !value!.StartsWith("Data Source", StringComparison.Ordinal))
            _netsql.Variables["NETSQL_CONNECTION"] = $"Data Source={_file}";
        var result = await _netsql.RunAsync(["query", .. args]);
        return result with { Out = result.Out.Replace("\r\n", "\n"), Err = result.Err.Replace("\r\n", "\n") };
    }

    private async Task<string> CountAsync() => (await QueryAsync("SELECT COUNT(*) AS n FROM Person", "--csv")).Out.Split('\n')[1];

    [Test]
    public async Task Rows_are_a_table()
    {
        var result = await QueryAsync("SELECT Id, Name FROM Person ORDER BY Id");
        await Assert.That(result).IsEqualTo(new CliResult(0, "Id  Name\n--  ----\n 1  Ann\n12  NULL\n(2 rows)\n", ""));
    }

    [Test]
    public async Task No_rows_and_several_results_are_tables_too()
        => await Assert.That((await QueryAsync("SELECT Id FROM Person WHERE Id = 0; SELECT 1 AS One")).Out).IsEqualTo("Id\n--\n(0 rows)\n\nOne\n---\n  1\n(1 row)\n");

    [Test]
    public async Task A_table_says_when_there_are_more_rows()
    {
        const string sql = "SELECT Id FROM Person ORDER BY Id";
        await Assert.That((await QueryAsync(sql, "--max-rows", "1")).Out).IsEqualTo("Id\n--\n 1\n(the first 1 row; there are more, see --max-rows)\n");
        await Assert.That((await QueryAsync(sql, "--max-rows", "2")).Out).EndsWith("(2 rows)\n");
        const string many = "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 1001) SELECT i FROM n";
        await Assert.That((await QueryAsync(many)).Out).Contains("\n1000\n(the first 1000 rows; there are more");
        await Assert.That((await QueryAsync(many, "--csv")).Out).EndsWith("\n1001\n");
    }

    [Test]
    public async Task A_statement_behind_a_shortened_table_still_runs()
    {
        await QueryAsync("SELECT Id FROM Person; DELETE FROM Person", "--max-rows", "1");
        await Assert.That(await CountAsync()).IsEqualTo("0");
    }

    [Test]
    public async Task Control_characters_do_not_reach_the_terminal()
        => await Assert.That((await QueryAsync("SELECT 'a' || char(27) || '[2J' || char(10) || char(9) || char(155) AS x")).Out).Contains("\na\\u001b[2J\\n\\t\\u009b\n");

    [Test]
    public async Task Csv_follows_rfc_4180_and_tells_null_from_empty()
    {
        _netsql.Variables["NETSQL_PROVIDER"] = "sqlite";
        _netsql.Variables["NETSQL_CONNECTION"] = $"Data Source={_file}";
        var result = await _netsql.RunAsync("query", "SELECT NULL AS a, '' AS \"b,c\", 'say \"hi\"' AS d, 'x' || char(10) || 'y' AS e, 1.5 AS f, x'01ff' AS g", "--csv");
        await Assert.That(result.Out).IsEqualTo("a,\"b,c\",d,e,f,g\r\n,\"\",\"say \"\"hi\"\"\",\"x\ny\",1.5,0x01FF\r\n");
    }

    [Test]
    public async Task Csv_holds_one_result()
    {
        var result = await QueryAsync("SELECT 1 AS a; SELECT 2 AS b", "--csv");
        await Assert.That(result.ExitCode).IsEqualTo(2);
        await Assert.That(result.Err).Contains("more than one result");
    }

    [Test]
    public async Task Sql_that_changes_data_runs_once_and_says_how_many_rows()
    {
        var result = await QueryAsync("INSERT INTO Person (Name) VALUES ('Bob')");
        await Assert.That(result).IsEqualTo(new CliResult(0, "", "(1 row affected)\n"));
        await Assert.That(await CountAsync()).IsEqualTo("3");
    }

    [Test]
    public async Task The_connection_decides_whether_it_can_write()
    {
        _netsql.Variables["NETSQL_CONNECTION"] = $"Data Source={_file};Mode=ReadOnly";
        var result = await QueryAsync("DELETE FROM Person");
        await CommandLineTests.AssertFails(result);
        await Assert.That(result.Err).Contains("readonly");
        await Assert.That(await CountAsync()).IsEqualTo("2");
    }

    [Test]
    public async Task A_missing_file_is_not_created()
    {
        var missing = _file + ".missing";
        _netsql.Variables["NETSQL_CONNECTION"] = $"Data Source={missing}";
        await CommandLineTests.AssertFails(await QueryAsync("CREATE TABLE t (a INT)"));
        await Assert.That(File.Exists(missing)).IsFalse();
    }

    [Test]
    [Arguments("SELECT nope FROM Person")]
    [Arguments("SELECT @x")]
    [Arguments(" ")]
    [Arguments("SELECT 1", "--max-rows", "0")]
    [Arguments("SELECT 1", "--max-rows", "5", "--csv")]
    [Arguments("SELECT 1", "--parameter", "x=int")]
    public async Task An_error_is_one_line_on_standard_error(params string[] args) => await CommandLineTests.AssertFails(await QueryAsync(args));

    [Test]
    public async Task Batches_run_in_order_until_one_fails()
    {
        _netsql.RealDatabase = false;
        _netsql.Database.Connection = $"Data Source={_file};Pooling=False";
        var result = await QueryAsync("INSERT INTO Person VALUES (2, 'b')\nGO\nINSERT INTO Nope VALUES (1)\ngo\nINSERT INTO Person VALUES (3, 'c')");
        await Assert.That(result.ExitCode).IsEqualTo(2);
        await Assert.That(result.Err).Contains("Batch 2 of 3 failed");
        _netsql.RealDatabase = true;
        await Assert.That(await CountAsync()).IsEqualTo("3");
    }

    [Test]
    public async Task Go_with_a_count_runs_nothing()
    {
        _netsql.RealDatabase = false;
        _netsql.Database.Connection = $"Data Source={_file};Pooling=False";
        await CommandLineTests.AssertFails(await QueryAsync("DELETE FROM Person\nGO 5"));
        _netsql.RealDatabase = true;
        await Assert.That(await CountAsync()).IsEqualTo("2");
    }

    // most are the cases of Net.Code.SqlConsole
    [Test]
    [Arguments("")]
    [Arguments("GO\r\n")]
    [Arguments("GO\r\nGO")]
    [Arguments("GO")]
    [Arguments("GX test", "GX test")]
    [Arguments("GOD", "GOD")]
    [Arguments("-- abc", "-- abc")]
    [Arguments("foo\r\ngo\r\nbar", "foo\r\n", "bar")]
    [Arguments("foo\r\nGO \r\nbar", "foo\r\n", "bar")]
    [Arguments("foo\r\n go", "foo\r\n")]
    [Arguments("foo\r\ngo\r\nGO\r\nbar", "foo\r\n", "bar")]
    [Arguments("foo\r\nGO --x\r\nbar", "foo\r\n", "bar")]
    [Arguments("foo\r\nGO\r\nfoo_go_bar\r\nGO\r\n", "foo\r\n", "foo_go_bar\r\n")]
    [Arguments("foo\r\nGOD\r\nbar", "foo\r\nGOD\r\nbar")]
    [Arguments("foo\r\nGO TEST\r\n", "foo\r\nGO TEST\r\n")]
    [Arguments("'foo ''bar'''\r\nGO", "'foo ''bar'''\r\n")]
    [Arguments("'foo /*bar*/'\r\nGO", "'foo /*bar*/'\r\n")]
    [Arguments("'foo\r\nGO\r\nbar'", "'foo\r\nGO\r\nbar'")]
    [Arguments("'foo''\r\nGO\r\nbar'", "'foo''\r\nGO\r\nbar'")]
    [Arguments("\"foo\nGO\n\"", "\"foo\nGO\n\"")]
    [Arguments("[it's]\nGO\nbar", "[it's]\n", "bar")]
    [Arguments("foo /*\r\nGO\r\n*/bar", "foo /*\r\nGO\r\n*/bar")]
    [Arguments("/* /* a */\nGO\n*/\nGO\nbar", "/* /* a */\nGO\n*/\n", "bar")]
    [Arguments("-- it's\nGO\nbar", "-- it's\n", "bar")]
    [Arguments("SELECT 1 GO\nbar", "SELECT 1 GO\nbar")]
    public async Task Go_on_a_line_of_its_own_ends_a_batch(string script, params string[] expected)
        => await Assert.That(string.Join("|", BatchSplitter.Split(script))).IsEqualTo(string.Join("|", expected));

    [Test]
    public async Task Values_are_the_same_in_every_culture()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("nl-BE");
        try
        {
            var date = new DateTime(2026, 12, 29, 13, 5, 0);
            object[] values = [1.5m, 1.5, true, date, date.AddMilliseconds(120), new DateTimeOffset(date, TimeSpan.FromHours(1)), new DateOnly(2026, 1, 2), new TimeOnly(3, 4), new TimeSpan(1, 2, 3), new[] { 1.5, 2 }];
            await Assert.That(string.Join("|", values.Select(ValueText.Format)))
                .IsEqualTo("1.5|1.5|true|2026-12-29 13:05:00|2026-12-29 13:05:00.12|2026-12-29 13:05:00+01:00|2026-01-02|03:04:00|01:02:03|{1.5,2}");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
