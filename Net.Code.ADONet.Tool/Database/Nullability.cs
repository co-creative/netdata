using System.Collections.Immutable;

using Net.Code.ADONet.SourceGenerators.Sql;

namespace Net.Code.ADONet.Tool.Database;

/// <summary>
/// A database reports that an expression can be NULL when it does not know it: SQL Server also <c>COUNT(*)</c> and
/// <c>CAST(Id AS bigint)</c> of a column that is not null. This corrects its answer from the text of the select list: an
/// expression that is never NULL is not null, another one is unknown, and only a column and an aggregate over the whole
/// table keep the answer of the database.
/// </summary>
internal static class Nullability
{
    private enum Answer { AsReported, Unknown, NotNull }

    private static readonly HashSet<string> NeverNull = new(StringComparer.OrdinalIgnoreCase)
        { "COUNT", "COUNT_BIG", "APPROX_COUNT_DISTINCT", "ROW_NUMBER", "RANK", "DENSE_RANK", "NTILE" };

    // NULL when there are no rows, unless there is a GROUP BY
    private static readonly HashSet<string> NullWithoutRows = new(StringComparer.OrdinalIgnoreCase)
        { "SUM", "MIN", "MAX", "AVG", "STRING_AGG", "STDEV", "STDEVP", "VAR", "VARP" };

    /// <summary>The columns, with what the select list says about those that the database reports as nullable.</summary>
    /// <remarks>Where the select list is not certain, SQL Server is right about most columns; for the others, see <see cref="CorrectOrUnknown"/>.</remarks>
    public static IReadOnlyList<QueryColumn> Correct(SqlText sql, IReadOnlyList<QueryColumn> columns) => TryCorrect(sql, columns) ?? columns;

    /// <summary>As <see cref="Correct"/>, but a nullable column is unknown when the select list is not certain.</summary>
    public static IReadOnlyList<QueryColumn> CorrectOrUnknown(SqlText sql, IReadOnlyList<QueryColumn> columns)
        => TryCorrect(sql, columns) ?? [.. columns.Select(c => c.Nullable is true ? c with { Nullable = null } : c)];

    /// <summary>
    /// The expression of each column, without its alias, or null for a column that comes from a <c>*</c>. An empty list when
    /// the first statement is not a query. For a set operation these are the expressions of its first part.
    /// </summary>
    public static IReadOnlyList<List<SqlToken>?> Expressions(SqlText sql, int columns)
    {
        if (!sql.IsWellFormed || FirstQuery(sql.Tokens) is not { } query || Selects(query) is not [var select, ..]) return [];
        var items = SelectList.Items(query, select);
        var firstStar = items.FindIndex(SelectList.IsStar);
        var lastStar = items.FindLastIndex(SelectList.IsStar);
        if (firstStar < 0 ? items.Count != columns : items.Count - 1 > columns) return [];
        return [.. Enumerable.Range(0, columns).Select(i =>
            firstStar < 0 || i < firstStar ? WithoutAlias(items[i])
            : i - (columns - items.Count) > lastStar ? WithoutAlias(items[i - (columns - items.Count)])
            : null)];
    }

    /// <summary>Whether the select list groups: without it, an aggregate gives a row when there are none.</summary>
    public static bool HasGroupBy(SqlText sql) => sql.Tokens.Any(t => t.IsKeyword("GROUP"));

    private static IReadOnlyList<QueryColumn>? TryCorrect(SqlText sql, IReadOnlyList<QueryColumn> columns)
    {
        if (columns.All(c => c.Nullable is not true)) return columns;
        if (!sql.IsWellFormed || FirstQuery(sql.Tokens) is not { } query || HasOtherColumns(query)) return null;

        var answers = new List<Answer[]>();
        foreach (var select in Selects(query))
        {
            if (AnswersOf(query, select, columns) is not { } found) return null;
            answers.Add(found);
        }
        if (answers.Count == 0) return null;
        return [.. columns.Select((c, i) => c.Nullable is not true ? c : c with
        {
            Nullable = answers.All(a => a[i] is Answer.AsReported) ? true : answers.All(a => a[i] is Answer.NotNull) ? false : null
        })];
    }

    /// <summary>The statement that returns the first result set, or null when that is not certain.</summary>
    private static ImmutableArray<SqlToken>? FirstQuery(ImmutableArray<SqlToken> tokens)
    {
        foreach (var separated in SelectList.Statements(tokens))
        {
            var statement = separated;
            // SET NOCOUNT ON, often without a ';'
            while (statement is [var set, _, var value, _, ..] && set.IsKeyword("SET") && (value.IsKeyword("ON") || value.IsKeyword("OFF"))) statement = statement[3..];
            if (statement[0].IsKeyword("DECLARE") || statement[0].IsKeyword("SET"))
            {
                // statements do not need a ';' between them
                if (Selects(statement).Count > 0) return null;
                continue;
            }
            if (!statement[0].IsKeyword("SELECT") && !statement[0].IsKeyword("WITH")) return null;
            return SelectList.HasInto(statement) || IsAssignment(statement) ? null : statement;
        }
        return null;
    }

