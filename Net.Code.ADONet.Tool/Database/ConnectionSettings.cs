using System.Data.Common;
using System.Text.RegularExpressions;

using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;

using MySqlConnector;

using Npgsql;

using Oracle.ManagedDataAccess.Client;

namespace Net.Code.ADONet.Tool.Database;

/// <summary>Which database to ask, from the environment and the arguments.</summary>
internal sealed partial class ConnectionSettings
{
    public const string DefaultConnectionVariable = "NETSQL_CONNECTION";
    public const string ProviderVariable = "NETSQL_PROVIDER";
    public const string SqlServer = "sqlserver";
    public const string PostgreSql = "postgresql";
    public const string Sqlite = "sqlite";
    public const string MySql = "mysql";
    public const string Oracle = "oracle";
    public const string DB2 = "db2";

    /// <summary>The providers, for a message.</summary>
    public const string Supported = $"{SqlServer}, {PostgreSql}, {Sqlite}, {MySql}, {Oracle} or {DB2}";

    private readonly IReadOnlyList<string> _secrets;

    private ConnectionSettings(string provider, string connectionString, IReadOnlyList<string> secrets, string? db2Driver)
    {
        DB2Driver = db2Driver;
        Provider = provider;
        ConnectionString = connectionString;
        _secrets = secrets;
    }

    /// <summary>One of <see cref="Supported"/>.</summary>
    public string Provider { get; }

    public string ConnectionString { get; }

    /// <summary>The value of <see cref="DB2DriverFile.Variable"/>.</summary>
    public string? DB2Driver { get; }

    /// <summary>Read the settings; throws when one is missing or not valid, without showing a value.</summary>
    /// <param name="variable">Reads an environment variable.</param>
    /// <param name="connectionVariable">The variable that holds the connection string; null for the default.</param>
    /// <param name="provider">The provider argument; null to read <see cref="ProviderVariable"/>.</param>
    public static ConnectionSettings Read(Func<string, string?> variable, string? connectionVariable, string? provider)
    {
        connectionVariable ??= DefaultConnectionVariable;
        provider ??= variable(ProviderVariable);
        if (string.IsNullOrWhiteSpace(provider))
            throw new NetsqlException($"No database provider: use --provider or the environment variable {ProviderVariable}, with {Supported}.");
        provider = provider.Trim().ToLowerInvariant();
        if (provider is not (SqlServer or PostgreSql or Sqlite or MySql or Oracle or DB2))
            throw new NetsqlException($"The provider '{NetsqlException.Show(provider)}' is not supported; use {Supported}.");
        var connectionString = variable(connectionVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new NetsqlException($"The environment variable {NetsqlException.Show(connectionVariable)} is not set; it must hold the connection string.");
        try
        {
            return new ConnectionSettings(provider, connectionString, Secrets(provider, connectionString), variable(DB2DriverFile.Variable));
        }
        catch (Exception e) when (e is ArgumentException or FormatException or KeyNotFoundException or OverflowException or InvalidOperationException or OracleException)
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
        IEnumerable<string?> values;
        switch (provider)
        {
            case SqlServer:
                var sqlServer = new SqlConnectionStringBuilder(connectionString);
                values = [sqlServer.Password, sqlServer.DataSource, sqlServer.UserID, .. sqlServer.DataSource.Split('\\', ',')];
                break;
            case PostgreSql:
                var postgreSql = new NpgsqlConnectionStringBuilder(connectionString);
                values = [postgreSql.Password, postgreSql.Host, postgreSql.Username, postgreSql.Passfile, postgreSql.SslPassword, .. (postgreSql.Host ?? "").Split(',')];
                break;
            case Sqlite:
                var sqlite = new SqliteConnectionStringBuilder(connectionString);
                values = [sqlite.Password, sqlite.DataSource];
                break;
            case MySql:
                var mySql = new MySqlConnectionStringBuilder(connectionString);
                values = [mySql.Password, mySql.Server, mySql.UserID, mySql.CertificatePassword, .. mySql.Server.Split(',')];
                break;
            case Oracle:
                var oracle = new OracleConnectionStringBuilder(connectionString);
                values = [oracle.Password, oracle.ProxyPassword, oracle.UserID, oracle.ProxyUserId, oracle.DataSource, .. HostsOf(oracle.DataSource)];
                break;
            default:
                // DB2's driver, which knows the names of the settings, is not loaded yet
                var db2 = new DbConnectionStringBuilder { ConnectionString = connectionString };
                values = [.. db2.Keys.Cast<string>().Where(k => !k.Equals("database", StringComparison.OrdinalIgnoreCase)).Select(k => (Key: k, Value: db2[k] as string))
                    .Where(s => s.Value is not null && (IsCredential().IsMatch(s.Key) || !IsPlainSetting().IsMatch(s.Value))).Select(s => s.Value), .. db2.TryGetValue("server", out var server) ? HostsOf((string)server) : []];
                break;
        }
        // the longest first, so that a value that contains another is removed whole
        return [.. values.OfType<string>().Where(v => v.Length > 1).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(v => v.Length)];
    }

    /// <summary>The hosts in <c>host:port/service</c>, or in an Oracle descriptor <c>(HOST=host)</c>.</summary>
    private static IEnumerable<string> HostsOf(string dataSource)
    {
        var descriptor = HostInDescriptor().Matches(dataSource);
        if (descriptor.Count > 0) return descriptor.Select(m => m.Groups[1].Value);
        var address = dataSource[(dataSource.IndexOf("//", StringComparison.Ordinal) is >= 0 and var i ? i + 2 : 0)..];
        return address.Split(',').Select(a => a.Split(':', '/')[0]);
    }

    [GeneratedRegex(@"HOST\s*=\s*([^)\s]+)", RegexOptions.IgnoreCase)]
    private static partial Regex HostInDescriptor();

    [GeneratedRegex("password|pwd|uid|user", RegexOptions.IgnoreCase)]
    private static partial Regex IsCredential();

    /// <summary>A number or a switch, which can also be a part of a message.</summary>
    [GeneratedRegex("^(\\d+|true|false|yes|no|on|off)$", RegexOptions.IgnoreCase)]
    private static partial Regex IsPlainSetting();
}

/// <summary>Creates the database for the settings.</summary>
internal static partial class Databases
{
    public static IDatabase Create(ConnectionSettings settings) => settings.Provider switch
    {
        ConnectionSettings.SqlServer => new SqlServerDatabase(settings),
        ConnectionSettings.PostgreSql => new PostgreSqlDatabase(settings),
        ConnectionSettings.Sqlite => new SqliteDatabase(settings),
        ConnectionSettings.MySql => new MySqlDatabase(settings),
        ConnectionSettings.Oracle => new OracleDatabase(settings),
        _ => new DB2Database(settings),
    };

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
        // a message can contain the address the name resolved to
        _ => Address().Replace(settings.Redact(DB2Database.WithoutPrefix(FirstLine(e.Message))), "***"),
    };

    /// <summary>Oracle adds a stack of positions and a link to its documentation.</summary>
    public static string FirstLine(string message) => message.Split(['\r', '\n'], 2)[0];

    [GeneratedRegex(@"\b\d{1,3}(\.\d{1,3}){3}\b|\[?::1\]?")]
    private static partial Regex Address();
}
