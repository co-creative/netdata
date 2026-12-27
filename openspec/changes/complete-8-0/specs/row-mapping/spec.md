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
