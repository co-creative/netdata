## Context

Tested on 2026-12-29 with a throwaway fixer, the 8.0.0 package and `dotnet format` of SDK 11.0.100, on a project that does not
compile:

| Diagnostic | Reported by | Fix applied |
|---|---|---|
| ADONET002 | source generator | no |
| ADONET004 | analyzer | yes |
| CS0311 | compiler | yes |

Editors were not tested.

## Decisions

**A separate assembly.** A fixer needs the Workspaces assemblies, which the command-line compiler does not load. Roslyn
therefore wants fixers apart from analyzers and generators. It references the same Roslyn version as the generator, 5.0.0.

**ADONET002 moves to an analyzer.** It uses `MapperInfo.NotPartial`, as the generator does now, under the same conditions: C# 11,
a library with the interface, and no ADONET001 or ADONET006 on the type. The generator still leaves the interface out.

**One edit per type, also for "fix all".** Many calls can use the same type, in other files or projects. The standard batch
fixer computes each fix alone, and drops or doubles edits that overlap. A fix-all provider of our own collects the
types first, and then edits each declaration once.

**Only when the fix solves the error.** For CS0311 and CS0315 the fix is offered when the constraint is one of our two interfaces, and the
type is declared in the solution and `MapperInfo.Unsupported` is null. A type that already has the attribute only gets `partial`.

**ADONET004 has no "fix all".** An unused parameter can also mean that the SQL lacks a condition; that needs a look at each one.
ADONET003 has none for the same reason.

## Risks

- `dotnet format` reads compiler errors only for fixers that support "fix all" in a solution: a test runs the real command.
- The generator adds no naming convention: on PostgreSQL, Oracle and DB2 a type may still need `ColumnNamingConvention`. The
  migration page says so next to the command.
