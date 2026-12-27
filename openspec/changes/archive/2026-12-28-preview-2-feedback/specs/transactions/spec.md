## ADDED Requirements

### Requirement: A transaction that ended outside its scope
When the transaction begun through the `Db` has ended without its scope being committed, rolled back or disposed, and the
provider shows it (`DbTransaction.Connection` is null), executing a command, batch or bulk copy on the `Db`, and beginning
a transaction, SHALL throw `InvalidOperationException` until the scope is disposed. The command SHALL NOT be executed.

#### Scenario: Rolled back by SQL Server
- **WHEN** a statement in the transaction fails with `XACT_ABORT` on, the caller catches the error and executes an insert
- **THEN** the insert throws `InvalidOperationException` and no row of the unit of work is stored

#### Scenario: After disposing the scope
- **WHEN** that scope is disposed
- **THEN** commands run again, without a transaction, and a new transaction can be begun
