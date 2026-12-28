using System.Data.Common;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace Net.Code.ADONet.Tool.Database;

/// <summary>
/// IBM's driver for DB2. It is not in the package of the tool: it is 175 MB for each platform and has a license of its own.
/// Who uses DB2 from .NET has it in the NuGet packages folder.
/// </summary>
internal static class DB2DriverFile
{
    /// <summary>The environment variable with the path of the driver, for when it is not in the NuGet packages folder.</summary>
    public const string Variable = "NETSQL_DB2_DRIVER";

    private const string AssemblyName = "IBM.Data.Db2";

    private static string Package => OperatingSystem.IsWindows() ? "Net.IBM.Data.Db2" : OperatingSystem.IsMacOS() ? "Net.IBM.Data.Db2-osx" : "Net.IBM.Data.Db2-lnx";

    /// <summary>The driver's factory.</summary>
    /// <param name="path">The value of <see cref="Variable"/>, or null.</param>
    public static DbProviderFactory Load(string? path)
    {
        try
        {
            var assembly = Loaded() ?? LoadFrom(string.IsNullOrWhiteSpace(path) ? Find(PackagesFolder()) : path);
            return (DbProviderFactory)assembly.GetType("IBM.Data.Db2.DB2Factory", throwOnError: true)!.GetField("Instance")!.GetValue(null)!;
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or TypeLoadException or TargetInvocationException or TypeInitializationException or UnauthorizedAccessException or ArgumentException)
        {
            throw new NetsqlException($"The DB2 driver cannot be loaded: {(e.InnerException ?? e).GetType().Name}.");
        }
    }

    private static Assembly? Loaded() => AssemblyLoadContext.Default.Assemblies.FirstOrDefault(a => a.GetName().Name == AssemblyName);

    private static string PackagesFolder() => Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } folder
        ? folder
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

    /// <summary>The newest driver in the packages folder that this .NET can load.</summary>
    internal static string Find(string packages)
    {
        var folder = Path.Combine(packages, Package.ToLowerInvariant());
        var files = !Directory.Exists(folder) ? [] : Directory.GetDirectories(folder)
            .Select(d => (Folder: d, Version: Version.TryParse(Path.GetFileName(d), out var v) ? v : null))
            .Where(d => d.Version is not null)
            .OrderByDescending(d => d.Version)
            .Select(d => FileIn(Path.Combine(d.Folder, "lib")));
        return files.FirstOrDefault(f => f is not null)
            ?? throw new NetsqlException($"The DB2 driver is not a part of netsql, and is not on this machine: restore a project that uses the package {Package}, or set {Variable} to the path of {AssemblyName}.dll.");
    }

    private static string? FileIn(string lib) => !Directory.Exists(lib) ? null : Directory.GetDirectories(lib)
        .Select(d => (File: Path.Combine(d, AssemblyName + ".dll"), Framework: Path.GetFileName(d)))
        .Where(f => File.Exists(f.File))
        // net10.0 before netstandard2.1, and not net11.0 on .NET 10
        .Select(f => (f.File, Version: f.Framework.StartsWith("netstandard", StringComparison.Ordinal) ? new Version(0, 0)
            : Version.TryParse(f.Framework.AsSpan("net".Length), out var v) && v.Major >= 5 && v.Major <= Environment.Version.Major ? v : null))
        .Where(f => f.Version is not null)
        .OrderByDescending(f => f.Version)
        .Select(f => f.File)
        .FirstOrDefault();

    private static Assembly LoadFrom(string file)
    {
        file = Path.GetFullPath(file);
        if (!File.Exists(file)) throw new NetsqlException($"The file that {Variable} names does not exist.");
        var native = NativeFolder(Path.GetDirectoryName(file)!);
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(file);
        NativeLibrary.SetDllImportResolver(assembly, (name, _, _) =>
            native is not null && new[] { name, name + ".dll", name + ".so", name + ".dylib" }.Select(n => Path.Combine(native, n)).FirstOrDefault(File.Exists) is { } library
                ? NativeLibrary.Load(library)
                : 0);
        return assembly;
    }

    /// <summary>The native part: next to the assembly in the output of a project, or in another folder of the package.</summary>
    private static string? NativeFolder(string folder)
    {
        var name = OperatingSystem.IsWindows() ? "bin" : "lib";
        return new[] { Path.Combine(folder, "clidriver", name), Path.Combine(folder, "..", "..", "buildTransitive", "clidriver", name) }
            .Select(Path.GetFullPath)
            .FirstOrDefault(Directory.Exists);
    }
}
