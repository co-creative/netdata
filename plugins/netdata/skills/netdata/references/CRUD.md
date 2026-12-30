<!-- Generated from docs/CRUD.md by: dotnet run --project Net.Code.ADONet.Site -- docs --skill plugins/netdata/skills/netdata/SKILL.md --guide Net.Code.ADONet/AgentGuide.md. Do not edit. -->

# CRUD helpers

For simple tables, the CRUD helpers write the SQL for you from the type: one table per type, one column per property, and a key. They are extension methods on `IDb`. The type is `partial` and marked `[MapFromDataRecord]`, as for [`AsEnumerable<T>()`](READING.md): the source generator writes the table, key and columns, so the helpers use no reflection and are safe for trimming and Native AOT.

| Method | Statement |
|---|---|
| `Insert(items)`, `InsertAsync(items)` | `INSERT INTO T (...) VALUES (...)` per item |
| `Update(items)`, `UpdateAsync(items)` | `UPDATE T SET ... WHERE key = ...` per item; returns the number of rows updated |
| `Delete(items)`, `DeleteAsync(items)` | `DELETE FROM T WHERE key = ...` per item |
| `SelectOne<T>(key)`, `SelectOneAsync<T>(key)` | `SELECT ... FROM T WHERE key = ...`; `null` when there is no row (for a [struct](SOURCE_GENERATOR.md#structs): its default value) |
| `SelectAll<T>()`, `SelectAllAsync<T>()` | `SELECT ... FROM T` |
| `Count<T>()`, `CountAsync<T>()` | `SELECT COUNT(*) FROM T` |

Inside a transaction begun with `db.BeginTransaction()`, they run in it without being given it (see [Transactions](TRANSACTIONS.md)). For a transaction you started on `db.Connection` yourself, each has an overload that takes a `DbTransaction`: `db.Insert(items, transaction)`, `await db.InsertAsync(items, transaction, cancellationToken)`. Pass `null` for no transaction. `InsertAsync` returns a `ValueTask`, and `UpdateAsync` a `ValueTask<int>`: await them directly, or call `AsTask()` where you need a `Task`.

```csharp
using System.ComponentModel.DataAnnotations;
using Microsoft.Data.Sqlite;
using Net.Code.ADONet;

using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
db.Execute("CREATE TABLE Product (Code TEXT PRIMARY KEY, Name TEXT NOT NULL, Price REAL NOT NULL)");

db.Insert([
    new Product("PEN", "Pen", 1.5),
    new Product("INK", "Ink", 4.25),
    new Product("NIB", "Nib", 0.75),
]);

db.Update([new Product("PEN", "Fountain pen", 25)]);
db.Delete([new Product("NIB", "", 0)]);

Console.WriteLine(db.Count<Product>()); // 2
Console.WriteLine(db.SelectOne<Product>("PEN")); // Product { Code = PEN, Name = Fountain pen, Price = 25 }
Console.WriteLine(db.SelectOne<Product>("NIB") is null); // True

[MapFromDataRecord]
public partial record Product([property: Key] string Code, string Name, double Price);
```

## Tables, columns and keys

The helpers follow the rules in [Mapping rows to types](MAPPING.md#table-names-and-keys):

- The table is the type name, or `[Table("name")]`. The column is the property name, or `[Column("name")]`. The database's [naming convention](PROVIDERS.md#naming-conventions) turns the type and property names into column and table names: `OrderLine` becomes `ORDER_LINE` for Oracle. A name in `[Table]` or `[Column]` is used as written.
- The key is the property with `[Key]`, else `Id`, else `{TypeName}Id`. With several `[Key]` properties, the key is composite.
- A property with `[DatabaseGenerated(DatabaseGeneratedOption.Identity)]` or `Computed` is not written, so the database can fill it in: an identity key, a computed column, a `rowversion`. `SelectOne` and `SelectAll` read it. The helpers do not read the generated value back after an insert.
- An override has the attributes of the property it overrides, unless it has its own.

Names are not quoted, so a table or column named after a reserved word (`Order`, `User`) needs `[Table]` or `[Column]` with a name the database accepts, or plain SQL.

## Rows updated

`Update` and `UpdateAsync` return the number of rows updated, over all items. When it is lower than the number of items, a row was not there, for example because someone else deleted it:

```csharp fragment
if (await db.UpdateAsync([product], cancellationToken) == 0)
    throw new InvalidOperationException($"Product {product.Id} no longer exists");
```

The provider counts the rows. On SQL Server with `SET NOCOUNT ON` there is no count, and the result is -1. Rows that a trigger changes are counted too, unless the trigger has `SET NOCOUNT ON`: without it, the count can look complete while a row was missing. A type with only key properties has nothing to update, so `Update` throws `InvalidOperationException`.

## The key for SelectOne

`SelectOne<T>(key)` takes the key value itself when the key is a single property: `db.SelectOne<Product>("PEN")`. The value must have the property's type; pass `42`, not `42L`, for an `int` key.

For a composite key, pass a tuple with the key values, in this order: the key properties among a record's constructor parameters, as the constructor has them; then other key properties, those of a base class first, as declared:

```csharp fragment
var line = db.SelectOne<OrderLine>((10, 2)); // [Key] int OrderId, [Key] int LineNumber
```

Warning [`ADONET008`](ANALYZERS.md#adonet008-key-does-not-match) reports a key with other types, another number of values, or the names of the key properties in another order.

## Batching

When the provider supports `DbBatch` (SqlClient and Npgsql do), `Insert`, `Update` and `Delete` send their statements in batches of 100, one round trip per batch. Otherwise, and with Oracle, they reuse one command and run it per item.

With Npgsql, each batch runs in an implicit transaction: when one row fails, the other rows of the same batch are rolled back too, while earlier batches stay. To make the whole operation all-or-nothing, run it in a [transaction](TRANSACTIONS.md); the batches then run in it.

## When to write the SQL yourself

The helpers cover single-table, whole-row operations. For partial updates, joins, upserts, or reading back generated keys, use `db.Sql(...)`: the [command builder](https://co-creative.github.io/netdata/COMMANDS.md) takes the same objects as parameters.
