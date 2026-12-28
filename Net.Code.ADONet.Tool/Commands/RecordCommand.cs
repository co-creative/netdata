using System.Text;

using Microsoft.CodeAnalysis.CSharp;

using Net.Code.ADONet.Tool.Database;

using Convention = global::NamingConvention;

namespace Net.Code.ADONet.Tool.Commands;

/// <summary><c>netsql record</c>: the source of the record that reads a query's result.</summary>
internal static class RecordCommand
{
    // types in the namespace System; the others are C# keywords
    private static readonly HashSet<string> SystemTypes = ["DateOnly", "TimeOnly", "TimeSpan", "DateTime", "DateTimeOffset", "Guid"];

    // members a record has, or cannot have
    private static readonly HashSet<string> Reserved =
        ["Clone", "Equals", "EqualityContract", "GetHashCode", "GetType", "ToString", "PrintMembers", "Deconstruct", "MemberwiseClone", "Finalize", "ReferenceEquals"];

    public static async Task<string> RunAsync(IDatabase database, string name, string? @namespace, string sql, IReadOnlyDictionary<string, string> parameterTypes, CancellationToken cancellationToken)
    {
        if (!IsIdentifier(name)) throw new NetsqlException($"'{NetsqlException.Show(name)}' is not a valid name for a record.");
        if (@namespace is not null && !@namespace.Split('.').All(IsIdentifier)) throw new NetsqlException($"'{NetsqlException.Show(@namespace)}' is not a valid namespace.");
        var query = await DescribeCommand.RunAsync(database, sql, parameterTypes, cancellationToken);
        return Write(name, @namespace, query.Columns);
    }

    internal static string Write(string name, string? @namespace, IReadOnlyList<QueryColumn> columns)
    {
        if (columns.Count == 0) throw new NetsqlException("The SQL returns no columns, so there is nothing to read into a record.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            // PostgreSQL calls an expression without alias ?column?
            if (column.Name is "" or "?column?") throw new NetsqlException($"Column {i + 1} has no name; add an alias (AS name).");
            if (!seen.Add(column.Name)) throw new NetsqlException($"Column {i + 1} has the same name as an earlier column, '{column.Name}'; add an alias (AS name).");
            if (column.CSharpType is null)
                throw new NetsqlException($"Column '{column.Name}' has {(column.Type == QueryColumn.Unknown ? "an unknown type; give it one in the SQL, with CAST" : $"type {column.Type}, which a generated mapper cannot read; convert it in the SQL, or leave it out")}.");
        }

        var properties = PropertyNames(name, columns);
        var pairs = columns.Zip(properties, (column, property) => (Column: column, Property: property)).ToList();
        // the first convention that gives every column its exact name; PascalCase needs no setting
        Convention? covering = null;
        foreach (var candidate in new[] { Convention.PascalCase, Convention.lowercase, Convention.UPPERCASE })
        {
            if (covering is null && pairs.All(p => p.Property.Transform(candidate) == p.Column.Name)) covering = candidate;
        }
        var parameters = pairs.Select(p =>
        {
            // without a covering convention a column is looked up by the property name, ignoring case
            var attribute = covering is null && !p.Property.Equals(p.Column.Name, StringComparison.OrdinalIgnoreCase)
                ? $"[property: Column({SymbolDisplay.FormatLiteral(p.Column.Name, quote: true)})] "
                : "";
            return $"{attribute}{p.Column.CSharpType}{(p.Column.Nullable is false ? "" : "?")} {p.Property}";
        }).ToList();

        var source = new StringBuilder();
        if (columns.Any(c => SystemTypes.Contains(c.CSharpType!))) source.Append("using System;\n");
        if (parameters.Any(p => p.StartsWith('['))) source.Append("using System.ComponentModel.DataAnnotations.Schema;\n");
        source.Append("using Net.Code.ADONet;\n\n");
        if (@namespace is not null) source.Append($"namespace {@namespace};\n\n");
        source.Append(covering is null or Convention.PascalCase ? "[MapFromDataRecord]\n" : $"[MapFromDataRecord(ColumnNamingConvention = NamingConvention.{covering})]\n");
        var line = $"public partial record {name}({string.Join(", ", parameters)});\n";
        source.Append(line.Length <= 120 ? line : $"public partial record {name}(\n    {string.Join(",\n    ", parameters)});\n");
        return source.ToString();
    }

    private static List<string> PropertyNames(string record, IReadOnlyList<QueryColumn> columns)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var column in columns)
        {
            var name = PascalCase(column.Name);
            if (name == record || Reserved.Contains(name)) name += "Value";
            var unique = name;
            for (var i = 2; !used.Add(unique); i++) unique = $"{name}{i}";
            result.Add(unique);
        }
        return result;
    }

    /// <summary><c>unit_price</c>, <c>UNIT_PRICE</c> and <c>unit price</c> are <c>UnitPrice</c>; <c>UnitPrice</c> stays.</summary>
    internal static string PascalCase(string column)
    {
        var name = new StringBuilder();
        foreach (var word in new string([.. column.Select(c => char.IsLetterOrDigit(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            name.Append(char.ToUpperInvariant(word[0]));
            name.Append(word.Any(char.IsLower) ? word[1..] : word[1..].ToLowerInvariant());
        }
        if (name.Length == 0) return "Column";
        return char.IsLetter(name[0]) ? name.ToString() : $"Column{name}";
    }

    private static bool IsIdentifier(string name) => SyntaxFacts.IsValidIdentifier(name) && SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None
        // contextual keywords that cannot be the name of a type
        && name is not ("record" or "var" or "dynamic" or "required" or "scoped" or "file" or "partial" or "where" or "nint" or "nuint" or "notnull" or "unmanaged" or "field" or "extension" or "await" or "yield");
}
