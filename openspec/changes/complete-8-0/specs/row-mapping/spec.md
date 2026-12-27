## ADDED Requirements

### Requirement: Properties a generated mapper reads
A generated mapper SHALL read a column for every instance property of the type that the generated code can set, including
inherited properties and the properties in the body of a record. It SHALL create a record with the constructor that takes the
most of its properties, by name and type, and set the other properties in an object initializer.

#### Scenario: Inherited property
- **WHEN** `Product : Entity` is mapped, and `Entity` declares `public int Id { get; set; }`
- **THEN** `Id` has the value of the column, and a result without that column throws `MappingException`

#### Scenario: Record with a property in its body
- **WHEN** `record Product(int Id) { public string Name { get; init; } }` is mapped
- **THEN** both properties have the values of their columns

### Requirement: Reading a number into an enum or a bool
A generated mapper SHALL read an integer column of any width into an enum, and SHALL throw `OverflowException` for a value
outside the range of the enum's underlying type. A decimal or floating point column for an enum SHALL fail the check before
the first row, except on Oracle, where a value that is not whole SHALL throw. It SHALL read any number into a `bool`: zero is
false, any other value is true.

#### Scenario: Value too large for the enum
- **WHEN** a `bigint` column with the value 5000000000 is read into a `DayOfWeek` property
- **THEN** an `OverflowException` is thrown

#### Scenario: CASE expression into a bool
- **WHEN** on SQL Server `SELECT CASE WHEN 1 = 1 THEN 1 ELSE 0 END AS V` is read into a `bool` property
- **THEN** the property is true
