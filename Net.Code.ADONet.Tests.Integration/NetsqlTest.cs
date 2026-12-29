using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging.Abstractions;

using Net.Code.ADONet;
using Net.Code.ADONet.Tests.Integration.Databases;
using Net.Code.ADONet.Tool;
using Net.Code.ADONet.Tool.Cli;
using Net.Code.ADONet.Tool.Commands;
using Net.Code.ADONet.Tool.Database;

namespace IntegrationTests.Netsql;

// the library's: netsql has an internal type with the same name
using NamingConvention = Net.Code.ADONet.NamingConvention;

/// <summary>What <c>netsql record</c> writes for <see cref="NetsqlTest{T}.TypesQuery"/>; the test compares them.</summary>
[MapFromDataRecord(ColumnNamingConvention = NamingConvention.lowercase)]
public partial record AllTypes(
    int Id,
    bool? VBool,
    short? VShort,
    long? VLong,
    decimal? VDecimal,
    float? VFloat,
    double? VDouble,
    string? VText,
    DateOnly? VDate,
    TimeOnly? VTime,
    DateTime? VDatetime,
    Guid? VGuid,
    byte[]? VBytes);

/// <summary>As <see cref="AllTypes"/>, for SQLite: its usual names for these types.</summary>
[MapFromDataRecord(ColumnNamingConvention = NamingConvention.lowercase)]
public partial record SqliteTypes(
    long Id,
    bool? VBool,
    short? VShort,
    long? VLong,
    decimal? VDecimal,
    double? VFloat,
    double? VDouble,
    string? VText,
    DateOnly? VDate,
    TimeOnly? VTime,
    DateTime? VDatetime,
    Guid? VGuid,
    byte[]? VBytes);

/// <summary>As <see cref="AllTypes"/>, for Oracle.</summary>
[MapFromDataRecord(ColumnNamingConvention = NamingConvention.UPPERCASE)]
public partial record OracleTypes(
    int Id,
    bool? VBool,
    short? VShort,
    long? VLong,
    decimal? VDecimal,
    float? VFloat,
    double? VDouble,
    string? VText,
    DateTime? VDate,
    TimeSpan? VTime,
    DateTime? VDatetime,
    byte[]? VGuid,
    byte[]? VBytes);

/// <summary>As <see cref="AllTypes"/>, for DB2.</summary>
[MapFromDataRecord(ColumnNamingConvention = NamingConvention.UPPERCASE)]
public partial record DB2Types(
    int Id,
    bool? VBool,
    short? VShort,
    long? VLong,
    decimal? VDecimal,
    float? VFloat,
    double? VDouble,
    string? VText,
    DateOnly? VDate,
    TimeOnly? VTime,
    DateTime? VDatetime,
    byte[]? VGuid,
    byte[]? VBytes);

/// <summary>The netsql tool against a real database.</summary>
[NotInParallel(DatabaseFixture.NotInParallelKey)]
public abstract class NetsqlTest<T>(DatabaseFixture<T> fixture, string provider) where T : IDatabaseImpl, new()
{
    internal const string TypesQuery = "SELECT id, v_bool, v_short, v_long, v_decimal, v_float, v_double, v_text, v_date, v_time, v_datetime, v_guid, v_bytes FROM ns_types";

    private protected IDatabase Database { get; private set; } = null!;

    private protected static CancellationToken None => CancellationToken.None;

    /// <summary>Creates ns_person, ns_address, ns_view and ns_types.</summary>
    protected abstract string Ddl { get; }

    protected IDb Db { get; private set; } = null!;

    protected virtual string ConnectionString => fixture.ConnectionString;

    protected virtual IDb CreateDb() => fixture.CreateDb(NullLogger.Instance);

    /// <summary>The SQL with this database's prefix for parameters.</summary>
    protected virtual string Dialect(string sql) => sql;

    /// <summary>How the database calls the type of a parameter that is compared with an int column.</summary>
    protected virtual string IntParameter => "int";

    /// <summary>Whether the database asks for the type of a parameter when it cannot deduce it.</summary>
    protected virtual bool AsksForParameterTypes => true;

    /// <summary>A query with @x and @y, of which the database cannot deduce the types.</summary>
    protected virtual string UntypedParameters => "SELECT id FROM ns_person WHERE @x IS NULL OR @x = @y";

    /// <summary>The record for <see cref="TypesQuery"/>, declared above.</summary>
    protected virtual string RecordName => nameof(AllTypes);

    protected virtual IReadOnlyList<object> ReadTypes() => [.. Db.Sql(TypesQuery + " ORDER BY id").AsEnumerable<AllTypes>()];

