using System.Collections.Concurrent;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.MSBuild;
using Microsoft.CodeAnalysis.Operations;

using Net.Code.ADONet.SourceGenerators;
using Net.Code.ADONet.SourceGenerators.Sql;

namespace Net.Code.ADONet.Tool.Commands;

/// <summary>A call of <c>IDb.Sql</c>. <paramref name="Sql"/> is null when the text is not constant.</summary>
/// <param name="File">The source file.</param>
/// <param name="Line">The line of the SQL, from 1.</param>
/// <param name="Sql">The SQL text.</param>
/// <param name="Mapped">The type the first result set is read into, when the call chain says so.</param>
/// <param name="ParameterTypes">The C# types of the parameters that the call chain supplies, as far as it shows them.</param>
internal sealed record SqlUse(string File, int Line, string? Sql, MappedType? Mapped, IReadOnlyDictionary<string, string>? ParameterTypes = null);

/// <summary>A type with a generated mapper, and the columns it reads.</summary>
internal sealed record MappedType(string Name, IReadOnlyList<MappedProperty> Properties);

/// <summary>
/// A mapped property; <paramref name="RejectsNull"/> when its type says that it is never null. <paramref name="Type"/> is the
/// type to check a column with, and <paramref name="TypeName"/> its name in C#.
/// </summary>
internal sealed record MappedProperty(string Name, string Column, bool RejectsNull, Type? Type = null, string? TypeName = null);

/// <summary>Reads the SQL in a C# project, as the compiler sees it.</summary>
internal static class ProjectReader
{
    /// <summary>The project file for a path to a project or a folder with one project.</summary>
    public static string Resolve(string? path, string currentDirectory)
    {
        var full = Path.GetFullPath(path ?? ".", currentDirectory);
        if (File.Exists(full))
        {
            return full.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ? full : throw new NetsqlException($"'{NetsqlException.Show(path!)}' is not a C# project.");
        }
        if (!Directory.Exists(full)) throw new NetsqlException($"The project '{NetsqlException.Show(path!)}' does not exist.");
        var projects = Directory.GetFiles(full, "*.csproj");
        return projects.Length switch
        {
            1 => projects[0],
            0 => throw new NetsqlException($"There is no C# project in '{full}'."),
            _ => throw new NetsqlException($"There are several C# projects in '{full}'; name one."),
        };
    }

    public static async Task<IReadOnlyList<SqlUse>> ReadAsync(string projectFile, CancellationToken cancellationToken)
    {
        var failures = new ConcurrentQueue<string>();
        using var workspace = MSBuildWorkspace.Create();
        using var handler = workspace.RegisterWorkspaceFailedHandler(e =>
        {
            if (e.Diagnostic.Kind == WorkspaceDiagnosticKind.Failure) failures.Enqueue(e.Diagnostic.Message);
        });

        Compilation? compilation;
        try
        {
            var project = await workspace.OpenProjectAsync(projectFile, cancellationToken: cancellationToken);
            compilation = await project.GetCompilationAsync(cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw NotLoaded(projectFile, e.Message);
        }
        if (compilation is null || SqlCallChain.Symbols.Find(compilation) is not { } symbols)
            throw NotLoaded(projectFile, failures.TryPeek(out var failure) ? failure : "it does not reference Net.Code.ADONet, or it is not restored (dotnet restore)");

        return Read(compilation, symbols, cancellationToken);
    }

    internal static IReadOnlyList<SqlUse> Read(Compilation compilation, SqlCallChain.Symbols symbols, CancellationToken cancellationToken)
    {
        var result = new List<SqlUse>();
        foreach (var tree in compilation.SyntaxTrees)
        {
            var root = tree.GetRoot(cancellationToken);
            var calls = root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(IsNamedSql).ToList();
            if (calls.Count == 0) continue;

            var model = compilation.GetSemanticModel(tree);
            // in code that does not compile, a call can be missed: that must not look like correct SQL
            if (model.GetDiagnostics(cancellationToken: cancellationToken).FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error) is { } error)
                throw new NetsqlException($"The project does not compile: {error}");

            foreach (var call in calls)
            {
                if (model.GetOperation(call, cancellationToken) is not IInvocationOperation operation || !symbols.IsSql(operation.TargetMethod)) continue;
                var argument = operation.Arguments[0].Value;
                var position = argument.Syntax.GetLocation().GetLineSpan();
                var sql = argument.ConstantValue is { HasValue: true, Value: string text } ? text : null;
                var line = position.StartLinePosition.Line + 1;
                if (sql is null || !SqlCallChain.TryCollectChain(operation, symbols, out var supplied, out var execute))
                {
                    result.Add(new SqlUse(position.Path, line, sql, null));
                    continue;
                }
                var types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var parameter in supplied)
                {
                    if (ClrTypes.OfParameter(parameter.Type) is { } type) types[parameter.Name] = type;
                }
                result.Add(new SqlUse(position.Path, line, sql, ReadInto(execute, symbols), types));
            }
        }
        return result;
    }

    private static bool IsNamedSql(InvocationExpressionSyntax call) => call.Expression switch
    {
        MemberAccessExpressionSyntax m => m.Name.Identifier.ValueText == "Sql",
        MemberBindingExpressionSyntax m => m.Name.Identifier.ValueText == "Sql",
        IdentifierNameSyntax n => n.Identifier.ValueText == "Sql",
        _ => false,
    };

    private static MappedType? ReadInto(IInvocationOperation execute, SqlCallChain.Symbols symbols)
    {
        var method = execute.TargetMethod.Name;
        if (!SqlCallChain.TypedReads.Contains(method) && !SqlCallChain.MultipleReads.Contains(method)) return null;
        // the database describes the first result set
        if (SqlCallChain.MappedType(execute, 0, symbols) is not { } type || MappedColumns.Of(type) is null) return null;
        return new MappedType(type.Name, [.. new MapperInfo(type).Properties.Select(p => new MappedProperty(p.Name, p.ColumnName, p.RejectsNull, ClrTypes.OfProperty(p.Type), ClrTypes.Name(p.Type)))]);
    }

    private static NetsqlException NotLoaded(string projectFile, string reason)
        => new($"The project {Path.GetFileName(projectFile)} cannot be loaded: {reason.Trim().TrimEnd('.')}.");
}
