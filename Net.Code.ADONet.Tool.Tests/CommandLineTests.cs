using System.Text.Json;

using Net.Code.ADONet.Tool.Database;

namespace Net.Code.ADONet.Tool.Tests;

public class CommandLineTests
{
    private readonly Netsql _netsql = new();

    [Test]
    public async Task Help_says_which_command_runs_SQL_and_lists_the_commands()
    {
        var result = await _netsql.RunAsync("--help");
        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.Out).Contains("Only 'netsql query' runs the SQL");
        foreach (var command in new[] { "schema", "describe", "record", "check", "query", "mcp" })
            await Assert.That(result.Out).Contains($"\n  {command} ");
    }

    [Test]
    [Arguments("schema", "--unknown")]
    [Arguments("unknown")]
    [Arguments("record")]
    [Arguments("schema", "--provider", "access")]
    [Arguments("describe")]
    [Arguments("describe", "SELECT 1", "--file", "x.sql")]
    [Arguments("describe", "--file", "does-not-exist.sql")]
    [Arguments("describe", "SELECT @x", "--parameter", "x")]
    [Arguments("describe", "SELECT @x", "--parameter", "x=int; DROP TABLE T")]
    [Arguments("describe", " ")]
    [Arguments("check", "does-not-exist")]
    public async Task An_error_is_one_line_on_standard_error(params string[] args) => await AssertFails(await _netsql.RunAsync(args));

    [Test]
    public async Task A_missing_connection_variable_is_named()
    {
        _netsql.Variables.Remove("NETSQL_CONNECTION");
        var result = await _netsql.RunAsync("schema");
        await AssertFails(result);
        await Assert.That(result.Err).Contains("NETSQL_CONNECTION");
        await Assert.That((await _netsql.RunAsync("schema", "--connection-env", "SHOP_DB")).Err).Contains("SHOP_DB");
    }

    [Test]
    public async Task An_unsupported_provider_names_the_supported_ones()
    {
        var result = await _netsql.RunAsync("schema", "--provider", "access");
        await Assert.That(result.Err).Contains("sqlserver, postgresql, sqlite, mysql, oracle or db2");
    }

    [Test]
    public async Task The_provider_option_wins_and_another_variable_can_be_named()
    {
        _netsql.Variables["SHOP_DB"] = "Host=pg.example;Username=u1;Password=p1";
        var result = await _netsql.RunAsync("schema", "--provider", "PostgreSQL", "--connection-env", "SHOP_DB");
        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(_netsql.Settings!.Provider).IsEqualTo("postgresql");
        await Assert.That(_netsql.Settings.ConnectionString).StartsWith("Host=pg.example");
        // programs that netsql starts do not inherit it
        await Assert.That(_netsql.Variables.ContainsKey("SHOP_DB")).IsFalse();
    }

    [Test]
    [Arguments("sqlserver", "Server=x;Pasword=S3cret!pw")]
    [Arguments("sqlserver", "Server=x;Password=ab;S3cret!pw")]
    [Arguments("postgresql", "Host=x;Port=S3cret!pw")]
    [Arguments("sqlite", "Data Source=x;Pasword=S3cret!pw")]
    [Arguments("mysql", "Server=x;Port=S3cret!pw")]
    [Arguments("oracle", "Data Source=x;Pasword=S3cret!pw")]
    [Arguments("oracle", "Data Source=x;Connection Timeout=S3cret!pw")]
    [Arguments("db2", "Server=x;Password=ab;S3cret!pw")]
    public async Task An_invalid_connection_string_is_not_shown(string provider, string connectionString)
    {
        _netsql.Variables["NETSQL_CONNECTION"] = connectionString;
        var result = await _netsql.RunAsync("schema", "--provider", provider);
        await AssertFails(result);
        await Assert.That(result.Err).DoesNotContain("S3cret");
    }

    [Test]
    public async Task Connection_details_are_removed_from_messages()
    {
        var settings = ConnectionSettings.Read(n => _netsql.Variables.GetValueOrDefault(n), null, null);
        var message = settings.Redact($"Login failed for user 'appuser' on DBHOST.example\r\nwith {Netsql.Password}: {settings.ConnectionString}; the appusers table");
        await Assert.That(message).IsEqualTo("Login failed for user '***' on *** with ***: ***; the appusers table");
    }

    [Test]
    [Arguments("sqlserver", "Server=tcp:127.0.0.1,1;User Id=appuser;Password=S3cret!pw;Connect Timeout=2;ConnectRetryCount=0")]
    [Arguments("postgresql", "Host=127.0.0.1;Port=1;Username=appuser;Password=S3cret!pw;Timeout=2")]
    public async Task An_unreachable_database_gives_no_connection_details(string provider, string connectionString)
    {
        _netsql.RealDatabase = true;
        _netsql.Variables["NETSQL_CONNECTION"] = connectionString;
        var result = await _netsql.RunAsync("schema", "--provider", provider);
        await AssertFails(result);
        await Assert.That(result.Err).Contains("Connecting to the database failed");
        await Assert.That(result.Err).DoesNotContain("S3cret").And.DoesNotContain("127.0.0.1").And.DoesNotContain("appuser");
    }

    [Test]
    [Arguments("sqlite", "Data Source=/secret/shop.db;Password=S3cret!pw", "file /secret/shop.db")]
    [Arguments("mysql", "Server=db1.example,db2.example;Uid=appuser;Pwd=S3cret!pw", "db2.example appuser S3cret!pw")]
    [Arguments("oracle", "Data Source=db1.example:1521/SHOP;User Id=appuser;Password=S3cret!pw", "db1.example appuser S3cret!pw")]
    [Arguments("oracle", "Data Source=(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST=db1.example)(PORT=1521))(CONNECT_DATA=(SERVICE_NAME=SHOP)));User Id=appuser;Password=S3cret!pw", "db1.example appuser S3cret!pw")]
    [Arguments("db2", "Server=db1.example;Database=SHOP;User ID=on;PWD=1234567;Connect Timeout=5", "db1.example on 1234567")]
    [Arguments("db2", "Server=db1.example:50000;Database=SHOP;UID=appuser;Password=S3cret!pw;Connect Timeout=5", "db1.example appuser S3cret!pw")]
    public async Task Each_provider_removes_its_connection_details(string provider, string connectionString, string message)
    {
        var settings = ConnectionSettings.Read(_ => connectionString, null, provider);
        await Assert.That(settings.Redact(message).Replace("file ", "").Replace(" ", "").Trim('*')).IsEqualTo("");
        await Assert.That(settings.Redact("5 rows in SHOP")).IsEqualTo("5 rows in SHOP");
    }

    [Test]
    public async Task A_missing_DB2_driver_says_how_to_get_it()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"netsql-{Guid.NewGuid():N}");
        var error = await Assert.That(() => DB2DriverFile.Find(folder)).ThrowsExactly<NetsqlException>();
        await Assert.That(error!.Message).Contains("Net.IBM.Data.Db2").And.Contains("NETSQL_DB2_DRIVER");
    }

    [Test]
    public async Task The_newest_DB2_driver_that_runs_here_is_used()
    {
        var folder = Directory.CreateTempSubdirectory("netsql-");
        try
        {
            var package = OperatingSystem.IsWindows() ? "net.ibm.data.db2" : OperatingSystem.IsMacOS() ? "net.ibm.data.db2-osx" : "net.ibm.data.db2-lnx";
            foreach (var path in new[] { "9.0.0.400/lib/net8.0", "10.0.0.400/lib/net8.0", "10.0.0.400/lib/net10.0", "10.0.0.400/lib/netstandard2.1", "11.0.0.100/lib/net99.0" })
            {
                var lib = Directory.CreateDirectory(Path.Combine(folder.FullName, package, path));
                await File.WriteAllTextAsync(Path.Combine(lib.FullName, "IBM.Data.Db2.dll"), "");
            }
            await Assert.That(DB2DriverFile.Find(folder.FullName).Replace('\\', '/')).EndsWith("10.0.0.400/lib/net10.0/IBM.Data.Db2.dll");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Test]
    // Oracle ends a block comment at the first */, and other space than this can hide what follows from the check
    [Arguments("SELECT 1 FROM dual", "SELECT")]
    [Arguments(" -- a\n /* b */ (select 1 FROM dual)", "select")]
    [Arguments("/* /* */ DROP TABLE t /* */ */", "DROP")]
    [Arguments("/*+ x */WITH a AS (SELECT 1 FROM dual) SELECT 1 FROM a", "WITH")]
    [Arguments("-- a\rDROP TABLE t", null)]
    [Arguments("/* a", null)]
    [Arguments("\u00a0DROP TABLE t", null)]
    [Arguments("SELECT_1", null)]
    [Arguments("\"SELECT\"", null)]
    [Arguments("", null)]
    public async Task The_first_word_is_the_one_that_Oracle_reads(string sql, string? expected)
        => await Assert.That(OracleDatabase.FirstWord(sql)).IsEqualTo(expected);

    [Test]
    public async Task An_unexpected_error_shows_only_its_type()
    {
        _netsql.Database.Answer = _ => throw new InvalidOperationException(Netsql.Password);
        var result = await _netsql.RunAsync("describe", "SELECT 1");
        await AssertFails(result);
        await Assert.That(result.Err).Contains("InvalidOperationException").And.DoesNotContain(Netsql.Password);
    }

    [Test]
    public async Task Schema_filters_on_name_and_schema_and_writes_a_file()
    {
        _netsql.Database.Tables = [FakeDatabase.Table("OrderLines"), FakeDatabase.Table("Orders"), FakeDatabase.Table("Person"), FakeDatabase.Table("Orders", "old")];
        await Assert.That(await Names("--table", "Order*")).IsEqualTo("dbo.OrderLines,dbo.Orders,old.Orders");
        await Assert.That(await Names("--table", "OLD.*", "--table", "person")).IsEqualTo("dbo.Person,old.Orders");
        // a dot in a pattern is a dot
        await Assert.That(await Names("--table", "o.d.*")).IsEqualTo("");

        _netsql.Folder = Directory.CreateTempSubdirectory("netsql-tests-").FullName;
        try
        {
            _netsql.Variables["NETSQL_CONNECTION"] = "Server=dbhost";
            var printed = (await _netsql.RunAsync("schema")).Out;
            _netsql.Variables["NETSQL_CONNECTION"] = "Server=x";
            var result = await _netsql.RunAsync("schema", "--output", "schema.json");
            await Assert.That((result.ExitCode, result.Out, result.Err)).IsEqualTo((0, "", ""));
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(_netsql.Folder, "schema.json"))).IsEqualTo(printed);
            await Assert.That(printed).StartsWith("{\n  \"netsql-schema\": 1,").And.DoesNotContain("\r").And.DoesNotContain("dbhost");
        }
        finally
        {
            Directory.Delete(_netsql.Folder, recursive: true);
        }

        async Task<string> Names(params string[] args)
        {
            _netsql.Variables["NETSQL_CONNECTION"] = "Server=dbhost";
            var json = JsonDocument.Parse((await _netsql.RunAsync(["schema", .. args])).Out);
            return string.Join(",", json.RootElement.GetProperty("tables").EnumerateArray().Select(t => $"{t.GetProperty("schema")}.{t.GetProperty("name")}"));
        }
    }

    [Test]
    public async Task Describe_reads_an_argument_a_file_or_standard_input()
    {
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, "SELECT 2");
            _netsql.Input = "SELECT 3";
            foreach (var args in new string[][] { ["@x"], ["--file", file], [] })
            {
                _netsql.Variables["NETSQL_CONNECTION"] = "Server=x";
                await Assert.That((await _netsql.RunAsync(["describe", .. args, "-p", "@x=nvarchar(50)", "-p", "y = double precision"])).Err).IsEqualTo("");
            }
            // SQL that starts with @ is not a response file
            await Assert.That(string.Join("|", _netsql.Database.Described.Select(d => d.Sql))).IsEqualTo("@x|SELECT 2|SELECT 3");
            await Assert.That(_netsql.Database.Described[0].Types["x"]).IsEqualTo("nvarchar(50)");
            await Assert.That(_netsql.Database.Described[0].Types["y"]).IsEqualTo("double precision");
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Test]
    [Arguments("schema", "--connection", "Server=x;Password=TopSecret1")]
    [Arguments("schema", "--connection=Server=x;Password=TopSecret1")]
    [Arguments("schema", "--password", "TopSecret1")]
    [Arguments("schema", "Server=x;Password=TopSecret1")]
    [Arguments("Server=x;Password=TopSecret1")]
    [Arguments("schema", "--provider", "Server=x;Password=TopSecret1")]
    [Arguments("schema", "--provider", "sqlserver", "TopSecret1;")]
    [Arguments("schema", "--provider", "sqlserver", "--provider", "Password=TopSecret1")]
    [Arguments("schema", "--connection-env", "Server=x;Password=TopSecret1")]
    [Arguments("check", "Server=x;Password=TopSecret1")]
    [Arguments("describe", "--file", "Server=x;Password=TopSecret1")]
    [Arguments("describe", "SELECT 1", "Server=x;Password=TopSecret1")]
    [Arguments("describe", "SELECT @a", "--parameter", "Server=x;Password=TopSecret1")]
    [Arguments("describe", "SELECT @a", "--parameter", "a=Server=x;Password=TopSecret1")]
    [Arguments("record", "Server=x;Password=TopSecret1", "SELECT 1 AS A")]
    [Arguments("record", "Row", "SELECT 1 AS A", "--namespace", "Server=x;Password=TopSecret1")]
    [Arguments("schema", "-pTopSecret1")]
    [Arguments("schema", "-P", "Password=TopSecret1")]
    public async Task A_connection_string_passed_by_mistake_is_not_shown(params string[] args)
    {
        var result = await _netsql.RunAsync(args);
        await AssertFails(result);
        await Assert.That(result.Err).DoesNotContain("TopSecret1").IgnoringCase();
    }

    [Test]
    public async Task An_unknown_option_or_command_is_named()
    {
        await Assert.That((await _netsql.RunAsync("schema", "--connection", "x")).Err).Contains("'--connection'").And.Contains("NETSQL_CONNECTION");
        await Assert.That((await _netsql.RunAsync("shema")).Err).Contains("'shema'");
    }

    [Test]
    public async Task Describe_writes_text_and_json()
    {
        _netsql.Database.Answer = _ => new QueryDescription([new("age", "int")],
            [new("Id", "int", "int", false), new("Name", "nvarchar(50)", "string", true), new("", "geography", null, null)]);
        await Assert.That((await _netsql.RunAsync("describe", "SELECT 1")).Out).IsEqualTo("""
            parameters
              age  int
            columns
              Id         int           int              not null
              Name       nvarchar(50)  string           null
              (no name)  geography     (not supported)  null unknown

            """.ReplaceLineEndings("\n"));

        _netsql.Variables["NETSQL_CONNECTION"] = "Server=x";
        var json = JsonDocument.Parse((await _netsql.RunAsync("describe", "SELECT 1", "--json")).Out).RootElement;
        await Assert.That(json.GetProperty("parameters")[0].GetProperty("name").GetString()).IsEqualTo("age");
        var columns = json.GetProperty("columns");
        await Assert.That(columns[0].GetProperty("csharpType").GetString()).IsEqualTo("int");
        await Assert.That(columns[1].GetProperty("nullable").GetBoolean()).IsTrue();
        await Assert.That(columns[2].GetProperty("nullable").ValueKind).IsEqualTo(JsonValueKind.Null);
    }

    [Test]
    public async Task A_type_that_cannot_be_deduced_says_how_to_supply_it()
    {
        _netsql.Database.Answer = _ => throw new ParameterTypeException(["x"]);
        var result = await _netsql.RunAsync("describe", "SELECT @x");
        await AssertFails(result);
        await Assert.That(result.Err).Contains("--parameter x=<database type>");
    }

    [Test]
    [Arguments("nvarchar(50)", "nvarchar(50)", "nvarchar(50)")]
    [Arguments("nvarchar(50)", "nvarchar(100)", "nvarchar(100)")]
    [Arguments("nvarchar(max)", "nvarchar(4000)", "nvarchar(max)")]
    [Arguments("nvarchar(50)", "varchar(50)", null)]
    [Arguments("int", "bigint", null)]
    [Arguments("decimal(9,2)", "decimal(18,2)", null)]
    public async Task The_type_of_a_repeated_parameter(string first, string second, string? expected)
    {
        await Assert.That(SqlServerDatabase.CommonType([first, second])).IsEqualTo(expected);
        await Assert.That(SqlServerDatabase.CommonType([second, first])).IsEqualTo(expected);
    }

    internal static async Task AssertFails(CliResult result)
    {
        await Assert.That(result.ExitCode).IsEqualTo(2);
        await Assert.That(result.Out).IsEqualTo("");
        await Assert.That(result.Err.TrimEnd('\r', '\n')).StartsWith("netsql: ").And.DoesNotContain("\n");
    }
}
