## ADDED Requirements

### Requirement: Transactions in a recording
Beginning a transaction through the `Db`, and committing or rolling it back through its scope, SHALL each be an entry of
kind begin-transaction, commit or rollback, with the outcome completed or the exception type. Disposing a scope that was
neither committed nor rolled back SHALL be recorded as a rollback. In the text, such an entry SHALL be a header line only,
with the isolation level when one was asked for: `#1 begin-transaction (Serializable): completed`. A transaction started on
`db.Connection` SHALL NOT be recorded.

#### Scenario: Rolled back
- **WHEN** a recorded unit of work begins a transaction, deletes a row and rolls back
- **THEN** the text shows `#1 begin-transaction: completed`, the delete as `#2`, and `#3 rollback: completed`
