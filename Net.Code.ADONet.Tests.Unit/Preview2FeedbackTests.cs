#nullable enable

using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Net.Code.ADONet.Tests.Unit;

[MapFromDataRecord] public partial record ByteValue(byte V);
[MapFromDataRecord] public partial record ShortValue(short V);
[MapFromDataRecord] public partial record IntValue(int V);
[MapFromDataRecord] public partial record LongValue(long V);
[MapFromDataRecord] public partial record DecimalValue(decimal V);
[MapFromDataRecord] public partial record FloatValue(float V);
[MapFromDataRecord] public partial record DoubleValue(double V);
[MapFromDataRecord] public partial record NullableLongValue(long? V);

public enum SmallEnum : byte { A, B }
[MapFromDataRecord] public partial record DayValue(DayOfWeek V);
[MapFromDataRecord] public partial record SmallEnumValue(SmallEnum V);
[MapFromDataRecord] public partial record BoolValue(bool V);
[MapFromDataRecord] public partial class PartlyMapped { public int Id { get; set; } public string? Name { get; set; } [NotMapped] public decimal Share { get; set; } }
[MapFromDataRecord] public partial record PartlyMappedRecord(int Id, [property: NotMapped] decimal Share, string? Name);
[MapFromDataRecord] public partial record BodyNotMapped(int Id, string? Name) { [NotMapped] public int Later { get; set; } [NotMapped] public string Label => Id + Name; }
public class VirtualNotMapped { [NotMapped] public virtual int Later { get; set; } }
[MapFromDataRecord] public partial class OverrideNotMapped : VirtualNotMapped { public int Id { get; set; } public override int Later { get; set; } }
[MapFromDataRecord] public partial class NoKey { public string? Name { get; set; } [Key, NotMapped] public int Id { get; set; } }
[Table("LegacyOrders"), MapFromDataRecord] public partial class ExplicitNames { public int Id { get; set; } [Column("CustName")] public string? Customer { get; set; } public decimal UnitPrice { get; set; } }
[MapFromDataRecord] public partial record BoolStored(int Id, bool Flag);

[MapFromDataRecord] public partial record TextStored(int Id, Guid Code, DateOnly Day, TimeOnly Clock, TimeSpan Duration, DateTimeOffset Stamp, decimal Price);
[MapFromDataRecord] public partial record KeyOnly([property: Key] int A, [property: Key] int B);
[MapFromDataRecord] public partial record Attachment(int Id, byte[]? Data);

/// <summary>What testing 8.0.0-preview.2 found, outside transactions and recording.</summary>
public class Preview2FeedbackTests
{
    // DataTableReader's getters are as strict as SqlClient's: each reads only its own type.
    sealed class TableCommand(params DataTable[] tables) : FakeCommand(new FakeConnection())
    {
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => new DataTableReader(tables);
    }

    static CommandBuilder Value(object value, DbConfig? config = null) => Value(value.GetType(), value, config);

    static CommandBuilder Value(Type type, object value, DbConfig? config = null)
    {
        var table = new DataTable();
        table.Columns.Add("V", type);
        table.Rows.Add(value);
        return new CommandBuilder(new TableCommand(table), config ?? DbConfig.Default).WithCommandText("SELECT V");
    }

    static Db Sqlite(string sql)
    {
        var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
        db.Execute(sql);
        return db;
    }

    // ---- numbers

    [Test]
    public async Task A_number_is_read_into_a_type_it_always_fits()
    {
        await Assert.That(Value(true).Single<ByteValue>().V).IsEqualTo((byte)1);
        await Assert.That(Value((short)200).Single<ByteValue>().V).IsEqualTo((byte)200);
        foreach (var v in new object[] { (byte)1, (short)1, true })
        {
            await Assert.That(Value(v).Single<ShortValue>().V).IsEqualTo((short)1);
            await Assert.That(Value(v).Single<FloatValue>().V).IsEqualTo(1f);
        }
        foreach (var v in new object[] { (byte)1, (short)1, 1, true })
        {
            await Assert.That(Value(v).Single<IntValue>().V).IsEqualTo(1);
            await Assert.That(Value(v).Single<DoubleValue>().V).IsEqualTo(1d);
        }
        foreach (var v in new object[] { (byte)1, (short)1, 1, 1L, true })
        {
            await Assert.That(Value(v).Single<LongValue>().V).IsEqualTo(1L);
            await Assert.That(Value(v).Single<DecimalValue>().V).IsEqualTo(1m);
        }
        await Assert.That(Value(0.5f).Single<DoubleValue>().V).IsEqualTo(0.5);
        await Assert.That(Value(false).Single<IntValue>().V).IsEqualTo(0);
    }

