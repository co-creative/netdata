## Why

`netsql` works with SQL Server and PostgreSQL only, while the library supports six databases. The backlog had the others
for after 8.0. The first two have proven the design, and all databases now run locally and in CI
(`tools/databases.ps1`), so the others can be in 8.0.0.

## What Changes

- `--provider` also accepts `sqlite`, `mysql`, `oracle` and `db2`, for every command and the MCP server.
- `netsql check` compares column types by the rules the library has for the database: not at all for SQLite, and without
  the check on narrower numbers for Oracle.
- `netsql` contains the drivers of SQLite, MySQL (MySqlConnector) and Oracle. DB2's driver is 175 MB for each platform and
  has a license of its own; `netsql` loads it from the NuGet packages folder of the machine, or from `NETSQL_DB2_DRIVER`.

## Capabilities

### Modified Capabilities

- `database-tool`: the supported providers, what is unknown on which database, and where DB2's driver comes from.

## Non-goals

- Parameter types on SQLite, Oracle and DB2: these databases do not tell. The type is `unknown`, and `check` does not
  look at it.
- MariaDB. It may work through the MySQL provider, but is not tested.
