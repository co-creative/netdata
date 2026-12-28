using System.ComponentModel;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using Net.Code.ADONet.Tool.Commands;

namespace Net.Code.ADONet.Tool.Mcp;

/// <summary>The tools every server has. They call the same command classes as the command line.</summary>
[McpServerToolType]
internal static class DatabaseTools
{
    /// <summary>The most tables <c>db_schema</c> describes in one result.</summary>
    internal const int MaxTables = 50;

    private const string SqlDescription = "The SQL, with named parameters (@name; :name for Oracle). It is analysed, never executed.";
    private const string TypesDescription = "Database types of parameters the database cannot deduce, as name=type, such as id=int.";

    [McpServerTool(Name = "db_schema", Title = "Tables and columns", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("The tables and views of the database with their columns, database types, nullability, primary key and foreign keys. " +
        "Use it before writing SQL. With more than 50 matches it returns only the names.")]
    public static Task<CallToolResult> Schema(
        McpSettings settings,
        ILogger<McpSettings> logger,
        [Description("Only tables and views that match one of these: name or schema.name, with * as wildcard. Omit for all.")] string[]? tables = null,
        CancellationToken cancellationToken = default)
        => ToolCall.RunAsync(logger, async () =>
        {
            var schema = await SchemaCommand.RunAsync(settings.Database, tables ?? [], cancellationToken);
            return schema.Tables.Count <= MaxTables
                ? Json.Write(schema)
                : Json.Write(new
                {
                    Note = $"{schema.Tables.Count} tables and views match, so these are only their names. Ask again with a narrower pattern in 'tables' to get the columns.",
                    Names = schema.Tables.Select(t => $"{t.Schema}.{t.Name}"),
                });
        });

    [McpServerTool(Name = "db_describe", Title = "Describe a query", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("The parameters of a SQL statement and the columns of its first result set, with database type, C# type and nullability " +
        "(null when unknown). Use it to check SQL you wrote. It does not run the SQL and returns no rows.")]
    public static Task<CallToolResult> Describe(
        McpSettings settings,
        ILogger<McpSettings> logger,
        [Description(SqlDescription)] string sql,
        [Description(TypesDescription)] string[]? parameterTypes = null,
        CancellationToken cancellationToken = default)
        => ToolCall.RunAsync(logger, async () =>
            Json.Write(await DescribeCommand.RunAsync(settings.Database, sql, DescribeCommand.ParameterTypes(parameterTypes ?? []), cancellationToken)));

    [McpServerTool(Name = "db_record", Title = "Write a record for a query", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("The C# source of the [MapFromDataRecord] record that reads the result of a query with Net.Code.ADONet: " +
        "db.Sql(sql).AsEnumerable<Name>(). It writes no file and does not run the SQL.")]
    public static Task<CallToolResult> Record(
        McpSettings settings,
        ILogger<McpSettings> logger,
        [Description(SqlDescription)] string sql,
        [Description("The name of the record.")] string name,
        [Description("The namespace of the record.")] string? @namespace = null,
        [Description(TypesDescription)] string[]? parameterTypes = null,
        CancellationToken cancellationToken = default)
        => ToolCall.RunAsync(logger, () =>
            RecordCommand.RunAsync(settings.Database, name, @namespace, sql, DescribeCommand.ParameterTypes(parameterTypes ?? []), cancellationToken));
}

/// <summary>The tool a server has when the user named a project.</summary>
[McpServerToolType]
internal static class ProjectTools
{
    [McpServerTool(Name = "db_check", Title = "Check the project's SQL", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Checks every constant db.Sql(\"...\") in the user's C# project against the database: SQL the database rejects, mapped columns " +
        "the query does not return or whose type does not fit the property, and nullable columns read into non-nullable properties. Reads the files as they are now. " +
        "It evaluates the project's build files, as dotnet build does, but does not run the SQL.")]
    public static Task<CallToolResult> Check(McpSettings settings, ILogger<McpSettings> logger, CancellationToken cancellationToken = default)
        => ToolCall.RunAsync(logger, async () =>
        {
            var project = settings.Project!;
            var uses = await ProjectReader.ReadAsync(project, cancellationToken);
            return Json.Write(await CheckCommand.RunAsync(settings.Database, uses, Path.GetDirectoryName(project)!, cancellationToken));
        });
}

/// <summary>Turns the outcome of a command into a tool result.</summary>
internal static class ToolCall
{
    /// <summary>Says which argument is missing or has another type. The server itself only reports that the call failed.</summary>
    public static McpRequestHandler<CallToolRequestParams, CallToolResult> CheckArguments(McpRequestHandler<CallToolRequestParams, CallToolResult> next)
        => async (context, cancellationToken) =>
        {
            if (context.MatchedPrimitive is McpServerTool { ProtocolTool: { InputSchema: var schema } tool })
            {
                var arguments = context.Params?.Arguments;
                bool Has(string name) => arguments is not null && arguments.TryGetValue(name, out var value) && value.ValueKind is not JsonValueKind.Null;
                var required = schema.TryGetProperty("required", out var names) ? names.EnumerateArray().Select(n => n.GetString()!).ToList() : [];
                if (required.Where(n => !Has(n)).ToList() is { Count: > 0 } missing)
                    return Text($"{tool.Name} needs the argument {string.Join(" and ", missing.Select(n => $"'{n}'"))}.", isError: true);
                foreach (var property in schema.GetProperty("properties").EnumerateObject().Where(p => Has(p.Name)))
                {
                    var array = property.Value.TryGetProperty("items", out _);
                    if (arguments![property.Name].ValueKind != (array ? JsonValueKind.Array : JsonValueKind.String))
                        return Text($"The argument '{property.Name}' of {tool.Name} must be {(array ? "an array of strings" : "a string")}.", isError: true);
                }
            }
            return await next(context, cancellationToken);
        };

    public static async Task<CallToolResult> RunAsync(ILogger logger, Func<Task<string>> work)
    {
        try
        {
            return Text(await work(), isError: false);
        }
        catch (ParameterTypeException e)
        {
            return Text($"{e.Message} Supply it in parameterTypes, as {string.Join(", ", e.Names.Select(n => $"{n}=<database type>"))}.", isError: true);
        }
        catch (NetsqlException e)
        {
            return Text(e.Message, isError: true);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Unexpected error in a tool call.");
            return Text($"Unexpected error: {e.GetType().Name}.", isError: true);
        }
    }

    private static CallToolResult Text(string text, bool isError) => new()
    {
        IsError = isError,
        Content = [new TextContentBlock { Text = text }],
        StructuredContent = !isError && text.StartsWith('{') ? JsonSerializer.Deserialize<JsonElement>(text) : null,
    };
}
