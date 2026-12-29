# database-tool Specification

## Purpose
Gives developers, scripts and CI the facts of a live database that yadal code depends on (schema, query parameters and
result columns), and checks a project's SQL against them, without running that SQL.

## Requirements

### Requirement: Tool package
The package `Net.Code.ADONet.Tool` SHALL install a .NET tool with the command `netsql` and the subcommands `schema`,
`describe`, `record`, `check`, `query` and `mcp`. It SHALL have the same version as `Net.Code.ADONet`, and SHALL run on .NET 10
and later. The `Net.Code.ADONet` package SHALL NOT gain a dependency because of it.

#### Scenario: Newer runtime
- **WHEN** the tool runs on a machine that has only the .NET 11 runtime
- **THEN** `netsql --help` succeeds, says that only `query` runs SQL, and lists the six subcommands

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

### Requirement: Schema
`netsql schema` SHALL write a JSON document with a format version and, for each table and view, its schema, name, kind,
columns (name, database type, nullability, and whether the database generates the value), primary key and foreign keys.
`--table <pattern>` (repeatable, `*` as wildcard, matched against `name` and `schema.name`) SHALL limit it to matching
tables and views; `--output <file>` SHALL write it to a file. The document SHALL be the same for the same schema: ordered
by schema and name, columns in table order, with no server name, database name or time.

#### Scenario: Unchanged schema
- **WHEN** `netsql schema` runs twice on an unchanged database
- **THEN** both documents are identical

#### Scenario: Filter
- **WHEN** `netsql schema --table "Order*"` runs on a database with `Orders`, `OrderLines` and `Person`
- **THEN** the document contains `Orders` and `OrderLines` only

