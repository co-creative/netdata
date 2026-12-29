#nullable enable

using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Net.Code.ADONet.Tests.Unit;

/// <summary>
/// The generic read methods look up the position of each column once per result set, not per row.
/// </summary>
public class OrdinalLookupTests
{
    static readonly GeneratedItem[] Rows = [.. Enumerable.Range(1, 100).Select(i => new GeneratedItem(i, "item " + i))];

    sealed class CountingReader(params GeneratedItem[][] sets) : ListDataReader<GeneratedItem>(sets)
    {
        public int Lookups { get; private set; }
        public override int GetOrdinal(string name)
        {
            Lookups++;
            return base.GetOrdinal(name);
        }
    }

    static (CommandBuilder, CountingReader) Command(int resultSets = 1)
    {
        var reader = new CountingReader([.. Enumerable.Repeat(Rows, resultSets)]);
        var command = new FakeCommand(new FakeConnection());
        command.SetReader(reader);
        return (new CommandBuilder(command, DbConfig.Default), reader);
    }

    static async Task AssertItems(IEnumerable<GeneratedItem> items) => await Assert.That(items).IsEquivalentTo(Rows, CollectionOrdering.Matching);

    [Test]
    public async Task AsEnumerable_LooksUpEachColumnOnce()
    {
        var (builder, reader) = Command();
        await AssertItems(builder.AsEnumerable<GeneratedItem>().ToList());
        await Assert.That(reader.Lookups).IsEqualTo(2);
    }

    [Test]
    public async Task AsEnumerableAsync_LooksUpEachColumnOnce()
    {
        var (builder, reader) = Command();
        var items = new List<GeneratedItem>();
        await foreach (var item in builder.AsEnumerableAsync<GeneratedItem>()) items.Add(item);
        await AssertItems(items);
        await Assert.That(reader.Lookups).IsEqualTo(2);
    }

    [Test]
    public async Task AsMultiResultSet_LooksUpEachColumnOncePerResultSet()
    {
        var (builder, reader) = Command(2);
        var (a, b) = builder.AsMultiResultSet<GeneratedItem, GeneratedItem>();
        await AssertItems(a);
        await AssertItems(b);
        await Assert.That(reader.Lookups).IsEqualTo(4);
    }

    [Test]
    public async Task AsMultiResultSetAsync_LooksUpEachColumnOncePerResultSet()
    {
        var (builder, reader) = Command(2);
        var (a, b) = await builder.AsMultiResultSetAsync<GeneratedItem, GeneratedItem>();
        await AssertItems(a);
        await AssertItems(b);
        await Assert.That(reader.Lookups).IsEqualTo(4);
    }

    const string IdFirst = "SELECT 1 AS Id, 'one' AS Name";
    const string NameFirst = "SELECT 'one' AS Name, 1 AS Id";

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OtherColumnOrder_GivesTheSameItems(bool record)
    {
        var expected = new GeneratedItem(1, "one");
        using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
        using var recording = record ? db.StartRecording() : null;

        foreach (var sql in new[] { IdFirst, NameFirst, IdFirst })
        {
            await Assert.That(db.Sql(sql).AsEnumerable<GeneratedItem>().Single()).IsEqualTo(expected);
            await Assert.That(await db.Sql(sql).SingleAsync<GeneratedItem>()).IsEqualTo(expected);
        }
        var (a, b) = db.Sql(IdFirst + ";" + NameFirst).AsMultiResultSet<GeneratedItem, GeneratedItem>();
        await Assert.That(a.Single()).IsEqualTo(expected);
        await Assert.That(b.Single()).IsEqualTo(expected);
        (a, b) = await db.Sql(IdFirst + ";" + NameFirst).AsMultiResultSetAsync<GeneratedItem, GeneratedItem>();
        await Assert.That(a.Single()).IsEqualTo(expected);
        await Assert.That(b.Single()).IsEqualTo(expected);
    }

    // implements what the interface had in 8.0, as does code that the generator of 8.0 wrote
    sealed record HandWritten(int Id) : IMapFromDataRecord<HandWritten>
    {
        public static HandWritten Map(IDataRecord record) => new(record.GetInt32(record.GetOrdinal("Id")) * 10);
        public static IReadOnlyList<MappedColumn> Columns { get; } = [new("Id", typeof(int), false)];
    }

    [Test]
    public async Task TypeWithoutTheOverload_IsMappedWithMap()
    {
        using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
        await Assert.That(db.Sql(NameFirst).AsEnumerable<HandWritten>().Single()).IsEqualTo(new HandWritten(10));
        await Assert.That(await db.Sql(NameFirst).SingleAsync<HandWritten>()).IsEqualTo(new HandWritten(10));
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CommandWithoutResultSet_GivesNoRows(bool record)
    {
        using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
        db.Execute("CREATE TABLE Item (Id INTEGER, Name TEXT)");
        using var recording = record ? db.StartRecording() : null;
        await Assert.That(db.Sql("UPDATE Item SET Id = 1").AsEnumerable<GeneratedItem>().ToList()).IsEmpty();
        var items = new List<GeneratedItem>();
        await foreach (var item in db.Sql("UPDATE Item SET Id = 1").AsEnumerableAsync<GeneratedItem>()) items.Add(item);
        await Assert.That(items).IsEmpty();
    }
}