    [Before(Test)]
    public void Initialize()
    {
        fixture.EnsureCreated();
        var required = (Environment.GetEnvironmentVariable("YADAL_REQUIRE_DATABASES") ?? "").Split(',', StringSplitOptions.TrimEntries);
        if (!fixture.IsAvailable && required.Contains(fixture.Target.Name, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{fixture.Target.Name} is required but not reachable", fixture.ConnectionFailureException);
        Skip.Unless(fixture.IsAvailable, fixture.ConnectionFailureException?.Message ?? "");
        Db = CreateDb();
        Drop();
        foreach (var statement in Ddl.Split("GO")) Db.Execute(statement);
        Database = Databases.Create(ConnectionSettings.Read(name => name == DB2DriverFile.Variable ? null : ConnectionString, null, provider));
    }

    [After(Test)]
    public void Cleanup()
    {
        // null when the test was skipped
        if (Db is null) return;
        Drop();
        Db.Dispose();
    }

    private void Drop()
    {
        foreach (var view in new[] { "ns_outer", "ns_view" }) DropView(view);
        foreach (var statement in new[] { "DROP TABLE IF EXISTS ns_address", "DROP TABLE IF EXISTS ns_person", "DROP TABLE IF EXISTS ns_types" })
            Db.Execute(statement);
    }

    protected virtual void DropView(string name) => Db.Execute($"DROP VIEW IF EXISTS {name}");

    private protected Task<QueryDescription> DescribeAsync(string sql, params (string Name, string Type)[] types)
        => DescribeCommand.RunAsync(Database, Dialect(sql), types.ToDictionary(t => t.Name, t => t.Type), None);

    private protected static string Nullability(QueryDescription query)
        => string.Join(",", query.Columns.Select(c => $"{c.Name.ToLowerInvariant()}:{c.Nullable switch { true => "yes", false => "no", null => "?" }}"));

    [Test]
    public async Task Schema_has_tables_views_generated_columns_and_keys_and_is_the_same_twice()
    {
        var schema = Lower(await SchemaCommand.RunAsync(Database, ["ns_*"], None));
        await Assert.That(string.Join(",", schema.Tables.Select(t => $"{t.Name}:{t.Kind}"))).IsEqualTo("ns_address:table,ns_person:table,ns_types:table,ns_view:view");
        var person = schema.Tables.Single(t => t.Name == "ns_person");
        await Assert.That(string.Join(",", person.Columns.Select(c => $"{c.Name}{(c.Nullable is true ? "?" : "")}{(c.Generated ? "*" : "")}"))).IsEqualTo("id*,first_name,last_name?,age,double_age?*");
        await Assert.That(string.Join(",", person.PrimaryKey)).IsEqualTo("id");
        var address = schema.Tables.Single(t => t.Name == "ns_address");
        // in the order of the key, not of the table
        await Assert.That(string.Join(",", address.PrimaryKey)).IsEqualTo("kind,person_id");
        var key = address.ForeignKeys.Single();
        await Assert.That((key.Columns.Single(), key.References.Split('.')[1], key.ReferencedColumns.Single())).IsEqualTo(("person_id", "ns_person", "id"));

        await Assert.That(Json.Write(await SchemaCommand.RunAsync(Database, [], None))).IsEqualTo(Json.Write(await SchemaCommand.RunAsync(Database, [], None)));
    }

    // Oracle and DB2 have names in capitals
    private static SchemaDocument Lower(SchemaDocument schema) => System.Text.Json.JsonSerializer.Deserialize<SchemaDocument>(Json.Write(schema).ToLowerInvariant(), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;

    [Test]
    public async Task Describe_gives_parameters_columns_and_nullability()
    {
        var query = await DescribeAsync("SELECT id, last_name FROM ns_person WHERE age >= @age");
        await Assert.That(query.Parameters.Single().Name).IsEqualTo("age");
        await Assert.That(query.Parameters.Single().Type).StartsWith(IntParameter);
        await Assert.That(Nullability(query)).IsEqualTo("id:no,last_name:yes");
        await Assert.That(query.Columns[0].CSharpType).IsEqualTo(IdType);
    }

    [Test]
    public async Task The_nullable_side_of_an_outer_join_is_not_reported_as_not_null()
    {
        var query = await DescribeAsync("SELECT p.id, a.city FROM ns_person p LEFT JOIN ns_address a ON a.person_id = p.id");
        await Assert.That(query.Columns[1].Nullable).IsNotEqualTo(false);
    }

    [Test]
    public async Task Statements_without_a_result_set_have_parameters_only()
    {
        var query = await DescribeAsync("DELETE FROM ns_person WHERE id = @id");
        await Assert.That(query.Parameters.Single().Name).IsEqualTo("id");
        await Assert.That(query.Columns).IsEmpty();
    }

    [Test]
    public async Task A_parameter_used_twice_is_reported_once()
    {
        var query = await DescribeAsync("SELECT id FROM ns_person WHERE last_name = @name OR first_name = @NAME OR age = @age");
        await Assert.That(string.Join(",", query.Parameters.Select(p => p.Name))).IsEqualTo("name,age");
        // and an error elsewhere in such SQL is still the database's own
        await Assert.That(() => DescribeAsync("SELECT nope FROM ns_person WHERE last_name = @name OR first_name = @name")).ThrowsExactly<SqlRejectedException>();
    }

    [Test]
    public async Task A_type_that_cannot_be_deduced_can_be_supplied()
    {
        var sql = UntypedParameters;
        if (AsksForParameterTypes)
        {
            var error = await Assert.That(() => DescribeAsync(sql)).ThrowsExactly<ParameterTypeException>();
            await Assert.That(error!.Names).IsNotEmpty();
        }
        else
        {
            await Assert.That((await DescribeAsync(sql)).Parameters.Count).IsEqualTo(2);
        }
        var query = await DescribeAsync(sql, ("x", "int"), ("y", "int"), ("unused", "int"));
        await Assert.That(string.Join(",", query.Parameters.Select(p => $"{p.Name}:{p.Type}"))).IsEqualTo("x:int,y:int");
    }

    [Test]
    public async Task Invalid_SQL_gives_the_message_of_the_database()
    {
        var error = await Assert.That(() => DescribeAsync("SELECT id, surname FROM ns_person")).ThrowsExactly<SqlRejectedException>();
        await Assert.That(error!.Message.ToLowerInvariant()).Contains("surname");
    }

    [Test]
    public async Task Nothing_is_executed()
    {
        string[] statements =
        [
            "DELETE FROM ns_person",
            "UPDATE ns_person SET age = 99",
            InsertReturningId,
            "DROP TABLE ns_person",
            "SELECT 1 AS a; COMMIT; DROP TABLE ns_person",
            "COMMIT; DELETE FROM ns_person",
            "/* /* */ DROP TABLE ns_person /* */ */",
            "-- x\rDROP TABLE ns_person",
            "TRUNCATE TABLE ns_person",
            "WITH c AS (SELECT 1 AS a) SELECT a FROM c; DELETE FROM ns_person",
            .. MoreStatements,
        ];
        foreach (var sql in statements)
        {
            // it may be refused, but it must not run
            try { await DescribeAsync(sql); } catch (SqlRejectedException) { } catch (SqlNotAnalyzedException) { }
            // nor through a parameter type, which becomes a part of the text
            try { await Database.DescribeAsync(Dialect("SELECT @x AS x FROM ns_person"), new Dictionary<string, string> { ["x"] = "int); DELETE FROM ns_person; --" }, None); } catch (NetsqlException) { }
            await Assert.That(Db.Sql("SELECT COUNT(*) FROM ns_person WHERE age = 42").AsScalar<int>()).IsEqualTo(1);
            await Assert.That(Db.Sql("SELECT COUNT(*) FROM ns_person").AsScalar<int>()).IsEqualTo(1);
        }
        if (!ReturnsRows) return;
        var insert = await DescribeAsync(InsertReturningId);
        await Assert.That(insert.Columns.Single().Name.ToLowerInvariant()).IsEqualTo("id");
    }

    protected virtual string IdType => "int";

    protected abstract string InsertReturningId { get; }

    /// <summary>Whether <see cref="InsertReturningId"/> gives a row.</summary>
    protected virtual bool ReturnsRows => true;

    /// <summary>Statements of this database that must not run.</summary>
    protected virtual IEnumerable<string> MoreStatements => [];

    /// <summary>
    /// Runs each query, on tables with and without rows, and looks for a NULL in a column that netsql calls not null.
    /// A database may refuse some of them.
    /// </summary>
    [Test]
    public async Task A_column_that_is_not_null_has_no_null()
    {
        string[] queries =
        [
            "SELECT id, first_name, last_name, age FROM ns_person",
            "SELECT * FROM ns_person",
            "SELECT id, id AS same FROM ns_view",
            "SELECT city, kind FROM ns_outer",
            "SELECT v.city, 1 AS one FROM ns_outer v",
            "SELECT a.city FROM ns_person p LEFT JOIN ns_address a ON a.person_id = p.id",
            "SELECT a.city, a.kind, p.id FROM ns_address a RIGHT JOIN ns_person p ON a.person_id = p.id",
            "SELECT a.city, p.id FROM ns_address a FULL JOIN ns_person p ON a.person_id = p.id",
            "SELECT s.city FROM ns_person p LEFT JOIN (SELECT person_id, city FROM ns_address) s ON s.person_id = p.id",
            "SELECT s.n FROM ns_person p LEFT JOIN (SELECT person_id, COUNT(*) AS n FROM ns_address GROUP BY person_id) s ON s.person_id = p.id",
            "SELECT x.city FROM (SELECT a.city FROM ns_person p LEFT JOIN ns_address a ON a.person_id = p.id) x",
            "WITH c AS (SELECT a.city FROM ns_person p LEFT JOIN ns_address a ON a.person_id = p.id) SELECT city FROM c",
            "SELECT id FROM ns_person UNION ALL SELECT double_age FROM ns_person",
            "SELECT id FROM ns_person UNION ALL SELECT NULL FROM ns_person",
            "SELECT double_age AS id FROM ns_person UNION SELECT id FROM ns_person",
            "SELECT COUNT(*) AS n FROM ns_person UNION ALL (SELECT double_age FROM ns_person)",
            "SELECT (SELECT city FROM ns_address WHERE person_id = -1) AS city FROM ns_person",
            "SELECT (SELECT COUNT(*) FROM ns_address) AS n FROM ns_person",
            "SELECT MAX(id) AS m, SUM(age) AS s, COUNT(*) AS n FROM ns_person WHERE id < 0",
            "SELECT id, MAX(age) AS m FROM ns_person WHERE id < 0",
            "SELECT first_name, COUNT(*) AS n FROM ns_person WHERE id < 0",
            "SELECT age, COUNT(*) AS n FROM ns_person GROUP BY age",
            "SELECT age, id, COUNT(*) AS n FROM ns_person GROUP BY ROLLUP (age, id)",
            "SELECT age, id, COUNT(*) AS n FROM ns_person GROUP BY CUBE (age, id)",
            "SELECT age, id FROM ns_person GROUP BY GROUPING SETS ((age), (id))",
            "SELECT age, id FROM ns_person GROUP BY age, id WITH ROLLUP",
            "SELECT COALESCE(double_age, 0) AS a, COALESCE(last_name, first_name) AS b, COALESCE(last_name, '') AS c FROM ns_person",
            "SELECT NULLIF(id, id) AS a, CASE WHEN id < 0 THEN 1 END AS b, CASE WHEN id < 0 THEN id ELSE double_age END AS c FROM ns_person",
            "SELECT LAG(id) OVER (ORDER BY id) AS a, ROW_NUMBER() OVER (ORDER BY id) AS b, SUM(id) OVER (ORDER BY id ROWS BETWEEN 2 PRECEDING AND 1 PRECEDING) AS c FROM ns_person",
            "SELECT id + double_age AS a, id + 1 AS b, UPPER(last_name) AS c FROM ns_person",
            "SELECT id / 0 AS a, CAST(first_name AS CHAR(30)) AS b, CAST('' AS CHAR(5)) AS c FROM ns_person",
            "SELECT p.*, a.* FROM ns_person p LEFT JOIN ns_address a ON a.person_id = p.id",
            "SELECT p.*, COUNT(*) OVER () AS n, a.city FROM ns_person p LEFT JOIN ns_address a ON a.person_id = p.id",
            .. MoreQueries,
        ];
        Db.Execute("CREATE VIEW ns_outer AS SELECT a.city, a.kind FROM ns_person p LEFT JOIN ns_address a ON a.person_id = p.id");
        var wrong = new List<string>();
        var refused = 0;
        foreach (var sql in queries)
        {
            QueryDescription query;
            try { query = await DescribeAsync(sql); }
            catch (NetsqlException e) when (e is SqlRejectedException or SqlNotAnalyzedException) { refused++; continue; }

            using var connection = CreateDb();
            using var command = connection.Connection.CreateCommand();
            command.CommandText = sql;
            try
            {
                using var reader = command.ExecuteReader();
                await Assert.That(reader.FieldCount).IsEqualTo(query.Columns.Count);
                while (reader.Read())
                    wrong.AddRange(query.Columns.Where((c, i) => c.Nullable is false && reader.IsDBNull(i)).Select(c => $"{c.Name} in {sql}"));
            }
            catch (System.Data.Common.DbException) { refused++; }
        }
        await Assert.That(string.Join("\n", wrong)).IsEqualTo("");
        await Assert.That(refused).IsLessThan(queries.Length / 3);
    }

    /// <summary>More queries for this database that give NULL where that is not obvious.</summary>
    protected virtual IEnumerable<string> MoreQueries => [];

    [Test]
    public async Task The_generated_record_reads_every_type_and_null()
    {
        var source = await RecordCommand.RunAsync(Database, RecordName, null, TypesQuery, new Dictionary<string, string>(), None);
        // this file has the same declaration, so the compiler has checked it and its mapper
        await Assert.That(await ThisDeclaration(RecordName)).IsEqualTo(source[source.IndexOf("[Map", StringComparison.Ordinal)..].Trim());

        var rows = ReadTypes();
        await Assert.That(rows.Count).IsEqualTo(2);
        await Assert.That(Values(rows[0])).IsEqualTo("VBool=True VShort=1 VLong=5000000000 VDecimal=1.5 VFloat=1.5 VDouble=1.5 VText=x VDate=2026-12-27 VTime=13:14:00 VDatetime=2026-12-27T00:00:00");
        await Assert.That(Values(rows[1])).IsEqualTo("");
    }

    /// <summary>The values that are not null, except those of the id, the guid and the bytes.</summary>
    private static string Values(object row) => string.Join(" ", row.GetType().GetProperties()
        .Where(p => p.Name is not ("Id" or "VGuid" or "VBytes" or "EqualityContract"))
        .Select(p => (p.Name, Value: p.GetValue(row)))
        .Where(p => p.Value is not null)
        .Select(p => $"{p.Name}={p.Value switch
        {
            DateTime { TimeOfDay.Ticks: 0 } d when p.Name == "VDate" => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            DateTime d => d.ToString("s", System.Globalization.CultureInfo.InvariantCulture),
            DateOnly d => d.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            TimeOnly t => t.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
            decimal d => d.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            var v => v,
        }}"));

    private static async Task<string> ThisDeclaration(string record)
    {
        // from bin/<configuration>/<framework>: a CI build replaces the path that [CallerFilePath] gives
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "NetsqlTest.cs");
        var text = (await File.ReadAllTextAsync(path)).ReplaceLineEndings("\n");
        var start = text.LastIndexOf("[MapFromDataRecord", text.IndexOf($"public partial record {record}(", StringComparison.Ordinal), StringComparison.Ordinal);
        return text[start..(text.IndexOf(");", start, StringComparison.Ordinal) + 2)];
    }

    [Test]
    public async Task Check_compares_SQL_and_a_type_with_the_database()
    {
        var type = new MappedType("Person", [new("Id", "id", true, WrongIdType, MappingName(WrongIdType)), new("LastName", "last_name", true), new("Email", "email", false)]);
        var result = await CheckCommand.RunAsync(Database, [new("A.cs", 1, "SELECT * FROM ns_person", type), new("A.cs", 2, "SELECT surname FROM ns_person", null), new("A.cs", 3, "SELECT id FROM ns_view", type)], ".", None);
        await Assert.That(string.Join(",", result.Problems.Select(p => $"{p.Line}:{p.Kind}")))
            .IsEqualTo(Database.TypeRules.Compares
                ? "1:column-type,1:nullable-column,1:missing-column,2:invalid-sql,3:column-type,3:missing-column,3:missing-column"
                : "1:nullable-column,1:missing-column,2:invalid-sql,3:missing-column,3:missing-column");
    }

    /// <summary>A type that cannot read the id.</summary>
    protected virtual Type WrongIdType => typeof(short);

    private static string MappingName(Type type) => type == typeof(short) ? "short" : type.Name;

    /// <summary>The database rejects a type it does not know, so this checks every name that ParameterType gives.</summary>
    [Test]
    [Arguments("first_name", "string")]
    [Arguments("age", "int")]
    [Arguments("age", "decimal")]
    public async Task Check_uses_the_parameter_types_of_the_code(string column, string type)
    {
        var sql = Dialect($"SELECT id FROM ns_person WHERE @p IS NULL OR {column} = @p");
        var result = await CheckCommand.RunAsync(Database, [new("A.cs", 1, sql, null, new Dictionary<string, string> { ["p"] = type })], ".", None);
        await Assert.That(CheckCommand.ToText(result)).StartsWith("1 SQL text checked, 0 problems, 0 not checked");
    }

    [Test]
    public async Task Every_parameter_type_is_a_type_of_the_database()
    {
        foreach (var type in new[] { "bool", "byte", "char", "short", "int", "long", "float", "double", "decimal", "string", "byte[]", "Guid", "DateTime", "DateTimeOffset", "DateOnly", "TimeOnly", "TimeSpan" })
        {
            if (!AsksForParameterTypes)
            {
                await Assert.That(Database.ParameterType(type)).IsNull();
                continue;
            }
            var query = await Database.DescribeAsync("SELECT @p AS p FROM ns_person", new Dictionary<string, string> { ["p"] = Database.ParameterType(type)! }, None);
            await Assert.That(query.Columns[0].CSharpType).IsNotNull();
        }
    }

    /// <summary>What <c>netsql query</c> shows for the first row of ns_types, without the Guid.</summary>
    protected virtual string ShownTypes => "1,true,1,5000000000,1.50,1.5,1.5,x,2026-12-27,13:14:00,2026-12-27 00:00:00,0x01";

    /// <summary>A query that Oracle and DB2 accept too.</summary>
    protected virtual string Third => "SELECT 1.0 / 3 AS third FROM ns_person";

    private async Task<(int ExitCode, string Out, string Err)> QueryAsync(params string[] args)
    {
        var output = new StringWriter();
        var errors = new StringWriter();
        var environment = new ToolEnvironment(name => name == DB2DriverFile.Variable ? null : ConnectionString, _ => { }, null, ".", Databases.Create);
        // with a decimal comma, which must not be in the output; it holds for this async method only
        System.Globalization.CultureInfo.CurrentCulture = new("nl-BE");
        var exitCode = await NetsqlCommandLine.RunAsync(["query", .. args, "--provider", provider], output, errors, environment);
        return (exitCode, output.ToString().ReplaceLineEndings("\n"), errors.ToString().ReplaceLineEndings("\n"));
    }

    [Test]
    public async Task Query_shows_rows_and_every_type()
    {
        var table = await QueryAsync("SELECT id, last_name FROM ns_person");
        await Assert.That((table.ExitCode, table.Out.ToLowerInvariant(), table.Err)).IsEqualTo((0, "id  last_name\n--  ---------\n 1  null\n(1 row)\n", ""));
        var types = await QueryAsync(TypesQuery.Replace(" v_guid,", "") + " ORDER BY id", "--csv");
        await Assert.That((types.ExitCode, types.Err)).IsEqualTo((0, ""));
        await Assert.That(types.Out.Split('\n')[1]).IsEqualTo(ShownTypes);
        await Assert.That(types.Out.Split('\n')[2]).IsEqualTo("2,,,,,,,,,,,");
        await Assert.That((await QueryAsync(Third, "--csv")).Out).Contains("\n0.333").Or.Contains("\n.333");
    }

    [Test]
    public async Task Query_changes_data_and_shows_an_error()
    {
        var changed = await QueryAsync("UPDATE ns_person SET last_name = 'Roe'");
        await Assert.That(changed).IsEqualTo((0, "", "(1 row affected)\n"));
        await Assert.That(Db.Sql("SELECT last_name FROM ns_person").AsScalar<string>()).IsEqualTo("Roe");
        var failed = await QueryAsync("SELECT nope FROM ns_person");
        await Assert.That((failed.ExitCode, failed.Out)).IsEqualTo((2, ""));
        await Assert.That(failed.Err).Contains("nope", StringComparison.OrdinalIgnoreCase);
        await Assert.That(failed.Err.TrimEnd('\n')).DoesNotContain("\n");
    }

    [Test]
    public async Task The_command_line_works_on_the_real_database()
    {
        var output = new StringWriter();
        var errors = new StringWriter();
        var environment = new ToolEnvironment(name => name == DB2DriverFile.Variable ? null : ConnectionString, _ => { }, null, ".", Databases.Create);
        var exitCode = await NetsqlCommandLine.RunAsync(["describe", "SELECT id FROM ns_person", "--provider", provider], output, errors, environment);
        await Assert.That((exitCode, errors.ToString())).IsEqualTo((0, ""));
        await Assert.That(output.ToString()).Contains("not null");
    }
}

[Property("Database", "SQLSERVER")]
[InheritsTests]
[ClassDataSource<DatabaseFixture<SqlServerDb>>(Shared = SharedType.PerClass)]
public class SqlServer(DatabaseFixture<SqlServerDb> fixture) : NetsqlTest<SqlServerDb>(fixture, ConnectionSettings.SqlServer)
{
    protected override string Ddl => """
        CREATE TABLE ns_person (id int IDENTITY PRIMARY KEY, first_name nvarchar(30) NOT NULL, last_name nvarchar(50) NULL, age int NOT NULL, double_age AS age * 2);
        CREATE TABLE ns_address (person_id int NOT NULL REFERENCES ns_person, kind int NOT NULL, city nvarchar(20) NOT NULL, PRIMARY KEY (kind, person_id));
        INSERT INTO ns_person (first_name, age) VALUES ('Jane', 42);
        CREATE TABLE ns_types (id int NOT NULL, v_bool bit, v_short smallint, v_long bigint, v_decimal decimal(9,2), v_float real, v_double float, v_text nvarchar(max), v_date date, v_time time, v_datetime datetime2, v_guid uniqueidentifier, v_bytes varbinary(10));
        INSERT INTO ns_types VALUES (1, 1, 1, 5000000000, 1.5, 1.5, 1.5, 'x', '2026-12-27', '13:14', '2026-12-27', NEWID(), 0x01);
        INSERT INTO ns_types (id) VALUES (2);
        GO
        CREATE VIEW ns_view AS SELECT id, last_name FROM ns_person
        """;

    protected override string InsertReturningId => "INSERT INTO ns_person (first_name, age) OUTPUT inserted.id VALUES ('x', 1)";

    [Test]
    // a column, and an aggregate over no rows
    [Arguments("SELECT last_name FROM ns_person", "last_name:yes")]
    [Arguments("SELECT TOP (1) p.last_name AS name, id FROM ns_person p", "name:yes,id:no")]
    [Arguments("SELECT SUM(age) AS n, MAX(id) m FROM ns_person", "n:yes,m:yes")]
    [Arguments("SELECT last_name FROM ns_person UNION ALL SELECT last_name FROM ns_person", "last_name:yes")]
    [Arguments("SELECT a FROM (SELECT last_name AS a FROM ns_person) x", "a:yes")]
    [Arguments("WITH c (a) AS (SELECT last_name FROM ns_person) SELECT a FROM c", "a:yes")]
    [Arguments("SELECT last_name FROM ns_person UNION ALL SELECT first_name AS last_name FROM ns_person", "last_name:yes")]
    [Arguments("SELECT CASE WHEN id > 1 THEN 1 END AS a, NULLIF(id, 1) AS b, LAG(id) OVER (ORDER BY id) AS c FROM ns_person", "a:yes,b:yes,c:yes")]
    // a part in parentheses, and one column with text
    [Arguments("SELECT COUNT(*) AS n FROM ns_person HAVING 1 = 0 UNION ALL (SELECT double_age FROM ns_person)", "n:yes")]
    [Arguments("SELECT COALESCE(double_age, 0) AS n FROM ns_person UNION ((SELECT double_age FROM ns_person))", "n:yes")]
    [Arguments("WITH c AS (SELECT id FROM ns_person) SELECT COUNT(*) AS n FROM c EXCEPT (SELECT double_age FROM ns_person)", "n:yes")]
    // never NULL, although SQL Server says it can be
    [Arguments("SELECT COUNT(*) AS n, COUNT_BIG(*) b, c = COUNT(DISTINCT age) FROM ns_person", "n:no,b:no,c:no")]
    [Arguments("SELECT *, COUNT(*) OVER () AS total, ROW_NUMBER() OVER (ORDER BY id) AS r FROM ns_address JOIN ns_person ON id = person_id", "person_id:no,kind:no,city:no,id:no,first_name:no,last_name:yes,age:no,double_age:yes,total:no,r:no")]
    [Arguments("SELECT COALESCE(SUM(age), 0) AS n, COALESCE(MAX(last_name), 'x') AS s FROM ns_person", "n:no,s:no")]
    [Arguments("DECLARE @x int = 1; SELECT COUNT(*) AS n FROM ns_person WHERE id = @x;", "n:no")]
    [Arguments("SET NOCOUNT ON SELECT COUNT(*) AS n FROM ns_person", "n:no")]
    [Arguments("WITH p AS (SELECT id FROM ns_person) SELECT COUNT(*) AS n FROM p", "n:no")]
    [Arguments("SELECT COUNT(*) AS n FROM ns_person UNION ALL SELECT COUNT(*) FROM ns_address", "n:no")]
    // not certain
    [Arguments("SELECT CAST(id AS bigint) AS n, age + 1 AS a, LEN(first_name) AS l FROM ns_person", "n:?,a:?,l:?")]
    [Arguments("SELECT age, SUM(id) AS n FROM ns_person GROUP BY age", "age:no,n:?")]
    [Arguments("SELECT COALESCE(last_name, first_name) AS n, (SELECT COUNT(*) FROM ns_address) AS c FROM ns_person", "n:?,c:?")]
    [Arguments("SELECT s.n FROM (SELECT COUNT(*) AS n FROM ns_person) s", "n:?")]
    [Arguments("SELECT * FROM (SELECT COUNT(*) AS n, MAX(last_name) m FROM ns_person) s", "n:?,m:?")]
    [Arguments("SELECT s.*, 1 AS b FROM (SELECT n = COUNT(*) FROM ns_person) s", "n:?,b:no")]
    [Arguments("WITH c AS (SELECT COUNT(*) AS n FROM ns_person) SELECT * FROM c", "n:?")]
    [Arguments("WITH c (i, n) AS (SELECT 1, COUNT(*) FROM ns_person) SELECT n FROM c", "n:?")]
    [Arguments("SELECT b FROM (SELECT a AS b FROM (SELECT COUNT(*) AS a FROM ns_person) x) y", "b:?")]
    [Arguments("SELECT CASE WHEN id > 1 THEN last_name ELSE 'x' END AS a, LAG(id, 1, 0) OVER (ORDER BY id) AS c FROM ns_person", "a:?,c:?")]
    [Arguments("SELECT id FROM ns_person UNION ALL SELECT COUNT(*) FROM ns_person", "id:?")]
    public async Task Nullability_of_an_expression_is_not_what_the_database_says(string sql, string expected)
        => await Assert.That(Nullability(await DescribeAsync(sql))).IsEqualTo(expected);

    [Test]
    [Arguments("SELECT COUNT(*) AS n FROM ns_person FOR JSON PATH")]
    [Arguments("SELECT COUNT(*) AS n FROM ns_person FOR XML PATH")]
    public async Task The_text_of_FOR_JSON_is_not_the_column_in_the_select_list(string sql)
        => await Assert.That((await DescribeAsync(sql)).Columns.Single().Nullable).IsTrue();

    [Test]
    public async Task Bytes_of_another_length_are_not_a_guid()
        => await Assert.That(() => Db.Sql("SELECT 0x01 AS Value").Single<Net.Code.ADONet.Tests.Integration.Data.ReadGuidValue>()).ThrowsExactly<FormatException>().WithMessageContaining("'Value'");

    [Test]
    public async Task A_repeated_parameter_gets_the_longest_length()
        => await Assert.That((await DescribeAsync("SELECT id FROM ns_person WHERE first_name = @n OR last_name = @n")).Parameters.Single().Type).IsEqualTo("nvarchar(50)");

    [Test]
    public async Task A_temporary_table_cannot_be_analysed()
        => await Assert.That(() => DescribeAsync("CREATE TABLE #t (a int); SELECT a FROM #t")).ThrowsExactly<SqlNotAnalyzedException>();
}

[Property("Database", "POSTGRESQL")]
[InheritsTests]
[ClassDataSource<DatabaseFixture<PostgreSqlDb>>(Shared = SharedType.PerClass)]
public class PostgreSql(DatabaseFixture<PostgreSqlDb> fixture) : NetsqlTest<PostgreSqlDb>(fixture, ConnectionSettings.PostgreSql)
{
    protected override string Ddl => """
        CREATE TABLE ns_person (id int GENERATED ALWAYS AS IDENTITY PRIMARY KEY, first_name varchar(30) NOT NULL, last_name text, age int NOT NULL, double_age int GENERATED ALWAYS AS (age * 2) STORED);
        CREATE TABLE ns_address (person_id int NOT NULL REFERENCES ns_person, kind int NOT NULL, city varchar(20) NOT NULL, PRIMARY KEY (kind, person_id));
        INSERT INTO ns_person (first_name, age) VALUES ('Jane', 42);
        CREATE TABLE ns_types (id int NOT NULL, v_bool boolean, v_short smallint, v_long bigint, v_decimal numeric(9,2), v_float real, v_double double precision, v_text text, v_date date, v_time time, v_datetime timestamp, v_guid uuid, v_bytes bytea);
        INSERT INTO ns_types VALUES (1, true, 1, 5000000000, 1.5, 1.5, 1.5, 'x', '2026-12-27', '13:14', '2026-12-27', gen_random_uuid(), '\x01');
        INSERT INTO ns_types (id) VALUES (2);
        CREATE VIEW ns_view AS SELECT id, last_name FROM ns_person
        """;

    protected override string InsertReturningId => "INSERT INTO ns_person (first_name, age) VALUES ('x', 1) RETURNING id";

    [Test]
    [Arguments("SELECT id FROM ns_person", "id:no")]
    [Arguments("SELECT s.id FROM (SELECT id FROM ns_person) s", "id:no")]
    [Arguments("SELECT p.id FROM ns_person p JOIN ns_address a ON a.person_id = p.id", "id:no")]
    // unknown: a view, an expression, a set operation, a grouping set, and any outer join
    [Arguments("SELECT id, last_name FROM ns_view", "id:?,last_name:?")]
    [Arguments("SELECT age + 1 AS n FROM ns_person", "n:?")]
    [Arguments("SELECT id FROM ns_person UNION ALL SELECT NULL", "id:?")]
    [Arguments("SELECT age FROM ns_person GROUP BY ROLLUP (age)", "age:?")]
    [Arguments("SELECT a.city FROM ns_address a RIGHT JOIN ns_person p ON a.person_id = p.id", "city:?")]
    [Arguments("SELECT a.city FROM ns_address a FULL JOIN ns_person p ON a.person_id = p.id", "city:?")]
    public async Task Not_null_only_when_it_is_certain(string sql, string expected)
        => await Assert.That(Nullability(await DescribeAsync(sql))).IsEqualTo(expected);

    [Test]
    public async Task Positional_parameters_cannot_be_analysed()
        => await Assert.That(() => DescribeAsync("SELECT id FROM ns_person WHERE id = $1")).ThrowsExactly<SqlNotAnalyzedException>();
}

/// <summary>SQLite in a file: netsql opens a connection of its own.</summary>
[Property("Database", "MSSQLITE")]
[InheritsTests]
[ClassDataSource<DatabaseFixture<MSSqLiteDb>>(Shared = SharedType.PerClass)]
public class Sqlite(DatabaseFixture<MSSqLiteDb> fixture) : NetsqlTest<MSSqLiteDb>(fixture, ConnectionSettings.Sqlite), IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"netsql-{Guid.NewGuid():N}.db");

    protected override string ConnectionString => $"Data Source={_file};Pooling=False";

    protected override IDb CreateDb()
    {
        var db = new Db(ConnectionString, Microsoft.Data.Sqlite.SqliteFactory.Instance);
        db.Connect();
        return db;
    }

    protected override string IntParameter => "unknown";

    protected override bool AsksForParameterTypes => false;

    protected override string IdType => "long";

    protected override string RecordName => nameof(SqliteTypes);

    // it stores a boolean as a number, and a date as the text that was inserted
    protected override string ShownTypes => "1,1,1,5000000000,1.5,1.5,1.5,x,2026-12-27,13:14,2026-12-27,0x01";

    protected override IReadOnlyList<object> ReadTypes() => [.. Db.Sql(TypesQuery + " ORDER BY id").AsEnumerable<SqliteTypes>()];

    protected override string Ddl => """
        CREATE TABLE ns_person (id integer PRIMARY KEY, first_name text NOT NULL, last_name text, age int NOT NULL, double_age int GENERATED ALWAYS AS (nullif(age, 41) * 2));
        CREATE TABLE ns_address (person_id int NOT NULL REFERENCES ns_person, kind int NOT NULL, city text NOT NULL, PRIMARY KEY (kind, person_id));
        INSERT INTO ns_person (first_name, age) VALUES ('Jane', 42);
        CREATE TABLE ns_types (id integer NOT NULL, v_bool boolean, v_short smallint, v_long bigint, v_decimal decimal(9,2), v_float real, v_double double, v_text text, v_date date, v_time time, v_datetime datetime, v_guid guid, v_bytes blob);
        INSERT INTO ns_types VALUES (1, 1, 1, 5000000000, 1.5, 1.5, 1.5, 'x', '2026-12-27', '13:14', '2026-12-27', '6f9619ff-8b86-d011-b42d-00cf4fc964ff', x'01');
        INSERT INTO ns_types (id) VALUES (2);
        CREATE VIEW ns_view AS SELECT id, last_name FROM ns_person
        """;

    protected override string InsertReturningId => "INSERT INTO ns_person (first_name, age) VALUES ('x', 1) RETURNING id";

    protected override IEnumerable<string> MoreStatements => ["PRAGMA user_version = 7; DELETE FROM ns_person", "PRAGMA journal_mode = WAL", "ATTACH 'netsql-attached.db' AS other", "VACUUM INTO 'netsql-attached.db'"];

    protected override IEnumerable<string> MoreQueries =>
    [
        "SELECT id, code FROM loose",
        "SELECT id FROM (SELECT id FROM ns_person UNION ALL SELECT NULL)",
        "SELECT \"city\" FROM \"ns_outer\"",
        "SELECT [city] FROM [ns_outer]",
        "SELECT city FROM 'ns_outer'",
        "SELECT iif(id < 0, 1, NULL) AS a, count(last_name) AS b, total(age) AS c FROM ns_person",
        "SELECT city FROM ns_person NATURAL LEFT JOIN ns_address",
    ];

    [Before(Test)]
    public void AddLooseTable() => Db?.Execute("CREATE TABLE loose (id int PRIMARY KEY, code text, UNIQUE (code)); INSERT INTO loose VALUES (NULL, NULL)");

    [Test]
    [Arguments("SELECT id, first_name, last_name FROM ns_person", "id:no,first_name:no,last_name:yes")]
    [Arguments("SELECT p.id, a.city FROM ns_person p JOIN ns_address a ON a.person_id = p.id", "id:no,city:no")]
    [Arguments("SELECT COUNT(*) AS n, MAX(id) AS m FROM ns_person", "n:no,m:yes")]
    [Arguments("SELECT age, COUNT(*) AS n FROM ns_person GROUP BY age", "age:no,n:no")]
    [Arguments("INSERT INTO ns_person (first_name, age) VALUES ('x', 1) RETURNING id, last_name", "id:no,last_name:yes")]
    // unknown: a primary key that accepts NULL, a view, a union, a subquery, and an expression
    [Arguments("SELECT id FROM loose", "id:?")]
    [Arguments("SELECT id, last_name FROM ns_view", "id:?,last_name:yes")]
    [Arguments("SELECT id FROM ns_person UNION ALL SELECT NULL", "id:?")]
    [Arguments("SELECT s.id FROM (SELECT id FROM ns_person) s", "id:?")]
    [Arguments("SELECT age + 1 AS n FROM ns_person", "n:?")]
    public async Task Not_null_only_when_it_is_certain(string sql, string expected)
        => await Assert.That(Nullability(await DescribeAsync(sql))).IsEqualTo(expected);

    [Test]
    [Arguments("SELECT COUNT(*) AS x FROM ns_person", "INTEGER:long")]
    [Arguments("SELECT CAST(age AS bigint) AS x FROM ns_person", "BIGINT:long")]
    [Arguments("SELECT 'a' AS x", "TEXT:string")]
    [Arguments("SELECT 1.5 AS x", "REAL:double")]
    [Arguments("SELECT ROW_NUMBER() OVER (ORDER BY id) AS x FROM ns_person", "INTEGER:long")]
    [Arguments("SELECT COUNT(*) + 1.5 AS x FROM ns_person", "unknown:")]
    [Arguments("SELECT age + 1 AS x FROM ns_person", "unknown:")]
    public async Task The_type_of_an_expression_only_when_the_text_shows_it(string sql, string expected)
    {
        var column = (await DescribeAsync(sql)).Columns.Single();
        await Assert.That($"{column.Type}:{column.CSharpType}").IsEqualTo(expected);
    }

    [Test]
    public async Task Parameters_keep_their_name_and_a_statement_later_can_have_one()
    {
        var query = await DescribeAsync("UPDATE ns_person SET age = $age WHERE id = :id; SELECT id FROM ns_person WHERE id = @other -- the end\n;");
        await Assert.That(string.Join(",", query.Parameters.Select(p => p.Name))).IsEqualTo("age,id,other");
        await Assert.That(query.Columns.Single().Name).IsEqualTo("id");
    }

    [Test]
    [Arguments("PRAGMA table_info(ns_person)")]
    [Arguments("CREATE TABLE t (a int); INSERT INTO t VALUES (1)")]
    [Arguments("SELECT my_function(id) FROM ns_person")]
    public async Task What_cannot_be_analysed_is_not_called_wrong(string sql)
        => await Assert.That(() => DescribeAsync(sql)).ThrowsExactly<SqlNotAnalyzedException>();

    [Test]
    public async Task A_file_that_does_not_exist_is_not_created()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"netsql-{Guid.NewGuid():N}.db");
        var database = Databases.Create(ConnectionSettings.Read(_ => $"Data Source={missing};Mode=ReadWriteCreate", null, "sqlite"));
        var error = await Assert.That(() => database.GetTablesAsync(None)).ThrowsExactly<NetsqlException>();
        await Assert.That(error!.Message).DoesNotContain(missing);
        await Assert.That(File.Exists(missing)).IsFalse();
    }

    public void Dispose()
    {
        File.Delete(_file);
        GC.SuppressFinalize(this);
    }
}

