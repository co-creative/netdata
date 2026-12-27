using Net.Code.ADONet.Tool.Database;

namespace Net.Code.ADONet.Tool.Cli;

/// <summary>What the command line takes from the process around it; tests supply their own.</summary>
/// <param name="Variable">Reads an environment variable.</param>
/// <param name="HideVariable">Removes a variable, so that programs this one starts do not inherit it.</param>
/// <param name="Input">Standard input, or null when it is a terminal.</param>
/// <param name="CurrentDirectory">The working directory.</param>
/// <param name="CreateDatabase">Creates the database for the settings.</param>
internal sealed record ToolEnvironment(
    Func<string, string?> Variable,
    Action<string> HideVariable,
    TextReader? Input,
    string CurrentDirectory,
    Func<ConnectionSettings, IDatabase> CreateDatabase)
{
    /// <summary>The environment of this process.</summary>
    public static ToolEnvironment Process() => new(
        Environment.GetEnvironmentVariable,
        name => Environment.SetEnvironmentVariable(name, null),
        Console.IsInputRedirected ? Console.In : null,
        Directory.GetCurrentDirectory(),
        Databases.Create);
}
