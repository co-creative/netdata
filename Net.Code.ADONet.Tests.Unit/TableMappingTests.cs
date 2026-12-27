using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;

using Microsoft.Data.Sqlite;

namespace Net.Code.ADONet.Tests.Unit;

public class EntityBase
{
    public int Id { get; set; }
    public virtual string Kind { get; set; } = "";
}

[MapFromDataRecord]
public partial class Shape : EntityBase
{
    // an override with only a getter is still assigned, through the inherited setter
    [Column("ShapeKind")] public override string Kind => base.Kind;
    public double Side { get; set; }
    public double Area => Side * Side;
    public int Version { get; private set; }
    public string Secret { private get; set; } = "";
    public string @class { get; set; } = "";
    internal int Hidden => 1;
    public ReadOnlySpan<char> Span => "x";
    [NotMapped] public List<string> Tags => [];
    public static int Count => 1;
    public int this[int i] => i;
}

[MapFromDataRecord, Table("order \"lines\"")]
public partial record KeyedLine([property: Key] int OrderId, [property: Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)] long Line, byte[]? Data, DayOfWeek? Day)
{
    public int Id { get; init; }
}

[MapFromDataRecord] public partial record KeyByTypeName(int KEYBYTYPENAMEID, int Other);

[MapFromDataRecord(ColumnNamingConvention = NamingConvention.lowercase)]
public partial record LowerCaseOrder(int OrderId, decimal UnitPrice, [property: Column("LegacyName")] string Name);

public record TenantBase([property: Key] int TenantId);
[MapFromDataRecord] public partial record TenantRow(int TenantId, [property: Key] int Id, string Name) : TenantBase(TenantId);

public class TenantEntity { [Key] public int TenantId { get; set; } [Column("title")] public virtual string Name { get; set; } = ""; }
[MapFromDataRecord]
public partial class TenantItem : TenantEntity
{
    [Key] public int Id { get; set; }
    public override string Name { get; set; } = "";
    [DatabaseGenerated(DatabaseGeneratedOption.Computed)] public int Twice { get; set; }
}

[MapFromDataRecord] public partial record Letters(int Id, char Letter, char? Other);

/// <summary>The table metadata that the generator writes, and the statements the CRUD helpers make from it.</summary>
public class TableMappingTests
{
    private static string Describe<T>() where T : IMapToTable<T> => string.Join("; ", T.Table.Columns.Select(c =>
        $"{c.Property} {c.Type.Name}{(c.Name is null ? "" : $" = {c.Name}")}{(c.MappedName is null ? " unread" : "")}{(c.Get is null ? " unwritten" : "")}{(c.IsKey ? " key" : "")}{(c.IsGenerated ? " generated" : "")}"));

    [Test]
    public async Task Every_property_with_a_public_getter_or_a_mapped_setter_is_a_column()
        => await Assert.That(Describe<Shape>()).IsEqualTo(
            "Id Int32 key; Kind String = ShapeKind; Side Double; Area Double unread; Version Int32 unread; Secret String unwritten; class String");

    [Test]
    public async Task Keys_generated_keys_and_the_table_name()
    {
        await Assert.That(Describe<KeyedLine>()).IsEqualTo("OrderId Int32 key; Line Int64 key generated; Data Byte[]; Day DayOfWeek; Id Int32");
        await Assert.That(QueryFactory<KeyedLine>.Get(MappingConvention.Default).Insert)
            .IsEqualTo("INSERT INTO order \"lines\" (OrderId, Data, Day, Id) VALUES (@OrderId, @Data, @Day, @Id)");
        await Assert.That(Describe<KeyByTypeName>()).StartsWith("KEYBYTYPENAMEID Int32 key; Other Int32");
    }

    [Test]
    public async Task A_column_gets_the_alias_that_the_mapper_reads_only_when_the_names_differ()
    {
        string Select(DbConfig config) => QueryFactory<LowerCaseOrder>.Get(config.MappingConvention).SelectAll;
        await Assert.That(Select(DbConfig.PostGreSQL)).IsEqualTo("SELECT order_id, unit_price, LegacyName FROM lower_case_order");
        await Assert.That(Select(DbConfig.Oracle)).IsEqualTo("SELECT ORDER_ID, UNIT_PRICE, LegacyName FROM LOWER_CASE_ORDER");
        await Assert.That(Select(DbConfig.Default)).IsEqualTo("SELECT OrderId AS order_id, UnitPrice AS unit_price, LegacyName FROM LowerCaseOrder");
    }

