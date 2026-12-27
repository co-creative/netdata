using System.Threading;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Net.Code.ADONet;

/// <summary>
/// <para>Yet Another Data Access Layer</para>
/// <para>usage: </para>
/// <code>
/// await using var db = new Db(connectionString, SqlClientFactory.Instance);
/// var people = await db.Sql("SELECT * FROM Person WHERE Age > @age")
///     .WithParameters(new { age = 18 })
///     .AsEnumerableAsync&lt;Person&gt;()
///     .ToListAsync();
/// </code>
/// <para>
/// A Db instance wraps a single connection, which is opened when the first command is executed and
/// stays open until the Db is disposed. A Db instance is not thread-safe; create one per unit of work
/// and rely on connection pooling.
/// </para>
/// </summary>
public class Db : IDb
{
    internal DbConfig Config { get; }
    /// <summary>The naming convention of the Db's configuration, used to map columns and parameters to properties.</summary>
    public MappingConvention MappingConvention => Config.MappingConvention;

    private DbConnection _connection;
    private readonly bool _externalConnection;
    private readonly ILogger _logger;

    /// <summary>
    /// Instantiate Db with existing connection. The connection is only used for creating commands;
    /// it should be disposed by the caller when done.
    /// </summary>
    /// <param name="connection">The existing connection</param>
    /// <param name="config"></param>
    /// <param name="logger"></param>
    public Db(DbConnection connection, DbConfig config, ILogger? logger = null)
    {
        _connection = connection;
        _externalConnection = true;
        _logger = logger ?? NullLogger.Instance;
        Config = config ?? DbConfig.Default;
    }

    /// <summary>
    /// Instantiate Db with connectionString and a custom IConnectionFactory
    /// </summary>
    /// <param name="connectionString">the connection string</param>
    /// <param name="providerFactory">the connection provider factory</param>
    /// <param name="logger"></param>
    public Db(string connectionString, DbProviderFactory providerFactory, ILogger? logger = null)
        : this(connectionString, DbConfig.FromProviderFactory(providerFactory), providerFactory, logger)
    {
    }

    /// <summary>
    /// Instantiate Db with connectionString and a custom IConnectionFactory
    /// </summary>
    /// <param name="connectionString">the connection string</param>
    /// <param name="config"></param>
    /// <param name="providerFactory">the connection factory</param>
    /// <param name="logger"></param>
    internal Db(string connectionString, DbConfig config, DbProviderFactory providerFactory, ILogger? logger = null)
    {
        _connection = providerFactory.CreateConnection() ?? throw new InvalidOperationException($"{providerFactory.GetType()} did not create a connection");
        _connection.ConnectionString = connectionString;
        _externalConnection = false;
        _logger = logger ?? NullLogger.Instance;
        Config = config;
    }

    /// <summary>
    /// Instantiate Db with a <see cref="DbDataSource"/> (e.g. NpgsqlDataSource). The Db creates (and owns)
    /// a connection from the data source. The database configuration is derived from the data source type, or,
    /// for a provider without its own data source type (such as Microsoft.Data.Sqlite), from the connection type.
    /// </summary>
    /// <param name="dataSource">the data source</param>
    /// <param name="logger"></param>
    public Db(DbDataSource dataSource, ILogger? logger = null)
    {
        _connection = dataSource.CreateConnection();
        _externalConnection = false;
        _logger = logger ?? NullLogger.Instance;
        // DbProviderFactory.CreateDataSource returns a data source type of System.Data.Common for providers
        // that do not have their own; its name says nothing about the provider
        var type = dataSource.GetType().Assembly == typeof(DbDataSource).Assembly ? _connection.GetType() : dataSource.GetType();
        Config = DbConfig.FromProviderName(type.FullName ?? type.Name);
    }

    /// <summary>
    /// Instantiate Db with a <see cref="DbDataSource"/> (e.g. NpgsqlDataSource). The Db creates (and owns)
    /// a connection from the data source.
    /// </summary>
    /// <param name="dataSource">the data source</param>
    /// <param name="config">the database configuration</param>
    /// <param name="logger"></param>
    public Db(DbDataSource dataSource, DbConfig config, ILogger? logger = null)
    {
        _connection = dataSource.CreateConnection();
        _externalConnection = false;
        _logger = logger ?? NullLogger.Instance;
        Config = config ?? DbConfig.Default;
    }