### Requirement: Describe a query
`netsql describe` SHALL take the SQL from an argument, from `--file <path>`, or from standard input, and report each
parameter (name, database type) and each column of the first result set (name, database type, C# type, nullability).
Nullability SHALL be `true`, `false` or unknown; it SHALL be `false` only when the database guarantees that the column of
this query cannot be `NULL`. Output SHALL be readable text, or JSON with `--json`.

#### Scenario: Query
- **WHEN** the SQL is `SELECT Id, Name FROM Person WHERE Age >= @age`, with `Id` not nullable and `Name` nullable
- **THEN** it reports parameter `age` with an integer type, column `Id` as not nullable and column `Name` as nullable

#### Scenario: Outer join
- **WHEN** the SQL is `SELECT p.Id, a.City FROM Person p LEFT JOIN Address a ON a.PersonId = p.Id` and `City` is `NOT NULL` in
  the table
- **THEN** `City` is not reported as `false`

#### Scenario: No result set
- **WHEN** the SQL is `DELETE FROM Person WHERE Id = @id`
- **THEN** it reports the parameter and no result columns, and exits with 0

#### Scenario: Parameter used twice
- **WHEN** the SQL is `SELECT Id FROM Person WHERE FirstName = @name OR LastName = @name` and both columns have the same
  type
- **THEN** it reports `name` once, with that type, on a provider that tells the type

#### Scenario: Type that cannot be deduced
- **WHEN** the database cannot deduce the type of `@x`
- **THEN** it exits with 2 and says to supply it with `--parameter x=<database type>`, after which describing succeeds

#### Scenario: Invalid SQL
- **WHEN** the SQL names a column that does not exist
- **THEN** it exits with 2 and shows the database's message

### Requirement: Record for a query
`netsql record <name>` SHALL take SQL as `describe` does and write the C# source of a `public partial record` with
`[MapFromDataRecord]` that reads the query's result: one property per column, in PascalCase, nullable unless the column's
nullability is `false`. It SHALL set `ColumnNamingConvention` when one convention covers every column, and add `[Column]`
only to properties that the convention does not cover. `--namespace` SHALL add a file-scoped namespace. The source SHALL
compile without ADONET diagnostics.

#### Scenario: PostgreSQL names
- **WHEN** the query returns `id integer` (not nullable) and `unit_price numeric` (nullable)
- **THEN** the record is `public partial record Product(int Id, decimal? UnitPrice)` with
  `ColumnNamingConvention = NamingConvention.lowercase`

#### Scenario: Reads the result
- **WHEN** the generated record is compiled and used with `db.Sql(sql).AsEnumerable<Product>()`
- **THEN** it reads every column, including `NULL` values

#### Scenario: Unnamed or duplicate column
- **WHEN** a result column has no name, or two have the same name
- **THEN** it exits with 2, names the column's position, and says to add an alias

#### Scenario: Unsupported type
- **WHEN** a column has a type that a generated mapper cannot read, such as `geography` or `integer[]`
- **THEN** it exits with 2 and names the column and its type

### Requirement: Check a project
`netsql check [project]` SHALL load a C# project (default: the one in the working directory), describe every constant SQL
text passed to `IDb.Sql`, and report with file and line:
- SQL that the database rejects, with its message;
- a column that the `[MapFromDataRecord]` type of the call maps and the query does not return, also with `SELECT *`;
- a column whose nullability is `true` that the type reads into a non-nullable property.

A column type that the library's check of the result rejects for the property SHALL be a problem. When the database cannot
deduce the type of a parameter, the tool SHALL use the type of the C# value in the call chain, when that is known.
SQL Server reports nearly every expression as nullable; the tool SHALL call an expression nullable only when that is certain,
and `COUNT` and the ranking functions not null.
It SHALL compare with a mapped type only for the call chains that the ADONET003 to ADONET005 analyzer analyses. SQL it
cannot check (not constant, a temporary table that SQL Server reports as such, a parameter type that cannot be deduced)
SHALL be counted and listed as not checked, with the reason, and SHALL NOT be a problem. Output SHALL be text, or JSON
with `--json`.

#### Scenario: Renamed column
- **WHEN** the project contains `db.Sql("SELECT Id, Surname FROM Person")` and the table has no `Surname`
- **THEN** it reports the file, line and database message, and exits with 1

#### Scenario: Missing column behind a star
- **WHEN** `db.Sql("SELECT * FROM Person").AsEnumerable<Person>()` maps `Email` and the table has no `Email`
- **THEN** it reports that `Person` maps `Email`, which the query does not return

#### Scenario: Unknown nullability
- **WHEN** a column's nullability is unknown and the property is not nullable
- **THEN** no problem is reported

#### Scenario: Not constant
- **WHEN** the project contains `db.Sql(query)` with a variable `query`, and no problems
- **THEN** the summary counts one text as not checked, and it exits with 0

#### Scenario: Project does not load
- **WHEN** the project cannot be loaded, for example because it is not restored
- **THEN** it exits with 2 and says so; it does not report that the SQL is correct

### Requirement: Exit codes and output streams
The tool SHALL exit with 0 on success, 1 when `check` finds problems, and 2 when it could not do its work. Results SHALL
go to standard output, errors as one line to standard error, and nothing SHALL go to standard output when the exit code
is 2, except the rows that `query` wrote before the error.

#### Scenario: Usage error
- **WHEN** an unknown option is given
- **THEN** it exits with 2, with one line on standard error and an empty standard output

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
comments, and `PRAGMA` and `ATTACH` on SQLite. It SHALL open a SQLite file read-only, except for
`query`, which opens it as the connection string says, and SHALL NOT create one.

#### Scenario: DDL behind a comment
- **WHEN** `describe` gets `/* /* */ DROP TABLE person /* */ */ SELECT 1 FROM dual` on Oracle
- **THEN** it is not analysed, and the table still exists

### Requirement: DB2 driver
The tool SHALL load IBM's driver from the path in `NETSQL_DB2_DRIVER`, or else the newest one for the platform in the NuGet
packages folder. When there is none, it SHALL exit with 2 and say how to get it.

#### Scenario: No driver
- **WHEN** the provider is `db2` and the driver is not on the machine
- **THEN** the error names the NuGet package and `NETSQL_DB2_DRIVER`

### Requirement: Only query executes supplied SQL
No command except `query` SHALL execute the SQL it is given or finds in a project. The other commands SHALL only ask the database to analyse it,
and otherwise run their own fixed catalog queries.

#### Scenario: Statement that changes data
- **WHEN** `describe` is given `DELETE FROM Person` or `INSERT INTO Person (Name) VALUES ('x') RETURNING Id`
- **THEN** it reports the parameters and result columns, and the rows of `Person` are unchanged

#### Scenario: Several statements
- **WHEN** `describe` is given `SELECT 1; COMMIT; DROP TABLE Person`
- **THEN** `Person` still exists afterwards, whether describing succeeds or fails
