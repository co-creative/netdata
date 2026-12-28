## Context

`IDatabase` has two questions: the tables, and the description of a SQL text that must not be executed. The second one
decides whether a database can be supported. Trials on 2026-12-28 (SQLite 3.49, MySQL 8.4, Oracle 23ai Free, DB2 12.1)
gave a way for each.

## Decisions

**D1 How each database describes SQL without executing it.**
- SQLite: `sqlite3_prepare_v2`, never `sqlite3_step`, on a connection that is opened read-only. Some pragmas run while they
  are prepared, so an authorizer refuses `PRAGMA` and `ATTACH`.
- MySQL: a prepared statement (`COM_STMT_PREPARE`). The server returns the parameters and columns. MySqlConnector keeps them
  in internal types, so the tool reads them with reflection; the tool ships the driver, so its version is fixed, and the
  integration tests fail when it changes. The alternative, `CommandBehavior.SchemaOnly`, sends the statement for execution.
- Oracle: `DBMS_SQL.PARSE` and `DESCRIBE_COLUMNS3`. `PARSE` executes DDL. The tool therefore only sends SQL whose first word
  is on a list (`SELECT`, `WITH`, `INSERT`, `UPDATE`, `DELETE`, `MERGE`, `BEGIN`, `DECLARE`). It finds that word itself: the
  lexer of the analyzer nests block comments and Oracle does not, so a comment could hide a `DROP` from it.
- DB2: `CommandBehavior.SchemaOnly`, which prepares and describes, in a transaction that is rolled back.

**D2 Nullability.** "Not null" only when it is certain. SQLite gives the origin of a column through a `UNION`, a view and a
subquery, which can add `NULL`: only a plain column of a single `SELECT` without outer join is not null. Oracle calls a
column of `GROUP BY ROLLUP` not null. "Null" for an expression only when the select list makes it certain, with the
code that SQL Server already needs.

**D3 DB2's driver** is not in the package: size, a native part for each platform, and IBM's license. Whoever has a project
that uses DB2 has the driver in the NuGet packages folder.

## Risks

- MySqlConnector can change its internals: only with a new version of the package, and then the tests fail.
- The package of the tool becomes larger, with SQLite's native library for every platform.
