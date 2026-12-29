## RENAMED Requirements

- FROM: `### Requirement: Supplied SQL is never executed`
- TO: `### Requirement: Only query executes supplied SQL`

## MODIFIED Requirements

### Requirement: Tool package
The package `Net.Code.ADONet.Tool` SHALL install a .NET tool with the command `netsql` and the subcommands `schema`,
`describe`, `record`, `check`, `query` and `mcp`. It SHALL have the same version as `Net.Code.ADONet`, and SHALL run on .NET 10
and later. The `Net.Code.ADONet` package SHALL NOT gain a dependency because of it.

#### Scenario: Newer runtime
- **WHEN** the tool runs on a machine that has only the .NET 11 runtime
- **THEN** `netsql --help` succeeds, says that only `query` runs SQL, and lists the six subcommands

### Requirement: Only query executes supplied SQL
No command except `query` SHALL execute the SQL it is given or finds in a project. The other commands SHALL only ask the database to analyse it,
and otherwise run their own fixed catalog queries.

#### Scenario: Statement that changes data
- **WHEN** `describe` is given `DELETE FROM Person` or `INSERT INTO Person (Name) VALUES ('x') RETURNING Id`
- **THEN** it reports the parameters and result columns, and the rows of `Person` are unchanged

#### Scenario: Several statements
- **WHEN** `describe` is given `SELECT 1; COMMIT; DROP TABLE Person`
- **THEN** `Person` still exists afterwards, whether describing succeeds or fails

### Requirement: SQL that analysis would execute
The tool SHALL refuse, as not analysed, SQL that the database would execute while analysing it: DDL on Oracle, also behind
comments, and `PRAGMA` and `ATTACH` on SQLite. It SHALL open a SQLite file read-only, except for
`query`, which opens it as the connection string says, and SHALL NOT create one.

#### Scenario: DDL behind a comment
- **WHEN** `describe` gets `/* /* */ DROP TABLE person /* */ */ SELECT 1 FROM dual` on Oracle
- **THEN** it is not analysed, and the table still exists

### Requirement: Exit codes and output streams
The tool SHALL exit with 0 on success, 1 when `check` finds problems, and 2 when it could not do its work. Results SHALL
go to standard output, errors as one line to standard error, and nothing SHALL go to standard output when the exit code
is 2, except the rows that `query --csv` wrote before the error.

#### Scenario: Usage error
- **WHEN** an unknown option is given
- **THEN** it exits with 2, with one line on standard error and an empty standard output
