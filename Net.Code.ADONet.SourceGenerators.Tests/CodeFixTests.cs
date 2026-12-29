using System.Collections.Immutable;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Net.Code.ADONet.CodeFixes;
using Net.Code.ADONet.SourceGenerators.Sql;

namespace Net.Code.ADONet.SourceGenerators.Tests;

/// <summary>The code fixes, applied in a workspace: the exact text they give, and that it compiles with the generator.</summary>
public class CodeFixTests
{
    const string Read = """

        public static class Q
        {
            public static object M(Net.Code.ADONet.IDb db) => db.Sql("SELECT * FROM T").AsEnumerable<Person>();
        }
        """;

    [Test]
    [Arguments("CS0311", "public record Person(int Id);", "[MapFromDataRecord]\npublic partial record Person(int Id);")]
    [Arguments("CS0311", "record Person(int Id);", "[MapFromDataRecord]\npartial record Person(int Id);")]
    [Arguments("CS0311", "public sealed class Person { public int Id { get; set; } }", "[MapFromDataRecord]\npublic sealed partial class Person { public int Id { get; set; } }")]
    [Arguments("CS0315", "public readonly record struct Person(int Id);", "[MapFromDataRecord]\npublic readonly partial record struct Person(int Id);")]
    [Arguments("CS0315", "struct Person { public int Id { get; set; } }", "[MapFromDataRecord]\npartial struct Person { public int Id { get; set; } }")]
    [Arguments("CS0311", "public partial record Person(int Id);", "[MapFromDataRecord]\npublic partial record Person(int Id);")]
    [Arguments("CS0311", "/// <summary>Doc</summary>\n[System.Serializable]\npublic record Person(int Id);", "/// <summary>Doc</summary>\n[MapFromDataRecord]\n[System.Serializable]\npublic partial record Person(int Id);")]
    [Arguments("CS0311", "[System.Serializable] // why\nrecord Person(int Id);", "[MapFromDataRecord]\n[System.Serializable] // why\npartial record Person(int Id);")]
    [Arguments("CS0311", "[MapFromDataRecord]\npublic record Person(int Id);", "[MapFromDataRecord]\npublic partial record Person(int Id);")]
    [Arguments("ADONET002", "[MapFromDataRecord]\npublic record Person(int Id);", "[MapFromDataRecord]\npublic partial record Person(int Id);")]
    public async Task Type_GetsAMapper(string id, string declaration, string expected)
    {
        var project = Project.Of("using Net.Code.ADONet;\n\n" + declaration + "\n" + (id == "ADONET002" ? "" : Read));
        var result = await project.FixAsync(id);
        await Assert.That(result.Text()).IsEqualTo("using Net.Code.ADONet;\n\n" + expected + "\n" + (id == "ADONET002" ? "" : Read));
        await result.AssertCompiles();
    }

    [Test]
    [Arguments("CS0311")]
    [Arguments("ADONET002")]
    public async Task ContainingTypes_BecomePartial(string id)
    {
        var attribute = id == "ADONET002" ? "        [MapFromDataRecord]\n" : "";
        var call = id == "ADONET002" ? "" : "\npublic static class Q { public static object M(IDb db) => db.Sql(\"SELECT 1\").Single<A.B.Person>(); }\n";
        var project = Project.Of($"using Net.Code.ADONet;\n\npublic static class A\n{{\n    internal class B\n    {{\n        // the row\n{attribute}        public record Person(int Id);\n    }}\n}}\n{call}");
        var result = await project.FixAsync(id);
        await Assert.That(result.Text()).IsEqualTo($"using Net.Code.ADONet;\n\npublic static partial class A\n{{\n    internal partial class B\n    {{\n        // the row\n        [MapFromDataRecord]\n        public partial record Person(int Id);\n    }}\n}}\n{call}");
        await result.AssertCompiles();
    }

    [Test]
    [Arguments("db.Insert(new[] { new Person(1) })")]
    [Arguments("db.SelectOne<Person>(1)")]
    [Arguments("db.Sql(\"SELECT 1\").AsEnumerableAsync<Person>()")]
    [Arguments("new Repository<Person>()")]
    public async Task EveryUseOfTheInterfaces_HasTheFix(string use)
    {
        var project = Project.Of($"using Net.Code.ADONet;\npublic record Person([property: System.ComponentModel.DataAnnotations.Key] int Id);\npublic class Repository<T> where T : IMapFromDataRecord<T>;\npublic static class Q {{ public static void M(IDb db) {{ _ = {(use.Contains("Insert", StringComparison.Ordinal) ? "1; " + use : use)}; }} }}\n");
        var result = await project.FixAsync("CS0311");
        await Assert.That(result.Text()).Contains("[MapFromDataRecord]\npublic partial record Person(");
        await result.AssertCompiles();
    }

