## ADDED Requirements

### Requirement: Properties that are not mapped
The CRUD helpers and `BulkCopy` SHALL leave out properties marked `[NotMapped]`: no column is written or read, and a
constructor parameter for such a property gets the default value of its type.

#### Scenario: Computed later
- **WHEN** a type has `[NotMapped] public decimal Share { get; set; }`, and its table has no such column
- **THEN** insert, update and select succeed, and `Share` has its default value after a select