    /// <summary>
    /// Whether the select lists do not say what all columns are: a set operation with a part in parentheses, or FOR JSON and
    /// FOR XML, which return one column with text.
    /// </summary>
    private static bool HasOtherColumns(ImmutableArray<SqlToken> tokens)
    {
        var depth = 0;
        for (var i = 0; i < tokens.Length - 1; i++)
        {
            if (tokens[i].IsOperator("(")) depth++;
            else if (tokens[i].IsOperator(")")) depth--;
            else if (depth > 0) continue;
            else if (tokens[i].IsKeyword("FOR") && (tokens[i + 1].IsKeyword("JSON") || tokens[i + 1].IsKeyword("XML"))) return true;
            else if ((tokens[i].IsKeyword("UNION") || tokens[i].IsKeyword("EXCEPT") || tokens[i].IsKeyword("INTERSECT"))
                && (tokens[i + 1].IsOperator("(") || (tokens[i + 1].IsKeyword("ALL") && i + 2 < tokens.Length && tokens[i + 2].IsOperator("(")))) return true;
        }
        return false;
    }

    private static bool IsAssignment(ImmutableArray<SqlToken> statement)
        => Selects(statement) is [var first, ..] && SelectList.Items(statement, first)[0] is [{ Kind: SqlTokenKind.NamedParameter }, var next, ..] && next.IsOperator("=");

    /// <summary>The index of the first SELECT that is not in parentheses, and of those that a UNION or so combines with it.</summary>
    private static List<int> Selects(ImmutableArray<SqlToken> tokens)
    {
        var result = new List<int>();
        var depth = 0;
        for (var i = 0; i < tokens.Length; i++)
        {
            if (tokens[i].IsOperator("(")) depth++;
            else if (tokens[i].IsOperator(")")) depth--;
            else if (depth == 0 && tokens[i].IsKeyword("SELECT") && (result.Count == 0 || SelectList.IsSetOperator(tokens[i - 1]))) result.Add(i);
        }
        return result;
    }

    private static Answer[]? AnswersOf(ImmutableArray<SqlToken> tokens, int select, IReadOnlyList<QueryColumn> columns)
    {
        var count = columns.Count;
        var items = SelectList.Items(tokens, select);
        var firstStar = items.FindIndex(SelectList.IsStar);
        var lastStar = items.FindLastIndex(SelectList.IsStar);
        if (firstStar < 0 ? items.Count != count : items.Count - 1 > count) return null;

        var grouped = IsGrouped(tokens, select);
        // what a * returns, by name
        var result = columns.Select(c => firstStar >= 0 && IsExpression(c.Name, tokens, []) ? Answer.Unknown : Answer.AsReported).ToArray();
        for (var i = 0; i < items.Count; i++)
        {
            // the columns before the first * and after the last one; it is not known how many each * returns
            if (firstStar < 0 || i < firstStar) result[i] = AnswerOf(items[i], tokens, grouped);
            else if (i > lastStar) result[count - items.Count + i] = AnswerOf(items[i], tokens, grouped);
        }
        return result;
    }

    private static bool IsGrouped(ImmutableArray<SqlToken> tokens, int select)
    {
        var depth = 0;
        for (var i = select + 1; i < tokens.Length; i++)
        {
            if (tokens[i].IsOperator("(")) depth++;
            else if (tokens[i].IsOperator(")")) depth--;
            else if (depth == 0 && tokens[i].IsKeyword("SELECT")) return false;
            else if (depth == 0 && tokens[i].IsKeyword("GROUP")) return true;
        }
        return false;
    }

    private static Answer AnswerOf(List<SqlToken> item, ImmutableArray<SqlToken> all, bool grouped)
    {
        var expression = WithoutAlias(item);
        if (expression.Count == 0) return Answer.AsReported;
        if (expression is [var only] && only.IsKeyword("NULL")) return Answer.AsReported;
        // a subquery or a common table expression can give the name to an expression
        if (SelectList.IsDottedName(expression)) return IsExpression(expression[^1].Value, all, []) ? Answer.Unknown : Answer.AsReported;
        if (IsCaseWithoutElse(expression)) return Answer.AsReported;
        if (expression is not [{ Kind: SqlTokenKind.Identifier } function, var open, ..] || !open.IsOperator("(")) return Answer.Unknown;

        var close = CloseOf(expression, 1);
        var whole = close == expression.Count - 1;
        var over = close + 2 < expression.Count && expression[close + 1].IsKeyword("OVER") && expression[close + 2].IsOperator("(")
            && CloseOf(expression, close + 2) == expression.Count - 1;
        if (NeverNull.Contains(function.Text) && (whole || over)) return Answer.NotNull;
        if (function.IsKeyword("NULLIF") && whole) return Answer.AsReported;
        // the first or last row has none, unless the third argument is a default
        if ((function.IsKeyword("LAG") || function.IsKeyword("LEAD")) && over && CommasIn(expression, close) < 2) return Answer.AsReported;
        if (NullWithoutRows.Contains(function.Text) && whole && !grouped) return Answer.AsReported;
        if (function.IsKeyword("COALESCE") && whole && expression[close - 1].Kind is SqlTokenKind.Number or SqlTokenKind.String
            && expression[close - 2].IsOperator(",")) return Answer.NotNull;
        return Answer.Unknown;
    }

