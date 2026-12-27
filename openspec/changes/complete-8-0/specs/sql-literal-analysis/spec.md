## ADDED Requirements

### Requirement: ADONET005 for multiple result sets
For `AsMultiResultSet` and `AsMultiResultSetAsync`, when the SQL consists only of `SELECT` statements separated by `;`, each
returning a result set, the analyzer SHALL compare each `SELECT` list with the type for that result set, under the rules for
a single result set. Otherwise it SHALL report nothing.

#### Scenario: Column missing in the second result set
- **WHEN** `SELECT Id FROM A; SELECT Id FROM Product` is read with `AsMultiResultSet<A, Product>()`, and `Product` maps `Price`
- **THEN** ADONET005 is reported, naming `Price` and `Product`

#### Scenario: Another statement in between
- **WHEN** the SQL has an `UPDATE` before the `SELECT` statements
- **THEN** no ADONET005 is reported
