using System.Threading;

namespace Net.Code.ADONet;

/// <summary>
/// Simple CRUD helpers. Table and column names follow the mapping convention of the database
/// ([Table] and [Column] attributes override them); the key is the property marked with [Key],
/// or else the property named 'Id' or '{TypeName}Id'. Overloads with a <see cref="DbTransaction"/> run
/// the statements in that transaction, which some providers (SqlClient) require when one is active.
/// </summary>
public static class DbExtensions
{
    extension(IDb db)
    {
        /// <summary>
        /// Insert a list of items. When the provider supports it, the statements are sent in batches.
        /// </summary>
        public void Insert<T>(IEnumerable<T> items) where T : IMapToTable<T> => db.Insert(items, null);
        /// <summary>
        /// Insert a list of items in the given transaction (on the Db's connection), or without one when it is null.
        /// </summary>
        public void Insert<T>(IEnumerable<T> items, DbTransaction? transaction) where T : IMapToTable<T> => Do(db, QueryFactory<T>.INSERT(db.MappingConvention), QueryFactory<T>.InsertParameters(items), transaction);
        /// <summary>
        /// Insert a list of items. When the provider supports it, the statements are sent in batches.
        /// </summary>
        public ValueTask InsertAsync<T>(IEnumerable<T> items, CancellationToken cancellationToken = default) where T : IMapToTable<T> => db.InsertAsync(items, null, cancellationToken);
        /// <summary>
        /// Insert a list of items in the given transaction (on the Db's connection), or without one when it is null.
        /// </summary>
        public async ValueTask InsertAsync<T>(IEnumerable<T> items, DbTransaction? transaction, CancellationToken cancellationToken = default) where T : IMapToTable<T> => await DoAsync(db, QueryFactory<T>.INSERT(db.MappingConvention), QueryFactory<T>.InsertParameters(items), transaction, cancellationToken).ConfigureAwait(false);
        /// <summary>
        /// Update a list of items. When the provider supports it, the statements are sent in batches.
        /// </summary>
        /// <returns>The number of rows updated, as the provider counts them; -1 when it does not report a count.</returns>
        public int Update<T>(IEnumerable<T> items) where T : IMapToTable<T> => db.Update(items, null);
        /// <summary>
        /// Update a list of items in the given transaction (on the Db's connection), or without one when it is null.
        /// </summary>
        /// <returns>The number of rows updated, as the provider counts them; -1 when it does not report a count.</returns>
        public int Update<T>(IEnumerable<T> items, DbTransaction? transaction) where T : IMapToTable<T> => Do(db, QueryFactory<T>.UPDATE(db.MappingConvention), QueryFactory<T>.UpdateParameters(items), transaction);
        /// <summary>
        /// Update a list of items. When the provider supports it, the statements are sent in batches.
        /// </summary>
        /// <returns>The number of rows updated, as the provider counts them; -1 when it does not report a count.</returns>
        public ValueTask<int> UpdateAsync<T>(IEnumerable<T> items, CancellationToken cancellationToken = default) where T : IMapToTable<T> => db.UpdateAsync(items, null, cancellationToken);
        /// <summary>
        /// Update a list of items in the given transaction (on the Db's connection), or without one when it is null.
        /// </summary>
        /// <returns>The number of rows updated, as the provider counts them; -1 when it does not report a count.</returns>
        public ValueTask<int> UpdateAsync<T>(IEnumerable<T> items, DbTransaction? transaction, CancellationToken cancellationToken = default) where T : IMapToTable<T> => DoAsync(db, QueryFactory<T>.UPDATE(db.MappingConvention), QueryFactory<T>.UpdateParameters(items), transaction, cancellationToken);

        /// <summary>
        /// Select all items from a table
        /// </summary>
        public List<T> SelectAll<T>() where T : IMapToTable<T> => db.SelectAll<T>(null);
        /// <summary>
        /// Select all items from a table, in the given transaction (on the Db's connection), or without one when it is null.
        /// </summary>
        public List<T> SelectAll<T>(DbTransaction? transaction) where T : IMapToTable<T> => db.Sql(QueryFactory<T>.SELECTALL(db.MappingConvention)).InTransactionOrNot(transaction).AsEnumerable<T>().ToList();
        /// <summary>
        /// Select all items from a table
        /// </summary>
        public IAsyncEnumerable<T> SelectAllAsync<T>(CancellationToken cancellationToken = default) where T : IMapToTable<T> => db.SelectAllAsync<T>(null, cancellationToken);
        /// <summary>
        /// Select all items from a table, in the given transaction (on the Db's connection), or without one when it is null.
        /// </summary>
        public IAsyncEnumerable<T> SelectAllAsync<T>(DbTransaction? transaction, CancellationToken cancellationToken = default) where T : IMapToTable<T> => db.Sql(QueryFactory<T>.SELECTALL(db.MappingConvention)).InTransactionOrNot(transaction).AsEnumerableAsync<T>(cancellationToken);

