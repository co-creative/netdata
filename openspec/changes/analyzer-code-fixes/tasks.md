## 1. Preparation

- [ ] 1.1 ADONET002 from an analyzer; the existing tests keep their expectations
- [ ] 1.2 Project `Net.Code.ADONet.CodeFixes`, packed in `analyzers/dotnet/cs`; test on the contents of the package

## 2. Fixes, tests first (source generator tests)

- [ ] 2.1 `partial` and `[MapFromDataRecord]`: ADONET002, CS0311, CS0315, with fix all
- [ ] 2.2 ADONET003 and ADONET004

## 3. Docs

- [ ] 3.1 `ANALYZERS.md`, `MIGRATING_TO_8.md`, `FOR_AGENTS.md` and the skill, release notes

## 4. Checks

- [ ] 4.1 Run `dotnet format` with the packed package on a small 7.x style project
- [ ] 4.2 `dotnet build`, `dotnet format`, the unit, source generator and tool tests, and a pack against 8.0.0
