using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

using Net.Code.ADONet.SourceGenerators;
using Net.Code.ADONet.Tool.Commands;
using Net.Code.ADONet.Tool.Database;

namespace Net.Code.ADONet.Tool.Tests;

public class RecordTests
{
    [Test]
    public async Task Names_of_PostgreSQL_use_the_lowercase_convention()
        => await AssertRecord([new("id", "integer", "int", false), new("unit_price", "numeric", "decimal", true)], """
            using Net.Code.ADONet;

            [MapFromDataRecord(ColumnNamingConvention = NamingConvention.lowercase)]
            public partial record Product(int Id, decimal? UnitPrice);

            """);

    [Test]
    public async Task Names_of_Oracle_style_use_the_uppercase_convention()
        => await AssertRecord([new("ORDER_ID", "int", "int", false), new("NAME", "varchar(5)", "string", null)], """
            using Net.Code.ADONet;

            [MapFromDataRecord(ColumnNamingConvention = NamingConvention.UPPERCASE)]
            public partial record Product(int OrderId, string? Name);

            """);

    [Test]
    public async Task Only_a_name_that_the_property_does_not_have_gets_an_attribute()
        => await AssertRecord([new("Id", "int", "int", false), new("ORDERDATE", "date", "DateOnly", false), new("unit \"price\"", "money", "decimal", true), new("Product", "bit", "bool", false), new("1st", "int", "int", false)], """
            using System;
            using System.ComponentModel.DataAnnotations.Schema;
            using Net.Code.ADONet;

            namespace My.App;

            [MapFromDataRecord]
            public partial record Product(
                int Id,
                DateOnly Orderdate,
                [property: Column("unit \"price\"")] decimal? UnitPrice,
                [property: Column("Product")] bool ProductValue,
                [property: Column("1st")] int Column1st);

            """, "My.App");

    [Test]
    public async Task Every_supported_type_and_awkward_name_compiles()
    {
        string[] types = ["bool", "byte", "short", "int", "long", "float", "double", "decimal", "string", "Guid", "byte[]", "DateOnly", "TimeOnly", "TimeSpan", "DateTime", "DateTimeOffset"];
        var columns = types.SelectMany((t, i) => new QueryColumn[] { new($"Req{i}", t, t, false), new($"Opt{i}", t, t, null) }).ToList();
        columns.AddRange([new("Clone", "int", "int", false), new("ToString", "int", "int", false), new("class", "int", "int", false),
            new("user_id", "int", "int", false), new("UserId", "int", "int", false), new("%", "int", "int", false), new("Équipe", "int", "int", false), new("a\\b", "int", "int", false)]);
        await AssertCompiles(RecordCommand.Write("Product", null, columns));
    }

    [Test]
    [Arguments("", "Column 2 has no name")]
    [Arguments("?column?", "Column 2 has no name")]
    [Arguments("ID", "Column 2 has the same name")]
    public async Task A_column_without_a_usable_name_says_to_add_an_alias(string name, string expected)
    {
        var error = await Assert.That(() => RecordCommand.Write("P", null, [new("Id", "int", "int", false), new(name, "int", "int", false)])).ThrowsExactly<NetsqlException>();
        await Assert.That(error!.Message).Contains(expected).And.Contains("alias");
    }

    [Test]
    public async Task An_unsupported_type_and_an_empty_result_are_errors()
    {
        var error = await Assert.That(() => RecordCommand.Write("P", null, [new("Place", "geography", null, true)])).ThrowsExactly<NetsqlException>();
        await Assert.That(error!.Message).Contains("Place").And.Contains("geography");
        await Assert.That(() => RecordCommand.Write("P", null, [])).ThrowsExactly<NetsqlException>();
    }

    [Test]
    [Arguments("class", null)]
    [Arguments("My Name", null)]
    [Arguments("record", null)]
    [Arguments("P", "My..App")]
    [Arguments("P(int X); class Q", null)]
    public async Task An_invalid_name_is_an_error(string name, string? @namespace)
    {
        var netsql = new Netsql();
        netsql.Database.Answer = _ => FakeDatabase.Columns(new QueryColumn("Id", "int", "int", false));
        await CommandLineTests.AssertFails(await netsql.RunAsync(["record", name, "SELECT 1", .. @namespace is null ? Array.Empty<string>() : ["--namespace", @namespace]]));
    }

    private static async Task AssertRecord(QueryColumn[] columns, string expected, string? @namespace = null)
    {
        var source = RecordCommand.Write("Product", @namespace, columns);
        await Assert.That(source).IsEqualTo(expected.ReplaceLineEndings("\n"));
        await AssertCompiles(source);
    }

    /// <summary>The source compiles without implicit usings, and neither the generator nor the analyzer reports anything.</summary>
    private static async Task AssertCompiles(string source)
    {
        var options = new CSharpParseOptions(LanguageVersion.Latest);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("Record" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source + "\npublic static class Use { public static object M(Net.Code.ADONet.IDb db) => db.Sql(\"SELECT * FROM T\").AsEnumerable<" + (source.Contains("namespace My.App", StringComparison.Ordinal) ? "My.App." : "") + "Product>(); }", options)],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        CSharpGeneratorDriver.Create([new MappingGenerator().AsSourceGenerator()], parseOptions: options)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generated);
        var all = await output.WithAnalyzers([new SourceGenerators.Sql.SqlLiteralAnalyzer()]).GetAllDiagnosticsAsync();
        var reported = generated.AddRange(all).Where(d => d.Severity >= DiagnosticSeverity.Warning && !d.Id.StartsWith("CS17", StringComparison.Ordinal)).Select(d => d.ToString());
        await Assert.That(string.Join("\n", reported) is { Length: > 0 } text ? text + "\n" + source : "").IsEqualTo("");
    }
}
