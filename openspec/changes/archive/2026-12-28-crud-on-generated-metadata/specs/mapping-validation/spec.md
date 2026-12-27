## REMOVED Requirements

### Requirement: Reflection mapping reports the same errors
**Reason**: there is no reflection mapping any more; the CRUD helpers read with the generated mapper.
**Migration**: none; the generated mapper throws the same `MappingException`.

## ADDED Requirements

### Requirement: CRUD helpers report the same errors
`SelectOne`, `SelectAll` and their async forms SHALL check the result as the generic read methods do, and SHALL throw
`MappingException` in the same cases.

#### Scenario: CRUD helper with an incompatible column
- **WHEN** `SelectAll<Person>()` runs on SQL Server against a table whose column `Salary` is `nvarchar` and `Person.Salary` is `decimal`
- **THEN** it throws `MappingException` that names `Person` and the column `Salary`
