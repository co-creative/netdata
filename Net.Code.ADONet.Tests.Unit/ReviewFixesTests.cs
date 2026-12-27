#nullable enable

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Net.Code.ADONet.Tests.Unit;

public partial class CrudInTransactionTests
{
    [MapFromDataRecord]
    public partial class Item
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }

    [Test]
    public async Task InsertUpdateDelete_AttachTheTransaction()
    {
        var connection = new FakeConnection();
        var db = new Db(connection, DbConfig.Default);
        db.Connect();
        using var transaction = connection.BeginTransaction();
        Item[] items = [new() { Id = 1, Name = "a" }, new() { Id = 2, Name = "b" }];

        db.Insert(items, transaction);
        db.Update(items, transaction);
        db.Delete(items, transaction);

        await Assert.That(connection.Commands.Count).IsEqualTo(3);
        foreach (var c in connection.Commands)
        {
            await Assert.That(c.Transaction).IsSameReferenceAs(transaction);
        }
    }

    [Test]
    public async Task InsertUpdateDeleteAsync_AttachTheTransaction()
    {
        var connection = new FakeConnection();
        var db = new Db(connection, DbConfig.Default);
        db.Connect();
        using var transaction = connection.BeginTransaction();
        Item[] items = [new() { Id = 1, Name = "a" }];

        await db.InsertAsync(items, transaction, CancellationToken.None);
        await db.UpdateAsync(items, transaction, CancellationToken.None);
        await db.DeleteAsync(items, transaction, CancellationToken.None);

        await Assert.That(connection.Commands.Count).IsEqualTo(3);
        foreach (var c in connection.Commands)
        {
            await Assert.That(c.Transaction).IsSameReferenceAs(transaction);
        }
    }

    [Test]
    public async Task WithoutTransaction_NoneIsAttached()
    {
        var connection = new FakeConnection();
        var db = new Db(connection, DbConfig.Default);
        db.Insert([new Item { Id = 1 }]);
        await Assert.That((await Assert.That(connection.Commands).HasSingleItem()).Transaction).IsNull();
    }

    [Test]
    public async Task Reads_RunInTheTransaction()
    {
        using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
        db.Execute("CREATE TABLE Item (Id INTEGER PRIMARY KEY, Name TEXT)");
        db.Connect();
        using var transaction = db.Connection.BeginTransaction();
        db.Insert([new Item { Id = 1, Name = "a" }], transaction);

        await Assert.That(db.Count<Item>(transaction)).IsEqualTo(1);
        await Assert.That(db.SelectOne<Item>(1, transaction)?.Name).IsEqualTo("a");
        await Assert.That(db.SelectAll<Item>(transaction)).HasSingleItem();

        transaction.Rollback();
        await Assert.That(db.Count<Item>()).IsEqualTo(0);
    }

    [Test]
    public async Task AsyncReads_RunInTheTransaction()
    {
        await using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
        await db.Sql("CREATE TABLE Item (Id INTEGER PRIMARY KEY, Name TEXT)").AsNonQueryAsync();
        await db.ConnectAsync();
        await using var transaction = await db.Connection.BeginTransactionAsync();
        await db.InsertAsync([new Item { Id = 1, Name = "a" }], transaction, CancellationToken.None);

        await Assert.That(await db.CountAsync<Item>(transaction, CancellationToken.None)).IsEqualTo(1);
        await Assert.That((await db.SelectOneAsync<Item>(1, transaction, CancellationToken.None))?.Name).IsEqualTo("a");
        await Assert.That(await db.SelectAllAsync<Item>(transaction, CancellationToken.None).ToListAsync()).HasSingleItem();
    }
}

public partial class ConventionCacheTests
{
    [MapFromDataRecord]
    public partial class Thing
    {
        public int Id { get; set; }
    }

    [Test]
    public async Task ConventionsWithCapturingLambdas_DoNotGrowTheCacheWithoutLimit()
    {
        for (var i = 0; i < 200; i++)
        {
            var prefix = "t" + i; // captured: every convention has new delegates, so it is a new cache key
            var convention = new MappingConvention(name => prefix + name, '@');
            QueryFactory<Thing>.Get(convention);
        }

        await Assert.That(QueryFactory<Thing>.CacheCount).IsBetween(1, BoundedCache.MaxEntries);
    }
}

public class ParameterLoggingTests
{
    private sealed class ListLogger : Microsoft.Extensions.Logging.ILogger
    {
        public System.Collections.Generic.List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }

    [Test]
    [Arguments(false, "{ @secret: ? }")]
    [Arguments(true, "{ @secret: \"hunter2\" }")]
    public async Task ParameterValues_AreLoggedOnlyWhenAskedFor(bool logValues, string expected)
    {
        var logger = new ListLogger();
        await using var db = new Db("Data Source=:memory:", SqliteFactory.Instance, logger) { LogParameterValues = logValues };

        db.Sql("SELECT @secret").WithParameter("@secret", "hunter2").AsScalar<string>();
        await db.Sql("SELECT @secret").WithParameter("@secret", "hunter2").AsScalarAsync<string>();

        await Assert.That(logger.Messages.Count(m => m == $"Parameters: {expected}")).IsEqualTo(2);
        await Assert.That(logger.Messages.Any(m => m.Contains("hunter2"))).IsEqualTo(logValues);
    }
}
