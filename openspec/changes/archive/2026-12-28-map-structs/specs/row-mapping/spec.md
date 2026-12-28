## ADDED Requirements

### Requirement: Structs get a mapper
The generator SHALL treat a `struct` as a class and a `record struct` as a record, `readonly` or not: the same mapper,
interfaces, diagnostics and analysis. A `ref struct` SHALL be error ADONET006. `SelectOne` and `SelectOneAsync` SHALL
return the default value of a struct when there is no row.

#### Scenario: Read into a record struct
- **WHEN** `[MapFromDataRecord] public readonly partial record struct Point(int Id, double X);` is read with
  `AsEnumerable<Point>()`
- **THEN** the project compiles, and each row is a `Point` with the values of the row

#### Scenario: No row
- **WHEN** `SelectOne<Point>(9)` finds no row
- **THEN** it returns `default(Point)`

#### Scenario: Struct that is not partial
- **WHEN** a struct marked `[MapFromDataRecord]` is not `partial`
- **THEN** the generator reports ADONET002, as for a class
