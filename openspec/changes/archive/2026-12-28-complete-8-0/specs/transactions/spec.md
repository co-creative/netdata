## ADDED Requirements

### Requirement: Deadlock on MySQL
When a command or a read in the transaction begun through the `Db` fails with MySQL error 1213, that transaction SHALL be
treated as ended by the database: later commands and `Commit` SHALL throw `InvalidOperationException` until the scope is
disposed.

#### Scenario: Caught deadlock
- **WHEN** a command fails as deadlock victim, and the caller catches the error, executes an insert and commits
- **THEN** both throw `InvalidOperationException`, and nothing of the unit of work is stored
