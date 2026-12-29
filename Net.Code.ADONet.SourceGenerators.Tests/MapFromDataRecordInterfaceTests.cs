using System.Collections.Immutable;
using System.Data;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Net.Code.ADONet.SourceGenerators.Tests;

/// <summary>
/// The generator makes partial [MapFromDataRecord] types implement IMapFromDataRecord&lt;T&gt;, and warns (ADONET002)
/// when a type or a containing type is not partial.
/// </summary>
public class MapFromDataRecordInterfaceTests
{
    // A generic method constrained to IMapFromDataRecord<T>, as the library's AsEnumerable<T>() is.
    const string Reader = """
        public static class Reader
        {
            public static T Read<T>(System.Data.IDataRecord record) where T : Net.Code.ADONet.IMapFromDataRecord<T> => T.Map(record);
        }
        """;

    [Test]
    [Arguments("public partial record Person(int Id, string Name);")]
    [Arguments("public partial class Person { public int Id { get; set; } public string Name { get; set; } = \"\"; }")]
    public async Task PartialType_ImplementsInterface_ExplicitlyAndLikeTheMapper(string declaration)
    {
        var source = $$"""
            using Net.Code.ADONet;
            namespace My.Namespace;

            [MapFromDataRecord]
            {{declaration}}

            {{Reader}}
            """;

        var (assembly, diagnostics) = Generated.Compile(source);
        await Assert.That(diagnostics).IsEmpty();

        var person = assembly.GetType("My.Namespace.Person", throwOnError: true)!;
        await Assert.That(person.GetInterfaces()).Contains(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IMapFromDataRecord<>) && i.GetGenericArguments()[0] == person);
        // explicit: the type's own public surface has no Map
        await Assert.That(person.GetMethod("Map", BindingFlags.Public | BindingFlags.Static)).IsNull();

