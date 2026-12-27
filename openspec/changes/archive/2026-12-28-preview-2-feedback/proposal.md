## Why

An independent test of 8.0.0-preview.2 (a real application on SQL Server and SQLite, plus probes) found cases where yadal
silently does the wrong thing, or fails in a way that does not say what to do. Several fixes change documented behaviour
or a return type, so they belong in 8.0.0, while it is in preview, and not in 8.x.

## What Changes

- **BREAKING** A transaction that ended outside its scope (SQL Server rolls back after some errors) makes every command
  throw until the scope is disposed. Until now the `Db` forgot it, and the rest of the unit of work was committed.
- **BREAKING** Generated mappers read a number into a wider type (`smallint` into `int`, `int` into `decimal`), which
  SqlClient refused, and a column that might not fit fails before the first row, except on Oracle.
- **BREAKING** `Update` and `UpdateAsync` return the number of rows updated.
- **BREAKING** A recording shows the begin, commit and rollback of the `Db`'s transaction.
- **BREAKING** Reading more result sets than the command returned throws, instead of giving empty collections.
- The CRUD helpers and `AsScalar` read back `Guid`, `DateOnly`, `TimeOnly`, `TimeSpan` and `DateTimeOffset` stored as text,
  and convert with the invariant culture: a decimal that SQLite stored as `12.50` was read as `125` where the
  comma is the decimal separator.
- A null `byte[]` property is sent as binary; SQL Server refused it for a `varbinary` column.
- `Update` of a type with only key properties throws a clear exception instead of sending invalid SQL.
- The generator maps `internal` types, classes with computed or get-only properties, nested types with the same name, and
  `[Column]` next to other attributes. What it cannot map is error `ADONET006`, on that type only.

## Capabilities

### New Capabilities

- `crud-helpers`: what the CRUD helpers return, and how values survive a round trip.

### Modified Capabilities

- `transactions`: a transaction that ended outside its scope.
- `mapping-validation`: numeric columns are compared by range, not only by category.
- `row-mapping`: which types get a mapper, numeric widening, and the number of result sets.
- `command-recording`: transaction entries.

## Non-goals

- Detecting a transaction that the server ended on MySQL: the provider does not show it.
- ADONET005 for `AsMultiResultSet`, and mapping inherited properties (backlog).
- Row counts for `Insert` and `Delete`.

## Impact

- **Public API**: `Update`/`UpdateAsync` return types; new `DbConfig.AllowNarrowingConversions`,
  `RecordedCommandKind` members, `RecordedCommand.IsolationLevel`, and numeric getters in `DataRecordGetterExtensions`.
- **Trimming/AOT**: unchanged; the new getters use no reflection and do not box.
- **Providers**: see `design.md`.
- **Docs**: migration page, release notes, and the pages on transactions, mapping, CRUD, recording and the generator.
