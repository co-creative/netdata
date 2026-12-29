# database-mcp-server Specification

## Purpose
Lets an AI agent that writes yadal code look up the real schema and query results' shape in the user's database, while
the user, not the agent, decides which database and project it can reach.

## Requirements

### Requirement: MCP server
`netsql mcp` SHALL run a Model Context Protocol server on standard input and output with the tools `db_schema`,
`db_describe` and `db_record`, which return the same results as the commands `schema`, `describe` and `record`. Standard
output SHALL carry only the protocol; log messages SHALL go to standard error.

#### Scenario: Tool list
- **WHEN** a client connects and lists the tools
- **THEN** it gets the three tools, each marked read-only and with a description of when to use it

#### Scenario: Same result
- **WHEN** `db_describe` and `netsql describe --json` get the same SQL
- **THEN** they return the same parameters and columns

### Requirement: The user chooses the database
The connection and the provider SHALL be fixed when the server starts, from its environment and arguments. No tool SHALL
accept or return a connection string, server name or environment variable name.

#### Scenario: Tool inputs
- **WHEN** the input schemas of all tools are inspected
- **THEN** none has a connection, provider or environment variable parameter

#### Scenario: Database unreachable
- **WHEN** the database cannot be reached
- **THEN** the server keeps running, and the tool returns an error without connection details

### Requirement: No execution and no data
No tool SHALL execute the SQL an agent supplies or return rows from tables; the server SHALL NOT offer `netsql query`. `db_describe` and `db_record` SHALL follow
"Only query executes supplied SQL" of `database-tool`.

#### Scenario: Destructive SQL
- **WHEN** an agent calls `db_describe` with `DROP TABLE Person`
- **THEN** the table still exists

### Requirement: Checking a project
The server SHALL offer the tool `db_check` only when it is started with `--project <path>`. The tool SHALL check that
project as `netsql check` does, and SHALL NOT accept a path. Its description SHALL say that it evaluates the project's
build files.

#### Scenario: Without a project
- **WHEN** the server is started without `--project`
- **THEN** the tool list does not contain `db_check`

#### Scenario: Edited code
- **WHEN** an agent changes SQL in the project and calls `db_check` again
- **THEN** the result reflects the changed file, without restarting the server

### Requirement: Bounded results
`db_schema` SHALL accept table patterns. When more than 50 tables and views match, it SHALL return only their names, with
a note to ask again with a narrower pattern.

#### Scenario: Large database
- **WHEN** `db_schema` is called without a pattern on a database with 400 tables
- **THEN** it returns the 400 names without columns, and the note

### Requirement: Errors the agent can act on
When a tool fails because of its input, it SHALL return the reason as a tool error (the database's message, or the
parameter whose type to supply), not as a protocol failure.

#### Scenario: Unknown column
- **WHEN** `db_describe` gets SQL that names a column that does not exist
- **THEN** the tool error contains the database's message, and the next call works
