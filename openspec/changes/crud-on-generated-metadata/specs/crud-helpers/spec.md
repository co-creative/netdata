## ADDED Requirements

### Requirement: Generated table metadata
The source generator SHALL implement `IMapToTable<T>` for each `partial` `[MapFromDataRecord]` type, with its table name,
key and columns. The CRUD helpers and `BulkCopy` SHALL require `T : IMapToTable<T>`, and SHALL use no reflection on `T`.

#### Scenario: Type without the attribute
- **WHEN** `Insert` is called with a type that is not marked `[MapFromDataRecord]`
- **THEN** the call does not compile

#### Scenario: Native AOT
- **WHEN** an application that calls the CRUD helpers is published with `PublishAot`
- **THEN** the library gives no trimming or AOT warning for them, and they work

### Requirement: Keys
The key SHALL be the properties marked `[Key]`, or else `Id`, or else `{TypeName}Id`. `SelectOne` and `SelectOneAsync`
SHALL take the value of a single key, and a tuple for a composite key, in the order in which the type declares its key
properties. Another number of values SHALL throw `InvalidOperationException` before anything is executed.

#### Scenario: Composite key
- **WHEN** `SelectOne<OrderLine>((10, 2))` runs for keys `OrderId` and `LineNumber`
- **THEN** it returns the row with `OrderId` 10 and `LineNumber` 2

### Requirement: Column aliases
The select statements SHALL give a column an alias when the database's naming convention gives it another name, ignoring
case, than the generated mapper reads.

#### Scenario: PostgreSQL
- **WHEN** `SelectAll<Order>()` runs on PostgreSQL for a property `UnitPrice`
- **THEN** the statement selects `unit_price AS UnitPrice`, and `UnitPrice` is filled
