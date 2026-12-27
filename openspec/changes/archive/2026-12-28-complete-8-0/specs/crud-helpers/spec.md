## ADDED Requirements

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
