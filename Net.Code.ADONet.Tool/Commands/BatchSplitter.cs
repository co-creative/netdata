using System.Text.RegularExpressions;

namespace Net.Code.ADONet.Tool.Commands;

/// <summary>
/// Splits a script at <c>GO</c>, which SQL Server's own tools do too: the server does not know it. It counts only on a line
/// of its own, outside strings, quoted names and comments.
/// </summary>
internal static partial class BatchSplitter
{
    /// <summary>The batches that have any text.</summary>
    public static IReadOnlyList<string> Split(string script)
    {
        List<string> batches = [];
        var start = 0;
        var i = 0;
        while (i < script.Length)
        {
            if ((i == 0 || script[i - 1] == '\n') && Separator().Match(script, i) is { Success: true } go)
            {
                if (go.Groups["count"].Success) throw new NetsqlException($"'{go.Value.Trim()}' would run a batch several times, which netsql does not do.");
                batches.Add(script[start..i]);
                start = i = go.Index + go.Length;
                continue;
            }
            i = script[i] switch
            {
                '\'' or '"' => EndOfQuoted(script, i, script[i]),
                '[' => EndOfQuoted(script, i, ']'),
                '-' when IsAt(script, i, "--") => script.IndexOf('\n', i) is >= 0 and var end ? end : script.Length,
                '/' when IsAt(script, i, "/*") => EndOfComment(script, i),
                _ => i + 1,
            };
        }
        batches.Add(script[start..]);
        return [.. batches.Where(b => !string.IsNullOrWhiteSpace(b))];
    }

    // a doubled quote ends one quoted part and starts the next
    private static int EndOfQuoted(string script, int start, char quote)
        => script.IndexOf(quote, start + 1) is >= 0 and var end ? end + 1 : script.Length;

    // comments of SQL Server can be nested
    private static int EndOfComment(string script, int start)
    {
        var depth = 0;
        for (var i = start; i < script.Length - 1; i++)
        {
            if (IsAt(script, i, "/*")) depth++;
            else if (IsAt(script, i, "*/")) depth--;
            else continue;
            i++;
            if (depth == 0) return i + 1;
        }
        return script.Length;
    }

    private static bool IsAt(string script, int i, string text) => string.CompareOrdinal(script, i, text, 0, text.Length) == 0;

    [GeneratedRegex(@"\G[ \t]*GO(?:[ \t]+(?<count>\d+))?[ \t]*(?:--[^\r\n]*)?\r?(?:\n|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Separator();
}
