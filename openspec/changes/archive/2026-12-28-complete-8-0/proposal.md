## Why

Three known gaps can give wrong data without an error, or go unchecked, and fixing them later would break 8.x: the generator
ignores inherited properties and those in the body of a record, a deadlock on MySQL silently ends the transaction, and
ADONET005 does not look at `AsMultiResultSet`.

## What Changes

- **BREAKING** Generated mappers read every property they can set, inherited ones and those in a record's body included.
- A deadlock on MySQL ends the `Db`'s transaction as on SQL Server: commands and `Commit` throw until the scope is disposed.
- ADONET005 compares each `SELECT` of a multiple result set query with its type.
- The integration tests for Microsoft.Data.Sqlite use that provider; they used System.Data.SQLite.
- Later findings of the preview tester: checked enum reads, numbers into `bool`, `[NotMapped]`, a public `Get<T>` on
  `IDataRecord`, and gaps in the migration guide.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `crud-helpers`: `[NotMapped]`.
- `row-mapping`: the properties a generated mapper reads.
- `transactions`: a deadlock on MySQL.
- `sql-literal-analysis`: ADONET005 for multiple result sets.

## Impact

- **Public API**: `Get<T>` on `IDataRecord` becomes public; `ReadBoolean` joins the numeric getters.
- **Trimming/AOT**: unchanged.
- **Providers**: only MySQL behaves differently, with MySql.Data and MySqlConnector.
