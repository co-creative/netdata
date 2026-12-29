## ADDED Requirements

### Requirement: Column positions are looked up once per result set
The generic read methods SHALL look up the position of each mapped column once per result set, after the column check and
before the first row, and SHALL map each row of a generated type with these positions. They SHALL NOT keep positions for
another result set or another execution. `Map(IDataRecord)` and `<Type>Mapper.To<Type>` SHALL keep looking them up for each
record.

#### Scenario: Many rows
- **WHEN** 100 rows are read with `AsEnumerable<Product>()` from a reader that counts calls to `GetOrdinal`
- **THEN** `GetOrdinal` is called once for each mapped column

#### Scenario: Same type, other column order
- **WHEN** `SELECT Id, Name FROM Product` and then `SELECT Name, Id FROM Product` are read into `Product`, as two queries or
  as two result sets of one command
- **THEN** both give the same products

#### Scenario: Type without the new member
- **WHEN** a type implements only `Map(IDataRecord)` and `Columns` of `IMapFromDataRecord<T>`
- **THEN** it compiles, and the generic read methods map each row with its `Map(IDataRecord)`

#### Scenario: Command without a result set
- **WHEN** an `UPDATE` is read with `AsEnumerable<Product>()`
- **THEN** the result is empty, and nothing is thrown
