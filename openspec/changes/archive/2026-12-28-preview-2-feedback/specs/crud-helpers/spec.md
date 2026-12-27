## Purpose

Defines what the CRUD helpers report about the rows they write, and that values they write can be read back.

## ADDED Requirements

### Requirement: Update reports the rows updated
`Update` and `UpdateAsync` SHALL return the total number of rows affected, as the provider counts them, or -1 when the
provider does not report a count for a statement. For a type with only key properties they SHALL throw
`InvalidOperationException` without executing anything.

#### Scenario: Row that does not exist
- **WHEN** three items are updated and the key of one is not in the table
- **THEN** the result is 2

### Requirement: Values survive a round trip
The CRUD helpers and `AsScalar` SHALL convert text to `Guid`, `DateOnly`, `TimeOnly`, `TimeSpan` and `DateTimeOffset`, and
16 bytes to `Guid`. Every conversion SHALL use the invariant culture.

#### Scenario: Decimal stored as text
- **WHEN** the current culture is `nl-BE` and SQLite stores a decimal as the text `12.50`
- **THEN** it is read as 12.50

### Requirement: Null binary values
A null in a property of type `byte[]` SHALL be sent as a parameter of type `DbType.Binary`, by the CRUD helpers and
`WithParameters`.

#### Scenario: varbinary on SQL Server
- **WHEN** an item with a null `byte[]` is inserted into a table with a `varbinary` column
- **THEN** the row is stored with `NULL`
