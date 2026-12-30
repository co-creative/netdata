<!-- Generated from docs/MIGRATING_TO_8.md by: dotnet run --project Net.Code.ADONet.Site -- docs --skill plugins/netdata/skills/netdata/SKILL.md --guide Net.Code.ADONet/AgentGuide.md. Do not edit. -->

# Migrating to 8.0

Version 8.0 removes the `dynamic` read API and the reflection behind `AsEnumerable<T>()`, and keeps one async method per operation. This page lists each removed or changed member and what to write instead. The [release notes](https://co-creative.github.io/netdata/RELEASE_NOTES.md) of 8.0.0 and its previews give more background.

If you have classes that implement `IDb`, add the [new members](#new-idb-member-startrecording) to those first: until they compile, the compiler does not report the other errors.

## Target framework

8.0 targets `net10.0` only; `net8.0` and `netstandard2.1` are gone. Projects on .NET 10 or later upgrade as below. Projects on .NET 8 or 9, which are out of support, move to .NET 10 or later first. Projects on .NET Core 3.x, Mono, Xamarin or Unity stay on 7.x.

## Microsoft.Data.SqlClient 8

8.0 depends on `Microsoft.Data.SqlClient` 8, which itself needs .NET 10. For SQL Server, check these changes of the driver:

- Waiting for a pooled connection now counts towards `Connect Timeout`, so opening a connection can time out sooner when the pool is busy.
- `MultiSubnetFailover` is on by default for eligible TCP connections, and a remote connection may no longer fall back to Named Pipes.
- `Type System Version=SQL Server 2005` is removed; delete it from the connection string.
- If you reference `Microsoft.Data.SqlClient.Extensions.Azure`, use the same version as `Microsoft.Data.SqlClient`.

The [release notes of SqlClient 8.0](https://github.com/dotnet/SqlClient/releases/tag/v8.0.0) give the full list. Other databases are not affected.

## Generic read methods need a generated mapper

`AsEnumerable<T>()`, `AsEnumerableAsync<T>()`, `Single<T>()`, `SingleAsync<T>()` and `AsMultiResultSet<T1, ...>()` now require `T : IMapFromDataRecord<T>`. They map with the mapper the [source generator](SOURCE_GENERATOR.md) writes, not with reflection. A call with any other type does not compile:

- **CS0311** for a class or a record: "There is no implicit reference conversion from 'Person' to 'IMapFromDataRecord&lt;Person&gt;'".
- **CS0315** for a struct: "There is no boxing conversion from 'Person' to 'IMapFromDataRecord&lt;Person&gt;'".

There are two fixes.

**Add `[MapFromDataRecord]` and `partial`** to the type (and `partial` to every type that contains it). The generator then implements `IMapFromDataRecord<T>`; if `partial` is missing it reports warning `ADONET002`.

```csharp fragment
// 7.x
record Person(int Id, string Name);

// 8.0
[MapFromDataRecord]
public partial record Person(int Id, string Name);
```

From version 8.1, the package does this for you. Run it in the folder of your solution, and look at the changes before you commit them:

```
dotnet format analyzers --diagnostics CS0311 CS0315
```

It changes each type in your source that a mapper can create and read; the errors that stay need one of the other fixes on this page. It does not set a naming convention, see below. Your editor offers the same fix on one error. See [Code fixes](ANALYZERS.md#code-fixes).

**Or pass a mapping function**, for a type you cannot or do not want to annotate:

```csharp fragment
var people = db.Sql("SELECT Id, Name FROM Person").AsEnumerable(r => new Person(r.GetInt32(0), r.GetString(1)));
```

Check these differences when you switch a type to a generated mapper:

- A name in `[Column("name")]` or `[Table("name")]` is used as written, in generated mappers and in the CRUD helpers. 7.x applied the naming convention to it: for PostgreSQL, `[Column("LegacyName")]` was `legacy_name`. Write the name as the database has it.
- The column naming convention comes from `[MapFromDataRecord(ColumnNamingConvention = ...)]`, not from the `Db`. For Oracle and DB2 set `NamingConvention.UPPERCASE`, for PostgreSQL `NamingConvention.lowercase`; see [Column names](SOURCE_GENERATOR.md#column-names).
- A class gets every property from a column, so every property needs a column in the query. The reflection mapping skipped properties without a column. Mark a property that is never a column, such as one your code computes later, `[NotMapped]` (from `System.ComponentModel.DataAnnotations.Schema`).
- Inherited properties are mapped, so they need a column too. Computed and get-only properties are not mapped, as before.
- A class needs a constructor without parameters; other types that a mapper cannot create are error [`ADONET006`](ANALYZERS.md#adonet006-type-cannot-be-created-by-a-mapper).
- A numeric column must always fit the property: a `bigint` column no longer reads into an `int` property, nor a `decimal` column into a `double`. Use a wider property or a `CAST`; [Numbers](MAPPING.md#numbers) has the table. `COUNT(*)` is a `bigint` on PostgreSQL and MySQL. Oracle is exempt.
- Each column is read with the typed getter for the property (`GetInt32`, ...), and the provider converts the value where it can. The reflection mapping converted with `Convert.ChangeType`. A column of another category than the property (text for a number) throws `MappingException` before the first row.
- Only the [supported property types](SOURCE_GENERATOR.md#supported-property-types) can be mapped; others are error `ADONET001`.

## Also new when you come from 7.1

7.2.0 was never published to nuget.org. Its changes are part of 8.0, so read its [release notes](https://co-creative.github.io/netdata/RELEASE_NOTES.md#720) too: some change behaviour, such as a `NULL` for a non-nullable value type, which now throws everywhere.

## Commands, transactions and CRUD helpers

- `Update` and `UpdateAsync` return the number of rows updated (`int`, `ValueTask<int>`). Calls compile unchanged; recompile code built against 7.x.
- `AsMultiResultSet` throws `InvalidOperationException` when the command returns fewer result sets than you read. It used to give empty collections.
- **The CRUD helpers and `BulkCopy` need a generated type**, like `AsEnumerable<T>()`: mark it `[MapFromDataRecord]` and declare it `partial`. Any other type gives CS0311 or CS0315. So a private type, or a type with a property that a [mapper cannot read](SOURCE_GENERATOR.md#supported-property-types) needs plain SQL, or `[NotMapped]` on that property.
- They read rows with the generated mapper, so its rules apply: a number must [always fit](MAPPING.md#numbers) the property (a `bigint` column for an `int` property throws), and a non-nullable `string` does not accept `NULL`.
- **`SelectOne` takes a tuple for a composite key**, not an object: write `SelectOne<OrderLine>((10, 2))` for `SelectOne<OrderLine>(new { OrderId = 10, LineNumber = 2 })`. See [the order of the values](CRUD.md#the-key-for-selectone). For a single key, pass the value, not an object with the property. The old forms still compile, with warning [`ADONET008`](ANALYZERS.md#adonet008-key-does-not-match), and throw `InvalidOperationException`.
- A generic method of your own that calls a CRUD helper needs the same constraint: `void Save<T>(T item) where T : class, IMapToTable<T>`. `IMapToTable<T>` includes `IMapFromDataRecord<T>`, so it replaces that one. In a static local function the compiler adds a misleading CS8422 to the CS0311; both go away with the constraint.
- A property marked `[DatabaseGenerated]` with `Identity` or `Computed` is not written any more, also when it is not a key.
- `SelectOne` and `SelectAll` give a column an alias when the database's naming convention differs from the type's: `SELECT unit_price AS UnitPrice`. This changes recorded or logged SQL, not the result.
- `MappingConvention` has no `FromDb` any more: leave that argument out of your own `DbConfig`. A column that kept its name from before 7.2 (`ORDER_I_D` for `OrderID`) needs `[Column("ORDER_I_D")]`.
- `AsScalar` converts values with the invariant culture, no longer with the culture of the thread, and the CRUD helpers read text with the getters of the provider. This matters for numbers and dates stored as text, as SQLite does: if your application wrote such text itself in another format, read it as a `string`.

## Mapping errors: MappingException

The generic read methods and the CRUD helpers check the result's columns against the type before the first row. A missing column, or a column whose type cannot be read into the property, throws `MappingException`, which lists every problem and the command text. See [Checking the result](MAPPING.md#checking-the-result).

- Code that caught `IndexOutOfRangeException` (missing column) or `InvalidCastException` (wrong type) from mapping must catch `MappingException`. It derives from `InvalidOperationException`, so `catch (InvalidOperationException)` still works.
- The error now also comes when the result has no rows.
- In the CRUD helpers, a column of another category (text for a `decimal`) was converted with `Convert.ChangeType`. It now throws. Make the column types match the properties.
- For SQLite only names are checked: `new Db(..., SqliteFactory.Instance)` now uses `DbConfig.SQLite`. If you pass a `DbConfig` of your own for SQLite, set `CheckColumnTypes = false` on it.
- A hand-written `IMapFromDataRecord<T>` implementation must also implement `Columns`; for the CRUD helpers, implement `IMapToTable<T>` too.

## Types from other assemblies

A type from a package or another project cannot be made `partial` here. Read it with a mapping function, as above, or declare a `[MapFromDataRecord]` record of your own with the columns of the query and convert from that.

## Removed members

The compiler reports a removed overload in terms of the ones that are left: **CS0411**, "The type arguments ... cannot be inferred from the usage", for `AsEnumerable()` and `AsMultiResultSet()` without type arguments; **CS1936**, "Could not find an implementation of the query pattern", for `from r in db.Sql(...)`; and **CS1061**, "'IDataRecord' does not contain a definition for 'Name'", for a property of a `dynamic` row.

| 7.x | 8.0 |
|---|---|
| `AsEnumerable()` (rows as `dynamic`) | `AsEnumerable<T>()` with a generated type, or `AsEnumerable(r => ...)` |
| `AsEnumerable<T>(Func<dynamic, T>)` | `AsEnumerable(Func<IDataRecord, T>)` |
| `AsEnumerableAsync()`, `AsEnumerableAsync(CancellationToken)` | `AsEnumerableAsync<T>()` or `AsEnumerableAsync(r => ...)` |
| `AsEnumerableAsync<T>(Func<dynamic, T>)` and its overload with a token | `AsEnumerableAsync(Func<IDataRecord, T>, cancellationToken)` |
| `AsMultiResultSet()` (lists of `dynamic`) | `AsMultiResultSet<T1, T2>()` or `AsMultiResultSet(map1, map2)` |
| `Select<T>(Func<dynamic, T>)`, `Select<T>(Func<IDataRecord, T>)`, LINQ query syntax `from r in db.Sql(...) select ...` | `AsEnumerable(r => ...)` |
| `Logger.Log` | an `ILogger` passed to the `Db` constructor; see [Logging](LOGGING.md) |

An untyped lambda now binds to `Func<IDataRecord, T>`. Code that read columns as properties of a `dynamic` row, `d => d.Name`, does not compile; read the column by name or position instead:

```csharp
using Microsoft.Data.Sqlite;
using Net.Code.ADONet;

using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
db.Execute("CREATE TABLE Person (Name TEXT, Age INTEGER); INSERT INTO Person VALUES ('Jane', 42), ('John', NULL)");

// 7.x: .AsEnumerable(d => $"{d.Name}: {d.Age ?? "unknown"}")
var people = db.Sql("SELECT Name, Age FROM Person ORDER BY Name")
    .AsEnumerable(r => $"{r.Get<string>("Name")}: {r.Get<int?>("Age")?.ToString() ?? "unknown"}");

foreach (var person in people)
{
    Console.WriteLine(person);
}
// Jane: 42
// John: unknown
```

`r.Get<T>(name)` converts the value to `T` and turns `NULL` into `null`, as the `dynamic` row did.

## One async method per operation

Each pair of async methods, one with and one without a `CancellationToken`, is now one method with `CancellationToken cancellationToken = default` as its last parameter. This applies to:

- `IDb.ConnectAsync` and `Db.ConnectAsync`
- `CommandBuilder.AsNonQueryAsync`, `AsScalarAsync<T>`, `AsEnumerableAsync`, `SingleAsync<T>`
- `InsertAsync`, `UpdateAsync`, `DeleteAsync`, `SelectAllAsync`, `SelectOneAsync`, `CountAsync`
- `BulkCopyAsync`

Calls compile unchanged, but code compiled against 7.x must be recompiled: the old methods are gone from the assembly. A class of your own that implements `IDb` must change `Task ConnectAsync()` to `Task ConnectAsync(CancellationToken cancellationToken = default)`.

## New IDb member: StartRecording

`IDb` has a new member, `CommandRecording StartRecording(RecordingOptions? options = null)`. A class of your own that implements `IDb` must add it. A class that wraps a `Db` forwards the call to it. `CommandRecording` has no public constructor, so another implementation, such as a test double, throws `NotSupportedException`. Code that only uses `IDb` needs no change.

## New IDb members: BeginTransaction and BeginTransactionAsync

`IDb` has two new members, `IDbTransactionScope BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified)` and `ValueTask<IDbTransactionScope> BeginTransactionAsync(IsolationLevel isolationLevel = IsolationLevel.Unspecified, CancellationToken cancellationToken = default)`. A class of your own that implements `IDb` must add them; a class that wraps a `Db` forwards the calls to it. Code that only uses `IDb` needs no change.

## New in 8.0

- `IMapFromDataRecord<T>`, implemented by the generator for `partial` `[MapFromDataRecord]` types, with the columns each type reads, and `IMapToTable<T>`, with its table, key and columns.
- `Get<T>(name)` and `Get<T>(position)` on `IDataRecord`, for mapping functions.
- `[NotMapped]` leaves a property out, in generated mappers and in the CRUD helpers.
- `MappingException`, thrown before the first row when the result does not match the type.
- `DbConfig.SQLite` and `DbConfig.CheckColumnTypes`.
- `AsMultiResultSetAsync<T1, ...>()`, and `AsMultiResultSet` and `AsMultiResultSetAsync` overloads that take one mapping function per result set.
- `AsScalarAsync()`, the async form of `AsScalar()`.
- `IDb.StartRecording()` and `CommandRecording`, to record the commands a `Db` runs, for approval tests. See [Testing: recording commands](TESTING.md).
- `IDb.BeginTransaction()` and `BeginTransactionAsync()`: every command the `Db` runs is in the transaction, without `InTransaction`. See [Transactions](TRANSACTIONS.md).
- Every read method on `CommandBuilder` has a synchronous form and an async form with the same name plus `Async`.