    [Test]
    public async Task Crud_works_with_every_naming_convention()
    {
        foreach (var config in new[] { DbConfig.Default, DbConfig.PostGreSQL, DbConfig.DB2 })
        {
            using var connection = new SqliteConnection("Data Source=:memory:");
            using var db = new Db(connection, new DbConfig(_ => { }, config.MappingConvention) { CheckColumnTypes = false });
            string Name(string s) => config.MappingConvention.ToDb(s);
            db.Execute($"CREATE TABLE {Name("LowerCaseOrder")} ({Name("OrderId")} INTEGER, {Name("UnitPrice")} TEXT, LegacyName TEXT)");
            db.Execute($"CREATE TABLE {Name("KeyByTypeName")} ({Name("KEYBYTYPENAMEID")} INTEGER, {Name("Other")} INTEGER)");
            db.Insert([new LowerCaseOrder(1, 2.5m, "x")]);
            await Assert.That(db.SelectAll<LowerCaseOrder>().Single()).IsEqualTo(new LowerCaseOrder(1, 2.5m, "x"));
            db.Insert([new KeyByTypeName(1, 2)]);
            await Assert.That(db.Update([new KeyByTypeName(1, 3)])).IsEqualTo(1);
            await Assert.That(await db.SelectOneAsync<KeyByTypeName>(1)).IsEqualTo(new KeyByTypeName(1, 3));
        }
    }

    [Test]
    public async Task An_inherited_key_comes_in_constructor_order_or_before_the_keys_of_the_type_itself()
    {
        await Assert.That(Describe<TenantRow>()).IsEqualTo("TenantId Int32 key; Id Int32 key; Name String");
        await Assert.That(Describe<TenantItem>()).IsEqualTo("TenantId Int32 key; Name String = title; Id Int32 key; Twice Int32 generated");
        using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
        db.Execute("CREATE TABLE TenantRow (TenantId INTEGER, Id INTEGER, Name TEXT)");
        db.Insert([new TenantRow(1, 2, "a"), new TenantRow(2, 1, "b")]);
        await Assert.That(db.SelectOne<TenantRow>((1, 2))).IsEqualTo(new TenantRow(1, 2, "a"));
    }

    [Test]
    public async Task A_generated_column_is_read_but_not_written()
    {
        using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
        db.Execute("CREATE TABLE TenantItem (TenantId INTEGER, Id INTEGER, title TEXT, Twice INTEGER GENERATED ALWAYS AS (Id * 2))");
        db.Insert([new TenantItem { TenantId = 1, Id = 2, Name = "a" }]);
        await Assert.That(db.Update([new TenantItem { TenantId = 1, Id = 2, Name = "b" }])).IsEqualTo(1);
        var item = db.SelectOne<TenantItem>((1, 2))!;
        await Assert.That((item.Name, item.Twice)).IsEqualTo(("b", 4));
        await Assert.That(string.Join(",", QueryFactory<TenantItem>.WrittenColumns.Select(c => c.Property))).IsEqualTo("TenantId,Name,Id");
    }

    [Test]
    public async Task A_char_is_read_from_text_of_one_character()
    {
        using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
        await Assert.That(db.Sql("SELECT 1 AS Id, 'x' AS Letter, NULL AS Other").Single<Letters>()).IsEqualTo(new Letters(1, 'x', null));
        await Assert.That(() => db.Sql("SELECT 1 AS Id, 'xy' AS Letter, NULL AS Other").Single<Letters>()).ThrowsExactly<FormatException>();
    }

    [Test]
    public async Task SelectOne_takes_a_tuple_for_a_composite_key()
    {
        using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
        db.Execute("CREATE TABLE KeyOnly (A INTEGER, B INTEGER)");
        db.Insert([new KeyOnly(1, 2), new KeyOnly(2, 1)]);
        await Assert.That(db.SelectOne<KeyOnly>((2, 1))).IsEqualTo(new KeyOnly(2, 1));
        await Assert.That(db.SelectOne<KeyOnly>((2, 2))).IsNull();
    }
}
