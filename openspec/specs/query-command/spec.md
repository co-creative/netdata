# query-command Specification

## Purpose
Lets a developer run SQL from the command line and see the rows, on the connection the other commands use. What the SQL may
do is up to that connection.

## Requirements

### Requirement: Run a query
`netsql query` SHALL take SQL from an argument, from `--file <path>` or from standard input, run it once, and write the rows to
standard output. It SHALL take the connection and provider as the other commands do. It SHALL NOT run SQL again after an
error.

#### Scenario: Rows
- **WHEN** `netsql query "SELECT Id, Name FROM Person"` runs and the table has two rows
- **THEN** it writes the column names and the two rows, and exits with 0

#### Scenario: Error
- **WHEN** the database reports an error
- **THEN** it exits with 2 and shows the database's message without connection details, and the SQL was sent once

### Requirement: SQL runs as given
The command SHALL send the SQL unchanged, except for the split at `GO`, also when it changes data, without a check and without a transaction of its own. It SHALL
write the number of affected rows to standard error when the database tells it. After an error it SHALL NOT run the batches that
follow, and with several batches SHALL say which one failed.

#### Scenario: Insert
- **WHEN** `netsql query "INSERT INTO Person (Name) VALUES ('Ann')"` runs
- **THEN** the row is in the table, and standard output is empty

#### Scenario: Read-only connection
- **WHEN** the same command runs with `Mode=ReadOnly` in the connection string of a SQLite file
- **THEN** it exits with 2 and shows the database's message

#### Scenario: Second batch fails
- **WHEN** the second of three batches fails
- **THEN** the first stays, the third does not run, and the message names batch 2

### Requirement: Batches
For SQL Server the command SHALL split the SQL at each line that has only `GO`, in any case and optionally with a comment, outside strings and
comments, and run the batches in order on one connection. It SHALL refuse `GO` with a count. For other databases `GO` SHALL have no
meaning.

#### Scenario: Go in a comment
- **WHEN** a script has `GO` on a line inside `/* ... */`
- **THEN** it is not split there

#### Scenario: Go with a count
- **WHEN** a script has the line `GO 5`
- **THEN** nothing runs, and it exits with 2

### Requirement: Output
The command SHALL write a table, or CSV with `--csv`. A table SHALL have at most 1000 rows, or the number that `--max-rows` gives, and
SHALL say when rows were left out. It SHALL show `NULL` as `NULL` and escape control characters. CSV SHALL follow RFC 4180, with all rows,
an empty field for `NULL` and `""` for an empty text. Values SHALL NOT depend on the culture of the machine.

#### Scenario: More rows
- **WHEN** a query returns 1001 rows
- **THEN** the table has 1000 rows, and a line says that there are more

#### Scenario: Null and empty in CSV
- **WHEN** a row has `NULL` and an empty text
- **THEN** the line is `,""`

#### Scenario: Decimal comma
- **WHEN** the machine uses a decimal comma and a value is 1.5
- **THEN** the output has `1.5`

#### Scenario: Several results in CSV
- **WHEN** the SQL returns two result sets and `--csv` is given
- **THEN** it exits with 2 and says that CSV holds one result; a table shows both
