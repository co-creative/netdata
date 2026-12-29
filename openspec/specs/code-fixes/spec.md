# code-fixes Specification

## Purpose
Corrects, in the editor or for a whole solution, the errors and warnings that have one obvious correction, so that code from
7.x moves to generated mappers without editing each type by hand.

## Requirements

### Requirement: Fix for a type without a generated mapper
For CS0311 and CS0315 on the constraint `IMapFromDataRecord<T>` or `IMapToTable<T>`, the package SHALL offer a fix that adds
`[MapFromDataRecord]` when it is missing, with its `using`, and `partial` to the type and every type that contains it. It
SHALL offer none when the type is not in the source of the solution, or a mapper cannot create it.

#### Scenario: Plain record
- **WHEN** `record Person(int Id)` is read with `AsEnumerable<Person>()`, and the fix is applied
- **THEN** the project compiles, and `Person` is declared once as a `partial` record with `[MapFromDataRecord]`

#### Scenario: Whole solution
- **WHEN** a type is used in ten calls in three files, and `dotnet format analyzers --diagnostics CS0311` runs
- **THEN** its declaration has one attribute and one `partial`

#### Scenario: Type from a package
- **WHEN** the type argument is declared in a referenced assembly
- **THEN** no fix is offered

### Requirement: Fix for ADONET002
The package SHALL offer a fix that declares the type and every type that contains it `partial`. ADONET002 SHALL keep its ID,
message, severity and location.

#### Scenario: Nested type
- **WHEN** a mapped type is in a class that is not `partial`, and the fix is applied
- **THEN** both are `partial`, and ADONET002 is not reported

### Requirement: Fix for ADONET003
The package SHALL offer to add `WithParameter` for the missing name when a local, parameter, field or property with that name,
ignoring case, can be used at the call. Otherwise it SHALL offer nothing.

#### Scenario: Value in scope
- **WHEN** the SQL uses `@age`, which is not supplied, and the method has a parameter `age`
- **THEN** the fix adds `.WithParameter("age", age)` after the SQL and the other parameters

#### Scenario: No value in scope
- **WHEN** nothing named `age` is in scope
- **THEN** no fix is offered

### Requirement: Fix for ADONET004
The package SHALL offer to remove the unused parameter: the `WithParameter` call, or its member in the anonymous object. It SHALL
NOT offer to fix all occurrences at once.

#### Scenario: Last member of an anonymous object
- **WHEN** the only member of `WithParameters(new { id })` is not used, and the fix is applied
- **THEN** the `WithParameters` call is removed