[Property("Database", "MYSQL")]
[InheritsTests]
[ClassDataSource<DatabaseFixture<MySqlDb>>(Shared = SharedType.PerClass)]
public class MySql(DatabaseFixture<MySqlDb> fixture) : NetsqlTest<MySqlDb>(fixture, ConnectionSettings.MySql)
{
    protected override string IntParameter => "bigint";

    protected override bool AsksForParameterTypes => false;

    protected override string Ddl => """
        CREATE TABLE ns_person (id int AUTO_INCREMENT PRIMARY KEY, first_name varchar(30) NOT NULL, last_name varchar(50), age int NOT NULL, double_age int GENERATED ALWAYS AS (nullif(age, 41) * 2))
        GO
        CREATE TABLE ns_address (person_id int NOT NULL, kind int NOT NULL, city varchar(20) NOT NULL, PRIMARY KEY (kind, person_id), FOREIGN KEY (person_id) REFERENCES ns_person (id))
        GO
        INSERT INTO ns_person (first_name, age) VALUES ('Jane', 42)
        GO
        CREATE TABLE ns_types (id int NOT NULL, v_bool tinyint(1), v_short smallint, v_long bigint, v_decimal decimal(9,2), v_float float, v_double double, v_text text, v_date date, v_time time, v_datetime datetime, v_guid char(36), v_bytes varbinary(10))
        GO
        INSERT INTO ns_types VALUES (1, 1, 1, 5000000000, 1.5, 1.5, 1.5, 'x', '2026-12-27', '13:14', '2026-12-27', UUID(), 0x01)
        GO
        INSERT INTO ns_types (id) VALUES (2)
        GO
        CREATE VIEW ns_view AS SELECT id, last_name FROM ns_person
        """;