    [Test]
    public async Task Using_IsAdded_WithoutTouchingTheRest()
    {
        var project = Project.Of(("a.cs", "// a header\n\nnamespace Some.Where;\n\npublic record Person(int Id);\n"), ("q.cs", "using Some.Where;\n" + Read));
        var result = await project.FixAsync("CS0311");
        await Assert.That(result.Text("a.cs")).Contains("using Net.Code.ADONet;");
        await Assert.That(result.Text("a.cs")).Contains("// a header");
        await Assert.That(result.Text("a.cs")).EndsWith("\n[MapFromDataRecord]\npublic partial record Person(int Id);\n");
        await result.AssertCompiles();
    }

    [Test]
    public async Task WindowsLineEndings_AreKept()
    {
        var project = Project.Of(("using Net.Code.ADONet;\n\npublic record Person(int Id);\n" + Read.ReplaceLineEndings("\n")).Replace("\n", "\r\n", StringComparison.Ordinal));
        var text = (await project.FixAsync("CS0311")).Text();
        await Assert.That(text.Replace("\r\n", "", StringComparison.Ordinal)).DoesNotContain("\n");
        await Assert.That(text).Contains("[MapFromDataRecord]\r\npublic partial record Person");
    }

    [Test]
    public async Task FixAll_EditsEachDeclarationOnce()
    {
        const string Calls = "using Net.Code.ADONet;\npublic static class {0} {{ public static void M(IDb db) {{ var q = db.Sql(\"SELECT 1\"); q.AsEnumerable<Person>(); q.Single<Person>(); q.AsMultiResultSet<Person, Order>(); q.Single<Outer.Line>(); }} }}\n";
        var project = Project.Of(
            ("types.cs", "using Net.Code.ADONet;\npublic record Person(int Id);\npublic record Order(int Id);\npublic class Outer\n{\n    public record Line(int Id);\n    [MapFromDataRecord]\n    public record Other(int Id);\n}\n"),
            ("a.cs", string.Format(null, Calls, "A")),
            ("b.cs", string.Format(null, Calls, "B")));
        var result = await project.FixAllAsync("CS0311", "ADONET002");
        await Assert.That(result.Text("types.cs")).IsEqualTo("using Net.Code.ADONet;\n[MapFromDataRecord]\npublic partial record Person(int Id);\n[MapFromDataRecord]\npublic partial record Order(int Id);\npublic partial class Outer\n{\n    [MapFromDataRecord]\n    public partial record Line(int Id);\n    [MapFromDataRecord]\n    public partial record Other(int Id);\n}\n");
        await result.AssertCompiles();
    }

    [Test]
    // a mapper cannot create or read these: the fix would give another error
    [Arguments("public abstract record Person(int Id);", "Person")]
    [Arguments("public record Person(System.Collections.Generic.List<int> Ids);", "Person")]
    // not in the source
    [Arguments("", "string")]
    [Arguments("", "System.Version")]
    public async Task NoFix_WhenItDoesNotHelp(string declaration, string type)
    {
        var project = Project.Of($"using Net.Code.ADONet;\n{declaration}\npublic static class Q {{ public static object M(IDb db) => db.Sql(\"SELECT 1\").AsEnumerable<{type}>(); }}\n");
        await Assert.That(await project.ActionsAsync("CS0311")).IsEmpty();
    }

    [Test]
    public async Task NoFix_ForAnotherConstraint()
    {
        var project = Project.Of("public record Person(int Id);\npublic static class Q { static void M<T>() where T : System.IDisposable { } public static void N() => M<Person>(); }\n");
        await Assert.That(await project.ActionsAsync("CS0311")).IsEmpty();
    }

    static string Method(string body, string members = "") => $"using Net.Code.ADONet;\npublic class Q\n{{\n    {members}\n    public static void M(IDb db, int id, string? name, object any)\n    {{\n        {body}\n    }}\n}}\n";

