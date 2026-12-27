using System.Diagnostics;
using System.IO.Pipelines;
using System.Text.Json;

using Microsoft.Extensions.Hosting;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Net.Code.ADONet.Tool.Database;
using Net.Code.ADONet.Tool.Mcp;

namespace Net.Code.ADONet.Tool.Tests;

public class McpTests
{
    private readonly FakeDatabase _database = new();

    [Test]
    public async Task The_tools_are_read_only_and_have_no_connection_inputs()
    {
        await using var server = await Server.StartAsync(new McpSettings(_database, null));
        var tools = await server.Client.ListToolsAsync();
        await Assert.That(string.Join(",", tools.Select(t => t.Name).Order())).IsEqualTo("db_describe,db_record,db_schema");
        foreach (var tool in tools)
        {
            await Assert.That(tool.ProtocolTool.Annotations!.ReadOnlyHint).IsTrue();
            await Assert.That(tool.Description).IsNotEmpty();
            var inputs = tool.JsonSchema.GetProperty("properties").EnumerateObject().Select(p => p.Name);
            await Assert.That(inputs.Except(["tables", "sql", "name", "namespace", "parameterTypes"])).IsEmpty();
        }
    }

    [Test]
    public async Task Describe_and_record_return_what_the_commands_print()
    {
        var netsql = new Netsql();
        netsql.Database.Answer = _database.Answer = _ => new QueryDescription([new("id", "int")], [new("Id", "int", "int", false)]);
        await using var server = await Server.StartAsync(new McpSettings(_database, null));

        var described = await server.CallAsync("db_describe", new { sql = "SELECT Id FROM T WHERE Id = @id", parameterTypes = new[] { "id=int" } });
        await Assert.That(Text(described)).IsEqualTo((await netsql.RunAsync("describe", "SELECT Id FROM T WHERE Id = @id", "--json")).Out);
        await Assert.That(described.StructuredContent!.Value.GetProperty("columns")[0].GetProperty("name").GetString()).IsEqualTo("Id");
        await Assert.That(_database.Described[0].Types["id"]).IsEqualTo("int");

        netsql.Variables["NETSQL_CONNECTION"] = "Server=x";
        var record = await server.CallAsync("db_record", new { sql = "SELECT 1", name = "Person", @namespace = "My.App" });
        await Assert.That(Text(record)).IsEqualTo((await netsql.RunAsync("record", "Person", "SELECT 1", "--namespace", "My.App")).Out);
    }

    [Test]
    public async Task A_failure_is_a_tool_error_and_the_next_call_works()
    {
        await using var server = await Server.StartAsync(new McpSettings(_database, null));
        foreach (var (error, expected) in new (Exception, string)[]
        {
            (new SqlRejectedException("Invalid column name 'X'."), "Invalid column name 'X'."),
            (new ParameterTypeException(["x"]), "x=<database type>"),
            (new NetsqlException("Connecting to the database failed: ConnectionRefused."), "Connecting"),
            (new InvalidOperationException(Netsql.Password), "InvalidOperationException"),
        })
        {
            _database.Answer = _ => throw error;
            var failed = await server.CallAsync("db_describe", new { sql = "SELECT X" });
            await Assert.That(failed.IsError).IsTrue();
            await Assert.That(Text(failed)).Contains(expected).And.DoesNotContain(Netsql.Password);
        }
        await Assert.That(server.Log.ToString()).DoesNotContain(Netsql.Password);
        _database.Answer = _ => FakeDatabase.Columns();
        await Assert.That((await server.CallAsync("db_describe", new { sql = "SELECT 1" })).IsError is true).IsFalse();
    }

    [Test]
    public async Task A_missing_or_wrong_argument_is_named()
    {
        await using var server = await Server.StartAsync(new McpSettings(_database, null));
        foreach (var (tool, arguments, expected) in new (string, object, string)[]
        {
            ("db_describe", new { }, "db_describe needs the argument 'sql'."),
            ("db_record", new { @namespace = "X" }, "db_record needs the argument 'sql' and 'name'."),
            ("db_describe", new { sql = 1 }, "The argument 'sql' of db_describe must be a string."),
            ("db_schema", new { tables = "Order*" }, "The argument 'tables' of db_schema must be an array of strings."),
        })
        {
            var result = await server.CallAsync(tool, arguments);
            await Assert.That(result.IsError).IsTrue();
            await Assert.That(Text(result)).IsEqualTo(expected);
        }
        await Assert.That((await server.CallAsync("db_schema", new { tables = (string[]?)null })).IsError is true).IsFalse();
    }