    /// <summary>
    /// Whether commands log the values of their parameters, at Trace level. Off by default: only the parameter
    /// names are logged, because values can be passwords or personal data. Turn it on for debugging only.
    /// </summary>
    public bool LogParameterValues { get; set; }

    private CommandRecording? _recording;

    /// <summary>The active recording, or null.</summary>
    internal CommandRecording? Recording => _recording;

    /// <summary>
    /// Starts recording the commands this Db executes, until the returned recording is disposed. Meant for tests:
    /// the recording keeps every command in memory. See <see cref="CommandRecording"/>.
    /// </summary>
    /// <param name="options">what the text of the recording shows; values are included by default</param>
    /// <exception cref="InvalidOperationException">a recording on this Db is active</exception>
    public CommandRecording StartRecording(RecordingOptions? options = null)
    {
        if (_recording is not null)
            throw new InvalidOperationException("A recording is already active on this Db. Dispose it before starting another one.");
        var recording = new CommandRecording(options, StopRecording);
        _recording = recording;
        return recording;
    }

    private void StopRecording(CommandRecording recording)
    {
        if (ReferenceEquals(_recording, recording))
            _recording = null;
    }

    /// <inheritdoc/>
    public void Connect()
    {
        if (_connection.State != ConnectionState.Open)
            _connection.Open();
    }
    /// <inheritdoc/>
    public void Disconnect()
    {
        if (_connection.State != ConnectionState.Closed)
            _connection.Close();
    }

    /// <inheritdoc/>
    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (_connection.State != ConnectionState.Open)
            await _connection.OpenAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The actual DbConnection (which will be opened, synchronously, if it is not open yet).
    /// Call <see cref="ConnectAsync(CancellationToken)"/> first to open it asynchronously.
    /// </summary>
    public DbConnection Connection
    {
        get
        {
            Connect();
            return _connection;
        }
    }

    /// <inheritdoc/>
    public string ConnectionString => _connection.ConnectionString;

    // The transaction begun through this Db. It ends when it is committed, rolled back or disposed through its scope.
    private DbTransactionScope? _scope;

    // Throws when the transaction ended outside its scope: the server rolled it back after an error (SQL Server with
    // XACT_ABORT, a deadlock victim), or it was ended on the provider's object. Forgetting it would run the rest of the
    // unit of work outside a transaction, where every command commits by itself. Noticed where ADO.NET then sets its
    // Connection to null (SqlClient, Oracle, SQLite), and from the error on MySQL (CommandFailed). Npgsql keeps the
    // Connection, but PostgreSQL itself rejects every command until the rollback.
    private DbTransaction? ActiveTransaction => _scope is { } scope && (scope.IsRolledBackByDatabase || HasNoConnection(scope.Transaction))
        ? throw new InvalidOperationException("The transaction begun through this Db has ended, but not through its scope: the database rolled it back after an error, or it was committed or rolled back on the provider's object. Dispose the scope before executing other commands.")
        : _scope?.Transaction;

    /// <summary>
    /// Called with every exception of a command or batch. MySQL rolls back the whole transaction of a deadlock victim, but
    /// its providers keep showing the transaction as active: only the error tells.
    /// </summary>
    internal void CommandFailed(DbTransaction? transaction, Exception exception)
    {
        if (_scope is { } scope && ReferenceEquals(scope.Transaction, transaction) && IsMySqlDeadlock(exception))
            scope.IsRolledBackByDatabase = true;
    }

    // MySql.Data and MySqlConnector both have a MySqlException, with the server's error number under this key.
    private static bool IsMySqlDeadlock(Exception exception)
    {
        const int deadlock = 1213; // ER_LOCK_DEADLOCK
        return exception is DbException && exception.GetType().Name == "MySqlException"
            && exception.Data["Server Error Code"] is int and deadlock;
    }