    protected override string InsertReturningId => "INSERT INTO ns_person (first_name, age) VALUES ('x', 1); SELECT LAST_INSERT_ID() AS id";

    protected override IEnumerable<string> MoreStatements => ["/*! DROP TABLE ns_person */", "# x\nDROP TABLE ns_person", "SET @a = 1; DELETE FROM ns_person", "SELECT 'it\\'s'; DELETE FROM ns_person"];

    protected override IEnumerable<string> MoreQueries =>
    [
        "SELECT 'it\\'s' AS a, last_name AS b, COUNT(*) AS c FROM ns_person GROUP BY last_name WITH ROLLUP",
        "SELECT IF(id < 0, 1, NULL) AS a, CAST('x' AS date) AS b, CONCAT(first_name, last_name) AS c FROM ns_person",
        "SELECT id DIV 0 AS a, 1 % 0 AS b, INET_ATON('x') AS c FROM ns_person",
    ];

    [Test]
    [Arguments("SELECT id, first_name, last_name FROM ns_person", "id:no,first_name:no,last_name:yes")]
    [Arguments("SELECT id FROM ns_view", "id:no")]
    [Arguments("SELECT COUNT(*) AS n, MAX(id) AS m FROM ns_person", "n:no,m:yes")]
    [Arguments("SELECT age FROM ns_person GROUP BY age WITH ROLLUP", "age:yes")]
    [Arguments("SELECT id FROM ns_person UNION ALL SELECT NULL", "id:yes")]
    [Arguments("SELECT UPPER(last_name) AS n FROM ns_person", "n:?")]
    public async Task Not_null_only_when_it_is_certain(string sql, string expected)
        => await Assert.That(Nullability(await DescribeAsync(sql))).IsEqualTo(expected);

