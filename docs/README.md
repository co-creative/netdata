# All pages

The Net.Code.ADONet documentation, published at [co-creative.github.io/netdata](https://co-creative.github.io/netdata/). The Markdown files in this folder are the source of the site; `site.json` sets the order of the navigation. Every C# example is compiled by the unit tests, and the ones that show their output are run against SQLite.

## Get started

- [Overview](index.md)
- [Install](INSTALL.md): the package, the providers and the platforms.
- [Quickstart](QUICKSTART.md): create a table, insert and query, in one small program.
- [For agents](FOR_AGENTS.md): one call for each task, the rules, and the fix for each error; for coding agents.

## Guide

- [Connections and lifetime](CONNECTIONS.md): creating a `Db`, `DbDataSource`, dependency injection.
- [Commands and parameters](COMMANDS.md): running SQL and stored procedures, parameters, scalars, timeouts, cancellation.
- [Reading results](READING.md): generated mappers, your own mapping function, multiple result sets, data readers.
- [Mapping rows to types](MAPPING.md): the rules for column names, constructors, conversions and `null`.
- [Generated mappers and AOT](SOURCE_GENERATOR.md): `[MapFromDataRecord]`, `IMapFromDataRecord<T>`, `partial`, supported types, trimming and Native AOT.
- [Analyzer warnings](ANALYZERS.md): ADONET001 to ADONET008, including the compile-time checks of SQL parameters and `SELECT` lists.
- [CRUD helpers](CRUD.md): insert, update, delete and select by key, and batching.
- [Transactions](TRANSACTIONS.md): a transaction on the `Db`, connection transactions and `TransactionScope`.
- [Databases and providers](PROVIDERS.md): `DbConfig`, naming conventions, Oracle.
- [SQL Server extras](SQL_SERVER.md): table-valued parameters and bulk copy.
- [Logging](LOGGING.md): what is logged, and how to turn it on.
- [Tracing](TRACING.md): OpenTelemetry traces of the commands, for each database.
- [Testing: recording commands](TESTING.md): record the commands a `Db` runs, as text for approval tests.

## Tools

- [The netsql command](CLI.md): the schema, a query's parameters and columns, a record for a query, a check of a project's SQL against the database, and the rows of a query.
- [The netsql MCP server](MCP.md): the same facts for a coding agent, without running SQL.
- [The agent skill](AGENT_SKILL.md): how to install the skill that teaches a coding agent this library.
- [The playground](PLAYGROUND.md): run the examples, or your own code, against SQLite in the browser.

## Reference

- [Migrating to 8.0](MIGRATING_TO_8.md): what to write instead of each removed or changed member.
- [Release notes](RELEASE_NOTES.md): what changed in each version.
