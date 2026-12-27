# Backlog

Ideas that were discussed and deliberately deferred. Each one becomes an OpenSpec change in `openspec/changes/` when
it is picked up. Remove an entry when its change is created.

## Deferred from the 8.0 planning (2026-12-19)

8.0.0 ships `streamline-api-v8`, `strict-mapping-errors`, `sql-literal-analyzer`, `agent-docs` and
`command-recording` in one release. These came up in the same discussion and wait until after 8.0.

- **SQL checked offline against a schema snapshot.** The analyzer checks constant SQL against the checked-in file that
  `netsql schema` writes (change `database-tool`): tables, columns, types, nullability. This means resolving SQL
  ourselves, so wait until `netsql check`, which asks the database, turns out not to be enough. `netsql check` could also
  report query plans (full scans).
- **`netsql query` and `netsql console`.** Run SQL from the command line, for people only, never over MCP. Rebuild them
  from `jhgbrt/SqlConsole` after `database-tool`: the `GO` splitter and its tests, the console, and table and CSV output.
  Do not copy its retry, which runs the whole input again after an error and can repeat an `INSERT`. Connection strings
  come from the environment, as in `database-tool`. Then deprecate `Net.Code.SqlConsole` on nuget.org and archive its
  repository.
- **CRUD helpers on generated metadata.** Generate table, key and column metadata for `[MapFromDataRecord]` types
  (building on `IMapFromDataRecord<T>.Columns` from `strict-mapping-errors`) so that `Insert`, `Update`, `Delete`,
  `SelectOne`, `SelectAll` and `Count` stop using reflection and become AOT-safe.
- **Ordinal caching per reader.** The generated mapper looks up ordinals by name on every row. Add a `static virtual`
  member to `IMapFromDataRecord<T>` (non-breaking, with a default) that maps with ordinals resolved once per result
  set.
- **ActivitySource / OpenTelemetry.** Trace commands through an `ActivitySource` with the OpenTelemetry database
  semantic conventions, for production use (`command-recording` covers tests).
- **Code fixes for the ADONET diagnostics.** For example add `[MapFromDataRecord]` and `partial`, add a missing
  `WithParameter`, remove an unused one.
- **Opt-in failure on extra columns** in the `strict-mapping-errors` check, for code that wants to forbid
  `SELECT *`.
- **Agent rule files for other tools** (Copilot instructions, Cursor rules) generated from `docs/FOR_AGENTS.md`, if
  `llms.txt` turns out not to be enough.

## Before and after 8.0.0

- **Before `kit release 8.0.0`:** delete `Net.Code.ADONet/CompatibilitySuppressions.xml` and set
  `KitPackageValidationBaseline` to 8.0.0-preview.2 in the same commit. Against preview 2 the suppression is
  unnecessary, which fails the pack in `release.yml`, after the tag is pushed.
- **After 8.0.0 is published:** the next `kit release` sets the baseline to 8.0.0 (task 7.4 of `streamline-api-v8`).

## Open questions

- Should 8.0.0 go through a public preview on nuget.org, or only local and CI builds before release?
  (`streamline-api-v8` design)

## Found while implementing 8.0 (2026-12-19)

- **Generator limits that 8.0 makes visible.** `[MapFromDataRecord]` types must be `public`; inherited properties are
  not mapped; a get-only or computed property makes the generated code fail with CS0200; a non-positional record with
  init-only properties gets no mapper. Under 7.x such types were read through reflection.
- **Microsoft.Data.Sqlite in the integration tests.** The `MSSqLite` test class uses `SqLiteDb`, so only
  System.Data.SQLite is covered.
- **`[Column]` with other attributes.** The generator honours `[Column]` only when it is the property's only
  attribute.
