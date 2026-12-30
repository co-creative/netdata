<!-- Generated from docs/TRACING.md by: dotnet run --project Net.Code.ADONet.Site -- docs --skill plugins/netdata/skills/netdata/SKILL.md --guide Net.Code.ADONet/AgentGuide.md. Do not edit. -->

# Tracing with OpenTelemetry

A trace shows which commands a request ran, how long each one took and which one failed. Net.Code.ADONet creates no traces itself: most database drivers already do, and a second trace of the same command would only be noise. So you turn on tracing for the driver, and the commands of a `Db` show up like any other.

| Database | Driver | How to turn it on | SQL text in the trace |
| --- | --- | --- | --- |
| SQL Server | `Microsoft.Data.SqlClient` | package `OpenTelemetry.Instrumentation.SqlClient`, `AddSqlClientInstrumentation()` | yes, literals replaced by `?` |
| PostgreSQL | `Npgsql` | package `Npgsql.OpenTelemetry`, `AddNpgsql()` | yes, literals included |
| MySQL | `MySqlConnector` | `AddSource("MySqlConnector")` | yes, literals included |
| MySQL | `MySql.Data` | package `MySql.Data.OpenTelemetry`, `AddConnectorNet()` | no |
| Oracle | `Oracle.ManagedDataAccess.Core` | package `Oracle.ManagedDataAccess.OpenTelemetry`, `AddOracleDataProviderInstrumentation()` | only when you ask for it, literals replaced by `?` |
| SQLite | `Microsoft.Data.Sqlite` | [automatic instrumentation](#sqlite-and-db2) | yes, literals replaced by `?` |
| DB2 | `Net.IBM.Data.Db2` | [automatic instrumentation](#sqlite-and-db2) | yes, literals replaced by `?` |

We ran a query that succeeds and one that fails through a `Db` with each of these, in December 2026. A failed command is marked as an error by all of them, but `MySql.Data` does so only in the tag `otel.status_code`, not in the status of the trace.

**Literals included** means that a value you write in the SQL text ends up in your tracing system. That is one more reason to pass values as [parameters](https://co-creative.github.io/netdata/COMMANDS.md).

## Set it up

Add the driver to the tracing of your application. In ASP.NET Core or a worker, with the packages `OpenTelemetry.Extensions.Hosting` and `OpenTelemetry.Exporter.OpenTelemetryProtocol`, and here for SQL Server:

```csharp fragment
using OpenTelemetry.Trace;

builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing
    .AddSqlClientInstrumentation()
    .AddOtlpExporter());
```

For another database, replace `AddSqlClientInstrumentation()` with the call from the table. Two of them need an extra `using`:

```csharp fragment
using Npgsql;                                  // AddNpgsql
using Oracle.ManagedDataAccess.OpenTelemetry;  // AddOracleDataProviderInstrumentation
```

Nothing changes in the code that uses the `Db`.

### Oracle: the SQL text

Oracle's driver leaves the SQL out unless you set an option:

```csharp fragment
tracing.AddOracleDataProviderInstrumentation(options => options.SetDbStatementForText = true);
```

### MySQL: which driver

`MySqlConnector` gives more useful traces than `MySql.Data`: it includes the SQL text and the error number. `MySql.Data` leaves out the SQL of your commands, but does trace the statements it runs itself when it connects, and the connection string without the password.

## SQLite and DB2

The drivers for SQLite and DB2 create no traces, and there is no instrumentation package for them like the one for SQL Server. There are three ways to get them anyway.

### Automatic instrumentation

OpenTelemetry's [automatic instrumentation](https://opentelemetry.io/docs/zero-code/dotnet/) adds tracing to a running .NET program through a profiler. It supports `Microsoft.Data.Sqlite` by name, and covers DB2 through its general support for ADO.NET drivers. Both are marked experimental. In DB2 traces the database system is `other_sql`.

Add the package and build for a specific platform:

```shell
dotnet add package OpenTelemetry.AutoInstrumentation
dotnet build -r win-x64
```

The output folder then contains a script that starts your program with tracing on. The usual OpenTelemetry environment variables say where the traces go; `console` is handy for a first try:

```powershell
$env:OTEL_SERVICE_NAME = "my-app"
$env:OTEL_TRACES_EXPORTER = "console"
.\instrument.cmd .\MyApp.exe
```

On Linux and macOS the script is `instrument.sh`. The profiler does not work with Native AOT.

### A wrapper around the connection

The package [DbActivities](https://github.com/seesharper/DbActivities) wraps a `DbConnection` and traces what goes through it. Give the wrapped connection to the `Db`, together with the `DbConfig` of the database, which the `Db` cannot derive from the wrapper:

```csharp fragment
using DbActivities;

var source = new ActivitySource("MyApp.Database");
await using var connection = new SqliteConnection(connectionString)
    .AsInstrumentedDbConnection(options => options.ActivitySource = source);
await connection.OpenAsync();
using var db = new Db(connection, DbConfig.SQLite);   // or DbConfig.DB2
```

It needs no profiler, but it has drawbacks: its last release is from 2023, it uses older names for the tags, it includes literals, and a failed command gets an `exception` event but no error status.

### Your own activity

When you only want to see a few operations, start an activity around them. This works for every database, with nothing but .NET:

```csharp fragment
private static readonly ActivitySource Source = new("MyApp.Database");

public async Task<List<Person>> FindAdultsAsync(IDb db, CancellationToken cancellationToken)
{
    using var activity = Source.StartActivity("Find adults", ActivityKind.Client);
    return await db.Sql("SELECT Id, Name, Age FROM Person WHERE Age >= 18")
        .AsEnumerableAsync<Person>(cancellationToken)
        .ToListAsync(cancellationToken);
}
```

Turn it on with `AddSource("MyApp.Database")`.

## Tracing, logging or recording

- **Tracing** is for a system that runs: durations and errors, in the context of a request.
- [**Logging**](LOGGING.md) writes the SQL and the parameter names of each command to your log.
- [**Recording**](TESTING.md) is for tests: the commands as text that you compare with an approved file.
