# row-mapping Specification

## Purpose
Maps the rows of a result to the caller's own types through generated mappers or hand-written functions, without
reflection or `dynamic`, so that reading is safe for trimming and AOT.

## Requirements

### Requirement: Generated types implement IMapFromDataRecord
For every `partial` class, record or struct marked `[MapFromDataRecord]`, the source generator SHALL make the type implement
`IMapFromDataRecord<T>`, whose static `Map(IDataRecord)` returns the mapped instance with the same behaviour as the
generated `<Type>Mapper.To<Type>` method. The implementation SHALL be explicit, so that it adds no member to the
type's own public surface and cannot clash with a member the type already declares. The `<Type>Mapper` class SHALL
still be generated.

#### Scenario: Partial record gets the interface
- **WHEN** a project declares `[MapFromDataRecord] public partial record Product(int Id, string Name);`
- **THEN** `Product` implements `IMapFromDataRecord<Product>`, and a generic method constrained to
  `IMapFromDataRecord<T>` that calls `T.Map(record)` returns a value equal to `ProductMapper.ToProduct(record)`

#### Scenario: Type that already declares a Map member
- **WHEN** a `[MapFromDataRecord]` partial type declares its own `public static Product Map(IDataRecord r)`
- **THEN** the project compiles, and reading the type through `IMapFromDataRecord<Product>` uses the generated
  mapping

#### Scenario: Type that is not partial
- **WHEN** a type marked `[MapFromDataRecord]` is not declared `partial` (or a containing type is not)
- **THEN** the generator generates `<Type>Mapper` and reports a warning that names the type and says it must be
  `partial` to be read with `AsEnumerable<T>()`

### Requirement: Generic reading requires a generated mapper
`AsEnumerable<T>()`, `AsEnumerableAsync<T>()`, `Single<T>()`, `SingleAsync<T>()` and `AsMultiResultSet<T1, …>()` (two to five type arguments) and `AsMultiResultSetAsync<T1, …>()` SHALL constrain each type argument to `IMapFromDataRecord<T>` and map each row with `T.Map`, without reflection. They SHALL NOT carry `[RequiresUnreferencedCode]` or `[RequiresDynamicCode]`.

#### Scenario: Reading a generated type
- **WHEN** `db.Sql("SELECT Id, Name FROM Product").AsEnumerable<Product>()` is enumerated for a generated `Product`
- **THEN** each row is returned as a `Product` mapped through `IMapFromDataRecord<Product>.Map`

#### Scenario: Reading a type without a generated mapper
- **WHEN** code calls `AsEnumerable<T>()` with a `T` that does not implement `IMapFromDataRecord<T>`
- **THEN** the code does not compile

#### Scenario: Trimmed and AOT-published application
- **WHEN** an application that reads generated types with `AsEnumerableAsync<T>()` is published with Native AOT
- **THEN** the publish reports no trimming or AOT warnings for those calls

### Requirement: Hand-written mapping functions
`AsEnumerable(Func<IDataRecord, T>)` and `AsEnumerableAsync(Func<IDataRecord, T>, CancellationToken)` SHALL map each
row with the given function, for any `T`. `AsMultiResultSet` and `AsMultiResultSetAsync` SHALL have overloads that
take one `Func<IDataRecord, Tn>` per result set, for two to five result sets.

#### Scenario: Type from another assembly
- **WHEN** code reads a type it cannot annotate with `db.Sql(sql).AsEnumerable(r => new Point(r.GetInt32(0), r.GetInt32(1)))`
- **THEN** each row is returned as mapped by the function

#### Scenario: Two result sets with mapping functions
- **WHEN** a command returns two result sets and is read with `AsMultiResultSet(ProductMapper.ToProduct, r => r.GetInt32(0))`
- **THEN** the first collection holds the products and the second the integers, in result set order

### Requirement: No dynamic read API
The library SHALL NOT expose members that return `dynamic` or take a `Func<dynamic, T>`, and `CommandBuilder` SHALL
NOT expose `Select` methods.

#### Scenario: Public surface
- **WHEN** the public API of the 8.0 assembly is inspected
- **THEN** no public member has `dynamic` in its signature and `CommandBuilder` has no member named `Select`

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

