# Release notes

Net.Code.ADONet follows semantic versioning: a minor or patch version does not break code that compiles against an earlier version with the same major number. Since 7.0, every package is checked against the previous release for binary compatibility; a major version, such as 8.0, breaks compatibility on purpose.

The playground includes an opt-in browser storage experiment that saves SQLite snapshots locally and supports database export and import. It is separate from the examples' in-memory databases.

The playground can also open a selected SQLite file as a temporary local copy at `/finance.db` for snippets. The copy is discarded on reload and does not change the original.

## Unreleased

- The agent skill gives the command that runs the `netsql` tool without installing it, and has the pages it links to, so it can be read without a network. See [The agent skill](AGENT_SKILL.md).

## 8.2.0

Released 2026-12-30.

- **[`netsql query`](CLI.md#query)** runs SQL and shows the rows, as a table or as CSV. It is the only command that runs the SQL you give it, and the MCP server does not offer it. Use a login that can only read when nothing may change.
- **Documentation:** [Tracing with OpenTelemetry](TRACING.md) shows how to trace the commands of a `Db` for each database, including SQLite and DB2.

## 8.1.0

Released 2026-12-29.

### Changed

- The generic read methods, such as `AsEnumerable<T>()`, look up the position of each column once per result set, not for every row. Reading many rows takes less time; how much depends on the provider. Rebuild your project, so that the source generator writes the new code. See [What is generated](SOURCE_GENERATOR.md#what-is-generated).
- ADONET002 comes from an analyzer instead of the source generator. Its ID, message and severity are the same.

### Added

- [Code fixes](ANALYZERS.md#code-fixes): for CS0311 and CS0315 on a type without a generated mapper, and for ADONET002, ADONET003 and ADONET004. `dotnet format analyzers --diagnostics CS0311 CS0315` adds `[MapFromDataRecord]` and `partial` to every type that needs it, which does the largest part of [migrating to 8.0](MIGRATING_TO_8.md#generic-read-methods-need-a-generated-mapper).
- `IMapFromDataRecord<T>` has a second `Map`, which takes the column positions. It has a default implementation, so a type that implements the interface by hand needs no change.

## 8.0.0

Released 2026-12-28.

The first stable version of 8.0. It is preview.12 without changes to the code. This section sums up what is different from 7.1; the sections of the previews below give the details. To upgrade, follow [Migrating to 8.0](MIGRATING_TO_8.md).

### Breaking

- The library targets `net10.0` only, and depends on `Microsoft.Data.SqlClient` 8.
- The `dynamic` read methods, `Select` and `Logger.Log` are removed.
- The generic read methods, the CRUD helpers and `BulkCopy` need a `partial` type marked `[MapFromDataRecord]`: they use the code of the source generator, not reflection. For another type, pass a mapping function to a read method, and write SQL instead of a CRUD helper.
- A result that does not match the type throws `MappingException` before the first row. A numeric column must always fit the property.
- `SelectOne` takes a tuple for a composite key.
- Each async operation is one method, with an optional `CancellationToken`. Recompile code that was built against 7.x.
- `IDb` has new members: `StartRecording`, `BeginTransaction` and `BeginTransactionAsync`.

### Added

- Generated mappers for classes, records and structs, and for the CRUD helpers. They are safe for trimming and native AOT; `WithParameters(object)` and table-valued parameters are not.
- Diagnostics `ADONET001` to `ADONET008`, which also compare the SQL in your code with your types. See [the analyzers](ANALYZERS.md).
- [Transactions](TRANSACTIONS.md) with `BeginTransaction`, and [recording commands](TESTING.md) for tests with `StartRecording`.
- [`netsql`](CLI.md), a .NET tool and MCP server that describes, checks and generates types for SQL without running it, on all six databases.
- `Get<T>` on `IDataRecord`, `[NotMapped]`, and an async form of every read method.

## 8.0.0-preview.12

Released 2026-12-28.

### Added

- `[MapFromDataRecord]` works on a `struct` and a `record struct`, for the read methods, the CRUD helpers and the analyzer. `SelectOne` gives the default value of a struct when there is no row. See [Structs](SOURCE_GENERATOR.md#structs).
- `netsql` also works with SQLite, MySQL, Oracle and DB2: `--provider sqlite`, `mysql`, `oracle` or `db2`, for every command and the MCP server. What each database can tell differs; see [describe](CLI.md#describe). DB2's driver is not a part of the tool; see [The DB2 driver](CLI.md#the-db2-driver).
- A page about [the playground](PLAYGROUND.md): running the examples and your own code, and opening a SQLite file.

### Changed

- The Claude Code plugin and the [agent skill](AGENT_SKILL.md) are called `netdata`, after the repository, instead of `yadal`, and come from the marketplace of all co-creative libraries. If you installed the old one, run `/plugin marketplace remove yadal`, which also removes its plugin, then `/plugin marketplace add co-creative/plugins` and `/plugin install netdata@co-creative`. If you copied `SKILL.md`, delete your `skills/yadal` folder and download it again.

### Fixed

- `DateOnly`, `TimeOnly`, `Guid`, `byte` and enum parameters work with DB2; IBM's provider rejects them. See [Parameter types](PROVIDERS.md#parameter-types).

## 8.0.0-preview.11

Released 2026-12-28.

### Fixed

- `netsql` called a column not null for a `UNION` whose second part is in parentheses, and for `FOR JSON` and `FOR XML`, when the first select item is a `COUNT` or a `COALESCE` with a constant.
- `netsql check` no longer reports a `COUNT(*)` in a subquery or common table expression that is read with `SELECT *`, and reports a nullable column again that a subquery renames.
- Bytes of another length than 16 for a `Guid` give an error that names the column.

## 8.0.0-preview.10

Released 2026-12-28.

### Changed

- A column with a date or time that has no conversion to the type of the property, such as a `time` for a `DateTime`, fails with a `MappingException` before the first row. It threw `InvalidCastException` at the first value; a nullable property with only `NULL` in its column worked. SQLite is as before: its column types are not checked.
- `ADONET008` also reports an array and the item itself as the key, and is silent for a hand-written `IMapToTable<T>`.
- `netsql check` names the C# type of a column whose type does not fit.

### Fixed

- `netsql` does not say that an expression can be `NULL` on SQL Server when that is not certain. SQL Server says so of nearly every expression, so `netsql check` reported `COUNT(*)`, `COALESCE(SUM(Total), 0)` and `CAST(Id AS bigint)`. `netsql record` makes the property for a `COUNT(*)` not nullable.
- A generated mapper reads text into a `DateTime` and a `Guid`, and 16 bytes into a `Guid`, also on SQL Server. It threw `InvalidCastException`.
- Text that is not a date, time or `Guid` gives an error that names the column.
- `netsql` does not repeat a connection string that is passed as a parameter type, a record name or a namespace, or a password in `-pPassword`.

## 8.0.0-preview.9

Released 2026-12-27.

Preview.8 was never published to nuget.org; its changes are here.

### Breaking

- The key values for `SelectOne` with a composite key have a fixed order, also when a part of the key is inherited: a record's constructor parameters first, then the properties of a base class before those of the type itself. In preview.7, inherited keys came last. See [the key for SelectOne](CRUD.md#the-key-for-selectone).
- A property marked `[DatabaseGenerated]` with `Identity` or `Computed` is not written by the CRUD helpers and `BulkCopy`, also when it is not a key.

### Added

- Warning [`ADONET008`](ANALYZERS.md#adonet008-key-does-not-match): the key passed to `SelectOne` does not match the key of the type.
- `netsql check` compares the types of the columns with the properties, and uses the type of the C# value for a parameter whose type the database cannot deduce.

### Fixed

- A generated mapper reads a `char` property on SQL Server. It threw `NotSupportedException`.
- `DateOnly` and `TimeOnly` parameters are sent correctly with `MySql.Data` and `System.Data.SQLite`. These providers sent text in the culture of the thread, and dropped the seconds of a time. With `System.Data.SQLite` the same goes for `DateTimeOffset` and `char`.
- `DateOnly`, `TimeOnly`, `Guid` and enum parameters work with Oracle. Its provider rejected them.
- A date or time that is stored as text is read into `DateOnly`, `TimeOnly`, `TimeSpan` and `DateTimeOffset` with every provider, not only with `Microsoft.Data.Sqlite`.
- `[Key]`, `[Column]` and `[DatabaseGenerated]` on a property also count for an override of it, as `[NotMapped]` does.
- `netsql` does not repeat the value of an unknown argument, which can be a connection string.
- The MCP tools of `netsql` say which argument is missing or has the wrong type.

## 8.0.0-preview.7

Released 2026-12-27.

### Breaking

- **The CRUD helpers and `BulkCopy` need a `partial` type marked `[MapFromDataRecord]`**, as `AsEnumerable<T>()` does. They use the table, key and columns that the source generator writes, not reflection, so they are safe for trimming and Native AOT. See [the migration guide](MIGRATING_TO_8.md#commands-transactions-and-crud-helpers).
- They read rows with the generated mapper, with its rules for numbers and `NULL`.
- `SelectOne` takes a tuple for a composite key, `SelectOne<OrderLine>((10, 2))`, instead of an object with the key properties.
- `MappingConvention` no longer has `FromDb`, which only the reflection mapping used.

### Added

- `IMapToTable<T>`, implemented by the generator: the table, key and columns of a type.

### Fixed

- A property named after a C# keyword (`@class`) no longer makes the generated mapper fail to compile.

## 8.0.0-preview.6

Released 2026-12-27.

### Breaking

- **A name in `[Column("name")]` or `[Table("name")]` is used as written**, in generated mappers, the CRUD helpers and `BulkCopy`. The naming convention was applied to it, so for PostgreSQL `[Column("LegacyName")]` was `legacy_name`. This only matters with a naming convention (PostgreSQL, Oracle, DB2 or your own).

### Added

- **The [`netsql`](CLI.md) command**, in the new package `Net.Code.ADONet.Tool`, for SQL Server and PostgreSQL. It writes the schema as JSON, describes the parameters and result columns of a query, writes the record that reads it, and checks the SQL of a project against the database. It never runs the SQL it is given. `netsql mcp` gives [the same to coding agents](MCP.md).
- Warning [`ADONET007`](ANALYZERS.md#adonet007-too-few-result-sets): `AsMultiResultSet` reads more result sets than the SQL has `SELECT` statements.

### Fixed

- `[NotMapped]` on a `required` property no longer makes the generated mapper fail to compile (CS9035); the property gets the default value of its type.
- `SelectOne` and `SelectAll` read a record with a `[NotMapped]` property in its body.
- `[NotMapped]` on a virtual property also counts for the properties that override it.
- A `[Column]` name with a quote or a backslash no longer makes the generated mapper fail to compile.
- `SelectOne`, `Update` and `Delete` of a type without a key property throw a clear exception instead of sending invalid SQL.

## 8.0.0-preview.5

Released 2026-12-27.

### Breaking

- **`[NotMapped]` leaves a property out**, in generated mappers, the CRUD helpers and `BulkCopy`, which ignored the attribute. Remove it from a property that does have a column.

### Fixed

- `Get<T>(name)` and `Get<T>(position)` on `IDataRecord`, which the documentation recommends in mapping functions, are public. They were internal, so the example in the migration guide did not compile.
- The [migration guide](MIGRATING_TO_8.md) names the compiler errors for the removed members, and says what to do with a property that is not a column.

## 8.0.0-preview.4

Released 2026-12-27.

### Breaking

- **The source generator maps inherited properties.** They silently kept their default values. A query must now return a column for each of them, or the read throws `MappingException`.
- **The source generator maps every settable property of a record**, also those in its body, which it ignored. Records without a positional parameter list, and records that derive from another record, no longer report `ADONET006`.

### Added

- `ADONET005` also checks `AsMultiResultSet`: each `SELECT` against the type for its result set.

### Fixed

- **Generated mappers silently changed a number that does not fit an enum**: `5000000000` became `705032704`. It now throws `OverflowException`, and a `decimal` or floating point column for an enum is a `MappingException` before the first row.
- Generated mappers read a number into a `bool` on SQL Server and PostgreSQL. It passed the check, then failed at the row.
- The CRUD helpers read a `bool` that SQLite stored in a `TEXT` column.
- `Commit` on a transaction that the database has ended says so, instead of giving the provider's message.
- `ADONET006` also reports a static class, and a type without a property that a mapper can set.
- **MySQL: a deadlock inside a transaction no longer lets the rest of the work through.** The server rolls the transaction back, but the provider keeps showing it as active, so later commands were committed by themselves and `Commit` succeeded. Both now throw `InvalidOperationException` until the scope is disposed.

## 8.0.0-preview.3

Released 2026-12-27.

What testing 8.0.0-preview.2 in an application found.

### Breaking

- **A transaction that the database ended no longer lets the rest of the work through.** SQL Server rolls a transaction back after some errors (`XACT_ABORT`, a deadlock). When the code caught the error, the `Db` forgot the transaction, and later commands were committed by themselves. Now every command throws `InvalidOperationException` until the scope is disposed. See [When the database ends the transaction](TRANSACTIONS.md#when-the-database-ends-the-transaction).
- **A numeric column must always fit the property**, for the generic read methods. A `bigint` column for an `int` property is a `MappingException` before the first row; SqlClient threw `InvalidCastException` at the first row, and other providers failed only on a value that did not fit. Oracle is exempt, and `DbConfig.AllowNarrowingConversions` exempts a configuration of your own. See [Numbers](MAPPING.md#numbers).
- **`Update` and `UpdateAsync` return the number of rows updated**, so an update of a row that no longer exists can be noticed. A binary break, not a source break.
- **Recordings show transactions**: `begin-transaction`, `commit` and `rollback` are entries of their own, so approved texts with a transaction change. See [What is recorded](TESTING.md#what-is-recorded).
- **`AsMultiResultSet` throws when the command returns fewer result sets than are read**, instead of giving empty collections.

### Added

- Generated mappers read a number into any type it always fits, on every provider: `smallint` into `int`, `int` into `long` or `decimal`, a SQL Server `bit` into a number. SqlClient refused these.
- The source generator maps `internal` types, classes with computed or get-only properties (which are skipped), and nested types with the same name in different types. `[Column]` also works next to other attributes, such as `[Key]`.
- Error [`ADONET006`](ANALYZERS.md#adonet006-type-cannot-be-created-by-a-mapper) names a type that a mapper cannot create, and why.

### Fixed

- **Numbers stored as text were read with the culture of the thread** by the CRUD helpers and `AsScalar`. SQLite stores a `decimal` as text, so where the comma is the decimal separator (Belgium, Germany, France), `12.50` could be read as `125`, without an error. Conversions now use the invariant culture.
- The CRUD helpers and `AsScalar` read `Guid`, `DateOnly`, `TimeOnly`, `TimeSpan` and `DateTimeOffset` from text, as SQLite stores them; they could write them, but not read them back.
- A null `byte[]` in the CRUD helpers and `WithParameters` is sent as binary. SQL Server rejected it for a `varbinary` column.
- `Update` of a type with only key properties throws a clear exception instead of sending invalid SQL.
- One type that cannot be mapped no longer stops the source generator (warning CS8785), which left every type in the project without a mapper.

## 8.0.0-preview.2

Released 2026-12-26.

A preview, to try the migration before the final release. New since 8.0.0-preview.1: the library targets .NET 10 instead of .NET 8 and depends on SqlClient 8.

Breaking: source and binary. [Migrating to 8.0](MIGRATING_TO_8.md) gives what to write instead of each removed or changed member.

### Breaking

- **.NET 10 and later only.** The `net8.0` and `netstandard2.1` targets are removed, and with them the dependency on `System.ComponentModel.Annotations`. 8.0.0-preview.1 still targeted `net8.0`; .NET 8 and 9 are out of support, and SqlClient 8 does not run on them. Projects on .NET Core 3.x, Mono, Xamarin or Unity stay on 7.x.
- **Dependencies:** `Microsoft.Data.SqlClient` 8, `Microsoft.Extensions.Logging.Abstractions` 11, and `Microsoft.Bcl.Cryptography` and `System.Security.Cryptography.Pkcs` 11, which replace vulnerable versions. SqlClient 8 changes connection defaults for SQL Server; see [Migrating to 8.0](MIGRATING_TO_8.md#microsoftdatasqlclient-8).
- **The generic read methods need a generated mapper.** `AsEnumerable<T>()`, `AsEnumerableAsync<T>()`, `Single<T>()`, `SingleAsync<T>()` and `AsMultiResultSet<T1, ...>()` (two to five types) require `T : IMapFromDataRecord<T>`, which the source generator implements for `partial` types marked `[MapFromDataRecord]`. A call with another type fails with CS0311 (CS0315 for a struct). They no longer use reflection, and no longer carry `[RequiresUnreferencedCode]` and `[RequiresDynamicCode]`. Their column names come from the attribute's `ColumnNamingConvention`, not from the `Db`'s `DbConfig`: on Oracle, DB2 and PostgreSQL, a type with multi-word property names needs `NamingConvention.UPPERCASE` or `lowercase` on its attribute (see [Migrating to 8.0](MIGRATING_TO_8.md)).
- **The `dynamic` read API is removed:** `AsEnumerable()`, `AsEnumerable<T>(Func<dynamic, T>)`, `AsEnumerableAsync()`, `AsEnumerableAsync<T>(Func<dynamic, T>)` (with and without a token) and `AsMultiResultSet()`. An untyped lambda now binds to `AsEnumerable(Func<IDataRecord, T>)`.
- **Both `Select` overloads on `CommandBuilder` are removed**, and with them LINQ query syntax over a command. Use `AsEnumerable(Func<IDataRecord, T>)`.
- **`Logger.Log` is removed.** It was obsolete, as an error, since 7.0.
- **Mapping errors are reported before the first row, all at once.** The generic read methods and the CRUD helpers compare the result's columns with the type before the first row, also when there are no rows, and throw `MappingException` (an `InvalidOperationException`) when a mapped column is missing or its type cannot be read into the property. The message lists every problem, the result's columns that the type does not map, and the command text, without parameter values. Until now the provider threw `IndexOutOfRangeException` or `InvalidCastException` at the first row; code that catches those must catch `MappingException`. Types are compared by category, so provider differences such as Oracle's `decimal` for `NUMBER` pass. For SQLite only names are checked. See [Checking the result](MAPPING.md#checking-the-result).
- **The CRUD helpers report mismatches too.** A settable property without a column kept its default value, and a column of another category than its property (text for a `decimal`) was converted with `Convert.ChangeType`; both now throw `MappingException`. A missing column for a constructor parameter throws `MappingException` instead of the `InvalidOperationException` of 7.2.
- **One async method per operation.** Each pair of async methods with and without a `CancellationToken` is now one method with `CancellationToken cancellationToken = default`: `IDb.ConnectAsync`, `Db.ConnectAsync`, `CommandBuilder.AsNonQueryAsync`, `AsScalarAsync<T>`, `AsEnumerableAsync`, `SingleAsync<T>`, the async CRUD helpers and `BulkCopyAsync`. Calls compile unchanged, but this is a binary break: recompile code built against 7.x. A class that implements `IDb` must change its `ConnectAsync` signature.
- **`IDb.StartRecording` is a new interface member.** A class of your own that implements `IDb` must implement it (see below).
- **`IDb.BeginTransaction` and `IDb.BeginTransactionAsync` are new interface members.** A class of your own that implements `IDb` must implement them (see below).

### New

- **`IMapFromDataRecord<T>`**, with `static abstract T Map(IDataRecord record)` and `static abstract IReadOnlyList<MappedColumn> Columns`, the columns `Map` reads. The generator implements it explicitly, delegating to `<Type>Mapper.To<Type>`, which is still generated.
- **`MappingException`**, with `TargetType`, `MissingColumns`, `TypeMismatches` (`ColumnTypeMismatch`), `UnmappedColumns` and `CommandText`.
- **`DbConfig.SQLite`**, chosen for Microsoft.Data.Sqlite and System.Data.SQLite (until now they got `DbConfig.Default`, with the same naming). It turns the column type check off, through the new `DbConfig.CheckColumnTypes`.
- `new Db(dataSource)` recognises the provider by its connection type when the data source is the one `DbProviderFactory.CreateDataSource` provides by default (Microsoft.Data.Sqlite has no data source of its own).
- **`AsMultiResultSetAsync<T1, ...>()`**, and `AsMultiResultSet` and `AsMultiResultSetAsync` overloads that take one `Func<IDataRecord, T>` per result set (two to five), for types without a generated mapper.
- **`AsScalarAsync()`**, the async form of `AsScalar()`. Every read method on `CommandBuilder` now has a sync and an async form.
- **Command recording for tests.** `IDb.StartRecording(RecordingOptions? options = null)` returns a `CommandRecording`: until it is disposed, every command the `Db` runs is recorded with its type, text, parameters and outcome (rows affected, rows read, scalar value, or the exception type). CRUD batches are one entry per `DbBatch`; `BulkCopy` is one entry with the table, the columns and the rows copied. `ToText()` writes the recording in a stable text format for approval tests, with options to replace or leave out values. New types: `CommandRecording`, `RecordedCommand`, `RecordedParameter`, `RecordedCommandKind`, `RecordingOptions`. Without an active recording, nothing changes. See [Testing: recording commands](TESTING.md).
- **Transactions on the `Db`.** `db.BeginTransaction()` and `await db.BeginTransactionAsync()` (with an optional isolation level) open the connection if needed, begin a transaction and return an `IDbTransactionScope`, with `Commit`, `Rollback` and their async forms, and the provider's transaction as `Transaction`. Until it is committed, rolled back or disposed through the scope, every command the `Db` runs is in it: `Sql`, `StoredProcedure`, `Execute`, the CRUD helpers and `BulkCopy`, also a command built before the transaction began. On SQL Server and MySQL, which reject a command without the connection's transaction, a unit of work no longer passes the transaction to every call. Beginning a second one while it is active, or running a command with `InTransaction` on another transaction, throws `InvalidOperationException`. A transaction started on `db.Connection` works as before. See [Transactions](TRANSACTIONS.md).
- **Warning `ADONET002`**: a `[MapFromDataRecord]` type, or a type that contains it, is not `partial`, so it does not implement `IMapFromDataRecord<T>`.
- The generator supports `[MapFromDataRecord]` types nested in other (`partial`) types.
- **SQL checks at compile time.** An analyzer checks constant SQL passed to `db.Sql(...)` against the rest of the call chain: warning `ADONET003` for a parameter the SQL uses but the chain does not supply, `ADONET004` for a supplied parameter the SQL does not use, and `ADONET005` for a column a `[MapFromDataRecord]` type maps but the `SELECT` list does not return. It stays silent when it cannot see the whole call. A project that treats warnings as errors can fail to build on upgrade; suppress a rule with `#pragma warning disable`, `<NoWarn>` or `dotnet_diagnostic.ADONET004.severity = none` in `.editorconfig`. See [Analyzer warnings](ANALYZERS.md).
- **A playground on the documentation site.** The [playground](https://co-creative.github.io/netdata/playground/) compiles C# in the browser, with the source generator and the analyzer warnings, and runs it against an in-memory SQLite database. Its samples are the runnable examples of these pages, and each of them has a "Try it" link.
- **A guide for coding agents.** [For agents](FOR_AGENTS.md) gives the call for each task, the rules, and the fix for each diagnostic and exception. The package contains it as `AGENTS.md`. The site publishes `llms.txt` (an index of the pages), `llms-full.txt` (every page in one file) and the Markdown of each page. For Claude Code, the repository is a plugin marketplace: `/plugin marketplace add co-creative/netdata`, then `/plugin install yadal@yadal`, installs the guide as the skill `yadal`.

### Changed

- **The repository moved and was renamed.** `jhgbrt/yadal` is now [co-creative/netdata](https://github.com/co-creative/netdata), one of the co-creative .NET libraries. GitHub redirects the old repository address. The package ID `Net.Code.ADONet`, the namespaces and the Claude Code plugin and skill `yadal` do not change; add the plugin marketplace as `co-creative/netdata`.
- **The documentation site moved** to [co-creative.github.io/netdata](https://co-creative.github.io/netdata/), the playground with it. The package's project, repository and release-notes links point there.
- **The site links to the other co-creative libraries**: the header leads to all co-creative projects, and the footer lists the libraries.

### Fixed

- The generator failed (warning CS8785) and wrote no mapper for a positional record with one property, such as `partial record Tag(int Id)`. It now writes one, so such a type can be read with `AsEnumerable<T>()`.

### Unchanged

`WithParameter`, `WithParameters(object)`, `WithTimeout`, `InTransaction`, scalars, non-queries, `AsReader`, `StoredProcedure`, `Connect`/`Disconnect`, the CRUD helpers (still reflection-based) and `BulkCopy`.

## 7.2.0

Binary compatible with 7.1.0. Fixes from a review of 7.1; some change behaviour, so read the **Changed** list before you upgrade.

### New

- **Transactions in the CRUD helpers.** `Insert`, `Update`, `Delete`, `SelectOne`, `SelectAll`, `Count` and their async forms have an overload that takes a `DbTransaction`. SQL Server requires the transaction on every command while one is active, so until now the helpers could not be used in a SQL Server transaction except through `TransactionScope`. Batches run in the transaction too. See [Transactions](TRANSACTIONS.md).
- **`Db.LogParameterValues`**, to log parameter values; see below.

### Changed

- **`NULL` for a non-nullable value type throws everywhere**, with a `NullReferenceException` that names the column. Until now a record (constructor) silently got the default value, `0` or `false`; a class (setter) threw with the message "Value is DbNull"; a generated mapper threw the provider's exception. If you relied on the default, make the property nullable, or use `COALESCE` in the query. See [Values](MAPPING.md#values).
- **A run of capitals is one word** in the naming conventions: `OrderID` maps to `ORDER_ID` for Oracle and DB2, and to `order_id` for PostgreSQL, also in generated mappers with `NamingConvention.UPPERCASE` or `lowercase`. It was `ORDER_I_D`. Columns named the old way are still found when reading, through `FromDb`. The CRUD helpers write the new names.
- **`MappingConvention.FromDb` is used:** a column that matches no property through `ToDb` is matched by its .NET name.
- **Parameter values are not logged by default**, because they can be passwords or personal data. Set `Db.LogParameterValues` to log them. See [Logging](LOGGING.md#parameter-values).
- A missing column for a record's constructor parameter throws an `InvalidOperationException` that names the column, instead of the provider's exception.
- The caches kept per mapping convention hold at most 32 conventions. A convention built from new lambdas for every `Db` no longer makes them grow without limit.

### Fixed

- `BulkCopyAsync` did not pass its cancellation token when it opened the connection.

## 7.1.0

Binary compatible with 7.0.0.

### New

- **Cancellation.** Every async method has an overload with a `CancellationToken`. The methods that return `IAsyncEnumerable<T>` also honour `WithCancellation`.
- **`DbDataSource`.** On .NET 8 and later, `new Db(dataSource)` creates the `Db` from a data source, such as `NpgsqlDataSource`. See [Connections and lifetime](CONNECTIONS.md#from-a-dbdatasource).
- `AsReaderAsync()`, returning a `DbDataReader`, and `AsEnumerableAsync(Func<IDataRecord, T>)`.
- `WithParameter(name, value, DbType, size)` for parameters with an explicit type.
- **Batching.** `Insert`, `Update` and `Delete` use `DbBatch` when the provider supports it (SqlClient, Npgsql): one round trip per 100 rows. Only with the built-in Default, PostgreSQL and DB2 configurations; Oracle, or a custom `DbConfig` with a command hook, still runs row by row. See [Batching](CRUD.md#batching).
- `BulkCopy` and `BulkCopyAsync` overloads that take a `SqlTransaction`.
- **Trimming and AOT annotations.** The reflection-based mapping and the `dynamic` APIs are marked `[RequiresUnreferencedCode]` and `[RequiresDynamicCode]`; generated mappers are AOT-safe. See [Generated mappers and AOT](SOURCE_GENERATOR.md#trimming-and-native-aot).

### Changed

- Commands open the connection when they run, no longer when they are created, and asynchronously for async methods.
- Column to property mapping falls back to a case-insensitive match when there is no exact match, like constructor mapping and generated mappers.
- `BulkCopy` uses the `Db`'s own connection instead of opening a second one. If a transaction is active on that connection, pass it to `BulkCopy`.
- Async commands log their parameters at `Trace` level, like synchronous commands.
- With batching, Npgsql runs each batch in an implicit transaction: a failing row rolls back the other rows of the same batch.
- The dependencies on `System.Linq.Async`, `Microsoft.CSharp` and `Microsoft.Bcl.AsyncInterfaces` are gone. `System.Linq.Async` conflicts with the async LINQ operators built into .NET 10. If your code used `ToListAsync()` and the like through this package, use .NET 10 or reference `System.Linq.AsyncEnumerable`.

### Fixed

- `BulkCopy` failed with "Login failed" after the `Db`'s connection had been opened. SqlClient removes the password from `ConnectionString` unless `Persist Security Info=true`.
- `WithTimeout` rounded sub-second timeouts down to 0, which means no timeout.
- `WithParameters` threw `KeyNotFoundException` for types with an indexer or with a property without a public getter. The same applied to the CRUD helpers and table-valued parameters.
- `Insert` bound the database-generated key as an extra parameter, which Oracle rejects with `BindByName`. `Delete` bound every property instead of only the key.

## 7.0.0

### Breaking

- Depends on Microsoft.Data.SqlClient 7. Entra ID (Azure AD) authentication now needs a reference to `Microsoft.Data.SqlClient.Extensions.Azure` in your application.

### New

- A `net8.0` target, next to `netstandard2.1`.
- `DateOnly` and `TimeOnly` support, including Npgsql 10, which returns `DateOnly` and `TimeOnly` for `date` and `time` columns.
- `IDataRecord` extensions: `GetDateOnly`, `GetTimeOnly`, `GetTimeSpan`, `GetDateTimeOffset`, `GetByteArray` and `GetEnum`.
- Source generator: `DateOnly`, `TimeOnly`, `TimeSpan`, `DateTimeOffset`, `byte[]` and enum properties, and error `ADONET001` for unsupported property types.

### Fixed

- Mapping a type with a public property with a non-public setter or getter threw `NullReferenceException`.
- Generated mappers cached column ordinals across queries, and did not map `DBNull` to `null` for nullable reference types.
- Record constructor mapping conversions, enum conversion, `SelectOne` key handling, `WithParameters` with runtime types, chunked `GetBytes` and `GetChars`, and thread safety of the query cache.
- Patched vulnerable transitive dependencies (`System.Security.Cryptography.Pkcs`, `Microsoft.Bcl.Memory`).

## Earlier versions

See the [commit history](https://github.com/jhgbrt/yadal/commits/master) and the [package versions](https://www.nuget.org/packages/Net.Code.ADONet#versions-body-tab) on NuGet.