    [Test]
    public async Task A_large_schema_gives_only_names()
    {
        _database.Tables = [.. Enumerable.Range(0, 51).Select(i => FakeDatabase.Table($"T{i}"))];
        await using var server = await Server.StartAsync(new McpSettings(_database, null));
        var all = (await server.CallAsync("db_schema", new { })).StructuredContent!.Value;
        await Assert.That(all.GetProperty("names").GetArrayLength()).IsEqualTo(51);
        await Assert.That(all.GetProperty("note").GetString()).Contains("narrower");
        await Assert.That(all.TryGetProperty("tables", out _)).IsFalse();
        var some = (await server.CallAsync("db_schema", new { tables = new[] { "T1*" } })).StructuredContent!.Value;
        await Assert.That(some.GetProperty("tables").GetArrayLength()).IsEqualTo(11);
    }

    [Test]
    public async Task Check_exists_only_with_a_project_and_reads_changed_files()
    {
        using var sample = await SampleProject.CreateAsync("db.Sql(\"SELECT Wrong\").AsNonQuery();");
        _database.Answer = sql => sql.Contains("Wrong", StringComparison.Ordinal) ? throw new SqlRejectedException("no") : FakeDatabase.Columns();
        await using var server = await Server.StartAsync(new McpSettings(_database, sample.ProjectFile));
        var tool = (await server.Client.ListToolsAsync()).Single(t => t.Name == "db_check");
        await Assert.That(tool.Description).Contains("build files");
        await Assert.That(tool.JsonSchema.TryGetProperty("properties", out var inputs) && inputs.EnumerateObject().Any()).IsFalse();

        await Assert.That(await Problems()).IsEqualTo(1);
        await sample.WriteAsync("db.Sql(\"SELECT Right\").AsNonQuery();");
        await Assert.That(await Problems()).IsEqualTo(0);

        async Task<int> Problems()
        {
            var result = await server.CallAsync("db_check", new { });
            if (result.IsError is true) Assert.Fail(Text(result));
            return result.StructuredContent!.Value.GetProperty("problems").GetArrayLength();
        }
    }

    [Test]
    public async Task The_process_writes_only_the_protocol_and_survives_an_unreachable_database()
    {
        var start = new ProcessStartInfo("dotnet", [ToolPath(), "mcp", "--provider", "postgresql"])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["NETSQL_CONNECTION"] = "Host=127.0.0.1;Port=1;Username=u1;Password=S3cret!pw;Timeout=2";
        using var process = Process.Start(start)!;
        var stderr = process.StandardError.ReadToEndAsync();
        await SendAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""");
        await ReceiveAsync(1);
        await SendAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        for (var id = 2; id <= 3; id++)
        {
            await SendAsync("""{"jsonrpc":"2.0","id":ID,"method":"tools/call","params":{"name":"db_schema","arguments":{}}}""".Replace("ID", $"{id}", StringComparison.Ordinal));
            var answer = await ReceiveAsync(id);
            await Assert.That(answer).Contains("Connecting to the database failed").And.DoesNotContain("S3cret").And.DoesNotContain("127.0.0.1");
        }
        process.StandardInput.Close();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.That(process.ExitCode).IsEqualTo(0);
        await Assert.That(await stderr).DoesNotContain("S3cret");

        async Task SendAsync(string message)
        {
            await process.StandardInput.WriteLineAsync(message);
            await process.StandardInput.FlushAsync();
        }

        async Task<string> ReceiveAsync(int id)
        {
            while (true)
            {
                var line = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)) ?? throw new InvalidOperationException("The server stopped. " + await stderr);
                // every line is a message: anything else fails to parse
                var message = JsonDocument.Parse(line).RootElement;
                if (message.TryGetProperty("id", out var value) && value.GetInt32() == id) return line;
            }
        }
    }

    /// <summary>The tool in its own output folder: the test project's folder has the assemblies for another framework.</summary>
    private static string ToolPath()
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        return Path.Combine(output.Parent!.Parent!.Parent!.Parent!.FullName, "Net.Code.ADONet.Tool", "bin", output.Parent.Name, "net10.0", "netsql.dll");
    }

    private static string Text(CallToolResult result) => ((TextContentBlock)result.Content[0]).Text;

    /// <summary>The real server, connected to a client through pipes.</summary>
    private sealed class Server(IHost host, McpClient client, StringWriter log) : IAsyncDisposable
    {
        public McpClient Client { get; } = client;

        public StringWriter Log { get; } = log;

        public static async Task<Server> StartAsync(McpSettings settings)
        {
            var toServer = new Pipe();
            var toClient = new Pipe();
            var log = new StringWriter();
            var host = NetsqlMcpServer.CreateHost(toServer.Reader.AsStream(), toClient.Writer.AsStream(), settings, log);
            await host.StartAsync();
            var client = await McpClient.CreateAsync(new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()));
            return new Server(host, client, log);
        }

        public async Task<CallToolResult> CallAsync(string tool, object arguments)
            => await Client.CallToolAsync(tool, JsonSerializer.SerializeToElement(arguments).EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value));

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            await host.StopAsync();
            host.Dispose();
        }
    }
}
