## Decisions

- **The deadlock is recognized by the error**: a `MySqlException` with `Data["Server Error Code"]` 1213, which MySql.Data and
  MySqlConnector both set. This needs no package reference and no extra round trip. The check runs in the exception filters
  around each execution and each `Read`, so it costs nothing while nothing fails. Lock wait timeouts (1205) only undo the
  statement by default, and are left alone.
- **`Commit` throws too.** MySQL accepts a commit after the rollback, of nothing.
- **A record uses the constructor that takes most of its properties**, and an object initializer for the rest. So positional,
  non-positional and derived records follow one rule, and nothing is left at its default value unnoticed.
- **ADONET005 stays silent unless every statement is a `SELECT`** separated by `;`: other statements, `SELECT INTO` and
  `SELECT @x = ...` may return no result set, which would shift the ones after it.
