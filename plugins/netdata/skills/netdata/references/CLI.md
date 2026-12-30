<!-- Generated from docs/CLI.md by: dotnet run --project Net.Code.ADONet.Site -- docs --skill plugins/netdata/skills/netdata/SKILL.md --guide Net.Code.ADONet/AgentGuide.md. Do not edit. -->

# The netsql command

`netsql` is a .NET tool that asks your database what your SQL needs to know: which columns a table has, what type a parameter must be, which result columns can be `NULL`. It writes the record that reads a query, checks the SQL in a project against the real schema, and can run a query to show its rows. It works with SQL Server, PostgreSQL, SQLite, MySQL, Oracle and DB2.

Only [`netsql query`](#query) runs the SQL you give it. For the other commands the database only analyses the text; see [What it does with your SQL](#what-it-does-with-your-sql).

## Install

You need the .NET 10 SDK or runtime, or a newer one.

```sh
dotnet tool install -g Net.Code.ADONet.Tool --version 8.2.0
netsql --help
```

To install it for one repository, use a tool manifest: `dotnet new tool-manifest` once, then `dotnet tool install Net.Code.ADONet.Tool --version 8.2.0`, and run it as `dotnet netsql`. The tool has the same version as the Net.Code.ADONet package.

## Connect

The connection string comes from an environment variable, never from an argument: arguments end up in the shell history and in process lists.

| What | Where |
|---|---|
| Connection string | `NETSQL_CONNECTION`, or the variable that `--connection-env <name>` names |
| Provider | `--provider` with `sqlserver`, `postgresql`, `sqlite`, `mysql`, `oracle` or `db2`, or else the variable `NETSQL_PROVIDER` |

```sh
export NETSQL_PROVIDER=postgresql
export NETSQL_CONNECTION="Host=localhost;Database=shop;Username=reader;Password=..."
netsql schema
```

In PowerShell: `$env:NETSQL_CONNECTION = "..."`. The password, the user and the server name are removed from error messages.

Use a login that can only read, unless you want to change data with [`netsql query`](#query). The tool needs no more than that, except on SQL Server, which describes an `INSERT`, `UPDATE` or `DELETE` only for a login that may run it.

The connection string is the one of the .NET driver: Microsoft.Data.SqlClient, Npgsql, Microsoft.Data.Sqlite, MySqlConnector, Oracle.ManagedDataAccess or IBM.Data.Db2. SQLite needs a file (`Data Source=shop.db`), which the tool never creates, and opens read-only except for `query`.

### The DB2 driver

IBM's driver is not a part of the tool: it is large, and has a license of its own. `netsql` takes the newest one in the NuGet packages folder of your machine, which has it when you have restored a project with the package `Net.IBM.Data.Db2` (Windows), `Net.IBM.Data.Db2-lnx` (Linux) or `Net.IBM.Data.Db2-osx` (macOS). To use another one, set `NETSQL_DB2_DRIVER` to the path of `IBM.Data.Db2.dll`. On Linux, the driver needs the system library libxml2.

## Commands

| Command | What it does |
|---|---|
| [`netsql schema`](#schema) | Writes the tables, views, columns and keys as JSON. |
| [`netsql describe`](#describe) | Shows the parameters and result columns of a query. |
| [`netsql record`](#record) | Writes the `[MapFromDataRecord]` record that reads a query. |
| [`netsql check`](#check) | Checks every constant `db.Sql("...")` in a C# project. |
| [`netsql query`](#query) | Runs SQL and shows the rows. |
| [`netsql mcp`](MCP.md) | Runs an MCP server for agents with the same operations, except `query`. |

`describe`, `record` and `query` take the SQL as an argument, from a file with `--file <path>`, or from standard input. SQL that starts with `--` looks like an option: put it in a file or on standard input.

## schema

```sh
netsql schema --table "Order*" --output schema.json
```

`--table` limits the result to matching tables and views; repeat it for more. The pattern is a `name` or `schema.name`, with `*` as wildcard, and ignores case. Without `--output` the JSON goes to standard output:

```json
{
  "netsql-schema": 1,
  "tables": [
    {
      "schema": "dbo",
      "name": "OrderLine",
      "kind": "table",
      "columns": [
        { "name": "Id", "type": "int", "nullable": false, "generated": true },
        { "name": "OrderId", "type": "int", "nullable": false, "generated": false },
        { "name": "Note", "type": "nvarchar(100)", "nullable": true, "generated": false }
      ],
      "primaryKey": ["Id"],
      "foreignKeys": [
        { "columns": ["OrderId"], "references": "dbo.Orders", "referencedColumns": ["Id"] }
      ]
    }
  ]
}
```

`generated` is `true` for a value the database makes itself: an identity, a sequence, a computed column or a `rowversion`. `nullable` is `null` for a view column of PostgreSQL, SQLite, Oracle and DB2, where it is not known. Without a database in the connection string, `schema` on MySQL lists all of them. The document has no server name, database name or time, and its order is fixed, so you can check it in: it changes only when the schema does.

## describe

```sh
netsql describe "SELECT o.Id, o.Note, c.Name FROM Orders o LEFT JOIN Customer c ON c.Id = o.CustomerId WHERE o.Total >= @total"
```

```text
parameters
  total  decimal(38,19)
columns
  Id    int            int     not null
  Note  nvarchar(100)  string  null
  Name  nvarchar(50)   string  null
```

The type of a parameter is the one the database suggests, which can be wider than the column.

A column has its name, database type, C# type, and whether it can be `NULL`: `not null` only when the database guarantees it for this query, `null` when it can be, and `null unknown` otherwise. PostgreSQL knows it only for a column that comes straight from a table; for an expression, a view, or `NOT NULL` columns in a query with an outer join, the answer is unknown. `--json` writes the same as JSON.

When the database cannot deduce the type of a parameter, supply it: `--parameter total=decimal(9,2)`, repeated for more.

Not every database tells as much:

| Database | What to know |
|---|---|
| SQLite | A parameter has no type: `unknown`. The type of a column is its declared type, which SQLite does not enforce; that of an expression is `unknown`, except for `COUNT`, `CAST`, a literal and some functions. |
| MySQL | Where MySQL cannot deduce the type of a parameter, it takes text (`varchar`). |
| Oracle | The type of a parameter is `unknown`. |
| DB2 | The type of a parameter is `unknown`, but DB2 can ask for it. One statement at a time. |

## record

```sh
netsql record Product --namespace Shop "SELECT id, unit_price FROM product"
```

```csharp fragment
using Net.Code.ADONet;

namespace Shop;

[MapFromDataRecord(ColumnNamingConvention = NamingConvention.lowercase)]
public partial record Product(int Id, decimal? UnitPrice);
```

The record reads the query as it is. This example runs in the [playground](https://co-creative.github.io/netdata/playground/?sample=cli/record), against SQLite; `netsql` itself does not run in the browser:

```csharp
using Microsoft.Data.Sqlite;
using Net.Code.ADONet;

using var db = new Db("Data Source=:memory:", SqliteFactory.Instance);
db.Execute("CREATE TABLE product (id INTEGER PRIMARY KEY, unit_price REAL)");
db.Execute("INSERT INTO product VALUES (1, 2.5), (2, NULL)");

foreach (var product in db.Sql("SELECT id, unit_price FROM product").AsEnumerable<Product>())
{
    Console.WriteLine($"{product.Id}: {product.UnitPrice?.ToString() ?? "no price"}");
}
// 1: 2.5
// 2: no price

// written by: netsql record Product "SELECT id, unit_price FROM product"
[MapFromDataRecord(ColumnNamingConvention = NamingConvention.lowercase)]
public partial record Product(int Id, decimal? UnitPrice);
```

A property is nullable unless the column is `not null` for certain; remove the `?` where you know better. When one [naming convention](SOURCE_GENERATOR.md#column-names) covers every column the record uses it; otherwise a property whose name differs from its column gets `[Column]`. A column without a name needs an alias in the SQL, and a type that a [generated mapper cannot read](SOURCE_GENERATOR.md#supported-property-types), such as `geography`, needs a conversion.

## check

```sh
dotnet restore
netsql check src/Shop/Shop.csproj
```

```text
Orders.cs(12): The database rejects the SQL: Invalid column name 'Surname'.
Orders.cs(31): Order maps column 'Note', which the query does not return.
Orders.cs(31): Column 'Total' can be NULL, but Order.Total is not nullable.
Orders.cs(44): Column 'Quantity' is bigint (long), which does not fit Line.Quantity (int).

24 SQL texts checked, 4 problems, 2 not checked
  not checked: Search.cs(18): The SQL is not constant.
  not checked: Import.cs(40): The SQL uses a temporary table: Invalid object name '#rows'.
```

It reads the project as the compiler does, asks the database about every constant SQL text passed to `db.Sql`, and compares the first result set with the type the call reads into, also for `SELECT *`: the names, the [types](MAPPING.md#checking-the-result) and whether a column can be `NULL`. For a parameter whose type the database cannot deduce (`@name IS NULL OR Name = @name`), it uses the type of the C# value. The [analyzer](ANALYZERS.md) finds a mismatch between SQL and C# while you type; `netsql check` finds one between SQL and the database.

SQL that cannot be checked is listed with the reason, and is not a problem. Limits to know:

- A nullable column stays nullable for the database when the query filters it (`WHERE Total IS NOT NULL`). Use `ISNULL` (SQL Server) or `COALESCE` with a constant (`COALESCE(Total, 0)`), or a nullable property.
- An expression is reported only when it is certain that it can be `NULL`, such as a `SUM` without `GROUP BY`, which is `NULL` when there are no rows. `COUNT(*)` never is, and of most other expressions the database does not know it. So a `SUM` with `GROUP BY` over a nullable column is not reported, nor is a column that gets its name from such an expression in a subquery or common table expression.
- Types are compared by the default rules, also when the application sets `AllowNarrowingConversions` or `CheckColumnTypes` on its own `DbConfig`.
- On SQLite the types are not compared, and on Oracle a number that may not fit is not reported, as in the library.
- PostgreSQL, SQLite, MySQL, Oracle and DB2 report a temporary table that the application creates in another statement as a table that does not exist, so SQL that uses one is reported as rejected.
- On MySQL, SQL with a user variable (`SET @row = 0`) is not checked.

The project must be restored and must compile. `check` evaluates the project's build files, as `dotnet build` does, so run it only on code you trust. The connection string is removed from the environment first.

In CI, run it against a database that has your migrations applied:

```yaml
- run: dotnet restore
- run: dotnet netsql check src/Shop
  env:
    NETSQL_PROVIDER: sqlserver
    NETSQL_CONNECTION: ${{ secrets.READER_CONNECTION }}
```

## query

```sh
netsql query "SELECT Id, Name FROM Person WHERE Age >= 18"
```

```text
Id  Name
--  ----
 1  Ann
 2  NULL
(2 rows)
```

`query` runs the SQL as it is, also when it changes data, and without a transaction of its own. What it may do is up to the connection: to be sure that nothing changes, use a login that can only read, or `Mode=ReadOnly` in the connection string of a SQLite file. It runs the SQL once, and does not try again after an error.

- **A table** shows at most 1000 rows; `--max-rows` changes that. The limit is on what is shown: the database still runs the whole query.
- **`--csv`** writes all rows as CSV, for one result: `netsql query --file report.sql --csv > report.csv`. `NULL` is an empty field, and an empty text is `""`.
- **Values** look the same on every machine: `1.5`, `2026-12-29 13:05:00`, `0x01FF`. A SQLite value is shown as it is stored.
- **The number of rows that a statement changed** goes to standard error.
- **Parameters** are not supported: replace `@age` with a value. MySQL gives no error for one, because `@age` is a variable there, which is `NULL`.
- **`GO`**, on a line of its own, separates the batches of a SQL Server script. After an error, the batches that follow do not run. `GO 5`, which repeats a batch, is refused.
- **Oracle** runs one statement or PL/SQL block at a time.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | The command did its work; `check` found no problems. |
| 1 | `check` found problems. |
| 2 | The command could not do its work: a usage error, no connection, invalid SQL for `describe`, `record` or `query`, or a project that does not load. |

Results go to standard output. With exit code 2 there is one line on standard error and nothing on standard output, except the rows that `query` wrote before the error.

## What it does with your SQL

`query` runs it. For the other commands:

| Database | How the SQL is analysed |
|---|---|
| SQL Server | `sp_describe_undeclared_parameters` and `sp_describe_first_result_set`, which take the SQL as a string and only analyse it. |
| PostgreSQL | The statement is prepared and described, never bound or executed, in a read-only transaction that is rolled back. |
| SQLite | The statement is compiled (`sqlite3_prepare_v2`), never stepped, on a file that is opened read-only. `PRAGMA` and `ATTACH`, which can run while they are compiled, are refused. |
| MySQL | The statement is prepared, never executed. |
| Oracle | `DBMS_SQL.PARSE` and `DBMS_SQL.DESCRIBE_COLUMNS3`. `PARSE` would run DDL, so the tool sends only queries, `INSERT`, `UPDATE`, `DELETE`, `MERGE` and PL/SQL blocks, and refuses everything else. |
| DB2 | The statement is prepared and described (`CommandBehavior.SchemaOnly`), never executed, in a transaction that is rolled back. |

So `netsql describe "DROP TABLE Orders"` leaves the table alone. The only queries these commands run are their own, on the system catalog.