    // System.Data.SQLite and Npgsql throw ObjectDisposedException from Connection once the transaction is disposed.
    internal static bool HasNoConnection(DbTransaction transaction)
    {
        try
        {
            return transaction.Connection is null;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    internal void Ended(DbTransactionScope scope)
    {
        if (ReferenceEquals(_scope, scope))
            _scope = null;
    }

    /// <inheritdoc/>
    public IDbTransactionScope BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified)
    {
        ThrowIfTransactionActive();
        Connect();
        var entry = _recording?.BeginTransactionEntry(RecordedCommandKind.BeginTransaction, isolationLevel);
        try
        {
            _scope = new DbTransactionScope(this, _connection.BeginTransaction(isolationLevel));
            entry?.CompleteTransaction();
            return _scope;
        }
        catch (Exception e) when (entry is not null && entry.RecordFailure(e))
        {
            throw;
        }
    }

    /// <inheritdoc/>
    public async ValueTask<IDbTransactionScope> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.Unspecified, CancellationToken cancellationToken = default)
    {
        ThrowIfTransactionActive();
        await ConnectAsync(cancellationToken).ConfigureAwait(false);
        var entry = _recording?.BeginTransactionEntry(RecordedCommandKind.BeginTransaction, isolationLevel);
        try
        {
            _scope = new DbTransactionScope(this, await _connection.BeginTransactionAsync(isolationLevel, cancellationToken).ConfigureAwait(false));
            entry?.CompleteTransaction();
            return _scope;
        }
        catch (Exception e) when (entry is not null && entry.RecordFailure(e))
        {
            throw;
        }
    }

    private void ThrowIfTransactionActive()
    {
        if (ActiveTransaction is not null)
            throw new InvalidOperationException("A transaction begun through this Db is active. Commit, roll back or dispose its scope before beginning another one.");
    }

    /// <summary>
    /// The transaction a command or batch runs in: the transaction begun through this Db while it is active,
    /// else <paramref name="requested"/>. Throws when <paramref name="requested"/> is another transaction than
    /// the active one.
    /// </summary>
    internal DbTransaction? TransactionFor(DbTransaction? requested)
    {
        var active = ActiveTransaction;
        if (active is null)
            return requested;
        if (requested is not null && !ReferenceEquals(requested, active))
            throw new InvalidOperationException("The command has a different transaction than the one begun through its Db. Pass the Db's transaction, or none.");
        return active;
    }

    /// <summary>Disposes the connection, unless it was passed in by the caller.</summary>
    public void Dispose()
    {
        _scope = null;
        if (_connection == null || _externalConnection) return;
        _connection.Dispose();
        _connection = null!;
    }

    /// <summary>Disposes the connection asynchronously, unless it was passed in by the caller.</summary>
    public async ValueTask DisposeAsync()
    {
        _scope = null;
        if (_connection == null || _externalConnection) return;
        await _connection.DisposeAsync().ConfigureAwait(false);
        _connection = null!;
    }

    /// <summary>
    /// Create a SQL query command builder
    /// </summary>
    /// <param name="sqlQuery"></param>
    /// <returns>a CommandBuilder instance</returns>
    public CommandBuilder Sql(string sqlQuery) => CreateCommand(CommandType.Text, sqlQuery);

    /// <summary>
    /// Create a Stored Procedure command builder
    /// </summary>
    /// <param name="sprocName">name of the sproc</param>
    /// <returns>a CommandBuilder instance</returns>
    public CommandBuilder StoredProcedure(string sprocName) => CreateCommand(CommandType.StoredProcedure, sprocName);

    private CommandBuilder CreateCommand(CommandType commandType, string command)
    {
        // the connection is opened (synchronously or asynchronously) when the command is executed
        var cmd = _connection.CreateCommand();
        Config.PrepareCommand(cmd);
        // Some providers (Microsoft.Data.Sqlite) give a new command the connection's open transaction. When that is
        // this Db's transaction, the builder treats it as attached by the Db, not set with InTransaction.
        // Not ActiveTransaction, which throws for a transaction that has ended: that is for the execution.
        var active = _scope?.Transaction;
        var attached = cmd.Transaction is { } transaction && ReferenceEquals(transaction, active) ? transaction : null;
        return new CommandBuilder(cmd, Config, _logger) { LogParameterValues = LogParameterValues, Owner = this, AttachedTransaction = attached }.OfType(commandType).WithCommandText(command);
    }

    /// <summary>
    /// Create a SQL command and execute it immediately (non query)
    /// </summary>
    /// <param name="command"></param>
    public int Execute(string command) => Sql(command).AsNonQuery();

