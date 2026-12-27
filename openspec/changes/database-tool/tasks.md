## 1. Prerequisites and project

- [ ] 1.1 Confirm that 8.0.0 is on nuget.org; do not start before that
- [ ] 1.2 Create `Net.Code.ADONet.Tool` (command `netsql`, `net10.0`, roll forward, no validation baseline) and
      `Net.Code.ADONet.Tool.Tests` (TUnit); add both to the solution and the packages to `Directory.Packages.props`
- [ ] 1.3 Command-line shell: exit codes, one-line errors, empty standard output on failure; unit tests first
- [ ] 1.4 Connection and provider from the environment, with secrets removed from messages; unit tests for a missing
      variable, an unknown provider and a password in an exception message

## 2. Schema

- [ ] 2.1 Schema model and JSON output with stable order, `--table` and `--output`; unit tests with a fake database
- [ ] 2.2 SQL Server catalog queries; integration tests (SQL Server): tables, views, generated columns, keys, two
      identical runs
- [ ] 2.3 PostgreSQL catalog queries; integration tests (PostgreSQL) for the same cases

## 3. Describe

- [ ] 3.1 `describe` from argument, file and standard input, as text and `--json`, with `--parameter`; unit tests
- [ ] 3.2 SQL Server, including parameters used twice; integration tests (SQL Server) for every describe scenario
- [ ] 3.3 PostgreSQL, including three-valued nullability; integration tests (PostgreSQL) for every describe scenario,
      plus views and `ROLLUP`
- [ ] 3.4 Integration tests (both) that nothing is executed: `DELETE`, `INSERT` with returned rows, `DROP TABLE`, and
      several statements with `COMMIT`

## 4. Record

- [ ] 4.1 Record source: C# types, naming convention, `[Column]`, namespace, and errors for unnamed, duplicate and
      unsupported columns; unit tests that compile the source with the generator and expect no diagnostics
- [ ] 4.2 Integration tests (both) that read a query with `NULL` values into the generated record

## 5. Check

- [ ] 5.1 Move chain recognition out of `SqlLiteralAnalyzer` without changing behaviour; the existing source generator
      tests stay unchanged and pass
- [ ] 5.2 Load a project and collect its constant SQL, locations and mapped types; unit tests with a sample project,
      including `const` SQL in another file, non-constant SQL and a project that does not load
- [ ] 5.3 Compare with the database and report problems and unchecked SQL as text and `--json`; unit tests with a fake
      database for every check scenario, and one integration test per provider

## 6. MCP server

- [ ] 6.1 `netsql mcp` with `db_schema`, `db_describe` and `db_record`; unit tests over a pipe: tool list, read-only
      marks, inputs without connection details, errors, large schema
- [ ] 6.2 `db_check` with `--project` only; unit tests with and without it, and after a file changes

## 7. Docs and packaging

- [ ] 7.1 `docs/CLI.md` and `docs/MCP.md` in `docs/site.json` (Reference): commands, exit codes, a CI example, client
      configuration, the read-only login advice and the known limits
- [ ] 7.2 `FOR_AGENTS.md`: when to use the tool; regenerate the skill and `AgentGuide.md`; README; `docs/RELEASE_NOTES.md`
      under `## Unreleased`; `.apm/instructions/netdata.instructions.md` and `apm compile`
- [ ] 7.3 Add the package and its tests to `kit.json`, run `kit sync` and `kit check`
- [ ] 7.4 Rehearse the pack in a separate clone, install the tool from it and run every command against a database
- [ ] 7.5 Ask the user to check that the nuget.org trusted publishing policy covers `Net.Code.ADONet.Tool`
- [ ] 7.6 `dotnet build`, `dotnet format --verify-no-changes`, and `dotnet test` on `Net.Code.ADONet.Tests.Unit`,
      `Net.Code.ADONet.SourceGenerators.Tests` and `Net.Code.ADONet.Tool.Tests`; Integration green in CI