        /// <summary>
        /// Select a single item. Without a row, the result is null, or for a struct its default value.
        /// </summary>
        public T? SelectOne<T>(object key) where T : IMapToTable<T> => db.SelectOne<T>(key, null);
        /// <summary>
        /// Select a single item, in the given transaction (on the Db's connection), or without one when it is null.
        /// </summary>
        public T? SelectOne<T>(object key, DbTransaction? transaction) where T : IMapToTable<T> => db
            .Sql(QueryFactory<T>.SELECTONE(db.MappingConvention))
            .InTransactionOrNot(transaction)
            .WithKey(QueryFactory<T>.ToKey(key))
            .AsEnumerable<T>().FirstOrDefault();
        /// <summary>
        /// Select a single item. Without a row, the result is null, or for a struct its default value.
        /// </summary>
        public ValueTask<T?> SelectOneAsync<T>(object key, CancellationToken cancellationToken = default) where T : IMapToTable<T> => db.SelectOneAsync<T>(key, null, cancellationToken);
        /// <summary>
        /// Select a single item, in the given transaction (on the Db's connection), or without one when it is null.
        /// </summary>
        public ValueTask<T?> SelectOneAsync<T>(object key, DbTransaction? transaction, CancellationToken cancellationToken = default) where T : IMapToTable<T> => AsyncEnumerableHelpers.FirstOrDefaultAsync(
            db.Sql(QueryFactory<T>.SELECTONE(db.MappingConvention))
              .InTransactionOrNot(transaction)
              .WithKey(QueryFactory<T>.ToKey(key))
              .AsEnumerableAsync<T>(cancellationToken),
            cancellationToken);

        /// <summary>
        /// Delete a list of items. When the provider supports it, the statements are sent in batches.
        /// </summary>
        public void Delete<T>(IEnumerable<T> items) where T : IMapToTable<T> => db.Delete(items, null);
        /// <summary>
        /// Delete a list of items in the given transaction (on the Db's connection), or without one when it is null.
        /// </summary>
        public void Delete<T>(IEnumerable<T> items, DbTransaction? transaction) where T : IMapToTable<T> => Do(db, QueryFactory<T>.DELETE(db.MappingConvention), QueryFactory<T>.DeleteParameters(items), transaction);
        /// <summary>
        /// Delete a list of items. When the provider supports it, the statements are sent in batches.
        /// </summary>
        public Task DeleteAsync<T>(IEnumerable<T> items, CancellationToken cancellationToken = default) where T : IMapToTable<T> => db.DeleteAsync(items, null, cancellationToken);
        /// <summary>
        /// Delete a list of items in the given transaction (on the Db's connection), or without one when it is null.
        /// </summary>
        public async Task DeleteAsync<T>(IEnumerable<T> items, DbTransaction? transaction, CancellationToken cancellationToken = default) where T : IMapToTable<T> => await DoAsync(db, QueryFactory<T>.DELETE(db.MappingConvention), QueryFactory<T>.DeleteParameters(items), transaction, cancellationToken).ConfigureAwait(false);

        /// <summary>
        /// Count
        /// </summary>
        public int Count<T>() where T : IMapToTable<T> => db.Count<T>(null);
        /// <summary>
        /// Count, in the given transaction (on the Db's connection), or without one when it is null.
        /// </summary>
        public int Count<T>(DbTransaction? transaction) where T : IMapToTable<T> => db.Sql(QueryFactory<T>.COUNT(db.MappingConvention)).InTransactionOrNot(transaction).AsScalar<int>();

        /// <summary>
        /// Count
        /// </summary>
        public Task<int> CountAsync<T>(CancellationToken cancellationToken = default) where T : IMapToTable<T> => db.CountAsync<T>(null, cancellationToken);
        /// <summary>
        /// Count, in the given transaction (on the Db's connection), or without one when it is null.
        /// </summary>
        public Task<int> CountAsync<T>(DbTransaction? transaction, CancellationToken cancellationToken = default) where T : IMapToTable<T> => db.Sql(QueryFactory<T>.COUNT(db.MappingConvention)).InTransactionOrNot(transaction).AsScalarAsync<int>(cancellationToken);
    }

    private static CommandBuilder InTransactionOrNot(this CommandBuilder commandBuilder, DbTransaction? transaction)
        => transaction is null ? commandBuilder : commandBuilder.InTransaction(transaction);

    private static int Do(IDb db, string query, IEnumerable<IEnumerable<(string name, object? value)>> parameterSets, DbTransaction? transaction)
    {
        if (db is Db concrete)
        {
            return concrete.ExecuteForEach(query, parameterSets, transaction);
        }
        using var commandBuilder = db.Sql(query).InTransactionOrNot(transaction);
        var total = 0;
        foreach (var parameters in parameterSets)
        {
            foreach (var (name, value) in parameters)
                commandBuilder.WithParameter(name, value);
            total = Db.AddRowCount(total, commandBuilder.AsNonQuery());
        }
        return total;
    }

    private static async ValueTask<int> DoAsync(IDb db, string query, IEnumerable<IEnumerable<(string name, object? value)>> parameterSets, DbTransaction? transaction, CancellationToken cancellationToken)
    {
        if (db is Db concrete)
        {
            return await concrete.ExecuteForEachAsync(query, parameterSets, transaction, cancellationToken).ConfigureAwait(false);
        }
        using var commandBuilder = db.Sql(query).InTransactionOrNot(transaction);
        var total = 0;
        foreach (var parameters in parameterSets)
        {
            foreach (var (name, value) in parameters)
                commandBuilder.WithParameter(name, value);
            total = Db.AddRowCount(total, await commandBuilder.AsNonQueryAsync(cancellationToken).ConfigureAwait(false));
        }
        return total;
    }
}