    /// <summary>
    /// Executes the same SQL statement once for each parameter set. Uses <see cref="DbBatch"/> when the
    /// provider supports it (one round trip per <paramref name="batchSize"/> statements); otherwise reuses
    /// a single command. Returns the rows affected, or -1 when the provider does not report them.
    /// </summary>
    internal int ExecuteForEach(string sql, IEnumerable<IEnumerable<(string name, object? value)>> parameterSets, DbTransaction? transaction = null, int batchSize = DefaultBatchSize)
    {
        var total = 0;
        if (CanCreateBatch)
        {
            Connect();
            foreach (var chunk in parameterSets.Chunk(batchSize))
            {
                using var batch = CreateBatch(sql, chunk, TransactionFor(transaction));
                var entry = BeginBatch(batch, sql);
                try
                {
                    var rowsAffected = batch.ExecuteNonQuery();
                    entry?.CompleteNonQuery(rowsAffected);
                    total = AddRowCount(total, rowsAffected);
                }
                catch (Exception e) when (Failed(batch, entry, e))
                {
                    throw;
                }
            }
            return total;
        }
        using var commandBuilder = Sql(sql);
        if (transaction is not null)
            commandBuilder.InTransaction(transaction);
        foreach (var parameters in parameterSets)
        {
            foreach (var (name, value) in parameters)
                commandBuilder.WithParameter(name, value);
            total = AddRowCount(total, commandBuilder.AsNonQuery());
        }
        return total;
    }

    /// <inheritdoc cref="ExecuteForEach"/>
    internal async Task<int> ExecuteForEachAsync(string sql, IEnumerable<IEnumerable<(string name, object? value)>> parameterSets, DbTransaction? transaction, CancellationToken cancellationToken, int batchSize = DefaultBatchSize)
    {
        var total = 0;
        if (CanCreateBatch)
        {
            await ConnectAsync(cancellationToken).ConfigureAwait(false);
            foreach (var chunk in parameterSets.Chunk(batchSize))
            {
                var batch = CreateBatch(sql, chunk, TransactionFor(transaction));
                await using var _ = batch.ConfigureAwait(false);
                var entry = BeginBatch(batch, sql);
                try
                {
                    var rowsAffected = await batch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    entry?.CompleteNonQuery(rowsAffected);
                    total = AddRowCount(total, rowsAffected);
                }
                catch (Exception e) when (Failed(batch, entry, e))
                {
                    throw;
                }
            }
            return total;
        }
        using var commandBuilder = Sql(sql);
        if (transaction is not null)
            commandBuilder.InTransaction(transaction);
        foreach (var parameters in parameterSets)
        {
            foreach (var (name, value) in parameters)
                commandBuilder.WithParameter(name, value);
            total = AddRowCount(total, await commandBuilder.AsNonQueryAsync(cancellationToken).ConfigureAwait(false));
        }
        return total;
    }

    internal const int DefaultBatchSize = 100;

    // -1 is "no count" (SQL Server with SET NOCOUNT ON), and stays so for the whole operation
    internal static int AddRowCount(int total, int rowsAffected) => total < 0 || rowsAffected < 0 ? -1 : total + rowsAffected;

    // for an exception filter, as in CommandBuilder: always false
    private bool Failed(DbBatch batch, RecordedCommand? entry, Exception exception)
    {
        entry?.RecordFailure(exception);
        CommandFailed(batch.Transaction, exception);
        return false;
    }

    // one entry per DbBatch sent, with the parameters of each of its commands
    private RecordedCommand? BeginBatch(DbBatch batch, string sql)
        => _recording?.BeginBatch(CommandType.Text, sql, RecordedParameter.From(batch.BatchCommands));

    private bool CanCreateBatch => Config.HasNoCommandPreparation && _connection.CanCreateBatch;

    private DbBatch CreateBatch(string sql, IEnumerable<IEnumerable<(string name, object? value)>> parameterSets, DbTransaction? transaction)
    {
        var batch = _connection.CreateBatch();
        batch.Transaction = transaction;
        DbCommand? parameterFactory = null;
        try
        {
            foreach (var parameters in parameterSets)
            {
                var batchCommand = batch.CreateBatchCommand();
                batchCommand.CommandText = sql;
                batchCommand.CommandType = CommandType.Text;
                foreach (var (name, value) in parameters)
                {
                    var p = batchCommand.CanCreateParameter
                        ? batchCommand.CreateParameter()
                        : (parameterFactory ??= _connection.CreateCommand()).CreateParameter();
                    p.ParameterName = name;
                    TypedNull.SetValue(p, value);
                    batchCommand.Parameters.Add(p);
                }
                batch.BatchCommands.Add(batchCommand);
            }
            Logger.LogBatch(_logger, sql, batch.BatchCommands.Count);
            return batch;
        }
        catch
        {
            batch.Dispose();
            throw;
        }
        finally
        {
            parameterFactory?.Dispose();
        }
    }
}
