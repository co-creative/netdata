using System.Data.Common;
using System.Text.RegularExpressions;

using Microsoft.Data.SqlClient;

using Npgsql;

namespace Net.Code.ADONet.Tool.Database;

/// <summary>Which database to ask, from the environment and the arguments.</summary>
internal sealed class ConnectionSettings
{
    public const string DefaultConnectionVariable = "NETSQL_CONNECTION";
    public const string ProviderVariable = "NETSQL_PROVIDER";
    public const string SqlServer = "sqlserver";
    public const string PostgreSql = "postgresql";

    private readonly IReadOnlyList<string> _secrets;

    private ConnectionSettings(string provider, string connectionString, IReadOnlyList<string> secrets)
    {
        Provider = provider;
        ConnectionString = connectionString;
        _secrets = secrets;
    }

    /// <summary><see cref="SqlServer"/> or <see cref="PostgreSql"/>.</summary>
    public string Provider { get; }

    public string ConnectionString { get; }

    /// <summary>Read the settings; throws when one is missing or not valid, without showing a value.</summary>
    /// <param name="variable">Reads an environment variable.</param>
    /// <param name="connectionVariable">The variable that holds the connection string; null for the default.</param>
    /// <param name="provider">The provider argument; null to read <see cref="ProviderVariable"/>.</param>
    public static ConnectionSettings Read(Func<string, string?> variable, string? connectionVariable, string? provider)
    {
        connectionVariable ??= DefaultConnectionVariable;
        provider ??= variable(ProviderVariable);
        if (string.IsNullOrWhiteSpace(provider))
            throw new NetsqlException($"No database provider: use --provider or the environment variable {ProviderVariable}, with {SqlServer} or {PostgreSql}.");
        provider = provider.Trim().ToLowerInvariant();
        if (provider is not (SqlServer or PostgreSql))
            throw new NetsqlException($"The provider '{NetsqlException.Show(provider)}' is not supported; use {SqlServer} or {PostgreSql}.");
        var connectionString = variable(connectionVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new NetsqlException($"The environment variable {NetsqlException.Show(connectionVariable)} is not set; it must hold the connection string.");
        try
        {
            return new ConnectionSettings(provider, connectionString, Secrets(provider, connectionString));
        }
        catch (Exception e) when (e is ArgumentException or FormatException or KeyNotFoundException)
        {
            // the provider's message can quote a part of the connection string
            throw new NetsqlException($"The connection string in {connectionVariable} is not valid for {provider}.");
        }
    }

    /// <summary>Removes the server, the user and the password from a provider's message, and makes it one line.</summary>
    public string Redact(string message)
    {
        message = message.Replace(ConnectionString, "***", StringComparison.OrdinalIgnoreCase);
        foreach (var secret in _secrets)
        {
            // whole words: the user 'sa' is not a part of 'same'
            message = Regex.Replace(message, $@"(?<!\w){Regex.Escape(secret)}(?!\w)", "***", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        return string.Join(" ", message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    private static List<string> Secrets(string provider, string connectionString)
    {
        string?[] values;
        if (provider == SqlServer)
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            values = [builder.Password, builder.DataSource, builder.UserID, .. builder.DataSource.Split('\\', ',')];
        }
        else
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString);
            values = [builder.Password, builder.Host, builder.Username, builder.Passfile, builder.SslPassword, .. (builder.Host ?? "").Split(',')];
        }
        // the longest first, so that a value that contains another is removed whole
        return [.. values.OfType<string>().Where(v => v.Length > 1).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(v => v.Length)];
    }
}

/// <summary>Creates the database for the settings.</summary>
internal static class Databases
{
    public static IDatabase Create(ConnectionSettings settings) => settings.Provider == ConnectionSettings.SqlServer
        ? new SqlServerDatabase(settings)
        : new PostgreSqlDatabase(settings);

    /// <summary>Opens a connection, or throws a message without connection details.</summary>
    public static async Task OpenAsync(DbConnection connection, ConnectionSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            await connection.OpenAsync(cancellationToken);
        }
        catch (Exception e) when (e is DbException or InvalidOperationException or TimeoutException or System.Net.Sockets.SocketException)
        {
            throw new NetsqlException($"Connecting to the database failed: {Reason(e, settings)}");
        }
    }

    private static string Reason(Exception e, ConnectionSettings settings) => e switch
    {
        PostgresException p => settings.Redact(p.MessageText),
        // these messages contain the address the name resolved to
        NpgsqlException { InnerException: System.Net.Sockets.SocketException s } => $"{s.SocketErrorCode}.",
        NpgsqlException { InnerException: TimeoutException } or TimeoutException => "the server did not answer in time.",
        SqlException s => settings.Redact(s.Errors.Count > 0 ? s.Errors[0].Message : s.Message),
        _ => settings.Redact(e.Message),
    };
}
