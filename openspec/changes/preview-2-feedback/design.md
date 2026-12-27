## Decisions

### An ended transaction throws until its scope is disposed

The `Db` sees the end where ADO.NET sets `DbTransaction.Connection` to null.

| Provider | A transaction the server ended |
|---|---|
| SQL Server | noticed: every command throws |
| SQLite | noticed for an end on the provider's object; Microsoft.Data.Sqlite itself rejects commands after a server-side rollback |
| Oracle | the server rolls back the statement, not the transaction |
| PostgreSQL | the server rejects every command until the rollback |
| MySQL | not noticed: after a deadlock, the provider still reports the transaction as active |

Building a command does not throw; executing it does.

### Numbers: widen in the mapper, reject before the first row

The generated code calls `ReadInt32` and its siblings. They compare the field type with the target and use the provider's
getter when they are equal, so the usual case costs one `GetFieldType` call. A narrower type is read with its own getter
and widened. SQLite, Oracle and MySQL are left to their own getters: these convert, and their field type does not bound
the value (Oracle reports `float` for `NUMBER(5,2)`, MySQL `bool` for `TINYINT(1)`).

The check rejects a column type that does not always fit (`bigint` into `int`, `float` into `decimal`), on every provider
that has distinct numeric types, so that the same code behaves the same way on each. Exceptions:

- **Oracle** (`DbConfig.AllowNarrowingConversions`): NUMBER is its only numeric type.
- **SQLite**: types are not checked at all.
- **`smallint` into `byte`**: PostgreSQL has no smaller integer. A value that does not fit throws `OverflowException`.
- **The CRUD helpers**: they convert every number, and keep doing so.

*Alternative:* convert everything, and fail on overflow. Rejected: the error then depends on the data.

### Transactions in recordings are always on

An option would keep the text of existing recordings, but 8.0 is a preview and the first version with recordings. A scope
disposed without a commit is recorded as a rollback.

### Mapper names of nested types

`<Type>Mapper` stays, so that existing code compiles. Only when types in one namespace share a name do their mappers get
the names of the containing types: `Orders_LineMapper`.

## Risks / Trade-offs

- [`COUNT(*)` is `bigint` on PostgreSQL and MySQL, so an `int` property for it now fails] → The message says to use a
  wider property or a `CAST`; the migration page has a table.
- [A type check on the reader's class name in the getters] → It decides only between two ways to read the same column,
  and only when the types differ.
