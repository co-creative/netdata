## 1. Running, tests first (fake database and SQLite)

- [ ] 1.1 Checks on the text: first word, `COMMIT` and `ROLLBACK`, with strings, quoted names and comments of each database
- [ ] 1.2 The `GO` splitter, with the test cases of `Net.Code.SqlConsole`
- [ ] 1.3 Reading: the transaction or session for each database, always rolled back
- [ ] 1.4 `--write`: batches, affected rows, stop at the first error

## 2. Output

- [ ] 2.1 Table with `--max-rows`, escaped control characters and several results
- [ ] 2.2 CSV

## 3. Command

- [ ] 3.1 `query` in `NetsqlCommandLine`, with the new text about running SQL in the help; test that the MCP server does not have it
- [ ] 3.2 Integration tests (`NetsqlTest`) on all six databases: the attempts of `design.md` leave the table unchanged

## 4. Docs

- [ ] 4.1 `CLI.md` (with what the protection does not stop), `MCP.md`, `index.md`, `README.md`, package description, release notes
- [ ] 4.2 `FOR_AGENTS.md` and the skill; `.apm/instructions/netdata.instructions.md` and `apm compile`

## 5. Checks

- [ ] 5.1 `dotnet build`, `dotnet format`, all tests, `kit check`
