<!-- Generated from docs/PROVIDERS.md by: dotnet run --project Net.Code.ADONet.Site -- docs --skill plugins/netdata/skills/netdata/SKILL.md --guide Net.Code.ADONet/AgentGuide.md. Do not edit. -->

# Databases and providers

Net.Code.ADONet talks to the database through its ADO.NET provider, so it works with any database that has one. A few databases need different settings; a `DbConfig` holds them.

## What a DbConfig sets

- **A naming convention**, which turns property and type names into column and table names for the [CRUD helpers](CRUD.md). [Generated mappers](SOURCE_GENERATOR.md#column-names) do not use it; they take the convention from `[MapFromDataRecord(ColumnNamingConvention = ...)]`.
- **The parameter prefix** the CRUD helpers write in their SQL: `@` or `:`.
- **A command hook**, run on every new command, for provider settings.
- **Whether column types are checked** (`CheckColumnTypes`) before the first row is read; see [Checking the result](MAPPING.md#checking-the-result). On for every configuration except `DbConfig.SQLite`.

## The built-in configurations

`new Db(connectionString, factory)` and `new Db(dataSource)` pick the configuration from the provider's type name:

| Configuration | Chosen for | Table and column names | Prefix | Command hook |
|---|---|---|---|---|
| `DbConfig.Default` | every other provider: SQL Server, MySQL, ... | as in .NET: `OrderLine` | `@` | none |
| `DbConfig.SQLite` | `Microsoft.Data.Sqlite...`, `System.Data.SQLite...` | as in .NET: `OrderLine` | `@` | none; column types are not checked |
| `DbConfig.PostGreSQL` | `Npgsql...` | lower case with underscores: `order_line` | `@` | none |
| `DbConfig.Oracle` | `Oracle...` | upper case with underscores: `ORDER_LINE` | `:` | sets `BindByName = true` |
| `DbConfig.DB2` | `IBM...` | upper case with underscores: `ORDER_LINE` | `@` | none |

`DbConfig.FromProviderFactory(factory)` and `DbConfig.FromProviderName(name)` return the same choice, for when you construct a `Db` from a connection. For a data source that the provider does not implement itself, such as the one `SqliteFactory.Instance.CreateDataSource(...)` returns, `new Db(dataSource)` uses the type of the connection it creates.

## Naming conventions

The convention converts a name at each capital letter: `OrderDate` becomes `ORDER_DATE` for Oracle and `order_date` for PostgreSQL.

A run of capitals is one word: `OrderID` becomes `ORDER_ID`, and `XMLData` becomes `XML_DATA`. (Before 7.2 it became `ORDER_I_D`: give such a column its name with `[Column]`.)

In your own SQL, the convention plays no part in the names you write; only the CRUD helpers and bulk copy apply it. With PostgreSQL, `SelectAll<Order>()` fills `OrderDate` from `order_date`. To read the result of your own SQL with a generated mapper, set `ColumnNamingConvention = NamingConvention.lowercase` on the attribute.

## Oracle

Oracle's provider binds parameters by position unless the command sets `BindByName`. The Oracle configuration sets it on every command, so named parameters work as with other databases. Write them with a colon in the SQL:

```csharp fragment
var orders = db.Sql("SELECT * FROM ORDERS WHERE CUSTOMER_ID = :customerId")
    .WithParameter("customerId", 42)
    .AsEnumerable<Order>(); // Order: [MapFromDataRecord(ColumnNamingConvention = NamingConvention.UPPERCASE)]
```

Because the hook sets a provider property, the CRUD helpers do not use `DbBatch` with Oracle.

## Parameter types

A parameter value goes to the provider as it is, and the provider chooses the database type. Not every provider accepts every .NET type that a mapper reads:

- **PostgreSQL**: Npgsql sends an enum only when it is mapped to a PostgreSQL enum type (`NpgsqlDataSourceBuilder.MapEnum`). For an `integer` column, pass the number, or use a number for the property.
- **MySQL**: `MySql.Data` sends a `Guid` as text, which fits a `CHAR(36)` column and not `BINARY(16)`, unless the connection string has `OldGuids=true`. MySQL does not store the offset of a `DateTimeOffset`: use UTC and a `DateTime`.
- **Oracle**: the provider rejects some types, so the library sends a `DateOnly` as a `DateTime`, a `TimeOnly` as a `TimeSpan`, a `Guid` as the 16 bytes for a `RAW(16)` column, and an enum as its number.
- **DB2**: IBM's provider rejects some types, so the library sends a `DateOnly` as a `DateTime`, a `TimeOnly` as a `TimeSpan`, a `Guid` as the 16 bytes for a `CHAR(16) FOR BIT DATA` column, a `byte` as a `short`, and an enum as its number. DB2 does not store the offset of a `DateTimeOffset`: use UTC and a `DateTime`. A `BINARY(16)` column refuses the `null` of a `Guid?`.
- `MySql.Data` and `System.Data.SQLite` do not know `DateOnly` and `TimeOnly`. The library sends MySQL a `DateTime` and a `TimeSpan` instead, and SQLite text in the same format as `Microsoft.Data.Sqlite`.

## Your own configuration

Set `AllowNarrowingConversions = true` for a provider that, like Oracle, does not report useful numeric types; see [Numbers](MAPPING.md#numbers).

Construct a `DbConfig` with a command hook and a `MappingConvention`, and pass it with a connection or a data source:

```csharp
using System.Data;
using Microsoft.Data.Sqlite;
using Net.Code.ADONet;

var config = new DbConfig(
    command => command.CommandTimeout = 120,
    new MappingConvention(
        ToDb: name => name.ToLowerInvariant(),
        Escape: '@'));

using var connection = new SqliteConnection("Data Source=:memory:");
using var db = new Db(connection, config);
db.Execute("CREATE TABLE note (text TEXT)");
db.Insert([new Note("hello")]);
Console.WriteLine(db.Count<Note>()); // 1

[MapFromDataRecord]
public partial record Note(string Text);
```

`ToDb` maps a .NET name to a database name. `Escape` is the parameter prefix.

A configuration of your own checks column types. For SQLite, turn that off, as `DbConfig.SQLite` does: `new DbConfig(hook, convention) { CheckColumnTypes = false }`.

Create a configuration once and reuse it, for example in a static field. Conventions are compared by their delegates, so a new configuration with new lambdas for every `Db` defeats the caches the library keeps per convention.

A configuration with a command hook does not use `DbBatch` for the CRUD helpers; see [batching](CRUD.md#batching).