    [Test]
    public async Task A_nullable_property_is_widened_too()
    {
        await Assert.That(Value(typeof(int), 7).Single<NullableLongValue>().V).IsEqualTo(7L);
        await Assert.That(Value(typeof(int), DBNull.Value).Single<NullableLongValue>().V).IsNull();
    }

    [Test]
    public async Task A_smallint_that_does_not_fit_a_byte_overflows()
        => await Assert.That(() => Value((short)300).Single<ByteValue>()).ThrowsExactly<OverflowException>();

    [Test]
    public async Task A_number_that_might_not_fit_fails_before_the_first_row()
    {
        await Narrowing<IntValue>(1L);
        await Narrowing<IntValue>(1m);
        await Narrowing<ShortValue>(1);
        await Narrowing<ByteValue>(1);
        await Narrowing<LongValue>(1m);
        await Narrowing<LongValue>(1d);
        await Narrowing<DecimalValue>(1d);
        await Narrowing<DecimalValue>(1f);
        await Narrowing<FloatValue>(1);
        await Narrowing<FloatValue>(1d);
        await Narrowing<DoubleValue>(1L);
        await Narrowing<DoubleValue>(1m);
    }

    static async Task Narrowing<T>(object value) where T : IMapFromDataRecord<T>
    {
        var e = (await Assert.That(() => Value(value).Single<T>()).ThrowsExactly<MappingException>())!;
        var mismatch = await Assert.That(e.TypeMismatches).HasSingleItem();
        await Assert.That(mismatch.FieldType).IsEqualTo(value.GetType());
        await Assert.That(e.Message).Contains("CAST");
    }

    [Test]
    public async Task Oracle_accepts_every_numeric_type_and_leaves_the_conversion_to_the_provider()
    {
        await Assert.That(DbConfig.Oracle.AllowNarrowingConversions).IsTrue();
        await Assert.That(DbConfig.Default.AllowNarrowingConversions).IsFalse();
        // not a MappingException: the check passes, and this reader's own getter rejects the value
        await Assert.That(() => Value(1m, DbConfig.Oracle).Single<IntValue>()).ThrowsExactly<InvalidCastException>();
    }

    [Test]
    public async Task An_enum_reads_an_integer_that_fits_and_rejects_the_rest()
    {
        foreach (var v in new object[] { (byte)1, (short)1, 1, 1L })
            await Assert.That(Value(v).Single<SmallEnumValue>().V).IsEqualTo(SmallEnum.B);
        await Assert.That(() => Value(5000000000).Single<DayValue>()).ThrowsExactly<OverflowException>();
        await Assert.That(() => Value(300).Single<SmallEnumValue>()).ThrowsExactly<OverflowException>();
        await Assert.That(() => Value(-1).Single<SmallEnumValue>()).ThrowsExactly<OverflowException>();
        await Narrowing<DayValue>(1m);
        await Narrowing<DayValue>(1d);
        await Narrowing<DayValue>(1f);
        // Oracle: every number is a decimal, so the value decides
        await Assert.That(Value(1m, DbConfig.Oracle).Single<DayValue>().V).IsEqualTo(DayOfWeek.Monday);
        foreach (var v in new object[] { 1.9m, 1.9d, 1.9f })
            await Assert.That(() => Value(v, DbConfig.Oracle).Single<DayValue>()).ThrowsExactly<OverflowException>();
    }

    [Test]
    public async Task A_bool_reads_any_number()
    {
        foreach (var v in new object[] { (byte)1, (short)-1, 1, 2L, 1m, 0.5f, 0.5d, true })
            await Assert.That(Value(v).Single<BoolValue>().V).IsTrue();
        foreach (var v in new object[] { (byte)0, (short)0, 0, 0L, 0m, 0f, 0d, false })
            await Assert.That(Value(v).Single<BoolValue>().V).IsFalse();
    }

    // ---- CRUD

    [Test]
    public async Task Crud_reads_a_bool_from_a_text_column()
    {
        using var db = Sqlite("CREATE TABLE BoolStored (Id INTEGER, Flag TEXT)");
        db.Insert([new BoolStored(1, true), new BoolStored(2, false)]);
        await Assert.That(db.SelectAll<BoolStored>().Select(b => b.Flag)).IsEquivalentTo([true, false]);
        await Assert.That(ConvertTo<bool>.From("True")).IsTrue();
    }

