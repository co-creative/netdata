using System.CommandLine;
using System.Text;

using Net.Code.ADONet.Tool.Commands;
using Net.Code.ADONet.Tool.Database;
using Net.Code.ADONet.Tool.Mcp;

namespace Net.Code.ADONet.Tool.Cli;

/// <summary>
/// The command line of <c>netsql</c>: parses the arguments with System.CommandLine, calls the command classes, and turns
/// results and errors into output and exit codes. System.CommandLine is used here only.
/// </summary>
internal static class NetsqlCommandLine
{
    /// <summary>
    /// Runs netsql. When it cannot do its work it writes one line to <paramref name="stderr"/> and nothing to
    /// <paramref name="stdout"/>, and returns <see cref="ExitCodes.CouldNotRun"/>.
    /// </summary>
    public static async Task<int> RunAsync(string[] args, TextWriter stdout, TextWriter stderr, ToolEnvironment environment)
    {
        // no response files: SQL can start with @
        var parsed = Build(environment).Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });
        // System.CommandLine would print its help to standard output and return 1, which means problems found
        if (parsed.Errors.Count > 0)
        {
            var messages = UsageErrors(parsed, args);
            await stderr.WriteLineAsync($"netsql: {string.Join(" ", messages)} Run 'netsql --help' for usage.");
            return ExitCodes.CouldNotRun;
        }
        return await parsed.InvokeAsync(new InvocationConfiguration { Output = stdout, Error = stderr, EnableDefaultExceptionHandler = false });
    }

    private static RootCommand Build(ToolEnvironment environment) => new(
        "netsql asks a database about its schema and your SQL. Only 'netsql query' runs the SQL it is given.\n\n" +
        $"Databases: {ConnectionSettings.Supported}.\n\n" +
        $"The connection string comes from the environment variable {ConnectionSettings.DefaultConnectionVariable}, the provider from --provider or {ConnectionSettings.ProviderVariable}.")
    {
        Schema(environment),
        Describe(environment),
        Record(environment),
        Check(environment),
        Query(environment),
        Mcp(environment),
    };

    private static Command Schema(ToolEnvironment environment)
    {
        var connection = new ConnectionOptions();
        var tables = new Option<string[]>("--table")
        {
            Description = "Only tables and views that match: name or schema.name, with * as wildcard. Repeat for more.",
            HelpName = "pattern",
        };
        var output = new Option<string?>("--output", "-o") { Description = "Write the JSON to this file.", HelpName = "file" };
        var command = new Command("schema", "Write the tables, views, columns and keys as JSON.") { tables, output };
        connection.AddTo(command);
        command.SetAction((parsed, cancellationToken) => ExecuteAsync(parsed, async () =>
        {
            var database = connection.Open(parsed, environment);
            var json = Json.Write(await SchemaCommand.RunAsync(database, parsed.GetValue(tables) ?? [], cancellationToken));
            if (parsed.GetValue(output) is not { } file) return (json, ExitCodes.Success);
            try
            {
                await File.WriteAllTextAsync(Path.GetFullPath(file, environment.CurrentDirectory), json, new UTF8Encoding(false), cancellationToken);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                throw FileError(file, "written", e);
            }
            return ("", ExitCodes.Success);
        }));
        return command;
    }

    private static Command Describe(ToolEnvironment environment)
    {
        var connection = new ConnectionOptions();
        var sql = new SqlOptions();
        var json = new Option<bool>("--json") { Description = "Write JSON." };
        var command = new Command("describe", "Show the parameters and result columns of a query, without running it.");
        sql.AddTo(command);
        command.Add(json);
        connection.AddTo(command);
        command.SetAction((parsed, cancellationToken) => ExecuteAsync(parsed, async () =>
        {
            var text = await sql.ReadAsync(parsed, environment, cancellationToken);
            var types = sql.ParameterTypes(parsed);
            var query = await DescribeCommand.RunAsync(connection.Open(parsed, environment), text, types, cancellationToken);
            return (parsed.GetValue(json) ? Json.Write(query) : DescribeCommand.ToText(query), ExitCodes.Success);
        }));
        return command;
    }

    private static Command Record(ToolEnvironment environment)
    {
        var connection = new ConnectionOptions();
        var sql = new SqlOptions();
        var name = new Argument<string>("name") { Description = "The name of the record." };
        var @namespace = new Option<string?>("--namespace") { Description = "The namespace of the record.", HelpName = "name" };
        var command = new Command("record", "Write the [MapFromDataRecord] record that reads the result of a query.") { name };
        sql.AddTo(command);
        command.Add(@namespace);
        connection.AddTo(command);
        command.SetAction((parsed, cancellationToken) => ExecuteAsync(parsed, async () =>
        {
            var text = await sql.ReadAsync(parsed, environment, cancellationToken);
            var types = sql.ParameterTypes(parsed);
            return (await RecordCommand.RunAsync(connection.Open(parsed, environment), parsed.GetValue(name)!, parsed.GetValue(@namespace), text, types, cancellationToken), ExitCodes.Success);
        }));
        return command;
    }

    private static Command Check(ToolEnvironment environment)
    {
        var connection = new ConnectionOptions();
        var project = new Argument<string?>("project")
        {
            Description = "The C# project, or its folder. Default: the working directory.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var json = new Option<bool>("--json") { Description = "Write JSON." };
        var command = new Command("check", "Check every constant db.Sql(\"...\") in a C# project against the database. Exit code 1 when there are problems.") { project, json };
        connection.AddTo(command);
        command.SetAction((parsed, cancellationToken) => ExecuteAsync(parsed, async () =>
        {
            var database = connection.Open(parsed, environment);
            var file = ProjectReader.Resolve(parsed.GetValue(project), environment.CurrentDirectory);
            var uses = await ProjectReader.ReadAsync(file, cancellationToken);
            var result = await CheckCommand.RunAsync(database, uses, environment.CurrentDirectory, cancellationToken);
            return (parsed.GetValue(json) ? Json.Write(result) : CheckCommand.ToText(result), result.Problems.Count > 0 ? ExitCodes.ProblemsFound : ExitCodes.Success);
        }));
        return command;
    }

    private static Command Query(ToolEnvironment environment)
    {
        var connection = new ConnectionOptions();
        var sql = new SqlOptions();
        var csv = new Option<bool>("--csv") { Description = "Write CSV, with all rows." };
        var maxRows = new Option<int?>("--max-rows") { Description = $"The most rows to show in a table. Default: {QueryCommand.DefaultMaxRows}.", HelpName = "number" };
        var command = new Command("query", "Run SQL and show the rows. It can change data when the connection allows it.");
        sql.AddTo(command, parameters: false);
        command.Add(csv);
        command.Add(maxRows);
        connection.AddTo(command);
        command.SetAction((parsed, cancellationToken) => ExecuteAsync(parsed, async () =>
        {
            var max = parsed.GetValue(maxRows);
            if (max < 1) throw new NetsqlException("--max-rows must be at least 1.");
            if (max is not null && parsed.GetValue(csv)) throw new NetsqlException("--max-rows is for a table; CSV has all rows.");
            var text = await sql.ReadAsync(parsed, environment, cancellationToken);
            // the rows are written as they come, and not at the end
            await QueryCommand.RunAsync(connection.Open(parsed, environment), text, parsed.GetValue(csv) ? null : max ?? QueryCommand.DefaultMaxRows,
                parsed.InvocationConfiguration.Output, parsed.InvocationConfiguration.Error, cancellationToken);
            return ("", ExitCodes.Success);
        }));
        return command;
    }

    private static Command Mcp(ToolEnvironment environment)
    {
        var connection = new ConnectionOptions();
        var project = new Option<string?>("--project")
        {
            Description = "Also offer db_check, for this C# project. It evaluates the build files of the project.",
            HelpName = "path",
        };
        var command = new Command("mcp", "Run an MCP server for agents on standard input and output: db_schema, db_describe, db_record, and db_check with --project.") { project };
        connection.AddTo(command);
        command.SetAction(async (parsed, cancellationToken) =>
        {
            var stderr = parsed.InvocationConfiguration.Error;
            McpSettings settings;
            try
            {
                var path = parsed.GetValue(project);
                settings = new McpSettings(connection.Open(parsed, environment), path is null ? null : ProjectReader.Resolve(path, environment.CurrentDirectory));
            }
            catch (NetsqlException e)
            {
                await stderr.WriteLineAsync($"netsql: {OneLine(e.Message)}");
                return ExitCodes.CouldNotRun;
            }
            // standard output carries the protocol only; anything else that writes to it goes to standard error
            await using var output = Console.OpenStandardOutput();
            Console.SetOut(stderr);
            await NetsqlMcpServer.RunAsync(Console.OpenStandardInput(), output, settings, stderr, cancellationToken);
            return ExitCodes.Success;
        });
        return command;
    }

    /// <summary>Runs a command's work. Its output is written only once the work is complete.</summary>
    private static async Task<int> ExecuteAsync(ParseResult parsed, Func<Task<(string Output, int ExitCode)>> work)
    {
        var stderr = parsed.InvocationConfiguration.Error;
        try
        {
            var (output, exitCode) = await work();
            await parsed.InvocationConfiguration.Output.WriteAsync(output);
            return exitCode;
        }
        catch (ParameterTypeException e)
        {
            await stderr.WriteLineAsync($"netsql: {e.Message} Supply it with {string.Join(" ", e.Names.Select(n => $"--parameter {n}=<database type>"))}.");
        }
        catch (NetsqlException e)
        {
            await stderr.WriteLineAsync($"netsql: {OneLine(e.Message)}");
        }
        catch (OperationCanceledException)
        {
            await stderr.WriteLineAsync("netsql: canceled.");
        }
        catch (Exception e)
        {
            // the message of an unexpected exception can contain a part of the connection string
            await stderr.WriteLineAsync($"netsql: unexpected error: {e.GetType().Name}.");
        }
        return ExitCodes.CouldNotRun;
    }

    /// <summary>
    /// What is wrong with the arguments, without their values: a connection string that is passed by mistake must not end up
    /// in a log. An option is shown up to its value, and a word only when nothing before it was unknown.
    /// </summary>
    private static IEnumerable<string> UsageErrors(ParseResult parsed, string[] args)
    {
        var unknown = parsed.UnmatchedTokens;
        if (unknown.Count > 0)
        {
            var name = unknown[0] switch
            {
                ['-', '-', ..] option => option.Split('=', ':')[0],
                // sqlcmd and mysql take a password right after the letter: -pSecret
                ['-', var letter, _, ..] => $"-{letter}...",
                var other => NetsqlException.Show(other)
            };
            yield return $"Unrecognized command or argument '{name}'.";
            if (name.StartsWith("--conn", StringComparison.OrdinalIgnoreCase))
                yield return $"The connection string comes from the environment variable {ConnectionSettings.DefaultConnectionVariable}.";
        }
        var commands = parsed.RootCommandResult.Command.Subcommands.Select(c => c.Name).ToHashSet();
        var values = args.Where(a => a.Length > 0 && !a.StartsWith('-') && !commands.Contains(a)).ToList();
        foreach (var message in parsed.Errors.Select(e => OneLine(e.Message)).Distinct())
        {
            if (unknown.Any(u => message.Contains($"'{OneLine(u)}'", StringComparison.Ordinal))) continue;
            yield return values.Aggregate(message, (m, v) => m.Replace(OneLine(v), "...", StringComparison.Ordinal));
        }
    }

    // the exception's message repeats the path
    private static NetsqlException FileError(string file, string action, Exception e) => NetsqlException.Show(file) == file
        ? new($"The file '{file}' cannot be {action}: {e.Message}")
        : new($"The file cannot be {action}: {e.GetType().Name}.");

    private static string OneLine(string message)
        => string.Join(" ", message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>The options that say which database to ask.</summary>
    private sealed class ConnectionOptions
    {
        private readonly Option<string?> _provider = new("--provider")
        {
            Description = $"{ConnectionSettings.Supported}. Default: the environment variable {ConnectionSettings.ProviderVariable}.",
            HelpName = "name",
        };

        private readonly Option<string?> _variable = new("--connection-env")
        {
            Description = $"The environment variable that holds the connection string. Default: {ConnectionSettings.DefaultConnectionVariable}.",
            HelpName = "variable",
        };

        public void AddTo(Command command)
        {
            command.Add(_provider);
            command.Add(_variable);
        }

        public IDatabase Open(ParseResult parsed, ToolEnvironment environment)
        {
            var variable = parsed.GetValue(_variable);
            var settings = ConnectionSettings.Read(environment.Variable, variable, parsed.GetValue(_provider));
            // check starts the build of a project, which has no business with the connection string
            environment.HideVariable(variable ?? ConnectionSettings.DefaultConnectionVariable);
            return environment.CreateDatabase(settings);
        }
    }

    /// <summary>The ways to give a command its SQL.</summary>
    private sealed class SqlOptions
    {
        private readonly Argument<string?> _sql = new("sql") { Description = "The SQL. Default: standard input.", Arity = ArgumentArity.ZeroOrOne };
        private readonly Option<string?> _file = new("--file", "-f") { Description = "Read the SQL from this file.", HelpName = "path" };

        private readonly Option<string[]> _parameters = new("--parameter", "-p")
        {
            Description = "The type of a parameter that the database cannot deduce, such as id=int. Repeat for more.",
            HelpName = "name=type",
        };

        public void AddTo(Command command, bool parameters = true)
        {
            command.Add(_sql);
            command.Add(_file);
            if (parameters) command.Add(_parameters);
        }

        public IReadOnlyDictionary<string, string> ParameterTypes(ParseResult parsed) => DescribeCommand.ParameterTypes(parsed.GetValue(_parameters) ?? []);

        public async Task<string> ReadAsync(ParseResult parsed, ToolEnvironment environment, CancellationToken cancellationToken)
        {
            var sql = parsed.GetValue(_sql);
            var file = parsed.GetValue(_file);
            if (sql is not null && file is not null) throw new NetsqlException("Give the SQL as an argument or with --file, not both.");
            if (sql is not null) return sql;
            if (file is null)
            {
                return environment.Input is { } input
                    ? await input.ReadToEndAsync(cancellationToken)
                    : throw new NetsqlException("No SQL: give it as an argument, with --file, or on standard input.");
            }
            try
            {
                return await File.ReadAllTextAsync(Path.GetFullPath(file, environment.CurrentDirectory), cancellationToken);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                throw FileError(file, "read", e);
            }
        }
    }
}
