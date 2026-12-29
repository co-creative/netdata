## Context

The other commands only have the database analyse SQL. This one runs it, on a connection that may be to production.

## Decisions

### Read-only by default, and how firm that is

Measured on 2026-12-29 on the test databases with the drivers the tests use, by trying to change a table:

| Database | Protection | `INSERT` | `CREATE TABLE` | What got through |
|---|---|---|---|---|
| SQLite | file opened with `Mode=ReadOnly` | refused | refused | nothing we tried |
| PostgreSQL | read-only transaction, and `default_transaction_read_only` on the session | refused | refused | `COMMIT; INSERT`, with the transaction alone |
| MySQL | `SET SESSION TRANSACTION READ ONLY` | refused | refused | `COMMIT`, then making the session writable |
| SQL Server | rollback only; it has no read-only transaction | rolled back | rolled back | `COMMIT; INSERT` and `ROLLBACK; INSERT` |
| DB2 | rollback only | rolled back | rolled back | a block with `COMMIT` in it |
| Oracle | `SET TRANSACTION READ ONLY` and rollback | rolled back (as `SYS`, for whom Oracle ignores read-only) | **created**: DDL commits by itself | DDL, and a block with `COMMIT` in it |

So the database alone is not enough, least of all on Oracle. Two checks on the text come first: it must start with `SELECT`,
`WITH` or `VALUES`, after comments, and must not contain the word `COMMIT` or `ROLLBACK` outside strings, quoted names and
comments. Those stop every case in the last column. PostgreSQL also ends a transaction with `END`, which we cannot refuse
because `CASE` uses it; there the setting on the session refuses the change.

**This protects against mistakes, not against intent.** SQL can still call a function or, on SQL Server, `EXEC` a procedure
that commits; on PostgreSQL, `END; BEGIN READ WRITE; INSERT ...; END` after a `SELECT` does change the table (measured); and a rollback does not give back sequence and identity values. Only a database user without write permission is a
guarantee. The docs say this in those words.

*Rejected:* parsing the SQL to decide whether it reads. We have no parser for six dialects, and a wrong "yes" is worse than a
short rule that people can remember.

### `--write` runs as the database does

With `--write` there is no transaction from us and no check of the text: each statement commits as it does by default, and
a script can use its own transactions. One transaction around everything would be safer, but breaks `VACUUM`,
`CREATE DATABASE` and `CREATE INDEX CONCURRENTLY`. On Oracle, DDL would commit it anyway. After an error nothing else runs, and the
message names the batch and says that earlier batches stay.

### Not over MCP, and what that does not cover

An MCP client can approve tools once and for all, so a tool that returns rows would hand an agent the data. But an agent that can
use a shell can also run `netsql query`, when the connection string is in that shell's environment. We cannot tell a person from
an agent there. The docs say so, and advise to set the variable in the configuration of the MCP server only, and to give it a user
that can only read.

### No retry

`Net.Code.SqlConsole` ran its input again after an error. Nothing does that here, also not after a lost connection.

### `GO`

`GO` is a separator of SQL Server's tools, not SQL. It is recognised only for SQL Server, on a line of its own, outside strings
and comments, optionally followed by a comment. We write a line-based splitter and reuse the test cases of
`Net.Code.SqlConsole`; its own splitter does not know `--` comments. `GO 5` is refused, not run once.

### Output

- A table holds at most 1000 rows, and says when there are more; `--max-rows` changes it. CSV has no limit and is written while
  reading.
- Control characters in a table are escaped, so data cannot send commands to the terminal.
- Values are the same in every culture: numbers with a point, dates in ISO 8601, binary as `0x...`.
- In CSV, `NULL` is an empty field and an empty text is `""`.

## Risks

- **Someone runs the wrong thing on production.** Default without writing, the checks, and documentation of what they do not
  stop.
- **The simple promise is gone.** "Never runs your SQL" was easy to trust. The other commands and the MCP server keep it, and each
  text says which part it is about.
- **False alarms:** a column named `commit` or `rollback` must be quoted, or needs `--write`. The message says so.
