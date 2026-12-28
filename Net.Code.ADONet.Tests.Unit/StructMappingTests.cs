using System.ComponentModel.DataAnnotations;

using Microsoft.Data.Sqlite;

namespace Net.Code.ADONet.Tests.Unit.Structs;

[MapFromDataRecord]
public readonly partial record struct Point([property: Key] int Id, double X, double? Y);

[MapFromDataRecord]
public partial struct Label
{
    public int Id { get; set; }
    public string? Text { get; set; }
}

/// <summary>Structs marked [MapFromDataRecord], with the read methods and the CRUD helpers.</summary>
public class StructMappingTests
{
    private static Db CreateDb()
    {
        var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
        db.Execute("CREATE TABLE Point (Id INTEGER PRIMARY KEY, X REAL NOT NULL, Y REAL); CREATE TABLE Label (Id INTEGER PRIMARY KEY, Text TEXT)");
        return db;
    }

    [Test]
    public async Task The_read_methods_map_a_struct()
    {
        using var db = CreateDb();
        db.Execute("INSERT INTO Point VALUES (1, 1.5, NULL), (2, 2.5, 3.5); INSERT INTO Label VALUES (1, 'a')");

        Point[] expected = [new(1, 1.5, null), new(2, 2.5, 3.5)];
        await Assert.That(db.Sql("SELECT * FROM Point ORDER BY Id").AsEnumerable<Point>()).IsEquivalentTo(expected);
        await Assert.That(await db.Sql("SELECT * FROM Point ORDER BY Id").AsEnumerableAsync<Point>().ToListAsync()).IsEquivalentTo(expected);
        await Assert.That(db.Sql("SELECT * FROM Point WHERE Id = 2").Single<Point>()).IsEqualTo(expected[1]);
        await Assert.That(await db.Sql("SELECT * FROM Point WHERE Id = 2").SingleAsync<Point>()).IsEqualTo(expected[1]);
        var (points, labels) = db.Sql("SELECT * FROM Point; SELECT * FROM Label").AsMultiResultSet<Point, Label>();
        await Assert.That((points.Count, labels.Single().Text)).IsEqualTo((2, "a"));
    }

    [Test]
    public async Task A_missing_column_and_NULL_are_reported_as_for_a_class()
    {
        using var db = CreateDb();
        // a variable, because the analyzer reports it in a constant
        var withoutY = "SELECT 1 AS Id, 1.0 AS X";
        await Assert.That(() => db.Sql(withoutY).AsEnumerable<Point>().ToList()).ThrowsExactly<MappingException>();
        await Assert.That(() => db.Sql("SELECT 1 AS Id, NULL AS X, 1.0 AS Y").AsEnumerable<Point>().ToList()).ThrowsExactly<NullReferenceException>().WithMessageContaining("'X'");
    }

    [Test]
    public async Task The_CRUD_helpers_write_and_read_a_struct()
    {
        using var db = CreateDb();
        db.Insert([new Point(1, 1, null), new Point(2, 2, 2)]);
        await db.InsertAsync([new Label { Id = 7, Text = "seven" }]);
        await Assert.That(db.Update([new Point(1, 10, 11)])).IsEqualTo(1);
        db.Delete([new Point(2, 0, null)]);

        await Assert.That(db.SelectAll<Point>()).IsEquivalentTo([new Point(1, 10, 11)]);
        await Assert.That(db.Count<Point>()).IsEqualTo(1);
        await Assert.That((await db.SelectOneAsync<Label>(7)).Text).IsEqualTo("seven");
    }

    [Test]
    public async Task SelectOne_without_a_row_is_the_default_of_a_struct()
    {
        using var db = CreateDb();
        await Assert.That(db.SelectOne<Point>(1)).IsEqualTo(default(Point));
        await Assert.That(await db.SelectOneAsync<Point>(1)).IsEqualTo(default(Point));
        // to tell it from a row
        await Assert.That(db.Sql("SELECT * FROM Point WHERE Id = 1").AsEnumerable<Point>().Cast<Point?>().FirstOrDefault()).IsNull();
    }
}
