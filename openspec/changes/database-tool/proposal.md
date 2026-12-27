## Why

An agent or developer who writes SQL for yadal can learn the API from the docs, but not what the actual database looks
like: which columns `Orders` has, what type a parameter must be, which result columns can be `NULL`. They guess, and
find out at run time. SQL Server and PostgreSQL can answer these questions without running the query; nothing in yadal
asks them.

`agent-docs` listed an MCP server as a non-goal, without a reason. A server that repeats the docs adds nothing; this one
gives what the docs cannot: facts from the live database. netcsv, netgraph and netdocs already ship a tool with an MCP
server.

## What Changes

- New .NET tool package `Net.Code.ADONet.Tool`, command `netsql`, for SQL Server and PostgreSQL:
  - `netsql schema` writes tables, views, columns, types, nullability and keys as JSON, to check in or read.
  - `netsql describe` reports the parameters and result columns of a query, without running it.
  - `netsql record` writes the `[MapFromDataRecord]` record for a query's result.
  - `netsql check` checks every constant `db.Sql("…")` in a C# project against the database: invalid SQL, a mapped column
    that the query does not return, and a nullable column read into a non-nullable property.
  - `netsql mcp` serves the same operations to agents over the Model Context Protocol.
- No command runs the SQL it is given. Connection strings come only from environment variables, and never appear in
  output.
- `kit.json` lists the second package, so `kit release` publishes both with the same version.

This is a minor release after 8.0.0 (8.1.0). Implementation starts once 8.0.0 is published; 8.0.0 does not wait for it.

## Capabilities

### New Capabilities

- `database-tool`: the `netsql` command line: its commands, output, exit codes, providers, and safety rules.
- `database-mcp-server`: the MCP server: its tools, what an agent can and cannot do through it, and its limits.

### Modified Capabilities

None. The analyzer's chain recognition is reused, not changed.

## Non-goals

- Running SQL or returning rows, in the command line or the MCP server. For people, `netsql query` and
  `netsql console` can follow as their own change (backlog), replacing `Net.Code.SqlConsole`; never over MCP.
- SQLite, MySQL and Oracle. They can follow once the first two have proven the design.
- Checking SQL offline against the checked-in schema file, in the analyzer. That means resolving SQL ourselves, and stays
  in the backlog; `netsql check` asks the database instead.
- Checking that a column's type converts to the property's type.
- Query plans, migrations, and scaffolding a whole database.

## Impact

- **Public API, trimming/AOT**: none; the library does not change and gains no dependency.
- **Providers**: SQL Server and PostgreSQL. Other providers get a clear error from the tool.
- **New projects**: `Net.Code.ADONet.Tool`, `Net.Code.ADONet.Tool.Tests`; database tests in
  `Net.Code.ADONet.Tests.Integration`.
- **Dependencies, of the tool only**: `System.CommandLine`, `ModelContextProtocol` and `Microsoft.Extensions.Hosting`
  (as in netcsv), `Npgsql` (the PostgreSQL provider), `Microsoft.CodeAnalysis.CSharp.Workspaces` and
  `Microsoft.CodeAnalysis.Workspaces.MSBuild` (to read a project for `check`).
- **Release**: `kit.json`, and `release.yml` and `ci.yml` as `kit sync` writes them. The first release publishes a new
  package ID on nuget.org.
- **Docs**: new pages `CLI.md` and `MCP.md`, `FOR_AGENTS.md` (and the generated skill and `AGENTS.md`), README, release
  notes.
