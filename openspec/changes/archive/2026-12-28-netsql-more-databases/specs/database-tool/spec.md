## MODIFIED Requirements

### Requirement: Connection from the environment
The tool SHALL read the connection string from the environment variable `NETSQL_CONNECTION`, or from the variable that
`--connection-env <name>` names, and the provider from `--provider` (`sqlserver`, `postgresql`, `sqlite`, `mysql`,
`oracle` or `db2`) or else `NETSQL_PROVIDER`. It SHALL NOT accept a connection string as an argument. It SHALL NOT write
the connection string, or a password from it, to any output, error message or log.

#### Scenario: Variable not set
- **WHEN** `netsql schema` runs and the connection variable is not set
- **THEN** it exits with 2 and one line on standard error that names the variable

#### Scenario: Failed login
- **WHEN** the database rejects the login
- **THEN** the error says that connecting failed, and contains neither the connection string nor the password

#### Scenario: Unsupported provider
- **WHEN** the provider is `access`
- **THEN** the tool exits with 2 and names the supported providers

## ADDED Requirements

### Requirement: What a database does not tell
Where a database does not report the type of a parameter (SQLite, Oracle, DB2), the tool SHALL call it `unknown` and SHALL
NOT ask for it, unless the database needs it to analyse the SQL. The type of a SQLite column SHALL be its declared type;
that of an expression SHALL be `unknown`, unless the SQL shows it (`COUNT`, `CAST`, a literal). `netsql check` SHALL
compare column types as the library does for that database: not for SQLite, and for Oracle without the check on
numbers that may not fit.

#### Scenario: SQLite types
- **WHEN** `check` finds a query on SQLite that reads an `INTEGER` column into an `int` property
- **THEN** it reports no problem

#### Scenario: Column through a union
- **WHEN** a SQLite query is `SELECT id FROM person UNION ALL SELECT NULL`
- **THEN** `id` is not reported as not null

### Requirement: SQL that analysis would execute
The tool SHALL refuse, as not analysed, SQL that the database would execute while analysing it: DDL on Oracle, also behind
comments, and `PRAGMA` and `ATTACH` on SQLite. It SHALL open a SQLite file read-only and SHALL NOT create one.

#### Scenario: DDL behind a comment
- **WHEN** `describe` gets `/* /* */ DROP TABLE person /* */ */ SELECT 1 FROM dual` on Oracle
- **THEN** it is not analysed, and the table still exists

### Requirement: DB2 driver
The tool SHALL load IBM's driver from the path in `NETSQL_DB2_DRIVER`, or else the newest one for the platform in the NuGet
packages folder. When there is none, it SHALL exit with 2 and say how to get it.

#### Scenario: No driver
- **WHEN** the provider is `db2` and the driver is not on the machine
- **THEN** the error names the NuGet package and `NETSQL_DB2_DRIVER`
