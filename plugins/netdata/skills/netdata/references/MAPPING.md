<!-- Generated from docs/MAPPING.md by: dotnet run --project Net.Code.ADONet.Site -- docs --skill plugins/netdata/skills/netdata/SKILL.md --guide Net.Code.ADONet/AgentGuide.md. Do not edit. -->

# Mapping rows to types

This page describes how a row becomes a `T`, and how the [CRUD helpers](CRUD.md) find the table and columns of a `T`. Both use code that the [source generator](SOURCE_GENERATOR.md) writes at compile time for each `partial` type marked `[MapFromDataRecord]`.

## Generated mappers

**A record** is created through its constructor; every constructor parameter needs a column. **A class** is created through its parameterless constructor, and every property is set from its column. Before the first row, the columns of the result are [checked](#checking-the-result) against the type.

```csharp
using Microsoft.Data.Sqlite;
using Net.Code.ADONet;

using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
db.Execute("CREATE TABLE Customer (Id INTEGER, Name TEXT, Country TEXT)");
db.Execute("INSERT INTO Customer VALUES (1, 'Contoso', 'BE')");

var record = db.Sql("SELECT Id, Name, Country FROM Customer").Single<CustomerRecord>();
Console.WriteLine(record); // CustomerRecord { Id = 1, Name = Contoso, Country = BE }

var customer = db.Sql("SELECT Id, Name, Country FROM Customer").Single<Customer>();
Console.WriteLine($"{customer.Name} {customer.Country}"); // Contoso BE

[MapFromDataRecord]
public partial record CustomerRecord(int Id, string Name, string Country);

[MapFromDataRecord]
public partial class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Country { get; set; } = "";
}
```

### Column names

A property reads the column with its own name, or the name in `[Column("name")]` (from `System.ComponentModel.DataAnnotations.Schema`). `ColumnNamingConvention` on the attribute turns `UnitPrice` into `unit_price` or `UNIT_PRICE`; a name in `[Column]` is used as written. See [Generated mappers](SOURCE_GENERATOR.md#column-names). The convention is fixed when the code is compiled, not taken from the `Db`. Providers look up a column name ignoring case when there is no exact match. You can always rename in the SQL instead: `SELECT order_date AS OrderDate`.

### Values

Each column is read with the getter for the property type (`GetInt32`, `GetString`, `GetDateOnly`, ...), and the provider converts the value where it can: SQLite's integers fit an `int` property. A number is also read into a wider type, such as a `smallint` column into an `int` or `decimal` property; see [Numbers](#numbers). Enums are read from a number or, ignoring case, from their name. `DateOnly`, `TimeOnly`, `TimeSpan` and `DateTimeOffset` accept the representations providers return; Npgsql 10 returns `DateOnly` and `TimeOnly` for `date` and `time` columns, most others `DateTime` and `TimeSpan`.

```csharp
using Microsoft.Data.Sqlite;
using Net.Code.ADONet;

using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
db.Execute("CREATE TABLE Ticket (Id INTEGER, Priority TEXT, Due TEXT, Closed INTEGER)");
db.Execute("INSERT INTO Ticket VALUES (7, 'high', '2026-12-24', NULL)");

var ticket = db.Sql("SELECT * FROM Ticket").Single<Ticket>();
Console.WriteLine($"{ticket.Id} {ticket.Priority} {ticket.Due:yyyy-MM-dd} {ticket.Closed is null}"); // 7 High 2026-12-24 True

public enum Priority { Low, Normal, High }

[MapFromDataRecord]
public partial record Ticket(int Id, Priority Priority, DateTime Due, bool? Closed);
```

**Make a property nullable when its column can be `NULL`.** A nullable property (`int?`, `string?`) reads `NULL` as `null`. A `NULL` for a non-nullable value type (`int`, `bool`, `DateTime`, an enum) throws a `NullReferenceException` that names the column. A `NULL` for a non-nullable `string` or `byte[]` is left to the provider, which throws.

```csharp
using Microsoft.Data.Sqlite;
using Net.Code.ADONet;

using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
db.Execute("CREATE TABLE Score (Player TEXT, Points INTEGER)");
db.Execute("INSERT INTO Score VALUES ('Ann', NULL)");

try
{
    db.Sql("SELECT * FROM Score").Single<Score>();
}
catch (NullReferenceException e)
{
    Console.WriteLine(e.Message.Split('.')[0]); // Column 'Points' is NULL, but the Score member it maps to is a non-nullable value type
}

Console.WriteLine(db.Sql("SELECT * FROM Score").Single<NullableScore>().Points is null); // True

[MapFromDataRecord]
public partial record Score(string Player, int Points);

[MapFromDataRecord]
public partial record NullableScore(string Player, int? Points);
```

## Checking the result

Before the first row of a result set, the generic read methods compare the result's columns with the columns the type maps (`IMapFromDataRecord<T>.Columns`, which the generator writes). This also happens when the result has no rows. When a mapped column is missing, or its type cannot be read into the property, they throw a `MappingException` that lists every problem at once:

```csharp
using Microsoft.Data.Sqlite;
using Net.Code.ADONet;

using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
db.Execute("CREATE TABLE Product (Id INTEGER, Name TEXT)");
var sql = "SELECT Id, Name AS Nme FROM Product";

try
{
    db.Sql(sql).AsEnumerable<Product>().ToList();
}
catch (MappingException e)
{
    Console.WriteLine(e.Message);
}
// The result does not match Product:
// - column 'Name' is missing
// Result columns that Product does not map: 'Nme'.
// Command: SELECT Id, Name AS Nme FROM Product

[MapFromDataRecord]
public partial record Product(int Id, string Name);
```

The query is in a variable here, which the analyzer does not check. Written directly in `db.Sql(...)`, the missing column is reported at compile time ([ADONET005](ANALYZERS.md#adonet005-mapped-column-is-not-selected)).

- **Names** are matched as the generated mapper matches them: exactly, or else ignoring case.
- **Extra columns** are allowed, so `SELECT *` works. When the check fails, the message lists them, because they often reveal a typo.
- **Types** are compared by category (and [numbers](#numbers) by range), as the provider reports them before the first row (`GetFieldType`). A field type and a property type are compatible when both are numeric (integers, floating point, `decimal`), text (`string`, `char`), date and time (`DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`), `bool`, `byte[]` or `Guid`. In addition: a number can be read into a `bool` or an enum, a `bool` into a number, `byte[]` into a `Guid` (Oracle `RAW(16)`, MySQL `BINARY(16)`), and text into an enum, a `Guid` or a date and time. Of two different date and time types, a date can be read into another type with a date, and a time of day into another time (`TimeOnly`, `TimeSpan`); a `DateTimeOffset` column only into a `DateTimeOffset`. The rest fails before the first row, except that Oracle's provider also converts a `DateTimeOffset`. A type outside these categories, such as a provider's spatial or JSON type, always passes.
- **SQLite** stores any value in any column, and its getters convert, so for SQLite only names are checked. `new Db(connectionString, SqliteFactory.Instance)` and `new Db(dataSource)` choose `DbConfig.SQLite`, which turns the type check off. A `DbConfig` of your own checks types unless you set `CheckColumnTypes = false`.
- `NULL` is not checked here; it fails at the row, see [Values](#values).
- Mapping functions (`AsEnumerable(r => ...)`) are not checked; their columns are unknown.

### Numbers

A numeric column must always fit the property. Otherwise the check fails before the first row, whatever values the rows have:

| Column | Property types that always fit |
|---|---|
| `bit` (SQL Server) | `bool`, and every numeric type |
| `tinyint` (SQL Server) | `byte`, `short`, `int`, `long`, `float`, `double`, `decimal` |
| `smallint` | `short`, `int`, `long`, `float`, `double`, `decimal`; also `byte`, with an `OverflowException` for a value that does not fit |
| `int` | `int`, `long`, `double`, `decimal` |
| `bigint` | `long`, `decimal` |
| `real` | `float`, `double` |
| `float`, `double precision` | `double` |
| `decimal`, `numeric` | `decimal` |

Two property types are wider:

- a `bool` reads any number: zero is `false`, every other value `true`;
- an enum reads any integer column, because its underlying type is often smaller than the column. A value outside the range of that type throws `OverflowException`. A `decimal` or floating point column fails the check.

For another type, use `CAST` in the SQL. A `decimal` column can hold more digits than .NET's `decimal` (28): such a value throws `OverflowException` at the row. `COUNT(*)` is an `int` on SQL Server, and a `bigint` on PostgreSQL and MySQL. `SUM` can return a wider type than its column.

Oracle has one numeric type, `NUMBER`, so there every numeric column passes and the provider converts the value, or throws at the row. `AllowNarrowingConversions = true` on a `DbConfig` of your own turns this check off for another database, but then its provider must convert the value: `Microsoft.Data.SqlClient` throws `InvalidCastException` for a `bigint` and an `int` property.

`MappingException` derives from `InvalidOperationException`. Its properties are `TargetType`, `MissingColumns`, `TypeMismatches` (column, field type and property type), `UnmappedColumns` and `CommandText`. Parameter values are never part of it.

## Tables, for the CRUD helpers

The CRUD helpers and `BulkCopy` use the table, key and columns that the generator writes for the same `[MapFromDataRecord]` type (`IMapToTable<T>.Table`).

- **Columns to write** are the properties with a public getter, also when the property has no setter. Mark a property that has no column `[NotMapped]`. Indexers and static properties are skipped.
- **Reading** uses the generated mapper, with everything above: values, `NULL`, numbers and the check of the result.
- **Column names** follow the database's [naming convention](PROVIDERS.md#naming-conventions): `OrderDate` is `ORDER_DATE` for Oracle and DB2, and `order_date` for PostgreSQL. A name in `[Column]` is used as written. Where the mapper reads another name than the database has, the `SELECT` gives the column that name (`SELECT order_date AS OrderDate`), so the CRUD helpers do not need `ColumnNamingConvention` on the attribute.

### Table names and keys

- The table is named after the type, with the mapping convention applied, or has the name in `[Table("name")]` as written.
- The key is the property marked `[Key]` (several for a composite key), or else the property named `Id`, or else `{TypeName}Id`.
- A property marked `[DatabaseGenerated(DatabaseGeneratedOption.Identity)]` (or `Computed`) is read, but not written.
