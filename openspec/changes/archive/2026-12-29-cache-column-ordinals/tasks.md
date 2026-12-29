## 1. Library

- [x] 1.1 Unit tests first: `GetOrdinal` calls for sync, async, recorded and multiple result set reads; another column
  order; a hand-written type; a command without a result set
- [x] 1.2 `Map(IDataRecord, ReadOnlySpan<int>)` with its default, and the lookup in every generic read method of
  `CommandBuilder`

## 2. Source generator

- [x] 2.1 Generate the new `Map`, with one body for both; update the snapshots; runtime tests for class, record, struct,
  nested and inherited types

## 3. Evidence and docs

- [x] 3.1 Add the benchmark to `samples/benchmark`, and run it on the finished code against 8.0.0
- [x] 3.2 `docs/SOURCE_GENERATOR.md`, and `docs/FOR_AGENTS.md` if it mentions the lookup; `## Unreleased` in the release notes

## 4. Checks

- [x] 4.1 Integration tests on all six databases
- [x] 4.2 `dotnet build`, `dotnet format`, the unit, source generator and tool tests, and a pack against 8.0.0