    [Test]
    public async Task Types_have_their_name()
    {
        Db.Execute("CREATE TABLE ns_outer_types (a int unsigned, b tinyint unsigned, c bigint unsigned, d decimal(9,2) unsigned, e char(3), f varchar(20), g json, h enum('x','y'), i year, j longtext, k blob, l binary(16), m bit(1), n timestamp, o mediumint, p tinyint, q decimal(5,0), r set('x'))");
        try
        {
            var types = (await DescribeAsync("SELECT * FROM ns_outer_types")).Columns.Select(c => $"{c.Type}:{c.CSharpType}");
            await Assert.That(string.Join(", ", types)).IsEqualTo("int unsigned:long, tinyint unsigned:byte, bigint unsigned:decimal, decimal(9,2) unsigned:decimal, char(3):string, varchar(20):string, json:string, enum:string, year:int, text:string, blob:byte[], binary(16):byte[], bit(1):bool, timestamp:DateTime, mediumint:int, tinyint:short, decimal(5,0):decimal, set:string");
        }
        finally
        {
            Db.Execute("DROP TABLE ns_outer_types");
        }
    }

    [Test]
    public async Task A_temporary_table_cannot_be_analysed()
        => await Assert.That(() => DescribeAsync("CREATE TEMPORARY TABLE t (a int); SELECT a FROM t")).ThrowsExactly<SqlNotAnalyzedException>();