    private static List<SqlToken> WithoutAlias(List<SqlToken> item)
    {
        if (item is [_, var equals, _, ..] && equals.IsOperator("=")) return item[2..];
        if (SelectList.IsDottedName(item) || item.Count < 2) return item;
        if (item[^2].IsKeyword("AS")) return item[..^2];
        return SelectList.NameOf(item) is null ? item : item[..^1];
    }

    private static bool IsCaseWithoutElse(List<SqlToken> expression)
    {
        if (!expression[0].IsKeyword("CASE")) return false;
        var depth = 0;
        for (var i = 0; i < expression.Count; i++)
        {
            if (expression[i].IsKeyword("CASE") || expression[i].IsOperator("(")) depth++;
            else if (expression[i].IsOperator(")")) depth--;
            else if (depth == 1 && expression[i].IsKeyword("ELSE")) return false;
            else if (expression[i].IsKeyword("END") && --depth == 0) return i == expression.Count - 1;
        }
        return false;
    }

    private static int CommasIn(List<SqlToken> tokens, int close)
    {
        var depth = 0;
        var count = 0;
        for (var i = 1; i < close; i++)
        {
            if (tokens[i].IsOperator("(")) depth++;
            else if (tokens[i].IsOperator(")")) depth--;
            else if (depth == 1 && tokens[i].IsOperator(",")) count++;
        }
        return count;
    }

    /// <summary>
    /// Whether a subquery or a common table expression can give the name to an expression, directly or through another name.
    /// The database then calls the column nullable because of the expression.
    /// </summary>
    private static bool IsExpression(string name, ImmutableArray<SqlToken> all, HashSet<string> seen)
    {
        if (!seen.Add(name.ToUpperInvariant())) return false;
        for (var i = 1; i < all.Length; i++)
        {
            if (all[i].Kind is not (SqlTokenKind.Identifier or SqlTokenKind.QuotedIdentifier) || !all[i].Value.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            // COUNT(*) A
            if (all[i - 1].IsOperator(")")) return true;
            // x AS A
            if (all[i - 1].IsKeyword("AS") && (ColumnBefore(all, i - 1) is not { } column || IsExpression(column, all, seen))) return true;
            // A = x
            if (i + 1 < all.Length && all[i + 1].IsOperator("=") && (all[i - 1].IsKeyword("SELECT") || all[i - 1].IsOperator(","))) return true;
            // WITH c (A) AS (SELECT x)
            if (ItemOfColumnList(all, i) is { } item && (!SelectList.IsDottedName(item) || IsExpression(item[^1].Value, all, seen))) return true;
        }
        return false;
    }

    /// <summary>The column in <c>SELECT t.Q AS A</c>, or null when the item is something else.</summary>
    private static string? ColumnBefore(ImmutableArray<SqlToken> all, int alias)
    {
        var start = alias - 1;
        while (start >= 2 && all[start - 1].IsOperator(".")) start -= 2;
        return start >= 1 && all[alias - 1].Kind is SqlTokenKind.Identifier or SqlTokenKind.QuotedIdentifier && !all[alias - 1].IsKeyword("END") && !all[alias - 1].IsKeyword("NULL")
            && (all[start - 1].IsKeyword("SELECT") || all[start - 1].IsKeyword("DISTINCT") || all[start - 1].IsOperator(","))
            ? all[alias - 1].Value
            : null;
    }

    /// <summary>The select item for a name in the column list of a common table expression, or null when it is not in one.</summary>
    private static List<SqlToken>? ItemOfColumnList(ImmutableArray<SqlToken> all, int name)
    {
        var open = name - 1;
        while (open > 1 && all[open].IsOperator(",")) open -= 2;
        var close = name + 1;
        while (close < all.Length && all[close].IsOperator(",")) close += 2;
        if (open < 1 || !all[open].IsOperator("(") || close + 3 >= all.Length || !all[close].IsOperator(")")
            || !all[close + 1].IsKeyword("AS") || !all[close + 2].IsOperator("(") || !all[close + 3].IsKeyword("SELECT")) return null;
        var end = CloseOf([.. all], close + 2);
        if (end < 0) return null;
        var items = SelectList.Items(all[(close + 3)..end], 0);
        var position = (name - open - 1) / 2;
        return position < items.Count && !items.Exists(SelectList.IsStar) ? WithoutAlias(items[position]) : null;
    }

    public static int CloseOf(List<SqlToken> tokens, int open)
    {
        var depth = 0;
        for (var i = open; i < tokens.Count; i++)
        {
            if (tokens[i].IsOperator("(")) depth++;
            else if (tokens[i].IsOperator(")") && --depth == 0) return i;
        }
        return -1;
    }
}