    [Test]
    [Arguments("db.Sql(\"DELETE FROM T WHERE Id = @id\").AsNonQuery();", "db.Sql(\"DELETE FROM T WHERE Id = @id\").WithParameter(\"id\", id).AsNonQuery();")]
    [Arguments("db.Sql(\"DELETE FROM T WHERE Id = @ID\").AsNonQuery();", "db.Sql(\"DELETE FROM T WHERE Id = @ID\").WithParameter(\"ID\", id).AsNonQuery();")]
    [Arguments("db.Sql(\"DELETE FROM T WHERE Id = @id AND Name = @name\").WithParameters(new { id }).WithTimeout(System.TimeSpan.Zero).AsNonQuery();",
        "db.Sql(\"DELETE FROM T WHERE Id = @id AND Name = @name\").WithParameters(new { id }).WithParameter(\"name\", name).WithTimeout(System.TimeSpan.Zero).AsNonQuery();")]
    [Arguments("db.Sql(\"DELETE FROM T WHERE Id = @id AND Name = @name\") // why\n            .WithParameter(\"name\", name)\n            .AsNonQuery();",
        "db.Sql(\"DELETE FROM T WHERE Id = @id AND Name = @name\") // why\n            .WithParameter(\"name\", name)\n            .WithParameter(\"id\", id)\n            .AsNonQuery();")]
    [Arguments("db.Sql(\"DELETE FROM T WHERE Id = @id\") // why\n            .AsNonQuery();", "db.Sql(\"DELETE FROM T WHERE Id = @id\") // why\n            .WithParameter(\"id\", id)\n            .AsNonQuery();")]
    [Arguments("var @class = 1; db.Sql(\"DELETE FROM T WHERE Id = @class\").AsNonQuery();", "var @class = 1; db.Sql(\"DELETE FROM T WHERE Id = @class\").WithParameter(\"class\", @class).AsNonQuery();")]
    [Arguments("db.Sql(\"DELETE FROM T WHERE Id = @limit\").AsNonQuery();", "db.Sql(\"DELETE FROM T WHERE Id = @limit\").WithParameter(\"limit\", Limit).AsNonQuery();")]
    public async Task MissingParameter_IsSuppliedFromScope(string before, string after)
    {
        var result = await Project.Of(Method(before, "const int Limit = 1;")).FixAsync("ADONET003");
        await Assert.That(result.Text()).IsEqualTo(Method(after, "const int Limit = 1;"));
        await result.AssertCompiles("ADONET003");
    }

    [Test]
    [Arguments("db.Sql(\"DELETE FROM T WHERE Id = @other\").AsNonQuery();")]
    // a type that is no parameter value, the variable that this statement declares, one that is declared later, an instance member
    [Arguments("db.Sql(\"DELETE FROM T WHERE Id = @db\").AsNonQuery();")]
    [Arguments("var count = db.Sql(\"SELECT @count\").AsScalar<int>();")]
    [Arguments("db.Sql(\"DELETE FROM T WHERE Id = @later\").AsNonQuery(); var later = 1;")]
    [Arguments("db.Sql(\"DELETE FROM T WHERE Id = @instance\").AsNonQuery();")]
    public async Task MissingParameter_WithoutValueInScope_HasNoFix(string body)
        => await Assert.That(await Project.Of(Method(body, "public int Instance { get; set; }")).ActionsAsync("ADONET003")).IsEmpty();

    [Test]
    [Arguments("db.Sql(\"DELETE FROM T\").WithParameter(\"id\", id).AsNonQuery();", "db.Sql(\"DELETE FROM T\").AsNonQuery();")]
    [Arguments("db.Sql(\"DELETE FROM T\")\n            .WithParameter(\"@id\", id)\n            .AsNonQuery();", "db.Sql(\"DELETE FROM T\")\n            .AsNonQuery();")]
    [Arguments("db.Sql(\"DELETE FROM T\") // why\n            .WithParameter(\"id\", id).AsNonQuery();", "db.Sql(\"DELETE FROM T\") // why\n.AsNonQuery();")]
    [Arguments("db.Sql(\"DELETE FROM T WHERE Id = @id\").WithParameters(new { id, name }).AsNonQuery();", "db.Sql(\"DELETE FROM T WHERE Id = @id\").WithParameters(new { id }).AsNonQuery();")]
    [Arguments("db.Sql(\"DELETE FROM T WHERE Id = @id\").WithParameters(new { Name = \"x\", id }).AsNonQuery();", "db.Sql(\"DELETE FROM T WHERE Id = @id\").WithParameters(new { id }).AsNonQuery();")]
    [Arguments("db.Sql(\"DELETE FROM T WHERE Id = @id\").WithParameters(new { id, name?.Length }).AsNonQuery();", "db.Sql(\"DELETE FROM T WHERE Id = @id\").WithParameters(new { id }).AsNonQuery();")]
    [Arguments("db.Sql(\"DELETE FROM T\").WithParameters(new { id }).AsNonQuery();", "db.Sql(\"DELETE FROM T\").AsNonQuery();")]
    public async Task UnusedParameter_IsRemoved(string before, string after)
    {
        var result = await Project.Of(Method(before)).FixAsync("ADONET004");
        await Assert.That(result.Text()).IsEqualTo(Method(after));
        await result.AssertCompiles("ADONET004");
    }