        var viaInterface = Generated.Read(assembly, person, Row(1, "Alice"));
        var viaMapper = assembly.GetType("My.Namespace.PersonMapper", throwOnError: true)!.GetMethod("ToPerson")!.Invoke(null, [Row(1, "Alice")]);
        await Assert.That(person.GetProperty("Id")!.GetValue(viaInterface)).IsEqualTo(1);
        await Assert.That(person.GetProperty("Name")!.GetValue(viaInterface)).IsEqualTo("Alice");
        await Assert.That(person.GetProperty("Id")!.GetValue(viaInterface)).IsEqualTo(person.GetProperty("Id")!.GetValue(viaMapper));
        await Assert.That(person.GetProperty("Name")!.GetValue(viaInterface)).IsEqualTo(person.GetProperty("Name")!.GetValue(viaMapper));
    }

    [Test]
    [Arguments("public partial record Person(string First, string Last);")]
    [Arguments("public partial record Person(string First) { public string? Last { get; init; } }")]
    [Arguments("public partial class Person { public string? First { get; set; } public string? Last { get; set; } }")]
    [Arguments("public partial class Person : Base { public string? Last { get; set; } } public class Base { public string? First { get; set; } }")]
    [Arguments("public partial struct Person { public string? First { get; set; } public string? Last { get; set; } }")]
    [Arguments("public readonly partial record struct Person(string First, string Last);")]
    [Arguments("public partial record @Person(string First, string Last);")]
    public async Task MapWithOrdinals_ReadsTheGivenPositions_InTheOrderOfColumns(string declaration)
    {
        var (assembly, diagnostics) = Generated.Compile($$"""
            using Net.Code.ADONet;
            namespace My.Namespace;

            [MapFromDataRecord]
            {{declaration}}

            public static class Reader
            {
                // positions by name, but in the row that has the two names swapped
                public static T Read<T>(System.Data.IDataRecord record) where T : IMapFromDataRecord<T>
                    => T.Map(record, System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(T.Columns, c => c.Name == "First" ? 1 : 0)));
            }
            """);
        await Assert.That(diagnostics).IsEmpty();

        var table = new DataTable();
        table.Columns.Add("First", typeof(string));
        table.Columns.Add("Last", typeof(string));
        table.Rows.Add("position 0", "position 1");
        using var reader = table.CreateDataReader();
        await Assert.That(reader.Read()).IsTrue();

        var person = assembly.GetType("My.Namespace.Person", throwOnError: true)!;
        var result = Generated.Read(assembly, person, reader);
        await Assert.That(person.GetProperty("First")!.GetValue(result)).IsEqualTo("position 1");
        await Assert.That(person.GetProperty("Last")!.GetValue(result)).IsEqualTo("position 0");
    }

    [Test]
    public async Task PositionalRecord_WithOneProperty_GetsAMapper()
    {
        // its copy constructor also has one parameter
        var source = $$"""
            using Net.Code.ADONet;
            namespace My.Namespace;

            [MapFromDataRecord]
            public partial record Person(int Id);

            {{Reader}}
            """;

        var (assembly, diagnostics) = Generated.Compile(source);
        await Assert.That(diagnostics).IsEmpty();

        var person = assembly.GetType("My.Namespace.Person", throwOnError: true)!;
        await Assert.That(person.GetInterfaces()).Contains(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IMapFromDataRecord<>) && i.GetGenericArguments()[0] == person);
        await Assert.That(assembly.GetType("My.Namespace.PersonMapper")?.GetMethod("ToPerson")).IsNotNull();
        await Assert.That(person.GetProperty("Id")!.GetValue(Generated.Read(assembly, person, Row(7, "ignored")))).IsEqualTo(7);
    }

    [Test]
    [Arguments("public partial struct Person { public int Id { get; set; } public string? Name { get; set; } }")]
    [Arguments("public readonly partial struct Person { public int Id { get; init; } public string? Name { get; init; } public string Upper => Name!.ToUpper(); }")]
    [Arguments("public partial struct Person { public Person() { } public required int Id { get; set; } = 3; public string? Name { get; set; } }")]
    [Arguments("public partial record struct Person(int Id, string? Name);")]
    [Arguments("public readonly partial record struct Person(int Id, string? Name);")]
    [Arguments("public partial record struct Person(int Id) { public string? Name { get; init; } }")]
    [Arguments("public partial record struct Person { public int Id { get; set; } public string? Name { get; set; } }")]
    [Arguments("internal partial struct Person { public int Id { get; internal set; } public string? Name { get; set; } }")]
    public async Task Structs_ImplementTheInterface(string declaration)
    {
        var (assembly, diagnostics) = Generated.Compile($$"""
            using Net.Code.ADONet;
            namespace My.Namespace;

            [MapFromDataRecord]
            {{declaration}}

            {{Reader}}
            """);
        await Assert.That(diagnostics).IsEmpty();

        var person = assembly.GetType("My.Namespace.Person", throwOnError: true)!;
        await Assert.That(person.IsValueType).IsTrue();
        await Assert.That(person.GetInterfaces().Select(i => i.Name)).Contains("IMapToTable`1");
        var p = Generated.Read(assembly, person, Row(2, "Bob"));
        await Assert.That(person.GetProperty("Id")!.GetValue(p)).IsEqualTo(2);
        await Assert.That(person.GetProperty("Name")!.GetValue(p)).IsEqualTo("Bob");
    }

    [Test]
    public async Task StructThatIsNotPartial_Reports_ADONET002()
    {
        var (_, diagnostics) = Generated.Compile("""
            using Net.Code.ADONet;
            namespace My.Namespace;

            [MapFromDataRecord]
            public struct Person { public int Id { get; set; } }
            """);
        await Assert.That(diagnostics.Select(d => d.Id)).IsEquivalentTo(["ADONET002"]);
    }

    [Test]
    [Arguments("public partial class Outer")]
    [Arguments("public static partial class Outer")]
    [Arguments("public partial record Outer")]
    [Arguments("public partial struct Outer")]
    public async Task NestedPartialType_InPartialContainer_ImplementsInterface(string container)
    {
        var source = $$"""
            using Net.Code.ADONet;
            namespace My.Namespace;

            {{container}}
            {
                [MapFromDataRecord]
                public partial record Person(int Id, string Name);
            }

            {{Reader}}
            """;

        var (assembly, diagnostics) = Generated.Compile(source);
        await Assert.That(diagnostics).IsEmpty();

        var person = assembly.GetType("My.Namespace.Outer+Person", throwOnError: true)!;
        var p = Generated.Read(assembly, person, Row(2, "Bob"));
        await Assert.That(person.GetProperty("Id")!.GetValue(p)).IsEqualTo(2);
        await Assert.That(person.GetProperty("Name")!.GetValue(p)).IsEqualTo("Bob");
    }

    [Test]
    public async Task TypeThatDeclaresItsOwnMap_Compiles_AndTheInterfaceUsesTheGeneratedMapping()
    {
        var source = $$"""
            using System.Data;
            using Net.Code.ADONet;
            namespace My.Namespace;

            [MapFromDataRecord]
            public partial record Person(int Id, string Name)
            {
                public static Person Map(IDataRecord r) => new(-1, "own");
            }

            {{Reader}}
            """;

        var (assembly, diagnostics) = Generated.Compile(source);
        await Assert.That(diagnostics).IsEmpty();

        var person = assembly.GetType("My.Namespace.Person", throwOnError: true)!;
        var p = Generated.Read(assembly, person, Row(3, "Carol"));
        await Assert.That(person.GetProperty("Id")!.GetValue(p)).IsEqualTo(3);
        await Assert.That(person.GetProperty("Name")!.GetValue(p)).IsEqualTo("Carol");
    }

    [Test]
    public async Task NoImplementation_WithoutVirtualStaticsInInterfaces()
    {
        // A core library without RuntimeFeature.VirtualStaticsInInterfaces, like netstandard2.0 or .NET 6.
        var corlib = CSharpCompilation.Create("corlib",
                [CSharpSyntaxTree.ParseText("""
                    namespace System
                    {
                        public class Object { }
                        public abstract class ValueType { }
                        public abstract class Enum : ValueType { }
                        public struct Void { }
                        public struct Boolean { }
                        public struct Int32 { }
                        public sealed class String { }
                        public abstract class Attribute { }
                        public class Type { }
                    }
                    """)],
                [],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .ToMetadataReference();
        var source = """
            namespace Net.Code.ADONet
            {
                public sealed class MapFromDataRecordAttribute : System.Attribute { }
                public interface IMapFromDataRecord<T> where T : IMapFromDataRecord<T> { }
            }
            namespace My.Namespace
            {
                [Net.Code.ADONet.MapFromDataRecord]
                public partial class Person { public int Id { get; set; } }
            }
            """;
        var compilation = CSharpCompilation.Create("NoVirtualStatics", [CSharpSyntaxTree.ParseText(source)], [corlib],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        await Assert.That(compilation.SupportsRuntimeCapability(RuntimeCapability.VirtualStaticsInInterfaces)).IsFalse();

        var result = CSharpGeneratorDriver.Create(new MappingGenerator()).RunGenerators(compilation).GetRunResult();

        var generated = (await Assert.That(result.GeneratedTrees).HasSingleItem()).ToString();
        await Assert.That(generated).Contains("class PersonMapper");
        await Assert.That(generated).DoesNotContain("IMapFromDataRecord");
        await Assert.That(result.Diagnostics).IsEmpty();
    }

    [Test]
    public async Task NonPartialType_Warns_ADONET002_AndStillGeneratesTheMapper()
    {
        var source = """
            using Net.Code.ADONet;
            namespace My.Namespace;

            [MapFromDataRecord]
            public record Person(int Id, string Name);
            """;

        var (result, compilation) = Generated.Run(source);

        var diagnostic = await Assert.That(Generated.Diagnostics(result, compilation)).HasSingleItem();
        await Assert.That(diagnostic.Id).IsEqualTo("ADONET002");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Warning);
        await Assert.That(diagnostic.GetMessage()).Contains("'Person'");
        await Assert.That(diagnostic.GetMessage()).Contains("partial");
        await Assert.That(diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan)).IsEqualTo("Person");
        await Assert.That(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)).IsEmpty();
        await Assert.That(compilation.GetTypeByMetadataName("My.Namespace.PersonMapper")).IsNotNull();
        await Assert.That((await Assert.That(result.GeneratedTrees).HasSingleItem()).ToString()).DoesNotContain("IMapFromDataRecord");
    }

    [Test]
    public async Task NonPartialContainingType_Warns_ADONET002_NamingTheContainer()
    {
        var source = """
            using Net.Code.ADONet;
            namespace My.Namespace;

            public class Outer
            {
                [MapFromDataRecord]
                public partial record Person(int Id, string Name);
            }
            """;

        var (result, compilation) = Generated.Run(source);

        var diagnostic = await Assert.That(Generated.Diagnostics(result, compilation)).HasSingleItem();
        await Assert.That(diagnostic.Id).IsEqualTo("ADONET002");
        await Assert.That(diagnostic.GetMessage()).Contains("'Outer'");
        await Assert.That(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)).IsEmpty();
    }

    [Test]
    [Arguments("public partial record Person { public Person(string other) { } public int Id { get; init; } }")]
    [Arguments("public partial record Person(int Id, string Name) { public Person(string Name, int Id) : this(Id, Name) { } }")]
    [Arguments("public abstract partial record Person(int Id);")]
    [Arguments("public static partial class Person { public static int Id { get; set; } }")]
    [Arguments("public partial class Person { public int Id => 1; }")]
    [Arguments("public partial record Person;")]
    [Arguments("public partial record Person<T>(int Id);")]
    [Arguments("public partial class Person(int id) { public int Id { get; } = id; }")]
    [Arguments("public partial class Person { private Person() { } public int Id { get; set; } }")]
    [Arguments("public ref partial struct Person { public int Id { get; set; } }")]
    [Arguments("public readonly partial struct Person(int id) { public int Id { get; } = id; }")]
    [Arguments("public partial struct Person<T> { public int Id { get; set; } }")]
    public async Task TypeThatCannotBeCreated_Reports_ADONET006_AndOtherTypesKeepTheirMapper(string declaration)
    {
        var source = $$"""
            using Net.Code.ADONet;
            namespace My.Namespace;

            public record Base(int Id);

            [MapFromDataRecord]
            {{declaration}}

            [MapFromDataRecord]
            public partial record Good(int Id, string Name);

            {{Reader}}
            """;

        var (result, compilation) = Generated.Run(source);

        var diagnostic = await Assert.That(result.Diagnostics).HasSingleItem();
        await Assert.That(diagnostic.Id).IsEqualTo("ADONET006");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);
        await Assert.That(diagnostic.GetMessage()).Contains("'Person'");
        await Assert.That(diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan)).IsEqualTo("Person");
        await Assert.That(compilation.GetTypeByMetadataName("My.Namespace.PersonMapper")).IsNull();
        await Assert.That(compilation.GetTypeByMetadataName("My.Namespace.GoodMapper")).IsNotNull();
        await Assert.That(compilation.GetTypeByMetadataName("My.Namespace.Good")!.Interfaces.Select(i => i.Name)).Contains("IMapFromDataRecord");
        await Assert.That(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)).IsEmpty();
    }

    [Test]
    [Arguments("public partial record Person { public int Id { get; init; } public string Name { get; init; } = \"\"; }")]
    [Arguments("public partial record Person { public required int Id { get; init; } public required string Name { get; set; } }")]
    [Arguments("public partial record Person(int Id) { public string Name { get; init; } = \"\"; }")]
    [Arguments("public partial record Person(int Id) { public string Name { get; set; } = \"\"; public string Label => Id + Name; }")]
    [Arguments("public partial record Person(int Id, string Name) { public Person(int Id) : this(Id, \"\") { } }")]
    [Arguments("public partial record Person(int Id, string Name) : BaseRecord(Id);")]
    [Arguments("public partial record Person(string Name) : InitRecord;")]
    [Arguments("public partial record Person(string Name) : BaseRecord(0);")]
    [Arguments("public partial class Person : BaseClass { public string Name { get; set; } = \"\"; }")]
    [Arguments("public partial class Person : Middle { public string Name { get; set; } = \"\"; }")]
    [Arguments("public partial class Person : BaseClass { public new int Id { get; set; } public string Name { get; set; } = \"\"; }")]
    [Arguments("public partial class Person : VirtualClass { public override int Id => base.Id; public string Name { get; set; } = \"\"; }")]
    public async Task InheritedAndBodyProperties_AreMapped(string declaration)
    {
        var (assembly, diagnostics) = Generated.Compile($$"""
            using Net.Code.ADONet;
            namespace My.Namespace;

            public record BaseRecord(int Id);
            public abstract record InitRecord { public int Id { get; init; } }
            public class BaseClass { public int Id { get; set; } public int Computed => Id; public int Hidden { get; private set; } }
            public class Middle : BaseClass { }
            public class VirtualClass { public virtual int Id { get; set; } }

            [MapFromDataRecord]
            {{declaration}}

            {{Reader}}
            """);
        await Assert.That(diagnostics).IsEmpty();
        var person = assembly.GetType("My.Namespace.Person", throwOnError: true)!;
        var item = Generated.Read(assembly, person, Row(7, "Alice"));
        await Assert.That(person.GetProperties().First(p => p.Name == "Id").GetValue(item)).IsEqualTo(7);
        await Assert.That(person.GetProperty("Name")!.GetValue(item)).IsEqualTo("Alice");
    }

    [Test]
    [Arguments("public partial class Person { public int Id { get; set; } public string Name { get; set; } = \"\"; [NotMapped] public decimal Share { get; set; } [NotMapped] public System.Collections.Generic.List<int>? Tags { get; set; } }")]
    [Arguments("public partial record Person(int Id, string Name) { [NotMapped] public decimal Share { get; set; } }")]
    [Arguments("public partial record Person(int Id, [property: NotMapped] decimal Share, string Name, [property: NotMapped] string? Tags = null);")]
    [Arguments("public partial class Person : Base { public string Name { get; set; } = \"\"; }")]
    [Arguments("public partial class Person { public int Id { get; set; } public string Name { get; set; } = \"\"; [NotMapped] public required decimal Share { get; set; } [NotMapped] public required string Later { get; set; } }")]
    [Arguments("public partial record Person(int Id, string Name) { [NotMapped] public required decimal Share { get; init; } }")]
    [Arguments("public partial class Person : VirtualBase { public override decimal Share { get; set; } public string Name { get; set; } = \"\"; }")]
    public async Task NotMappedProperty_NeedsNoColumn(string declaration)
    {
        var (assembly, diagnostics) = Generated.Compile($$"""
            using System.ComponentModel.DataAnnotations.Schema;
            using Net.Code.ADONet;
            namespace My.Namespace;

            public class Base { public int Id { get; set; } [NotMapped] public decimal Share { get; set; } }
            public class VirtualBase { public int Id { get; set; } [NotMapped] public virtual decimal Share { get; set; } }

            [MapFromDataRecord]
            {{declaration}}

            {{Reader}}
            """);
        await Assert.That(diagnostics).IsEmpty();
        var person = assembly.GetType("My.Namespace.Person", throwOnError: true)!;
        var item = Generated.Read(assembly, person, Row(7, "Alice"));
        await Assert.That(person.GetProperty("Id")!.GetValue(item)).IsEqualTo(7);
        await Assert.That(person.GetProperty("Name")!.GetValue(item)).IsEqualTo("Alice");
        await Assert.That(person.GetProperty("Share")!.GetValue(item)).IsEqualTo(0m);
    }

    [Test]
    public async Task PrivateNestedType_Reports_ADONET006()
    {
        var (result, compilation) = Generated.Run("""
            using Net.Code.ADONet;
            namespace My.Namespace;

            public partial class Outer
            {
                [MapFromDataRecord]
                private partial record Person(int Id);
            }
            """);
        await Assert.That((await Assert.That(result.Diagnostics).HasSingleItem()).Id).IsEqualTo("ADONET006");
        await Assert.That(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)).IsEmpty();
    }

    [Test]
    public async Task Class_ComputedGetOnlyAndPrivateSetProperties_AreNotMapped()
    {
        var (assembly, diagnostics) = Generated.Compile($$"""
            using Net.Code.ADONet;
            namespace My.Namespace;

            [MapFromDataRecord]
            public partial class Person
            {
                public int Id { get; set; }
                public string Name { get; init; } = "";
                public string Label => Id + Name;
                public System.Collections.Generic.List<int> Tags { get; } = new();
                public int Secret { get; private set; }
                public static int Count { get; set; }
                public int this[int i] { get => i; set { } }
            }

            {{Reader}}
            """);
        await Assert.That(diagnostics).IsEmpty();
        var person = assembly.GetType("My.Namespace.Person", throwOnError: true)!;
        await Assert.That(person.GetProperty("Label")!.GetValue(Generated.Read(assembly, person, Row(1, "Alice")))).IsEqualTo("1Alice");
    }

    [Test]
    [Arguments("internal partial record Person(int Id, string Name);")]
    [Arguments("partial record Person(int Id, string Name);")]
    [Arguments("internal partial class Person { public int Id { get; set; } public string Name { get; set; } = \"\"; }")]
    public async Task InternalType_GetsAnInternalMapper(string declaration)
    {
        var (assembly, diagnostics) = Generated.Compile($$"""
            using Net.Code.ADONet;
            namespace My.Namespace;

            [MapFromDataRecord]
            {{declaration}}

            {{Reader}}
            """);
        await Assert.That(diagnostics).IsEmpty();
        await Assert.That(assembly.GetType("My.Namespace.PersonMapper", throwOnError: true)!.IsPublic).IsFalse();
        var person = assembly.GetType("My.Namespace.Person", throwOnError: true)!;
        await Assert.That(person.GetProperty("Name")!.GetValue(Generated.Read(assembly, person, Row(1, "Alice")))).IsEqualTo("Alice");
    }

    [Test]
    public async Task NestedTypesWithTheSameName_GetTheirOwnMapper()
    {
        var (assembly, diagnostics) = Generated.Compile($$"""
            using Net.Code.ADONet;
            namespace My.Namespace;

            public partial class O1 { [MapFromDataRecord] public partial record Person(int Id); }
            public partial class O2 { [MapFromDataRecord] public partial record Person(string Name); }
            public partial class O3 { [MapFromDataRecord] public partial record Other(int Id); }

            {{Reader}}
            """);
        await Assert.That(diagnostics).IsEmpty();
        await Assert.That(assembly.GetType("My.Namespace.O1_PersonMapper")).IsNotNull();
        await Assert.That(assembly.GetType("My.Namespace.O2_PersonMapper")).IsNotNull();
        await Assert.That(assembly.GetType("My.Namespace.OtherMapper")).IsNotNull();
        var person = assembly.GetType("My.Namespace.O2+Person", throwOnError: true)!;
        await Assert.That(person.GetProperty("Name")!.GetValue(Generated.Read(assembly, person, Row(1, "Alice")))).IsEqualTo("Alice");
    }

    [Test]
    public async Task ColumnAttribute_NextToAnotherAttribute_NamesTheColumn()
    {
        var (assembly, diagnostics) = Generated.Compile($$"""
            using System.ComponentModel.DataAnnotations;
            using System.ComponentModel.DataAnnotations.Schema;
            using Net.Code.ADONet;
            namespace My.Namespace;

            [MapFromDataRecord]
            public partial record Person([property: Key, Column("Id")] int Number);

            {{Reader}}
            """);
        await Assert.That(diagnostics).IsEmpty();
        var person = assembly.GetType("My.Namespace.Person", throwOnError: true)!;
        await Assert.That(person.GetProperty("Number")!.GetValue(Generated.Read(assembly, person, Row(5, "x")))).IsEqualTo(5);
    }

    [Test]
    [Arguments("public record Person(int Id, string Name);", "CS0311")]
    [Arguments("public class Person { public int Id { get; set; } }", "CS0311")]
    [Arguments("public struct Person { public int Id { get; set; } }", "CS0315")]
    public async Task GenericRead_WithTypeWithoutGeneratedMapper_DoesNotCompile(string declaration, string expectedError)
    {
        var source = $$"""
            using Net.Code.ADONet;
            namespace My.Namespace;

            {{declaration}}

            public static class Use
            {
                public static object Read(CommandBuilder cb) => cb.AsEnumerable<Person>();
            }
            """;

        var (_, compilation) = Generated.Run(source);

        var error = await Assert.That(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)).HasSingleItem();
        await Assert.That(error.Id).IsEqualTo(expectedError);
    }

    static DataTableReader Row(int id, string name)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add(id, name);
        var reader = table.CreateDataReader();
        if (!reader.Read())
            Assert.Fail("The table has no row.");
        return reader;
    }

    internal static class Generated
    {
        static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

        static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(IMapFromDataRecord<>).Assembly.Location)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray();

        public static (GeneratorDriverRunResult Result, Compilation Compilation) Run(string source)
        {
            var compilation = CSharpCompilation.Create(
                "InterfaceTests_" + Guid.NewGuid().ToString("N"),
                [CSharpSyntaxTree.ParseText(source, ParseOptions)],
                References,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
            var driver = CSharpGeneratorDriver.Create([new MappingGenerator().AsSourceGenerator()], parseOptions: ParseOptions)
                .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
            return (driver.GetRunResult(), output);
        }

        public static (Assembly Assembly, ImmutableArray<Diagnostic> Diagnostics) Compile(string source)
        {
            var (result, compilation) = Run(source);
            using var stream = new MemoryStream();
            var emitted = compilation.Emit(stream);
            if (!emitted.Success)
                Assert.Fail(string.Join(Environment.NewLine, emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
            stream.Position = 0;
            var context = new AssemblyLoadContext(compilation.AssemblyName, isCollectible: true);
            return (context.LoadFromStream(stream), Diagnostics(result, compilation));
        }

        /// <summary>The diagnostics of the generator and of the analyzer that goes with it.</summary>
        public static ImmutableArray<Diagnostic> Diagnostics(GeneratorDriverRunResult result, Compilation compilation)
            => [.. result.Diagnostics, .. compilation.WithAnalyzers([new PartialAnalyzer()]).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult()];

        public static object Read(Assembly assembly, Type type, IDataRecord record)
        {
            var read = assembly.GetType("My.Namespace.Reader", throwOnError: true)!.GetMethod("Read")!.MakeGenericMethod(type);
            try
            {
                return read.Invoke(null, [record])!;
            }
            catch (TargetInvocationException e) when (e.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }
    }
}