    [Test]
    public async Task A_user_variable_cannot_be_analysed()
        => await Assert.That(() => DescribeAsync("SET @row = 0; SELECT @row := @row + 1 AS r, id FROM ns_person WHERE age = @age")).ThrowsExactly<SqlNotAnalyzedException>();

    [Test]
    public async Task Each_parameter_has_its_own_type()
        => await Assert.That((await DescribeAsync("SELECT id FROM ns_person WHERE age = @age AND last_name = @name")).Parameters.Select(p => $"{p.Name}:{p.Type}")).IsEquivalentTo(["age:bigint", "name:varchar"]);
}

[Property("Database", "ORACLE")]
[InheritsTests]
[ClassDataSource<DatabaseFixture<OracleDb>>(Shared = SharedType.PerClass)]
public class Oracle(DatabaseFixture<OracleDb> fixture) : NetsqlTest<OracleDb>(fixture, ConnectionSettings.Oracle)
{
    protected override string Dialect(string sql) => sql.Replace('@', ':');

    protected override string IntParameter => "unknown";

    protected override bool AsksForParameterTypes => false;

    // one numeric type: only another kind of type is wrong
    protected override Type WrongIdType => typeof(Guid);

    protected override string RecordName => nameof(OracleTypes);

    // its DATE has a time
    protected override string ShownTypes => "1,true,1,5000000000,1.5,1.5,1.5,x,2026-12-27 00:00:00,13:14:00,2026-12-27 00:00:00,0x01";

