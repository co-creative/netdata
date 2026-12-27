## ADDED Requirements

### Requirement: Numeric columns that might not fit
For the generic read methods, a numeric field type SHALL be compatible with a numeric property type only when every value
of the field type fits the property type exactly, or when the `Db`'s configuration has `AllowNarrowingConversions`, as
`DbConfig.Oracle` has. A 16-bit integer SHALL be compatible with a `byte` property. The message SHALL say to use a wider
property type or a `CAST`. The reflection mapping of the CRUD helpers SHALL accept every numeric type.

#### Scenario: bigint into int
- **WHEN** on SQL Server, PostgreSQL or MySQL a `bigint` column is read into an `int` property
- **THEN** a `MappingException` is thrown before the first row, also when there are no rows

#### Scenario: Oracle
- **WHEN** on Oracle a `NUMBER(18,0)` column is read into an `int` property
- **THEN** no `MappingException` is thrown

#### Scenario: Wider property
- **WHEN** a `smallint` column is read into a `decimal` property
- **THEN** no `MappingException` is thrown

### Requirement: Date and time columns
A column with a date SHALL be readable into another type with a date, and a time of day into another time. Another pair of
different date and time types SHALL fail with `MappingException` before the first row; a `DateTimeOffset` column SHALL be
readable only into a `DateTimeOffset`, except on Oracle, whose provider converts it.

#### Scenario: A time for a DateTime
- **WHEN** a `time` column is mapped to a `DateTime` property
- **THEN** the read throws `MappingException` before the first row
