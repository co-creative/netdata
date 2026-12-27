using System.Diagnostics;

namespace Net.Code.ADONet.Tool.Tests;

/// <summary>A restored C# project in a temporary folder that references the library and its generator.</summary>
public sealed class SampleProject : IDisposable
{
    private const string Data = """
        using Net.Code.ADONet;
        namespace Sample;
        public static class Queries { public const string People = "SELECT * FROM Person"; }
        [MapFromDataRecord] public partial record Person(int Id, string Name, string? Email);
        """;

    public string Folder { get; } = Directory.CreateTempSubdirectory("netsql-sample-").FullName;

    public string ProjectFile => Path.Combine(Folder, "Sample.csproj");

    public string CodeFile => Path.Combine(Folder, "Code.cs");

    public static async Task<SampleProject> CreateAsync(string body, bool restore = true)
    {
        var sample = new SampleProject();
        var library = typeof(IDb).Assembly.Location;
        var generator = typeof(SourceGenerators.MappingGenerator).Assembly.Location;
        var references = restore ? $"""<Reference Include="{library}" /><Analyzer Include="{generator}" />""" : """<PackageReference Include="Net.Code.ADONet" Version="7.0.0" />""";
        await File.WriteAllTextAsync(sample.ProjectFile, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net11.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
              <ItemGroup>{references}</ItemGroup>
            </Project>
            """);
        await File.WriteAllTextAsync(Path.Combine(sample.Folder, "Data.cs"), Data);
        await sample.WriteAsync(body);
        if (restore)
        {
            var start = new ProcessStartInfo("dotnet", ["restore", sample.ProjectFile]) { RedirectStandardOutput = true, WorkingDirectory = sample.Folder };
            using var process = Process.Start(start)!;
            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) throw new InvalidOperationException(output);
        }
        return sample;
    }

    /// <summary>Writes Code.cs: the body starts on line 5.</summary>
    public Task WriteAsync(string body) => File.WriteAllTextAsync(CodeFile, $$"""
        using Net.Code.ADONet;
        namespace Sample;
        public static class Code { public static void M(IDb db, string query)
        {
        {{body}}
        } }
        """);

    public void Dispose()
    {
        try { Directory.Delete(Folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
