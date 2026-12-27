# crud-helpers Specification

## Purpose
The CRUD helpers and `BulkCopy`: the generated table metadata they use, their keys, and what they write and read.

## Requirements

### Requirement: Properties that are not mapped
The CRUD helpers and `BulkCopy` SHALL leave out properties marked `[NotMapped]`: no column is written or read, and a
constructor parameter for such a property gets the default value of its type.

#### Scenario: Computed later
- **WHEN** a type has `[NotMapped] public decimal Share { get; set; }`, and its table has no such column
- **THEN** insert, update and select succeed, and `Share` has its default value after a select

### Requirement: Explicit table and column names
The CRUD helpers and `BulkCopy` SHALL use a name in `[Table]` or `[Column]` as written. The naming convention SHALL apply
only to names derived from type and property names.

#### Scenario: PostgreSQL
- **WHEN** a type is marked `[Table("LegacyOrders")]` and a property `[Column("CustName")]`, on PostgreSQL
- **THEN** the SQL contains `LegacyOrders` and `CustName`, and a property `UnitPrice` without an attribute is `unit_price`

### Requirement: Update reports the rows updated
`Update` and `UpdateAsync` SHALL return the total number of rows affected, as the provider counts them, or -1 when the
provider does not report a count for a statement. For a type with only key properties they SHALL throw
`InvalidOperationException` without executing anything.

#### Scenario: Row that does not exist
- **WHEN** three items are updated and the key of one is not in the table
- **THEN** the result is 2

### Requirement: Values survive a round trip
The CRUD helpers and `AsScalar` SHALL convert text to `Guid`, `DateOnly`, `TimeOnly`, `TimeSpan` and `DateTimeOffset`, and
16 bytes to `Guid`. Every conversion SHALL use the invariant culture.

#### Scenario: Decimal stored as text
- **WHEN** the current culture is `nl-BE` and SQLite stores a decimal as the text `12.50`
- **THEN** it is read as 12.50

### Requirement: Null binary values
A null in a property of type `byte[]` SHALL be sent as a parameter of type `DbType.Binary`, by the CRUD helpers and
`WithParameters`.

#### Scenario: varbinary on SQL Server
- **WHEN** an item with a null `byte[]` is inserted into a table with a `varbinary` column
- **THEN** the row is stored with `NULL`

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
