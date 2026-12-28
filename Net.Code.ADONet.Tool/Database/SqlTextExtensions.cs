using System.Text;

using Net.Code.ADONet.SourceGenerators.Sql;

namespace Net.Code.ADONet.Tool.Database;

internal static class SqlTextExtensions
{
    /// <summary>The SQL with a cast around each parameter whose type is known.</summary>
    public static string WithTypes(this SqlText sql, IReadOnlyDictionary<string, string> types)
    {
        var result = new StringBuilder(sql.Sql);
        foreach (var p in sql.Parameters.Reverse())
        {
            if (types.TryGetValue(p.Name, out var type))
                result.Remove(p.Start, p.Length).Insert(p.Start, $"CAST({p} AS {type})");
        }
        return result.ToString();
    }

    /// <summary>The parameters of the SQL for a database that does not tell their types: the supplied type, or unknown.</summary>
    public static List<QueryParameter> ParametersWith(this SqlText sql, IReadOnlyDictionary<string, string> types)
        => [.. sql.ParameterNames.Select(name => new QueryParameter(name, types.GetValueOrDefault(name) ?? QueryColumn.Unknown))];

    /// <summary>Whether the SQL has this word, outside strings and comments.</summary>
    public static bool HasWord(this SqlText sql, IReadOnlySet<string> words)
        => sql.Tokens.Any(t => t.Kind == SqlTokenKind.Identifier && words.Contains(t.Text));
}