    [Test]
    [Arguments("en-US")]
    [Arguments("nl-BE")]
    public async Task Crud_reads_back_what_it_wrote_as_text_in_any_culture(string culture)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(culture);
        try
        {
            using var db = Sqlite("CREATE TABLE TextStored (Id INTEGER, Code TEXT, Day TEXT, Clock TEXT, Duration TEXT, Stamp TEXT, Price TEXT)");
            var item = new TextStored(1, Guid.NewGuid(), new(2026, 12, 27), new(13, 4, 5, 678), new(1, 2, 3, 4, 5),
                new(2026, 12, 27, 13, 4, 5, TimeSpan.FromHours(2)), 12.50m);
            db.Insert([item]);
            await Assert.That(db.SelectOne<TextStored>(1)).IsEqualTo(item);
            await Assert.That(db.Sql("SELECT Day FROM TextStored").AsScalar<DateOnly>()).IsEqualTo(item.Day);
            await Assert.That(db.Sql("SELECT Price FROM TextStored").AsScalar<decimal>()).IsEqualTo(12.50m);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Test]
    public async Task Sixteen_bytes_convert_to_a_Guid()
    {
        var guid = Guid.NewGuid();
        await Assert.That(ConvertTo<Guid>.From(guid.ToByteArray())).IsEqualTo(guid);
    }

    [Test]
    public async Task Update_returns_the_rows_updated()
    {
        using var db = Sqlite("CREATE TABLE Attachment (Id INTEGER, Data BLOB); INSERT INTO Attachment VALUES (1, NULL), (2, NULL)");
        await Assert.That(db.Update([new Attachment(1, [1]), new Attachment(2, [2]), new Attachment(3, [3])])).IsEqualTo(2);
        await Assert.That(await db.UpdateAsync([new Attachment(3, [3])])).IsEqualTo(0);
        await Assert.That(db.Update(Array.Empty<Attachment>())).IsEqualTo(0);
    }

    [Test]
    public async Task Update_adds_up_the_batches()
    {
        using var db = new Db(new FakeBatchConnection(), DbConfig.Default);
        var items = Enumerable.Range(1, 101).Select(i => new Attachment(i, null)).ToList();
        await Assert.That(db.Update(items)).IsEqualTo(101);
        await Assert.That(await db.UpdateAsync(items)).IsEqualTo(101);
    }

    [Test]
    public async Task No_count_for_one_statement_is_no_count_for_the_update()
    {
        await Assert.That(Db.AddRowCount(3, -1)).IsEqualTo(-1);
        await Assert.That(Db.AddRowCount(-1, 3)).IsEqualTo(-1);
        await Assert.That(Db.AddRowCount(3, 2)).IsEqualTo(5);
    }

    [Test]
    public async Task Update_of_a_type_with_only_keys_says_so()
    {
        using var db = Sqlite("CREATE TABLE KeyOnly (A INTEGER, B INTEGER)");
        var e = await Assert.That(() => db.Update([new KeyOnly(1, 2)])).ThrowsExactly<InvalidOperationException>();
        await Assert.That(e!.Message).Contains("has no property to update");
        db.Insert([new KeyOnly(1, 2)]);
        await Assert.That(db.Count<KeyOnly>()).IsEqualTo(1);
    }

