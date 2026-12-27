using System.Text;
using System.Text.RegularExpressions;

using Net.Code.ADONet.Tool.Database;

namespace Net.Code.ADONet.Tool.Commands;

/// <summary><c>netsql describe</c>: the parameters and result columns of a query.</summary>
internal static partial class DescribeCommand
{
    public static Task<QueryDescription> RunAsync(IDatabase database, string sql, IReadOnlyDictionary<string, string> parameterTypes, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sql)) throw new NetsqlException("The SQL is empty.");
        return database.DescribeAsync(sql, parameterTypes, cancellationToken);
    }

    /// <summary>Reads <c>name=type</c> pairs; the name may have its prefix.</summary>
    public static IReadOnlyDictionary<string, string> ParameterTypes(IEnumerable<string> pairs)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in pairs)
        {
            var match = Pair().Match(pair);
            if (!match.Success) throw new NetsqlException($"'{NetsqlException.Show(pair)}' is not a parameter type; write name=type, such as id=int or name=nvarchar(50).");
            result[match.Groups["name"].Value] = match.Groups["type"].Value;
        }
        return result;
    }

    [GeneratedRegex(@"^\s*[@:]?(?<name>\w+)\s*=\s*(?<type>[\w][\w .,()\[\]""]*?)\s*$")]
    private static partial Regex Pair();

    public static string ToText(QueryDescription query)
    {
        var text = new StringBuilder();
        Table(text, "parameters", [.. query.Parameters.Select(p => new[] { p.Name, p.Type })]);
        Table(text, "columns", [.. query.Columns.Select(c => new[]
        {
            c.Name.Length > 0 ? c.Name : "(no name)", c.Type, c.CSharpType ?? "(not supported)",
            c.Nullable switch { true => "null", false => "not null", null => "null unknown" },
        })]);
        return text.ToString();
    }

    private static void Table(StringBuilder text, string title, List<string[]> rows)
    {
        text.Append(title).Append(rows.Count == 0 ? ": none\n" : "\n");
        foreach (var row in rows)
        {
            var cells = row.Select((cell, i) => i == row.Length - 1 ? cell : cell.PadRight(rows.Max(r => r[i].Length)));
            text.Append("  ").AppendJoin("  ", cells).Append('\n');
        }
    }
}
