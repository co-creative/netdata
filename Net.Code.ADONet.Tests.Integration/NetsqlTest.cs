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

    [Before(Test)]
    public void Initialize()
    {
        fixture.EnsureCreated();
        var required = (Environment.GetEnvironmentVariable("YADAL_REQUIRE_DATABASES") ?? "").Split(',', StringSplitOptions.TrimEntries);
        if (!fixture.IsAvailable && required.Contains(fixture.Target.Name, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{fixture.Target.Name} is required but not reachable", fixture.ConnectionFailureException);
        Skip.Unless(fixture.IsAvailable, fixture.ConnectionFailureException?.Message ?? "");
        Db = fixture.CreateDb(NullLogger.Instance);
        Drop();
        foreach (var statement in Ddl.Split("GO")) Db.Execute(statement);
        Database = Databases.Create(ConnectionSettings.Read(_ => fixture.ConnectionString, null, provider));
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
        foreach (var statement in new[] { "DROP VIEW IF EXISTS ns_view", "DROP TABLE IF EXISTS ns_address", "DROP TABLE IF EXISTS ns_person", "DROP TABLE IF EXISTS ns_types" })
            Db.Execute(statement);
    }

    private protected Task<QueryDescription> DescribeAsync(string sql, params (string Name, string Type)[] types)
        => DescribeCommand.RunAsync(Database, sql, types.ToDictionary(t => t.Name, t => t.Type), None);

    private protected static string Nullability(QueryDescription query)
        => string.Join(",", query.Columns.Select(c => $"{c.Name}:{c.Nullable switch { true => "yes", false => "no", null => "?" }}"));

    [Test]
    public async Task Schema_has_tables_views_generated_columns_and_keys_and_is_the_same_twice()
    {
        var schema = await SchemaCommand.RunAsync(Database, ["ns_*"], None);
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

    [Test]
    public async Task Describe_gives_parameters_columns_and_nullability()
    {
        var query = await DescribeAsync("SELECT id, last_name FROM ns_person WHERE age >= @age");
        await Assert.That(query.Parameters.Single().Name).IsEqualTo("age");
        await Assert.That(query.Parameters.Single().Type).StartsWith("int");
        await Assert.That(Nullability(query)).IsEqualTo("id:no,last_name:yes");
        await Assert.That(query.Columns[0].CSharpType).IsEqualTo("int");
    }

    [Test]
    public async Task The_nullable_side_of_an_outer_join_is_not_reported_as_not_null()
    {
        var query = await DescribeAsync("SELECT p.id, a.city FROM ns_person p LEFT JOIN ns_address a ON a.person_id = p.id");
        await Assert.That(query.Columns.Single(c => c.Name == "city").Nullable).IsNotEqualTo(false);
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
        const string sql = "SELECT id FROM ns_person WHERE @x IS NULL OR @x = @y";
        var error = await Assert.That(() => DescribeAsync(sql)).ThrowsExactly<ParameterTypeException>();
        await Assert.That(error!.Names).IsNotEmpty();
        var query = await DescribeAsync(sql, ("x", "int"), ("y", "int"), ("unused", "int"));
        await Assert.That(string.Join(",", query.Parameters.Select(p => $"{p.Name}:{p.Type}"))).IsEqualTo("x:int,y:int");
    }

    [Test]
    public async Task Invalid_SQL_gives_the_message_of_the_database()
    {
        var error = await Assert.That(() => DescribeAsync("SELECT id, surname FROM ns_person")).ThrowsExactly<SqlRejectedException>();
        await Assert.That(error!.Message).Contains("surname");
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
        ];
        foreach (var sql in statements)
        {
            // it may be refused, but it must not run
            try { await DescribeAsync(sql); } catch (SqlRejectedException) { } catch (SqlNotAnalyzedException) { }
            // nor through a parameter type, which becomes a part of the text
            try { await Database.DescribeAsync("SELECT @x AS x", new Dictionary<string, string> { ["x"] = "int); DELETE FROM ns_person; --" }, None); } catch (NetsqlException) { }
            await Assert.That(Db.Sql("SELECT COUNT(*) FROM ns_person WHERE age = 42").AsScalar<int>()).IsEqualTo(1);
            await Assert.That(Db.Sql("SELECT COUNT(*) FROM ns_person").AsScalar<int>()).IsEqualTo(1);
        }
        var insert = await DescribeAsync(InsertReturningId);
        await Assert.That(insert.Columns.Single().Name).IsEqualTo("id");
    }

    protected abstract string InsertReturningId { get; }

    [Test]
    public async Task The_generated_record_reads_every_type_and_null()
    {
        var source = await RecordCommand.RunAsync(Database, nameof(AllTypes), null, TypesQuery, new Dictionary<string, string>(), None);
        // this file has the same declaration, so the compiler has checked it and its mapper
        await Assert.That(await ThisDeclaration()).IsEqualTo(source[source.IndexOf("[Map", StringComparison.Ordinal)..].Trim());

        var rows = Db.Sql(TypesQuery + " ORDER BY id").AsEnumerable<AllTypes>().ToList();
        await Assert.That(rows.Count).IsEqualTo(2);
        await Assert.That((rows[0].VBool, rows[0].VLong, rows[0].VDecimal, rows[0].VText, rows[0].VDate, rows[0].VTime)).IsEqualTo((true, 5_000_000_000, 1.5m, "x", new DateOnly(2026, 12, 27), new TimeOnly(13, 14)));
        await Assert.That(rows[1]).IsEqualTo(new AllTypes(2, null, null, null, null, null, null, null, null, null, null, null, null));
    }

    private static async Task<string> ThisDeclaration()
    {
        // from bin/<configuration>/<framework>: a CI build replaces the path that [CallerFilePath] gives
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "NetsqlTest.cs");
        var text = (await File.ReadAllTextAsync(path)).ReplaceLineEndings("\n");
        var start = text.IndexOf("[MapFromDataRecord(", StringComparison.Ordinal);
        return text[start..(text.IndexOf(");", start, StringComparison.Ordinal) + 2)];
    }

    [Test]
    public async Task Check_compares_SQL_and_a_type_with_the_database()
    {
        var type = new MappedType("Person", [new("Id", "id", true, typeof(short), "short"), new("LastName", "last_name", true), new("Email", "email", false)]);
        var result = await CheckCommand.RunAsync(Database, [new("A.cs", 1, "SELECT * FROM ns_person", type), new("A.cs", 2, "SELECT surname FROM ns_person", null), new("A.cs", 3, "SELECT id FROM ns_view", type)], ".", None);
        await Assert.That(string.Join(",", result.Problems.Select(p => $"{p.Line}:{p.Kind}")))
            .IsEqualTo("1:column-type,1:nullable-column,1:missing-column,2:invalid-sql,3:column-type,3:missing-column,3:missing-column");
    }

    /// <summary>The database rejects a type it does not know, so this checks every name that ParameterType gives.</summary>
    [Test]
    [Arguments("first_name", "string")]
    [Arguments("age", "int")]
    [Arguments("age", "decimal")]
    public async Task Check_uses_the_parameter_types_of_the_code(string column, string type)
    {
        var sql = $"SELECT id FROM ns_person WHERE @p IS NULL OR {column} = @p";
        var result = await CheckCommand.RunAsync(Database, [new("A.cs", 1, sql, null, new Dictionary<string, string> { ["p"] = type })], ".", None);
        await Assert.That(CheckCommand.ToText(result)).StartsWith("1 SQL text checked, 0 problems, 0 not checked");
    }

    [Test]
    public async Task Every_parameter_type_is_a_type_of_the_database()
    {
        foreach (var type in new[] { "bool", "byte", "char", "short", "int", "long", "float", "double", "decimal", "string", "byte[]", "Guid", "DateTime", "DateTimeOffset", "DateOnly", "TimeOnly", "TimeSpan" })
        {
            var query = await Database.DescribeAsync("SELECT @p AS p", new Dictionary<string, string> { ["p"] = Database.ParameterType(type)! }, None);
            await Assert.That(query.Columns[0].CSharpType).IsNotNull();
        }
    }

    [Test]
    public async Task The_command_line_works_on_the_real_database()
    {
        var output = new StringWriter();
        var errors = new StringWriter();
        var environment = new ToolEnvironment(_ => fixture.ConnectionString, _ => { }, null, ".", Databases.Create);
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
