## MODIFIED Requirements

### Requirement: No execution and no data
No tool SHALL execute the SQL an agent supplies or return rows from tables; the server SHALL NOT offer `netsql query`. `db_describe` and `db_record` SHALL follow
"Only query executes supplied SQL" of `database-tool`.

#### Scenario: Destructive SQL
- **WHEN** an agent calls `db_describe` with `DROP TABLE Person`
- **THEN** the table still exists
