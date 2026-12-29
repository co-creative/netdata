# Net.Code.ADONet

[![CI](https://github.com/co-creative/netdata/actions/workflows/ci.yml/badge.svg)](https://github.com/co-creative/netdata/actions/workflows/ci.yml)
[![Docs](https://github.com/co-creative/netdata/actions/workflows/pages.yml/badge.svg)](https://co-creative.github.io/netdata/)
[![NuGet](https://img.shields.io/nuget/v/Net.Code.ADONet.svg)](https://www.nuget.org/packages/Net.Code.ADONet)
[![Downloads](https://img.shields.io/nuget/dt/Net.Code.ADONet.svg)](https://www.nuget.org/packages/Net.Code.ADONet)

In a nutshell, this library (also known as YaDal, yet another data access layer) is
- a light-weight Fluent API for ADO.Net
- small enough
- designed to help you get rid of the DBNull.Value mess, as well as the overall ADO.Net cruft
- NOT an ORM

## Install

```sh
dotnet add package Net.Code.ADONet               # the library
dotnet tool install -g Net.Code.ADONet.Tool      # the netsql command
```

Version 8.0 targets .NET 10 and later. Upgrading from 7.x: see [Migrating to 8.0](https://co-creative.github.io/netdata/MIGRATING_TO_8.html).

## Example

```csharp
// from a connection string and provider factory...
await using var db = new Db(connectionString, SqlClientFactory.Instance);
// ...or from a DbDataSource; the Db does not own the data source, so dispose it yourself
// (typically it is a singleton): await using var dataSource = NpgsqlDataSource.Create(connectionString);
//                                 await using var db = new Db(dataSource);

// map rows to objects, with a mapper the source generator writes for [MapFromDataRecord] partial types
var adults = await db.Sql("SELECT * FROM Person WHERE Age >= @age")
    .WithParameters(new { age = 18 })
    .AsEnumerableAsync<Person>(cancellationToken)
    .ToListAsync(cancellationToken);

// scalars, non-queries, explicit parameter types, timeouts
var count = await db.Sql("SELECT COUNT(*) FROM Person").AsScalarAsync<int>(cancellationToken);
await db.Sql("UPDATE Person SET Name = @name WHERE Id = @id")
    .WithParameter("name", "Jane", DbType.String, size: 100)
    .WithParameter("id", 42)
    .WithTimeout(TimeSpan.FromSeconds(30))
    .AsNonQueryAsync(cancellationToken);

// simple CRUD (table/column names follow the database's mapping convention);
// sent in batches when the provider supports DbBatch (e.g. SqlClient, Npgsql; not with Oracle)
await db.InsertAsync(people, cancellationToken);
var person = await db.SelectOneAsync<Person>(42, cancellationToken);
```

All async methods take an optional `CancellationToken` as their last parameter. A `Db` wraps a single connection that is opened when the
first command executes; it is not thread-safe, so create one per unit of work and rely on connection pooling.

### Source generated mappers (AOT-friendly)

`AsEnumerable<T>()`, `Single<T>()`, `AsMultiResultSet<...>()` and their async forms read types that the source
generator maps. Mark the type with `[MapFromDataRecord]` and declare it `partial`:

```csharp
[MapFromDataRecord]
public partial record Product(int Id, string Name, decimal Price);

var products = db.Sql("SELECT Id, Name, Price FROM Product").AsEnumerable<Product>().ToList();

// any other type: pass a mapping function
var points = db.Sql("SELECT X, Y FROM Point").AsEnumerable(r => new Point(r.GetInt32(0), r.GetInt32(1))).ToList();
```

These read methods need no reflection and are safe for trimming and Native AOT. The same goes for
the CRUD helpers. `WithParameters(object)` uses reflection and is annotated as not trimming/AOT compatible.

### Ask your database

The `netsql` tool shows the schema of your database, describes a query, writes the record that
reads it, and checks the SQL in a project against the database. Only `netsql query` runs the SQL you give it. The tool is
also an MCP server for coding agents, which never runs SQL. See [The netsql command](https://co-creative.github.io/netdata/CLI.html).

## Documentation

The documentation is at **[co-creative.github.io/netdata](https://co-creative.github.io/netdata/)**, with a [playground](https://co-creative.github.io/netdata/playground/) that runs in the browser.

- [Quickstart](https://co-creative.github.io/netdata/QUICKSTART.html): create a table, insert and query, in one small program
- [Commands and parameters](https://co-creative.github.io/netdata/COMMANDS.html) and [reading results](https://co-creative.github.io/netdata/READING.html)
- [The netsql command](https://co-creative.github.io/netdata/CLI.html): ask your database, and check the SQL in a project
- [Release notes](https://co-creative.github.io/netdata/RELEASE_NOTES.html)

Each runnable example in the documentation has a "Try it" link that opens it in the playground, which compiles C# with the source generator and the analyzers and runs it against SQLite.

## For coding agents

The [agent guide](https://co-creative.github.io/netdata/FOR_AGENTS.html) gives the call for each task and the rules to follow. [llms.txt](https://co-creative.github.io/netdata/llms.txt) lists every page of the documentation as Markdown. The package contains the guide as `AGENTS.md`, and `netsql mcp` is an [MCP server](https://co-creative.github.io/netdata/MCP.html).

For Claude Code, install the guide as a skill ([other agents](https://co-creative.github.io/netdata/AGENT_SKILL.html)):

```
/plugin marketplace add co-creative/plugins
/plugin install netdata@co-creative
```

## Build

You need the .NET SDK that `global.json` names, and the co-creative package feed in `nuget.config` (see `RELEASING.md`, "Setup"). The shared build, site builder, workflows and release come from the co-creative library kit (`kit.json`).

- Build and test: `dotnet test --project Net.Code.ADONet.Tests.Unit -c Release`.
- Documentation site with the playground: `dotnet dnx CoCreative.LibraryKit --yes -- site _site`. The build fails on broken links and on pages missing from `docs/site.json`.
- The integration tests run against real databases: see `Net.Code.ADONet.Tests.Integration/README.md`.

## Licence

MIT.