    [Test]
    public async Task MissingParameter_IsSuppliedFromAnInstanceMember()
    {
        var project = Project.Of("using Net.Code.ADONet;\npublic class B { protected int Age => 1; }\npublic class Q : B { public void M(IDb db) { db.Sql(\"DELETE FROM T WHERE Age = @age\").AsNonQuery(); } }\n");
        var result = await project.FixAsync("ADONET003");
        await Assert.That(result.Text()).Contains(".WithParameter(\"age\", Age).AsNonQuery()");
        await result.AssertCompiles("ADONET003");
    }

    [Test]
    public async Task UnusedProperty_OfAnotherType_HasNoFix()
        => await Assert.That(await Project.Of(Method("db.Sql(\"DELETE FROM T\").WithParameters(new Args(1)).AsNonQuery();", "sealed record Args(int Id);")).ActionsAsync("ADONET004")).IsEmpty();

    /// <summary>
    /// For its light bulb, an editor analyzes only the code at the cursor. A diagnostic outside the syntax that its analyzer
    /// was called for is then not found, although it is in the list of errors.
    /// </summary>
    [Test]
    [Arguments("ADONET003", "db.Sql(\"DELETE FROM T WHERE Id = @id\")\n            .AsNonQuery();")]
    [Arguments("ADONET004", "db.Sql(\"DELETE FROM T\").WithParameters(new { id }).AsNonQuery();")]
    [Arguments("ADONET004", "db.Sql(\"DELETE FROM T WHERE Id = @id\")\n            .WithParameter(\"id\", id)\n            .WithParameter(\"name\", name)\n            .AsNonQuery();")]
    public async Task Diagnostic_IsFoundAtTheCursor(string id, string body)
        => await Assert.That(await Project.Of(Method(body)).IsFoundAtItsLocationAsync(id)).IsTrue();

    [Test]
    [Arguments("[MapFromDataRecord]\npublic record Person(int Id);")]
    [Arguments("public class Outer\n{\n    public int Other;\n\n    [MapFromDataRecord]\n    public partial record Person(int Id);\n}")]
    public async Task NotPartial_IsFoundAtTheCursor(string declaration)
        => await Assert.That(await Project.Of("using Net.Code.ADONet;\n" + declaration + "\n").IsFoundAtItsLocationAsync("ADONET002")).IsTrue();

    [Test]
    public async Task ParameterFixes_HaveNoFixAll() => await Assert.That(new ParameterCodeFix().GetFixAllProvider()).IsNull();

    /// <summary>A project in a workspace that references the library and runs its generator.</summary>
    sealed class Project(Solution solution, ProjectId id)
    {
        static readonly CodeFixProvider[] Fixes = [new MappedTypeCodeFix(), new ParameterCodeFix()];

        static readonly MetadataReference[] References = [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(IDb).Assembly.Location).Distinct(StringComparer.OrdinalIgnoreCase).Select(path => MetadataReference.CreateFromFile(path))];

        public static Project Of(string source) => Of(("a.cs", source));

