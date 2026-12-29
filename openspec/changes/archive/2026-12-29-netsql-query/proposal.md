## Why

`netsql` shows what a query returns, but not its rows. To see those, a developer opens another program and gives it the
connection again. `Net.Code.SqlConsole`, the author's older tool, does this, but it is a second tool with its own options,
and after an error it runs the whole input again, which can repeat an `INSERT`.

## What Changes

A sixth command runs SQL and prints the result:

```
netsql query "SELECT Id, Name FROM Person WHERE Age >= 18"
netsql query --file report.sql --csv > report.csv
netsql query --file cleanup.sql
```

```
Id  Name
--  ----
 1  Ann
 2  NULL
(2 rows)
```

- **Runs what it is given,** also SQL that changes data, as the database does by default. Who must not write uses a connection
  that cannot: a read-only user, or `Mode=ReadOnly` for SQLite.
- **For people.** The MCP server does not get it.
- **Runs once.** No retry after an error.
- SQL Server scripts are split at `GO`.

**This changes a promise.** `netsql` says today, in its help, the README, the docs and the package description, that it never
runs the SQL it is given. That becomes: only `netsql query` runs SQL; the other commands and the MCP server never do.

## Capabilities

### New Capabilities

- `query-command`: what `netsql query` runs and what it prints.

### Modified Capabilities

- `database-tool`: the sixth command, the promise about execution, opening SQLite files, and output of a query that
  fails halfway.
- `database-mcp-server`: refers to the promise by its new name; what it offers does not change.

## Impact

- **Library:** none. **Tool:** a new command, not breaking, so 8.2. No new package: the table and the CSV are a few lines of
  our own.
- **Providers:** all six, with the same behaviour; `GO` only for SQL Server.
- **Docs:** `CLI.md`, `MCP.md`, `index.md`, `FOR_AGENTS.md` with the skill made from it, `README.md`, the package
  description, `.apm/instructions/netdata.instructions.md`, release notes.

## Non-goals

- Protection against writing: no `--write`, no check of the SQL, no transaction of our own. The connection decides.
- `netsql console`, the interactive version. It stays in the backlog, and so does retiring `Net.Code.SqlConsole`.
- Parameters. SQL copied from code with `@age` in it needs a value in its place. Binding a value needs its database type,
  which SQLite, Oracle and DB2 do not tell; it can be added later without breaking anything.
- JSON output, export to files other than through `>`, and query plans.
