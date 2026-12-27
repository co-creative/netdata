## ADDED Requirements

### Requirement: Types that get a mapper
The generator SHALL generate a mapper for `public` and `internal` classes and records, with the accessibility of the type.
Of a class it SHALL map the properties the generated code can set, and skip static, computed, get-only and private-set
properties. `[Column]` SHALL name the column also next to other attributes. When mapped types in one namespace share a
name, each mapper class SHALL be named after its containing types too.

A type that a mapper cannot create SHALL be reported as error ADONET006 on that type, with the reason, and SHALL NOT
affect other types: a record without exactly one constructor that takes its init-only properties, a class without an
accessible parameterless constructor, and an abstract, generic, private or file-local type.

#### Scenario: One unsupported record
- **WHEN** a project has a record with init-only properties and no matching constructor, and a positional record
- **THEN** ADONET006 is reported on the first, and the second gets its mapper

#### Scenario: Computed property
- **WHEN** a class has a property `Label => Id + Name`
- **THEN** the project compiles, and no column `Label` is needed

#### Scenario: Same name in two containers
- **WHEN** `Orders.Line` and `Invoices.Line` are both mapped
- **THEN** both can be read, and the mapper classes are `Orders_LineMapper` and `Invoices_LineMapper`

### Requirement: Reading numbers
A generated mapper SHALL read a numeric column into a property of any numeric type that every value of the column's type
fits, and a SQL Server `bit` into any numeric property, on every provider, without boxing.

#### Scenario: int into decimal
- **WHEN** on SQL Server `SELECT SUM(Quantity) AS Total` over an `int` column is read into a `decimal` property
- **THEN** the property has the sum

### Requirement: Number of result sets
`AsMultiResultSet` and `AsMultiResultSetAsync` SHALL throw `InvalidOperationException` when the command returns fewer
result sets than are read, naming both numbers. Additional result sets SHALL be ignored.

#### Scenario: Missing SELECT
- **WHEN** SQL with one `SELECT` is read with `AsMultiResultSet<Order, OrderLine>()`
- **THEN** it throws, and does not return an empty second collection
