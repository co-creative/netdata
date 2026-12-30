<!-- Generated from docs/ANALYZERS.md by: dotnet run --project Net.Code.ADONet.Site -- docs --skill plugins/netdata/skills/netdata/SKILL.md --guide Net.Code.ADONet/AgentGuide.md. Do not edit. -->

# Analyzer warnings

The package includes a source generator and an analyzer. They report these diagnostics while you build:

| Id | Severity | Meaning |
|---|---|---|
| [`ADONET001`](#adonet001-unsupported-property-type) | Error | A `[MapFromDataRecord]` property has a type the generator cannot read. |
| [`ADONET002`](#adonet002-type-is-not-partial) | Warning | A `[MapFromDataRecord]` type, or a type that contains it, is not `partial`. |
| [`ADONET003`](#adonet003-sql-parameter-is-not-supplied) | Warning | The SQL uses a parameter that the call does not supply. |
| [`ADONET004`](#adonet004-supplied-parameter-is-not-used) | Warning | The call supplies a parameter that the SQL does not use. |
| [`ADONET005`](#adonet005-mapped-column-is-not-selected) | Warning | The `SELECT` list does not return a column that the target type maps. |
| [`ADONET006`](#adonet006-type-cannot-be-created-by-a-mapper) | Error | A mapper cannot create the `[MapFromDataRecord]` type, for example a class without a parameterless constructor. |
| [`ADONET007`](#adonet007-too-few-result-sets) | Warning | `AsMultiResultSet` reads more result sets than the SQL has `SELECT` statements. |
| [`ADONET008`](#adonet008-key-does-not-match) | Warning | The key passed to `SelectOne` does not match the key of the type. |

## Code fixes

Your editor offers a fix for these, and `dotnet format` applies those of the first two rows to a whole solution:

| Diagnostic | Fix |
|---|---|
| CS0311, CS0315: the type has no generated mapper | Adds `[MapFromDataRecord]` to the type, and `partial` to it and to every type that contains it. |
| ADONET002 | Adds `partial` to the type and to every type that contains it. |
| ADONET003 | Adds `.WithParameter("age", age)`, when a variable, parameter, field or property with that name is in scope. |
| ADONET004 | Removes the `WithParameter` call, or the member of the anonymous object. |

```
dotnet format analyzers --diagnostics CS0311 CS0315 ADONET002
```

CS0311 and CS0315 are compiler errors about any generic constraint. The fix is only there for the constraints of this library, on a type in your own source that a mapper can create and read. ADONET003 and ADONET004 can also mean that the SQL is wrong, so look at each one: `dotnet format` does not fix them.

## ADONET001: unsupported property type

A property of a `[MapFromDataRecord]` type has a type that cannot be read from a data record, so no mapper is generated for the type.

```csharp fragment
[MapFromDataRecord]
public partial record Product(int Id, List<string> Tags); // ADONET001 on Tags
```

Fix: use a [supported type](SOURCE_GENERATOR.md#supported-property-types), mark the property `[NotMapped]` when it is not a column, or read the type with your own mapping function.

## ADONET002: type is not partial

The type, or a type that contains it, is not `partial`. `ProductMapper` is generated, but the type does not implement `IMapFromDataRecord<T>`, so `AsEnumerable<Product>()` and the CRUD helpers do not compile.

```csharp fragment
public static class Queries // ADONET002: Queries is not partial
{
    [MapFromDataRecord]
    public partial record Product(int Id, string Name);
}
```

Fix: declare the type and every type that contains it `partial`. See [`partial` and ADONET002](SOURCE_GENERATOR.md#partial-and-adonet002).

## ADONET006: type cannot be created by a mapper

No mapper is generated for the type, and the message says why. Other types are not affected.

```csharp fragment
[MapFromDataRecord]
public partial class Product(int id) // ADONET006: no constructor without parameters
{
    public int Id { get; } = id;
}
```

| Type | Fix |
|---|---|
| A record whose constructors have a parameter that is not one of its properties, by name and type; or with two such constructors with as many parameters | Make it a positional record, `record Product(int Id, string Name)`. |
| A class without an accessible constructor without parameters | Add one, or make it a record. |
| An abstract type | Mark the types that derive from it. |
| A static class, or a type without a property that the mapper can set | Remove the attribute, or add a property with a setter. |
| A `ref struct` | Remove `ref`. |
| A generic type, or one inside a generic type | Use a type without type parameters. |
| A private, protected or file-local type | Make it `public` or `internal`. |

For any of them, you can also read the rows with your own mapping function.

## ADONET008: key does not match

The parameter of `SelectOne` is an `object`, so the compiler accepts any key. This rule compares it with the key of the type:

```csharp fragment
[MapFromDataRecord]
public partial record OrderLine([property: Key] int OrderId, [property: Key] int LineNumber, int Quantity);

db.SelectOne<OrderLine>((lineNumber, orderId));                 // ADONET008: the names are in another order
db.SelectOne<OrderLine>(new { OrderId = 10, LineNumber = 2 });  // ADONET008: an anonymous object
db.SelectOne<OrderLine>(orderLine);                             // ADONET008: the item itself
db.SelectOne<OrderLine>((10, 2L));                              // ADONET008: a long for an int
db.SelectOne<OrderLine>((orderId, lineNumber));                 // correct
```

At run time a wrong type or number of values throws `InvalidOperationException`, but values in the wrong order select another row. Fix: pass a [tuple in the order of the key](CRUD.md#the-key-for-selectone). The names in the tuple count only when they are the names of all key properties, ignoring case. C# infers them, so a swap on purpose, such as looking up the edge in the other direction with `(edge.ToId, edge.FromId)`, is reported too: name the values, `(FromId: edge.ToId, ToId: edge.FromId)`. The rule is silent for a type without `[MapFromDataRecord]`.

## SQL checks

ADONET003, ADONET004 and ADONET005 check the SQL text against the rest of the call. They only run on a call chain that is one expression, from `db.Sql(...)` to the method that runs it, with only `WithParameter`, `WithParameters`, `WithTimeout` and `InTransaction` in between, and:

- the SQL is a constant string: a literal or a `const`, not interpolated or built at run time;
- each `WithParameter` has a constant name;
- each `WithParameters(arg)` has an `arg` whose properties are known at compile time: an anonymous type, a struct or a sealed class.

In every other case they report nothing. They also report nothing for SQL that may not be what it looks like: an unterminated string or comment, a backslash before a quote (a MySQL escape), a `#` that may start a MySQL comment, and `CREATE PROCEDURE`, `FUNCTION` or `TRIGGER` statements. A problem the analyzer misses still fails at run time.

Parameters in the SQL are `@name` and `:name`. Not parameters: text in strings, quoted identifiers and comments, `@@ROWCOUNT` and other globals, PostgreSQL `::` casts, a `:` after a quote (a JSON key, `'id':p.Id`), variables that the SQL declares or assigns itself (`DECLARE @x`, `SET @x`, `@x :=`, `INTO @x`), and named arguments of `EXEC` (`@arg =`). Names are compared without their prefix and ignoring case: `WithParameter("@id", 1)`, `WithParameter("id", 1)` and `WithParameter("ID", 1)` all supply `@id`.

### ADONET003: SQL parameter is not supplied

```csharp fragment
db.Sql("SELECT * FROM Person WHERE Age >= @age AND City = @city") // ADONET003: 'city' is not supplied
    .WithParameters(new { age = 18 })
    .AsEnumerable<Person>();
```

Fix: supply the parameter, for example `.WithParameters(new { age = 18, city = "Ghent" })`, or remove it from the SQL.

A MySQL user variable that an earlier command or the session sets, and this SQL only reads (`SELECT @rownum`), looks
the same as a parameter that is not supplied, and is reported. Suppress the warning on that line.

### ADONET004: supplied parameter is not used

```csharp fragment
db.Sql("DELETE FROM Person WHERE Id = @id")
    .WithParameter("id", 1)
    .WithParameter("name", "x") // ADONET004: 'name' is not used
    .AsNonQuery();
```

Fix: remove the parameter, or use it in the SQL. ADONET004 does not run when the SQL has positional parameters (`?`, `:1`, `$1`) or SQLite `$name` parameters.

### ADONET005: mapped column is not selected

```csharp fragment
[MapFromDataRecord]
public partial record Product(int Id, string Name, decimal Price);

db.Sql("SELECT Id, Name FROM Product") // ADONET005: 'Product' maps column 'Price'
    .AsEnumerable<Product>();
```

At run time this query fails, because the generated mapper looks up every column it maps. Fix: add the column to the `SELECT` list, or remove the property from the type.

ADONET005 runs when the chain reads into a `[MapFromDataRecord]` type with `AsEnumerable<T>()`, `Single<T>()`, their async forms, or `AsEnumerable(ProductMapper.ToProduct)`. The SQL must be one `SELECT` statement with a list it can read. With `AsMultiResultSet` it compares each `SELECT` with the type for its result set, when the SQL consists of `SELECT` statements separated by `;`. It reads a list as follows: it uses the same column names as the generated mapper (`[Column]` and `ColumnNamingConvention` included), takes the name of an item from `AS alias`, a trailing alias or the last part of `t.Column`, and compares names ignoring case. It reports nothing for `SELECT *`, `t.*`, an expression without an alias, or a statement that starts with `WITH`.

### ADONET007: too few result sets

```csharp fragment
db.Sql("SELECT Id, Name, Price FROM Product") // ADONET007: reads 2 result sets, but the SQL has only 1 SELECT statement
    .AsMultiResultSet<Product, Product>();
```

At run time this throws `InvalidOperationException`. Fix: add the missing `SELECT`, or read fewer result sets. ADONET007 runs when the SQL consists of `SELECT` statements (which may start with `WITH`) separated by `;`.

The analyzer does not know your database. [`netsql check`](CLI.md#check) compares the same SQL with the real schema.

## Suppressing a warning

Suppress one occurrence with `#pragma`:

```csharp fragment
#pragma warning disable ADONET004 // say here why the parameter stays
db.Sql("DELETE FROM Person WHERE Id = @id").WithParameter("id", id).WithParameter("reason", reason).AsNonQuery();
#pragma warning restore ADONET004
```

Turn a rule off, or change its severity, for a whole project in `.editorconfig`:

```ini
[*.cs]
dotnet_diagnostic.ADONET004.severity = none
dotnet_diagnostic.ADONET003.severity = error
```

Or in the project file: `<NoWarn>$(NoWarn);ADONET004</NoWarn>`.
