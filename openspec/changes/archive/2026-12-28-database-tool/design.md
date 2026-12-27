## Context

See `proposal.md` for the motivation. What shapes the approach:

- netcsv has the pattern to follow: command classes that know nothing of the command line, a thin System.CommandLine
  layer, a thin MCP layer over the same classes, and its exit codes.
- The analyzer already has a SQL lexer, parameter recognition with positions, column-name rules and chain recognition, as
  internal types in `Net.Code.ADONet.SourceGenerators` (`netstandard2.0`).
- `kit release` gives every package in the repository one version.

## Goals / Non-Goals

**Goals:** let the database do the analysis; one implementation behind the command line and MCP; a safety boundary that
does not depend on recognising dangerous SQL.

**Non-Goals:** parsing or resolving SQL ourselves; a provider plug-in model.

## Decisions

### Ask the database to analyse, never to execute

| | SQL Server | PostgreSQL |
|---|---|---|
| Parameters | `sp_describe_undeclared_parameters` | `NpgsqlCommandBuilder.DeriveParameters` |
| Columns | `sp_describe_first_result_set`, with the parameters declared | `ExecuteReader(CommandBehavior.SchemaOnly)` |
| Why nothing runs | The SQL is a string argument of a procedure that only analyses it | Npgsql sends Parse, Describe and Sync, without Bind or Execute (read in its source) |

The integration tests prove it with statements that would change data. On PostgreSQL the connection also runs in a
read-only transaction that is rolled back, in case a later Npgsql version behaves differently.

*Alternative:* run the query in a transaction and roll back. Rejected: triggers, sequences, `COMMIT` inside the text and
locks all have effects.

The describe procedures of SQL Server and Npgsql's schema-only execution were tried on both databases before the
implementation: `SELECT 1; COMMIT; DROP TABLE Person` leaves the table in place on both.

*Alternative:* a deny list of keywords. Rejected: it can be bypassed, and it blocks `INSERT … RETURNING`, which is worth
describing.

### Parameters used twice on SQL Server

SQL Server refuses to deduce a parameter that occurs more than once (error 11508), which is common in real queries. The
tool then gives each occurrence its own name (`@name__1`, `@name__2`; the lexer gives the positions), deduces again and
uses the type if all occurrences agree. If they differ only in length it takes the longest; otherwise it asks for
`--parameter`. The renamed text is used only for this step.

### Three-valued nullability

- SQL Server reports nullability for the query itself: used as is.
- Npgsql reports the nullability of the base table's column (`attnotnull`), so a `NOT NULL` column behind a `LEFT JOIN`
  looks not nullable. For PostgreSQL the answer is `false` only for a `NOT NULL` column of a table when the SQL contains
  no outer join, no `GROUPING SETS`, `ROLLUP` or `CUBE`, and no `OLD` or `NEW` row of a `RETURNING` list; `true` for a nullable table column; and unknown for the rest
  (expressions, view columns).

`record` treats unknown as nullable, which always reads correctly; `check` reports only `true`, so it raises no false
alarms.

### Connection strings only from the environment

An argument would end up in shell history, process lists and checked-in MCP configuration. The MCP configuration names
the variable instead. Provider exceptions are reduced to their message, and the values of the connection string are
removed from it before it is shown.

### `check` reads the project with MSBuildWorkspace

It gives constants, `partial` types and mapped types exactly as the compiler sees them. *Alternative:* parse the files
alone: no dependency, but `const` SQL in another file and mapped types would be missed.

The analyzer's chain recognition moves from `SqlLiteralAnalyzer` to its own class with unchanged behaviour. The tool
links the needed source files (`Sql/`, `ColumnNames.cs`) rather than referencing the generator assembly, which is built
against an older Roslyn on purpose. The tool project overrides the Roslyn version with the latest, so it understands
current C#.

Evaluating a project runs its build logic. The tool removes the connection string from its own environment before it
starts that, so build logic does not inherit it; an MCP client that sets the variable for more than this server can
still expose it. That is why the MCP server only
offers `db_check` for a project the user named at start. An agent that can edit that project can still change its build
files, as it can for `dotnet build`; the docs say so.

### The name `netsql`

It fits next to `netcsv` and `netpdf`. `yadal`, the project's nickname, says nothing to someone who knows only the
package name, and `netdata` would clash with the command of the well-known Netdata monitoring agent. Because the name
suggests that the tool runs SQL, the first line of `netsql --help` says that it does not.

### Start over rather than from SqlConsole

`Net.Code.SqlConsole` (command `sqlc`, repository `jhgbrt/SqlConsole`) runs SQL interactively. It has no code for
schemas, parameter types, records or MCP, and it is built on an embedded copy of an old yadal, a 2021 beta of
System.CommandLine, and passwords as command-line options. Its `GO` splitter, console and result rendering are useful
for running SQL, which is a later change (`openspec/backlog.md`).

### Tests

- `Net.Code.ADONet.Tool.Tests` (TUnit, in CI and `kit release`): command line, exit codes, record generation, project
  reading and the MCP server over a pipe, with a fake database behind the one interface the commands use.
- `Net.Code.ADONet.Tests.Integration`: both providers against real databases, including the "nothing is executed" cases.

## Risks / Trade-offs

- [Database account with too many rights] → No command executes supplied SQL; the docs recommend a read-only login. SQL
  Server requires permission to execute the described statement, so describing an `INSERT` with a read-only login fails
  there with a clear message.
- [Names, comments and messages from the database reach the agent] → They are data; the server's instructions say so, as
  in netcsv.
- [PostgreSQL cannot tell a temporary table from a missing one] → `check` reports it as rejected SQL; documented.
- [A tool of tens of megabytes, mostly Roslyn and SqlClient] → Accepted: it is a development tool, separate from the
  library.
- [First release of a new package ID: package validation would look for a previous version that does not exist] → The tool
  project turns the baseline off; a rehearsal pack comes before the release. The nuget.org trusted publishing policy must
  cover the new ID.
- [The tool delays 8.0.0] → The library does not depend on it, so 8.0.0 can still ship without it.

## Migration Plan

Additive; nothing to migrate. Released with 8.0.0, after a preview. If the tool is faulty, unlist its package; the
library is unaffected.
