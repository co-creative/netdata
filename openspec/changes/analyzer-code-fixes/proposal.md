## Why

Since 8.0 the generic read methods and the CRUD helpers need a `partial` type marked `[MapFromDataRecord]`. A project that
comes from 7.x gets a CS0311 at each call, and every type must be edited by hand. The other diagnostics with one
obvious correction are also typed by hand.

## What Changes

The package offers code fixes, in the editor and with `dotnet format`:

| Diagnostic | Fix |
|---|---|
| CS0311, CS0315 on `IMapFromDataRecord<T>` or `IMapToTable<T>` | Add `[MapFromDataRecord]` to the type, and `partial` to it and the types that contain it |
| ADONET002 | Add `partial` to the type and the types that contain it |
| ADONET003 | Add `.WithParameter("age", age)`, only when a local, parameter, field or property with that name is in scope |
| ADONET004 | Remove the `WithParameter` call, or the member of the anonymous object |

A migration from 7.x then starts with:

```
dotnet format analyzers --diagnostics CS0311 CS0315 --severity error
```

ADONET002 is reported by an analyzer instead of the source generator, with the same ID, text, severity and location: a
diagnostic of a generator cannot have a code fix (see `design.md`).

## Capabilities

### New Capabilities

- `code-fixes`: which diagnostics have a fix, and what it changes.

## Impact

- **Public API:** none; not breaking, so 8.1.
- **Package:** a second assembly in `analyzers/dotnet/cs`, `Net.Code.ADONet.CodeFixes.dll`. Nothing is added to `lib` or
  to the dependencies of the package. The build needs `Microsoft.CodeAnalysis.CSharp.Workspaces`, private to the project.
- **Providers, trimming, AOT:** no effect.
- **Docs:** `ANALYZERS.md`, `MIGRATING_TO_8.md`, `FOR_AGENTS.md` with the skill made from it, release notes.

## Non-goals

- ADONET001 and ADONET006 (a choice about the design of the type), ADONET005 and ADONET007 (editing SQL text) and ADONET008
  (which value belongs to which key is not known).
- ADONET003 without a value in scope: a placeholder would hide the warning and leave the mistake.
- Types that are not in the source of the solution.