### Requirement: Properties a generated mapper leaves out
A generated mapper SHALL NOT read a column for a property marked `[NotMapped]`, whatever its type. When the property is a
constructor parameter of a record, it SHALL get the default value of its type.

#### Scenario: Unsupported type
- **WHEN** a mapped class has `[NotMapped] public List<int>? Tags { get; set; }`
- **THEN** a mapper is generated without ADONET001, and no column `Tags` is needed

### Requirement: Reading a column in a mapping function
`IDataRecord` SHALL have the public extension methods `Get<T>(string name)` and `Get<T>(int position)`, which convert the
value to `T`, give `null` for `NULL`, and throw for `NULL` when `T` cannot be null.

#### Scenario: Nullable column
- **WHEN** `r.Get<int?>("Age")` reads a `NULL`
- **THEN** the result is `null`

### Requirement: Explicit column names in a generated mapper
A generated mapper SHALL look up a name in `[Column]` as written, whatever `ColumnNamingConvention` is.

#### Scenario: With a convention
- **WHEN** a type with `ColumnNamingConvention = NamingConvention.lowercase` has a property marked `[Column("LegacyName")]`
- **THEN** the mapper looks up `LegacyName`

### Requirement: Types that get a mapper
The generator SHALL generate a mapper for `public` and `internal` classes and records, with the accessibility of the type.
Of a class it SHALL map the properties the generated code can set, and skip static, computed, get-only and private-set
properties. `[Column]` SHALL name the column also next to other attributes. When mapped types in one namespace share a
name, each mapper class SHALL be named after its containing types too.

A type that a mapper cannot create SHALL be reported as error ADONET006 on that type, with the reason, and SHALL NOT
affect other types: a record whose constructors take anything else than its properties, a class without an
accessible parameterless constructor, and an abstract, generic, private or file-local type.

#### Scenario: One unsupported record
- **WHEN** a project has a record whose only constructor takes a parameter that is not a property, and a positional record
- **THEN** ADONET006 is reported on the first, and the second gets its mapper

#### Scenario: Computed property
- **WHEN** a class has a property `Label => Id + Name`
- **THEN** the project compiles, and no column `Label` is needed

#### Scenario: Same name in two containers
- **WHEN** `Orders.Line` and `Invoices.Line` are both mapped
- **THEN** both can be read, and the mapper classes are `Orders_LineMapper` and `Invoices_LineMapper`

### Requirement: Reading numbers
A generated mapper SHALL read a numeric column into a property of any numeric type that every value of the column's type
fits, and a SQL Server `bit` into any numeric property, on every provider, without boxing.

#### Scenario: int into decimal
- **WHEN** on SQL Server `SELECT SUM(Quantity) AS Total` over an `int` column is read into a `decimal` property
- **THEN** the property has the sum

### Requirement: Number of result sets
`AsMultiResultSet` and `AsMultiResultSetAsync` SHALL throw `InvalidOperationException` when the command returns fewer
result sets than are read, naming both numbers. Additional result sets SHALL be ignored.

#### Scenario: Missing SELECT
- **WHEN** SQL with one `SELECT` is read with `AsMultiResultSet<Order, OrderLine>()`
- **THEN** it throws, and does not return an empty second collection

### Requirement: Structs get a mapper
The generator SHALL treat a `struct` as a class and a `record struct` as a record, `readonly` or not: the same mapper,
interfaces, diagnostics and analysis. A `ref struct` SHALL be error ADONET006. `SelectOne` and `SelectOneAsync` SHALL
return the default value of a struct when there is no row.

#### Scenario: Read into a record struct
- **WHEN** `[MapFromDataRecord] public readonly partial record struct Point(int Id, double X);` is read with
  `AsEnumerable<Point>()`
- **THEN** the project compiles, and each row is a `Point` with the values of the row

#### Scenario: No row
- **WHEN** `SelectOne<Point>(9)` finds no row
- **THEN** it returns `default(Point)`

#### Scenario: Struct that is not partial
- **WHEN** a struct marked `[MapFromDataRecord]` is not `partial`
- **THEN** the generator reports ADONET002, as for a class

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
