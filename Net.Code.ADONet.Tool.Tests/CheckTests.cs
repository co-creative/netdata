using System.Text.Json;

using Net.Code.ADONet.Tool.Commands;
using Net.Code.ADONet.Tool.Database;

namespace Net.Code.ADONet.Tool.Tests;

public class CheckTests
{
    private readonly Netsql _netsql = new();

    public CheckTests() => _netsql.Database.Answer = sql =>
        sql.Contains("Surname", StringComparison.Ordinal) ? throw new SqlRejectedException("Invalid column name 'Surname'.")
        : sql.Contains('#', StringComparison.Ordinal) ? throw new SqlNotAnalyzedException("The SQL uses a temporary table.")
        : sql.Contains("@odd", StringComparison.Ordinal) ? throw new ParameterTypeException(["odd"])
        : FakeDatabase.Columns(new("ID", "int", "int", null), new("Name", "nvarchar(50)", "string", true));

    [Test]
    public async Task Problems_and_unchecked_SQL_are_listed_with_file_and_line()
    {
        using var sample = await SampleProject.CreateAsync("""
            db.Sql("SELECT Id, Surname FROM Person").AsNonQuery();
            db.Sql(Queries.People).AsEnumerable<Person>().ToList();
            db.Sql(query).AsNonQuery();
            db.Sql("SELECT Id FROM #t").AsNonQuery();
            db.Sql("SELECT @odd").WithParameter("odd", 1).AsScalar();
            db.Sql(Queries.People).AsEnumerable(r => r.GetInt32(0)).ToList();
            """);
        _netsql.Folder = sample.Folder;
        var result = await _netsql.RunAsync("check");
        await Assert.That(result.Err).IsEqualTo("");
        await Assert.That(result.ExitCode).IsEqualTo(1);
        // Id: the nullability is unknown, which is no problem
        await Assert.That(result.Out).IsEqualTo("""
            Code.cs(5): The database rejects the SQL: Invalid column name 'Surname'.
            Code.cs(6): Column 'Name' can be NULL, but Person.Name is not nullable.
            Code.cs(6): Person maps column 'Email', which the query does not return.

            3 SQL texts checked, 3 problems, 3 not checked
              not checked: Code.cs(7): The SQL is not constant.
              not checked: Code.cs(8): The SQL uses a temporary table.
              not checked: Code.cs(9): The database cannot deduce the type of parameter 'odd'.

            """.ReplaceLineEndings("\n"));
        // the same text is described once
        await Assert.That(_netsql.Database.Described.Count).IsEqualTo(4);

        // without problems the exit code is 0, although one text is not checked; the changed file is read again
        await sample.WriteAsync("db.Sql(query).AsNonQuery();");
        _netsql.Variables["NETSQL_CONNECTION"] = "Server=x";
        result = await _netsql.RunAsync("check", sample.ProjectFile, "--json");
        await Assert.That(result.ExitCode).IsEqualTo(0);
        var json = JsonDocument.Parse(result.Out).RootElement;
        await Assert.That(json.GetProperty("problems").GetArrayLength()).IsEqualTo(0);
        await Assert.That(json.GetProperty("notChecked")[0].GetProperty("kind").GetString()).IsEqualTo(CheckCommand.NotConstant);

        // code that does not compile can hide a call
        await sample.WriteAsync("db.Sql(\"SELECT 1\").AsNothing();");
        _netsql.Variables["NETSQL_CONNECTION"] = "Server=x";
        result = await _netsql.RunAsync("check");
        await CommandLineTests.AssertFails(result);
        await Assert.That(result.Err).Contains("does not compile").And.Contains("Code.cs(5");
    }

    [Test]
    public async Task Column_types_and_the_parameter_types_of_the_code_are_used()
    {
        _netsql.Database.Answer = sql => sql.Contains("@name", StringComparison.Ordinal) && _netsql.Database.Described[^1].Types.Count == 0
            ? throw new ParameterTypeException(["name"])
            : FakeDatabase.Columns(new("Id", "bigint", "long", false), new("Name", "int", "int", false), new("Email", "geography", null, false));
        using var sample = await SampleProject.CreateAsync("""
            var name = "x";
            db.Sql("SELECT * FROM Person WHERE @name IS NULL OR Name = @name").WithParameters(new { name }).Single<Person>();
            db.Sql("SELECT * FROM Person WHERE @name IS NULL OR Name = @name").WithParameter("name", 1).AsNonQuery();
            """);
        _netsql.Folder = sample.Folder;
        var result = await _netsql.RunAsync("check");
        await Assert.That(result.Err).IsEqualTo("");
        await Assert.That(result.Out).IsEqualTo("""
            Code.cs(6): Column 'Id' is bigint (long), which does not fit Person.Id (int).
            Code.cs(6): Column 'Name' is int, which does not fit Person.Name (string).

            1 SQL text checked, 2 problems, 1 not checked
              not checked: Code.cs(7): The database cannot deduce the type of parameter 'name'.

            """.ReplaceLineEndings("\n"));
        await Assert.That(_netsql.Database.Described[1].Types["name"]).IsEqualTo("nvarchar(4000)");
    }

    [Test]
    public async Task A_project_that_is_not_restored_is_an_error()
    {
        using var sample = await SampleProject.CreateAsync("db.Sql(\"SELECT 1\").AsNonQuery();", restore: false);
        _netsql.Folder = sample.Folder;
        var result = await _netsql.RunAsync("check");
        await CommandLineTests.AssertFails(result);
        await Assert.That(result.Err).Contains("Sample.csproj");
    }

    [Test]
    public async Task A_folder_without_one_project_is_an_error()
    {
        _netsql.Folder = Directory.CreateTempSubdirectory("netsql-empty-").FullName;
        try
        {
            await CommandLineTests.AssertFails(await _netsql.RunAsync("check"));
            await File.WriteAllTextAsync(Path.Combine(_netsql.Folder, "A.csproj"), "");
            await File.WriteAllTextAsync(Path.Combine(_netsql.Folder, "B.csproj"), "");
            _netsql.Variables["NETSQL_CONNECTION"] = "Server=x";
            await Assert.That((await _netsql.RunAsync("check")).Err).Contains("several");
        }
        finally
        {
            Directory.Delete(_netsql.Folder, recursive: true);
        }
    }
}