    [Test]
    public async Task A_null_byte_array_is_a_binary_parameter()
    {
        var command = new CommandBuilder(new FakeCommand(new FakeConnection()), DbConfig.Default);
        command.WithParameters(new { data = (byte[]?)null, name = (string?)null });
        var p = command.Command.Parameters["data"];
        await Assert.That(p.DbType).IsEqualTo(DbType.Binary);
        await Assert.That(p.Value).IsEqualTo(DBNull.Value);
        await Assert.That(command.Command.Parameters["name"].DbType).IsNotEqualTo(DbType.Binary);

        object boxed = new { data = (byte[]?)null };
        var second = new CommandBuilder(new FakeCommand(new FakeConnection()), DbConfig.Default).WithParameters(boxed);
        await Assert.That(second.Command.Parameters["data"].DbType).IsEqualTo(DbType.Binary);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Crud_writes_a_null_byte_array_as_binary(bool batched)
    {
        var connection = batched ? new FakeBatchConnection() : new FakeConnection();
        using var db = new Db(connection, DbConfig.Default);
        db.Insert([new Attachment(1, null)]);
        var parameters = connection is FakeBatchConnection b ? b.Batches[0].BatchCommands[0].Parameters : connection.Commands[0].Parameters;
        await Assert.That(parameters["Data"].DbType).IsEqualTo(DbType.Binary);
        await Assert.That(parameters["Data"].Value).IsEqualTo(DBNull.Value);
    }

    [Test]
    public async Task Crud_leaves_out_a_NotMapped_property()
    {
        using var db = Sqlite("CREATE TABLE PartlyMapped (Id INTEGER, Name TEXT); CREATE TABLE PartlyMappedRecord (Id INTEGER, Name TEXT)");
        db.Insert([new PartlyMapped { Id = 1, Name = "a", Share = 5 }]);
        await Assert.That(db.Update([new PartlyMapped { Id = 1, Name = "b", Share = 5 }])).IsEqualTo(1);
        var item = db.SelectOne<PartlyMapped>(1)!;
        await Assert.That((item.Name, item.Share)).IsEqualTo(("b", 0m));

        db.Insert([new PartlyMappedRecord(1, 5, "a")]);
        await Assert.That(db.SelectAll<PartlyMappedRecord>().Single()).IsEqualTo(new PartlyMappedRecord(1, 0, "a"));
    }

    [Test]
    public async Task NotMapped_in_a_record_body_and_on_an_overridden_property()
    {
        using var db = Sqlite("CREATE TABLE BodyNotMapped (Id INTEGER, Name TEXT); CREATE TABLE OverrideNotMapped (Id INTEGER)");
        db.Insert([new BodyNotMapped(1, "a") { Later = 5 }]);
        await Assert.That(db.SelectOne<BodyNotMapped>(1)).IsEqualTo(new BodyNotMapped(1, "a"));
        db.Insert([new OverrideNotMapped { Id = 1, Later = 5 }]);
        await Assert.That(db.SelectAll<OverrideNotMapped>().Single().Later).IsEqualTo(0);
    }

    [Test]
    public async Task A_type_without_a_key_column_says_so()
    {
        using var db = Sqlite("CREATE TABLE NoKey (Name TEXT)");
        db.Insert([new NoKey { Name = "a" }]);
        foreach (var act in new Action[] { () => db.Update([new NoKey()]), () => db.Delete([new NoKey()]), () => db.SelectOne<NoKey>(1) })
            await Assert.That((await Assert.That(act).ThrowsExactly<InvalidOperationException>())!.Message).Contains("has no key property");
    }

    [Test]
    public async Task Explicit_table_and_column_names_are_used_as_written()
    {
        foreach (var (config, price) in new[] { (DbConfig.PostGreSQL, "unit_price"), (DbConfig.Oracle, "UNIT_PRICE") })
        {
            var sql = QueryFactory<ExplicitNames>.Get(config.MappingConvention).SelectAll;
            await Assert.That(sql).EndsWith($"CustName, {price} AS UnitPrice FROM LegacyOrders");
        }
    }

    // ---- result sets

    [Test]
    public async Task Fewer_result_sets_than_read_throws()
    {
        using var db = Sqlite("CREATE TABLE T (V INTEGER)");
        const string one = "SELECT V FROM T";
        const string two = "SELECT V FROM T; SELECT V FROM T";
#pragma warning disable ADONET007 // the point of this test: too few result sets
        var e = await Assert.That(() => db.Sql(one).AsMultiResultSet<IntValue, IntValue>()).ThrowsExactly<InvalidOperationException>();
        await Assert.That(e!.Message).Contains("returned 1 result set(s), but 2 are read");
        await Assert.That(() => db.Sql(two).AsMultiResultSet(r => 1, r => 1, r => 1)).ThrowsExactly<InvalidOperationException>();
        await Assert.That(() => db.Sql(one).AsMultiResultSetAsync<IntValue, IntValue>()).ThrowsExactly<InvalidOperationException>();
        await Assert.That(() => db.Sql(two).AsMultiResultSetAsync(r => 1, r => 1, r => 1)).ThrowsExactly<InvalidOperationException>();
#pragma warning restore ADONET007
        // empty result sets are fine
        var (a, b) = db.Sql(two).AsMultiResultSet<IntValue, IntValue>();
        await Assert.That(a.Count + b.Count).IsEqualTo(0);
    }
}