    protected override IReadOnlyList<object> ReadTypes() => [.. Db.Sql(TypesQuery + " ORDER BY id").AsEnumerable<OracleTypes>()];

    protected override string Ddl => """
        CREATE TABLE ns_person (id number(9) GENERATED ALWAYS AS IDENTITY PRIMARY KEY, first_name varchar2(30) NOT NULL, last_name varchar2(50), age number(9) NOT NULL, double_age number(9) GENERATED ALWAYS AS (nullif(age, 41) * 2))
        GO
        CREATE TABLE ns_address (person_id number(9) NOT NULL REFERENCES ns_person, kind number(9) NOT NULL, city varchar2(20) NOT NULL, PRIMARY KEY (kind, person_id))
        GO
        INSERT INTO ns_person (first_name, age) VALUES ('Jane', 42)
        GO
        CREATE TABLE ns_types (id number(9) NOT NULL, v_bool boolean, v_short number(4), v_long number(18), v_decimal number(9,2), v_float binary_float, v_double binary_double, v_text clob, v_date date, v_time interval day to second, v_datetime timestamp, v_guid raw(16), v_bytes blob)
        GO
        INSERT INTO ns_types VALUES (1, true, 1, 5000000000, 1.5, 1.5, 1.5, 'x', DATE '2026-12-27', INTERVAL '0 13:14:00' DAY TO SECOND, TIMESTAMP '2026-12-27 00:00:00', SYS_GUID(), HEXTORAW('01'))
        GO
        INSERT INTO ns_types (id) VALUES (2)
        GO
        CREATE VIEW ns_view AS SELECT id, last_name FROM ns_person
        """;

