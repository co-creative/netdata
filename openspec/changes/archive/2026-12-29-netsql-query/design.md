## Context

The other commands only have the database analyse SQL. This one runs it.

## Decisions

### The connection decides what is allowed

The command sends the SQL as it is, without a transaction of its own, so each statement commits as it does by default and a
script can use its own transactions. After an error the batches that follow do not run, and the message names the batch.

*Rejected:* reading by default, with `--write` to change data. Measured on 2026-12-29: a read-only transaction or a rollback
is easy to get around on every database but SQLite, and Oracle commits DDL regardless. Checks on the text to close those gaps would be
a harness of workarounds that still is no guarantee. A database user without write permission is one, and it is the user's to configure.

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
- Values are the same in every culture: numbers with a point, dates as `2026-12-29 13:05:00`, binary as `0x...`.
- A value that the driver cannot give as a .NET type, such as an Oracle number with 38 digits, is shown as the driver's own text.
- In CSV, `NULL` is an empty field and an empty text is `""`.

## Risks

- **Someone runs the wrong thing on production.** As with any SQL client; `CLI.md` recommends a read-only user in one sentence.
- **The simple promise is gone.** "Never runs your SQL" was easy to trust. The other commands and the MCP server keep it, and each
  text says which part it is about.
