using System.Text;

using Net.Code.ADONet.Tool.Database;

namespace Net.Code.ADONet.Tool.Commands;

/// <summary>The result of <c>netsql check</c>.</summary>
/// <param name="Checked">How many SQL texts the database analysed.</param>
/// <param name="Problems">What is wrong.</param>
/// <param name="NotChecked">The SQL texts nothing is known about, with the reason.</param>
internal sealed record CheckResult(int Checked, IReadOnlyList<CheckMessage> Problems, IReadOnlyList<CheckMessage> NotChecked);

/// <summary>A message about the SQL on a line; <paramref name="Kind"/> is one of the constants of <see cref="CheckCommand"/>.</summary>
internal sealed record CheckMessage(string File, int Line, string Kind, string Message);

/// <summary><c>netsql check</c>: compares the SQL in a project with the database.</summary>
internal static class CheckCommand
{
    public const string InvalidSql = "invalid-sql";
    public const string MissingColumn = "missing-column";
    public const string NullableColumn = "nullable-column";
    public const string NotConstant = "not-constant";
    public const string NotAnalyzed = "not-analyzed";

    /// <param name="database">The database to ask.</param>
    /// <param name="uses">The SQL in the project.</param>
    /// <param name="folder">File names in the result are relative to this folder.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    public static async Task<CheckResult> RunAsync(IDatabase database, IReadOnlyList<SqlUse> uses, string folder, CancellationToken cancellationToken)
    {
        var problems = new List<CheckMessage>();
        var notChecked = new List<CheckMessage>();
        var described = new Dictionary<string, (QueryDescription? Query, NetsqlException? Error)>(StringComparer.Ordinal);
        var count = 0;
        foreach (var use in uses.OrderBy(u => u.File, StringComparer.Ordinal).ThenBy(u => u.Line))
        {
            CheckMessage Message(string kind, string message)
                => new(Path.GetRelativePath(folder, use.File).Replace('\\', '/'), use.Line, kind, message);

            if (string.IsNullOrWhiteSpace(use.Sql))
            {
                notChecked.Add(Message(NotConstant, use.Sql is null ? "The SQL is not constant." : "The SQL is empty."));
                continue;
            }
            if (!described.TryGetValue(use.Sql, out var result))
            {
                try
                {
                    result = (await database.DescribeAsync(use.Sql, new Dictionary<string, string>(), cancellationToken), null);
                }
                catch (Exception e) when (e is SqlRejectedException or SqlNotAnalyzedException)
                {
                    result = (null, (NetsqlException)e);
                }
                described.Add(use.Sql, result);
            }
            if (result.Error is SqlNotAnalyzedException unknown)
            {
                notChecked.Add(Message(NotAnalyzed, unknown.Message));
                continue;
            }
            count++;
            if (result.Query is not { } query)
            {
                problems.Add(Message(InvalidSql, $"The database rejects the SQL: {result.Error!.Message}"));
                continue;
            }
            if (use.Mapped is not { } type) continue;
            foreach (var property in type.Properties)
            {
                // as the mapper looks it up: the exact name, else ignoring case
                var column = query.Columns.FirstOrDefault(c => c.Name == property.Column)
                    ?? query.Columns.FirstOrDefault(c => c.Name.Equals(property.Column, StringComparison.OrdinalIgnoreCase));
                if (column is null)
                    problems.Add(Message(MissingColumn, $"{type.Name} maps column '{property.Column}', which the query does not return."));
                else if (column.Nullable is true && property.RejectsNull)
                    problems.Add(Message(NullableColumn, $"Column '{column.Name}' can be NULL, but {type.Name}.{property.Name} is not nullable."));
            }
        }
        return new CheckResult(count, problems, notChecked);
    }

    public static string ToText(CheckResult result)
    {
        var text = new StringBuilder();
        foreach (var p in result.Problems) text.Append($"{p.File}({p.Line}): {p.Message}\n");
        if (result.Problems.Count > 0) text.Append('\n');
        text.Append($"{result.Checked} SQL {(result.Checked == 1 ? "text" : "texts")} checked, {result.Problems.Count} {(result.Problems.Count == 1 ? "problem" : "problems")}, {result.NotChecked.Count} not checked\n");
        foreach (var n in result.NotChecked) text.Append($"  not checked: {n.File}({n.Line}): {n.Message}\n");
        return text.ToString();
    }
}