        public static Project Of(params (string Name, string Text)[] files)
        {
            var id = ProjectId.CreateNewId();
            var solution = new AdhocWorkspace().CurrentSolution
                .AddProject(ProjectInfo.Create(id, VersionStamp.Default, "Test", "Test", LanguageNames.CSharp,
                    parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
                    compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable),
                    metadataReferences: References,
                    analyzerReferences: [new Generator()]));
            foreach (var (name, text) in files)
                solution = solution.AddDocument(DocumentId.CreateNewId(id), name, SourceText.From(text));
            return new(solution, id);
        }

        sealed class Generator : AnalyzerReference
        {
            // a workspace finds a generator back by its instance
            static readonly ImmutableArray<ISourceGenerator> Instance = [new MappingGenerator().AsSourceGenerator()];
            public override string? FullPath => null;
            public override object Id => nameof(Generator);
            public override ImmutableArray<DiagnosticAnalyzer> GetAnalyzers(string language) => [];
            public override ImmutableArray<DiagnosticAnalyzer> GetAnalyzersForAllLanguages() => [];
            public override ImmutableArray<ISourceGenerator> GetGenerators(string language) => Instance;
            public override ImmutableArray<ISourceGenerator> GetGeneratorsForAllLanguages() => Instance;
        }

        public string Text(string name = "a.cs") => solution.GetProject(id)!.Documents.Single(d => d.Name == name).GetTextAsync().Result.ToString();

        async Task<ImmutableArray<Diagnostic>> DiagnosticsAsync()
        {
            var compilation = await solution.GetProject(id)!.GetCompilationAsync();
            return await compilation!.WithAnalyzers([new SqlLiteralAnalyzer(), new PartialAnalyzer()]).GetAllDiagnosticsAsync();
        }

        /// <summary>Analyzes only the start of the diagnostic, as an editor does with the cursor there.</summary>
        public async Task<bool> IsFoundAtItsLocationAsync(string diagnosticId)
        {
            var location = (await DiagnosticsAsync()).Single(d => d.Id == diagnosticId).Location;
            var compilation = (await solution.GetProject(id)!.GetCompilationAsync())!;
            var atCursor = await compilation.WithAnalyzers([new SqlLiteralAnalyzer(), new PartialAnalyzer()])
                .GetAnalyzerSemanticDiagnosticsAsync(compilation.GetSemanticModel(location.SourceTree!), new TextSpan(location.SourceSpan.Start, 0), default);
            return atCursor.Any(d => d.Id == diagnosticId);
        }

        public async Task<List<CodeAction>> ActionsAsync(string diagnosticId)
        {
            var diagnostic = (await DiagnosticsAsync()).First(d => d.Id == diagnosticId);
            var actions = new List<CodeAction>();
            var document = solution.GetDocument(diagnostic.Location.SourceTree)!;
            foreach (var fix in Fixes.Where(f => f.FixableDiagnosticIds.Contains(diagnosticId)))
                await fix.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), default));
            return actions;
        }

        public async Task<Project> FixAsync(string diagnosticId)
        {
            var action = await Assert.That(await ActionsAsync(diagnosticId)).HasSingleItem();
            return await ApplyAsync(action!);
        }

        public async Task<Project> FixAllAsync(params string[] diagnosticIds)
        {
            var fix = new MappedTypeCodeFix();
            var context = new FixAllContext(solution.GetProject(id)!.Documents.First(), fix, FixAllScope.Solution, nameof(MappedTypeCodeFix),
                diagnosticIds, new Provider([.. (await DiagnosticsAsync()).Where(d => diagnosticIds.Contains(d.Id))]), default);
            return await ApplyAsync((await fix.GetFixAllProvider().GetFixAsync(context))!);
        }

        async Task<Project> ApplyAsync(CodeAction action)
        {
            var operations = await action.GetOperationsAsync(default);
            return new(operations.OfType<ApplyChangesOperation>().Single().ChangedSolution, id);
        }

        /// <summary>No errors, and nothing left for the fixes of the type or of the given diagnostic.</summary>
        public async Task AssertCompiles(string? without = null)
            => await Assert.That((await DiagnosticsAsync()).Where(d => d.Severity == DiagnosticSeverity.Error || d.Id == "ADONET002" || d.Id == without)).IsEmpty();

        sealed class Provider(ImmutableArray<Diagnostic> diagnostics) : FixAllContext.DiagnosticProvider
        {
            public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Microsoft.CodeAnalysis.Project project, CancellationToken cancellationToken) => Task.FromResult<IEnumerable<Diagnostic>>(diagnostics);
            public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken) => throw new NotSupportedException();
            public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Microsoft.CodeAnalysis.Project project, CancellationToken cancellationToken) => throw new NotSupportedException();
        }
    }
}
