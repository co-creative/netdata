namespace Net.Code.ADONet;
/// <summary>
/// How .NET names map to database names.
/// </summary>
/// <param name="ToDb">Turns a property or type name into a column or table name (e.g. OrderDate to ORDER_DATE).</param>
/// <param name="Escape">The parameter prefix in SQL, such as '@' or ':'.</param>
/// <remarks>
/// Conventions are compared by their delegates. Create a convention (or a <see cref="DbConfig"/>) once and reuse it:
/// a new one with new lambdas for every Db defeats the caches that are kept per convention.
/// </remarks>
public record struct MappingConvention(Func<string, string> ToDb, char Escape)
{
    /// <summary>
    /// No transformation: tables and columns are named like the .NET types and properties.
    /// </summary>
    public static readonly MappingConvention Default = new(StringExtensions.NoOp, '@');

    /// <summary>The parameter name for a name, with the escape character in front, such as <c>@Id</c>.</summary>
    /// <param name="s">The name.</param>
    public string Parameter(string s) => $"{Escape}{s}";
}
