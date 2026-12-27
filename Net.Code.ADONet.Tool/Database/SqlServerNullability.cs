using System.Collections.Immutable;

using Net.Code.ADONet.SourceGenerators.Sql;

namespace Net.Code.ADONet.Tool.Database;

/// <summary>
/// SQL Server reports that nearly every expression can be NULL, also <c>COUNT(*)</c> and <c>CAST(Id AS bigint)</c> of a
/// column that is not null. This corrects its answer from the text of the select list: an expression that is never NULL is
/// not null, another one is unknown, and only a column and an aggregate over the whole table keep the answer of SQL Server.
/// </summary>
internal static class SqlServerNullability
{
    private enum Answer { AsReported, Unknown, NotNull }

    private static readonly HashSet<string> NeverNull = new(StringComparer.OrdinalIgnoreCase)
        { "COUNT", "COUNT_BIG", "APPROX_COUNT_DISTINCT", "ROW_NUMBER", "RANK", "DENSE_RANK", "NTILE" };

    // NULL when there are no rows, unless there is a GROUP BY
    private static readonly HashSet<string> NullWithoutRows = new(StringComparer.OrdinalIgnoreCase)
        { "SUM", "MIN", "MAX", "AVG", "STRING_AGG", "STDEV", "STDEVP", "VAR", "VARP" };

    /// <summary>The columns, with what the select list says about those that SQL Server reports as nullable.</summary>
    public static IReadOnlyList<QueryColumn> Correct(SqlText sql, IReadOnlyList<QueryColumn> columns)
    {
        if (!sql.IsWellFormed || columns.All(c => c.Nullable is not true) || FirstQuery(sql.Tokens) is not { } query) return columns;

        var answers = new List<Answer[]>();
        foreach (var select in Selects(query))
        {
            if (AnswersOf(query, select, columns.Count) is not { } found) return columns;
            answers.Add(found);
        }
        if (answers.Count == 0) return columns;
        return [.. columns.Select((c, i) => c.Nullable is not true ? c : c with
        {
            Nullable = answers.All(a => a[i] is Answer.AsReported) ? true : answers.All(a => a[i] is Answer.NotNull) ? false : null
        })];
    }

    /// <summary>The statement that returns the first result set, or null when that is not certain.</summary>
    private static ImmutableArray<SqlToken>? FirstQuery(ImmutableArray<SqlToken> tokens)
    {
        foreach (var statement in SelectList.Statements(tokens))
        {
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

    private static Answer[]? AnswersOf(ImmutableArray<SqlToken> tokens, int select, int count)
    {
        var items = SelectList.Items(tokens, select);
        var firstStar = items.FindIndex(SelectList.IsStar);
        var lastStar = items.FindLastIndex(SelectList.IsStar);
        if (firstStar < 0 ? items.Count != count : items.Count - 1 > count) return null;

        var grouped = IsGrouped(tokens, select);
        var result = new Answer[count];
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
        if (SelectList.IsDottedName(expression)) return IsAlias(expression[^1].Value, item, all) ? Answer.Unknown : Answer.AsReported;
        if (expression is not [{ Kind: SqlTokenKind.Identifier } function, var open, ..] || !open.IsOperator("(")) return Answer.Unknown;

        var close = CloseOf(expression, 1);
        var whole = close == expression.Count - 1;
        var over = close + 2 < expression.Count && expression[close + 1].IsKeyword("OVER") && expression[close + 2].IsOperator("(")
            && CloseOf(expression, close + 2) == expression.Count - 1;
        if (NeverNull.Contains(function.Text) && (whole || over)) return Answer.NotNull;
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

    private static bool IsAlias(string name, List<SqlToken> item, ImmutableArray<SqlToken> all)
    {
        for (var i = 1; i < all.Length; i++)
        {
            if (all[i].Kind is not (SqlTokenKind.Identifier or SqlTokenKind.QuotedIdentifier) || !all[i].Value.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (all[i].Start >= item[0].Start && all[i].Start <= item[^1].Start) continue;
            if (all[i - 1].IsKeyword("AS") || all[i - 1].IsOperator(")") || (i + 1 < all.Length && all[i + 1].IsOperator("=") && all[i - 1].IsKeyword("SELECT"))) return true;
        }
        return false;
    }

    private static int CloseOf(List<SqlToken> tokens, int open)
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
