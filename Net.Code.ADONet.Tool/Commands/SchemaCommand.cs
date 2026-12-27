using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

using Net.Code.ADONet.Tool.Database;

namespace Net.Code.ADONet.Tool.Commands;

/// <summary>The document of <c>netsql schema</c>; <paramref name="Version"/> is the version of its format.</summary>
internal sealed record SchemaDocument([property: JsonPropertyName("netsql-schema")] int Version, IReadOnlyList<TableInfo> Tables);

/// <summary><c>netsql schema</c>: the tables and views that match.</summary>
internal static class SchemaCommand
{
    /// <param name="database">The database to ask.</param>
    /// <param name="patterns">Patterns for <c>name</c> or <c>schema.name</c>, with <c>*</c> as wildcard; none for all.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public static async Task<SchemaDocument> RunAsync(IDatabase database, IReadOnlyList<string> patterns, CancellationToken cancellationToken)
    {
        var tables = await database.GetTablesAsync(cancellationToken);
        var matches = patterns.Select(Matcher).ToList();
        return new SchemaDocument(1, matches.Count == 0
            ? tables
            : [.. tables.Where(t => matches.Any(m => m.IsMatch(t.Name) || m.IsMatch($"{t.Schema}.{t.Name}")))]);
    }

    private static Regex Matcher(string pattern)
        => new($"^{Regex.Escape(pattern).Replace(@"\*", ".*", StringComparison.Ordinal)}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
}