    protected override string InsertReturningId => "INSERT INTO ns_person (first_name, age) VALUES ('x', 1) RETURNING id INTO :id";

    protected override bool ReturnsRows => false;

    protected override IEnumerable<string> MoreStatements =>
    [
        "/* /* */ DROP TABLE ns_person /* */ */ SELECT 1 FROM dual",
        "BEGIN DELETE FROM ns_person; COMMIT; END;",
        "BEGIN EXECUTE IMMEDIATE 'DROP TABLE ns_person'; END;",
        "\u00a0DROP TABLE ns_person",
        "-- x\u2028DROP TABLE ns_person",
        "WITH FUNCTION f RETURN number IS PRAGMA AUTONOMOUS_TRANSACTION; BEGIN DELETE FROM ns_person; COMMIT; RETURN 1; END; SELECT f() FROM dual",
    ];

    protected override IEnumerable<string> MoreQueries =>
    [
        "SELECT a.city FROM ns_person p, ns_address a WHERE a.person_id (+) = p.id",
        "SELECT COALESCE(last_name, '') AS a, NVL(last_name, '') AS b, '' AS c, first_name || last_name AS d FROM ns_person",
        "SELECT COALESCE(last_name, CAST('' AS varchar2(5))) AS a, 'x' AS b FROM ns_person",
        "SELECT TRIM(' ') AS a, REPLACE('x', 'x') AS b, SUBSTR(first_name, 99) AS c, DECODE(id, -1, 1) AS d FROM ns_person",
    ];

    [Test]
    [Arguments("SELECT id, first_name, last_name FROM ns_person", "id:no,first_name:no,last_name:yes")]
    [Arguments("SELECT p.id, a.city FROM ns_person p JOIN ns_address a ON a.person_id = p.id", "id:no,city:no")]
    [Arguments("SELECT COUNT(*) AS n, MAX(id) AS m FROM ns_person", "n:no,m:yes")]
    [Arguments("SELECT age FROM ns_person GROUP BY ROLLUP (age)", "age:?")]
    [Arguments("SELECT COALESCE(last_name, 'x') AS a, COALESCE(last_name, '') AS b FROM ns_person", "a:?,b:?")]
    public async Task Not_null_only_when_it_is_certain(string sql, string expected)
        => await Assert.That(Nullability(await DescribeAsync(sql))).IsEqualTo(expected);

    [Test]
    [Arguments("CREATE TABLE t (a number)")]
    [Arguments("ALTER SESSION SET NLS_LANGUAGE = 'DUTCH'")]
    public async Task DDL_is_not_analysed(string sql)
        => await Assert.That(() => DescribeAsync(sql)).ThrowsExactly<SqlNotAnalyzedException>();

    [Test]
    public async Task Statements_have_parameters_also_after_INTO()
    {
        var query = await DescribeAsync("INSERT INTO ns_person (first_name, age) VALUES (:name, :age) RETURNING id INTO :id");
        await Assert.That(string.Join(",", query.Parameters.Select(p => p.Name))).IsEqualTo("name,age,id");
    }

    [Test]
    public async Task An_error_in_PL_SQL_says_what_it_is()
        => await Assert.That((await Assert.That(() => DescribeAsync("BEGIN nope; END;")).ThrowsExactly<SqlRejectedException>())!.Message).Contains("PLS-00201");

    [Test]
    public async Task An_error_is_one_line_without_the_tool_in_it()
    {
        var error = await Assert.That(() => DescribeAsync("SELECT surname FROM ns_person")).ThrowsExactly<SqlRejectedException>();
        await Assert.That(error!.Message).StartsWith("ORA-00904").And.DoesNotContain("DBMS_SQL").And.DoesNotContain("\n");
    }
}

[Property("Database", "DB2")]
[InheritsTests]
[ClassDataSource<DatabaseFixture<DB2Db>>(Shared = SharedType.PerClass)]
public class DB2(DatabaseFixture<DB2Db> fixture) : NetsqlTest<DB2Db>(fixture, ConnectionSettings.DB2)
{
    protected override string IntParameter => "unknown";

    // DB2 has no DROP VIEW IF EXISTS
    protected override void DropView(string name)
    {
        if (Db.Sql($"SELECT COUNT(*) FROM SYSCAT.VIEWS WHERE VIEWNAME = '{name.ToUpperInvariant()}' AND VIEWSCHEMA = CURRENT SCHEMA").AsScalar<int>() > 0) Db.Execute($"DROP VIEW {name}");
    }

    // in a comparison, DB2 takes text
    protected override string UntypedParameters => "SELECT @x AS x, @y AS y FROM ns_person";

    protected override string RecordName => nameof(DB2Types);

    protected override IReadOnlyList<object> ReadTypes() => [.. Db.Sql(TypesQuery + " ORDER BY id").AsEnumerable<DB2Types>()];

    protected override string Ddl => """
        CREATE TABLE ns_person (id int NOT NULL GENERATED ALWAYS AS IDENTITY PRIMARY KEY, first_name varchar(30) NOT NULL, last_name varchar(50), age int NOT NULL, double_age int GENERATED ALWAYS AS (nullif(age, 41) * 2))
        GO
        CREATE TABLE ns_address (person_id int NOT NULL REFERENCES ns_person, kind int NOT NULL, city varchar(20) NOT NULL, PRIMARY KEY (kind, person_id))
        GO
        INSERT INTO ns_person (first_name, age) VALUES ('Jane', 42)
        GO
        CREATE TABLE ns_types (id int NOT NULL, v_bool boolean, v_short smallint, v_long bigint, v_decimal decimal(9,2), v_float real, v_double double, v_text clob(1000), v_date date, v_time time, v_datetime timestamp, v_guid char(16) for bit data, v_bytes varbinary(10))
        GO
        INSERT INTO ns_types VALUES (1, true, 1, 5000000000, 1.5, 1.5, 1.5, 'x', '2026-12-27', '13:14:00', '2026-12-27 00:00:00', GENERATE_UNIQUE() || x'010203', BX'01')
        GO
        INSERT INTO ns_types (id) VALUES (2)
        GO
        CREATE VIEW ns_view AS SELECT id, last_name FROM ns_person
        """;

    protected override string InsertReturningId => "SELECT id FROM FINAL TABLE (INSERT INTO ns_person (first_name, age) VALUES ('x', 1))";

    protected override IEnumerable<string> MoreStatements => ["TRUNCATE TABLE ns_person IMMEDIATE", "BEGIN DELETE FROM ns_person; COMMIT; END", "CALL SYSPROC.ADMIN_CMD('DESCRIBE TABLE ns_person')"];

    [Test]
    [Arguments("SELECT id, first_name, last_name FROM ns_person", "id:no,first_name:no,last_name:yes")]
    [Arguments("SELECT COUNT(*) AS n, MAX(id) AS m FROM ns_person", "n:no,m:yes")]
    [Arguments("SELECT age, SUM(id) AS n FROM ns_person GROUP BY age", "age:no,n:?")]
    public async Task Not_null_only_when_it_is_certain(string sql, string expected)
        => await Assert.That(Nullability(await DescribeAsync(sql))).IsEqualTo(expected);
}
