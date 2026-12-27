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
SHALL take the value of a single key, and a tuple for a composite key. Its values SHALL be in this order: the keys among a
record's constructor parameters, in constructor order, then other keys, those of a base class first, as declared. Another
number or type of values SHALL throw `InvalidOperationException` before anything is executed. The analyzer SHALL report a key
that does not match as `ADONET008`, also when the names in a tuple are those of the keys in another order. It SHALL be silent for a hand-written `IMapToTable<T>`.

#### Scenario: Inherited key
- **WHEN** a record with constructor parameters `TenantId` and `Id` inherits the key property `TenantId`
- **THEN** `SelectOne` takes `(TenantId, Id)`

#### Scenario: Composite key
- **WHEN** `SelectOne<OrderLine>((10, 2))` runs for keys `OrderId` and `LineNumber`
- **THEN** it returns the row with `OrderId` 10 and `LineNumber` 2

### Requirement: Column aliases
The select statements SHALL give a column an alias when the database's naming convention gives it another name, ignoring
case, than the generated mapper reads.

#### Scenario: PostgreSQL
- **WHEN** `SelectAll<Order>()` runs on PostgreSQL for a property `UnitPrice`
- **THEN** the statement selects `unit_price AS UnitPrice`, and `UnitPrice` is filled

### Requirement: Values the database generates
A property marked `[DatabaseGenerated]` with `Identity` or `Computed` SHALL be read, and SHALL NOT be inserted or updated.

#### Scenario: Computed column
- **WHEN** a type with a `Computed` property is inserted and read back
- **THEN** the insert does not name the column, and the read gives its value

### Requirement: A value of every supported type survives a round trip
A value written by a CRUD helper SHALL be read back unchanged for every property type a generated mapper supports, on each
provider, except where the provider itself cannot send or store it; the documentation names those cases.

#### Scenario: Time on MySQL
- **WHEN** `TimeOnly` 13:14:15 is inserted into a `TIME` column with `MySql.Data`
- **THEN** it is read back with its seconds, whatever the culture of the thread
