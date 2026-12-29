## 1. Running, tests first (fake database and SQLite)

- [ ] 1.1 The `GO` splitter, with the test cases of `Net.Code.SqlConsole`
- [ ] 1.2 Run the batches: rows, affected rows, stop at the first error

## 2. Output

- [ ] 2.1 Table with `--max-rows`, escaped control characters and several results
- [ ] 2.2 CSV

## 3. Command

- [ ] 3.1 `query` in `NetsqlCommandLine`, with the new text about running SQL in the help; test that the MCP server does not have it
- [ ] 3.2 Integration tests (`NetsqlTest`) on all six databases: a query, an insert and an error

## 4. Docs

- [ ] 4.1 `CLI.md` (with the advice to use a read-only user), `MCP.md`, `index.md`, `README.md`, package description, release notes
- [ ] 4.2 `FOR_AGENTS.md` and the skill; `.apm/instructions/netdata.instructions.md` and `apm compile`

## 5. Checks

- [ ] 5.1 `dotnet build`, `dotnet format`, all tests, `kit check`
