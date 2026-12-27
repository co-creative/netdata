using System.Threading;

namespace Net.Code.ADONet;

/// <summary>
/// A transaction begun through <see cref="IDb.BeginTransaction"/>. While it is active, every command the Db executes
/// runs in it. Commit or roll it back through this object, and dispose it: disposing a transaction that was neither
/// committed nor rolled back rolls it back. Either way, the Db stops using the transaction and a new one can begin.
/// When the database itself ends the transaction (SQL Server does after some errors, MySQL after a deadlock), every command of the Db throws
/// <see cref="InvalidOperationException"/> until the scope is disposed.
/// </summary>
public interface IDbTransactionScope : IDisposable, IAsyncDisposable
{
    /// <summary>
    /// The provider's transaction, for code that works on the connection directly (Dapper, a provider-specific API).
    /// End the transaction through this scope, not through this object: after a commit or rollback on this object,
    /// every command of the Db fails until the scope is disposed.
    /// </summary>
    DbTransaction Transaction { get; }

    /// <summary>True once the transaction was committed, rolled back or disposed through this scope.</summary>
    bool IsCompleted { get; }

    /// <summary>Commits the transaction and disposes it.</summary>
    void Commit();

    /// <summary>Commits the transaction and disposes it, asynchronously.</summary>
    Task CommitAsync(CancellationToken cancellationToken = default);

    /// <summary>Rolls the transaction back and disposes it.</summary>
    void Rollback();

    /// <summary>Rolls the transaction back and disposes it, asynchronously.</summary>
    Task RollbackAsync(CancellationToken cancellationToken = default);
}

internal sealed class DbTransactionScope(Db owner, DbTransaction transaction) : IDbTransactionScope
{
    public DbTransaction Transaction => transaction;

    public bool IsCompleted { get; private set; }

    /// <summary>Whether an error showed that the database rolled the transaction back (see <see cref="Db.CommandFailed"/>).</summary>
    internal bool IsRolledBackByDatabase { get; set; }

    public void Commit()
    {
        ThrowIfCompleted();
        Record(RecordedCommandKind.Commit, () =>
        {
            ThrowIfRolledBack();
            transaction.Commit();
        });
        End();
        transaction.Dispose();
    }

    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfCompleted();
        await RecordAsync(RecordedCommandKind.Commit, () =>
        {
            ThrowIfRolledBack();
            return transaction.CommitAsync(cancellationToken);
        }).ConfigureAwait(false);
        End();
        await transaction.DisposeAsync().ConfigureAwait(false);
    }

    public void Rollback()
    {
        ThrowIfCompleted();
        Record(RecordedCommandKind.Rollback, transaction.Rollback);
        End();
        transaction.Dispose();
    }

    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfCompleted();
        await RecordAsync(RecordedCommandKind.Rollback, () => transaction.RollbackAsync(cancellationToken)).ConfigureAwait(false);
        End();
        await transaction.DisposeAsync().ConfigureAwait(false);
    }

    // The provider rolls back a transaction that is disposed before it is committed or rolled back.
    public void Dispose()
    {
        if (IsCompleted) return;
        End();
        Record(RecordedCommandKind.Rollback, transaction.Dispose);
    }

    public async ValueTask DisposeAsync()
    {
        if (IsCompleted) return;
        End();
        await RecordAsync(RecordedCommandKind.Rollback, () => transaction.DisposeAsync().AsTask()).ConfigureAwait(false);
    }

    private void Record(RecordedCommandKind kind, Action end)
    {
        var entry = owner.Recording?.BeginTransactionEntry(kind);
        try
        {
            end();
            entry?.CompleteTransaction();
        }
        catch (Exception e) when (entry is not null && entry.RecordFailure(e))
        {
            throw;
        }
    }

    private async Task RecordAsync(RecordedCommandKind kind, Func<Task> end)
    {
        var entry = owner.Recording?.BeginTransactionEntry(kind);
        try
        {
            await end().ConfigureAwait(false);
            entry?.CompleteTransaction();
        }
        catch (Exception e) when (entry is not null && entry.RecordFailure(e))
        {
            throw;
        }
    }

    private void End()
    {
        IsCompleted = true;
        owner.Ended(this);
    }

    // MySQL would accept the commit, of nothing. Other providers throw, but do not say why it has ended.
    private void ThrowIfRolledBack()
    {
        if (IsRolledBackByDatabase || Db.HasNoConnection(transaction))
            throw new InvalidOperationException("The transaction cannot be committed: it has already ended. The database rolled it back after an error, or it was committed or rolled back on the provider's object.");
    }

    private void ThrowIfCompleted()
    {
        if (IsCompleted)
            throw new InvalidOperationException("The transaction was already committed, rolled back or disposed.");
    }
}
