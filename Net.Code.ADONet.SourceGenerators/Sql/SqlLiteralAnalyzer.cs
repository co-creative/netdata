using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

using static Net.Code.ADONet.SourceGenerators.Sql.SqlCallChain;

namespace Net.Code.ADONet.SourceGenerators.Sql;

/// <summary>
/// ADONET003-005 and ADONET007: checks constant SQL passed to <c>IDb.Sql</c> against the parameters and the result type of the same
/// fluent call chain. Reports only when the whole chain is known; silent otherwise.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SqlLiteralAnalyzer : DiagnosticAnalyzer
{
    const string Category = "Net.Code.ADONet.Sql";

    /// <summary>The diagnostic property that holds the parameter or column name.</summary>
    public const string NameProperty = "Name";

    internal static readonly DiagnosticDescriptor ParameterNotSupplied = new(
        id: "ADONET003",
        title: "SQL parameter is not supplied",
        messageFormat: "The SQL uses parameter '{0}', but the call chain does not supply it",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor ParameterNotUsed = new(
        id: "ADONET004",
        title: "Supplied parameter is not used in the SQL",
        messageFormat: "Parameter '{0}' is supplied, but the SQL does not use it",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor ColumnNotSelected = new(
        id: "ADONET005",
        title: "Mapped column is not in the SELECT list",
        messageFormat: "'{1}' maps column '{0}', but the SELECT list does not return it",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor TooFewResultSets = new(
        id: "ADONET007",
        title: "SQL returns fewer result sets than are read",
        messageFormat: "'{0}' reads {1} result sets, but the SQL has only {2} SELECT statement(s)",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [ParameterNotSupplied, ParameterNotUsed, ColumnNotSelected, TooFewResultSets];

    /// <summary>Words before a <c>#name</c> that make it a T-SQL temporary table rather than a MySQL comment.</summary>
    static readonly ImmutableHashSet<string> TableKeywords = ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase,
        "FROM", "INTO", "JOIN", "TABLE", "UPDATE", "INSERT", "DELETE", "EXISTS", "APPLY");

    static readonly ImmutableHashSet<string> RoutineKeywords = ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase,
        "PROCEDURE", "PROC", "FUNCTION", "TRIGGER", "PACKAGE");

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (Symbols.Find(start.Compilation) is not { } symbols) return;
            start.RegisterOperationAction(c => Analyze(c, symbols), OperationKind.Invocation);
        });
    }

    static void Analyze(OperationAnalysisContext context, Symbols symbols)
    {
        // From the call that executes the SQL, not from Sql(...): with the cursor in the chain, an editor only runs the
        // analysis of the calls around it, and this one is around all others.
        if (FindSql((IInvocationOperation)context.Operation, symbols) is not { Arguments.Length: 1 } invocation) return;
        var sqlArgument = invocation.Arguments[0].Value;
        if (sqlArgument.ConstantValue is not { HasValue: true, Value: string text }) return;

        if (!TryCollectChain(invocation, symbols, out var supplied, out var execute)) return;

        var sql = SqlText.Parse(text);
        if (!sql.IsWellFormed) return;
        // MySQL backslash escapes ('it\'s', "a\"b") are not lexed: the string boundaries may be wrong.
        if (text.Contains("\\'") || text.Contains("\\\"")) return;
        // A '#' that is not a T-SQL temp table name may start a MySQL comment.
        if (sql.Tokens.Any(t => t.Kind == SqlTokenKind.Identifier && t.Text.All(c => c == '#'))) return;
        if (DefinesRoutine(sql.Tokens)) return;

        var sqlLocation = sqlArgument.Syntax.GetLocation();
        var suppliedNames = new HashSet<string>(supplied.Select(s => s.Name), StringComparer.OrdinalIgnoreCase);

        // ADONET003
        var possibleComments = PossibleHashComments(sql, text);
        var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in sql.Parameters)
        {
            if (suppliedNames.Contains(p.Name) || possibleComments.Any(r => r.Contains(p.Start))) continue;
            if (reported.Add(p.Name))
                context.ReportDiagnostic(Create(ParameterNotSupplied, sqlLocation, p.Name));
        }

        // ADONET004
        if (!sql.HasPositionalParameters && !supplied.Any(s => s.Written.StartsWith("$", StringComparison.Ordinal)) && !HasDollarName(sql.Tokens))
        {
            var used = new HashSet<string>(sql.ParameterNames, StringComparer.OrdinalIgnoreCase);
            used.UnionWith(sql.DeclaredVariables);
            foreach (var s in supplied.Where(s => !used.Contains(s.Name)))
                context.ReportDiagnostic(Create(ParameterNotUsed, s.Location, s.Name));
        }

        // ADONET005
        if (TypedReads.Contains(execute.TargetMethod.Name))
        {
            CheckColumns(sql.GetSelectList(), 0);
        }
        else if (MultipleReads.Contains(execute.TargetMethod.Name))
        {
            // ADONET007
            var read = execute.TargetMethod.TypeArguments.Length;
            if (SelectList.MaxResultSets(sql) is { } returned && returned < read)
                context.ReportDiagnostic(Create(TooFewResultSets, sqlLocation, execute.TargetMethod.Name, read, returned));

            if (sql.GetSelectLists() is { } lists)
            {
                for (var i = 0; i < lists.Count; i++)
                    CheckColumns(lists[i], i);
            }
        }

        void CheckColumns(SelectList select, int resultSet)
        {
            if (!select.IsKnown || select.Columns.Any(c => c.StartsWith("#", StringComparison.Ordinal))) return;
            if (MappedType(execute, resultSet, symbols) is not { } type || MappedColumns.Of(type) is not { } columns) return;
            var selected = new HashSet<string>(select.Columns, StringComparer.OrdinalIgnoreCase);
            foreach (var column in columns.Where(c => !selected.Contains(c)).Distinct(StringComparer.OrdinalIgnoreCase))
                context.ReportDiagnostic(Create(ColumnNotSelected, sqlLocation, column, type.Name));
        }
    }

    static Diagnostic Create(DiagnosticDescriptor descriptor, Location location, string name, params object[] more)
        => Diagnostic.Create(descriptor, location, ImmutableDictionary<string, string?>.Empty.Add(NameProperty, name), [name, .. more]);

    /// <summary><c>CREATE</c>/<c>ALTER</c> … <c>PROCEDURE</c>/<c>FUNCTION</c>/<c>TRIGGER</c>/<c>PACKAGE</c>: the body
    /// has its own parameters and variables.</summary>
    static bool DefinesRoutine(ImmutableArray<SqlToken> tokens)
    {
        for (var i = 0; i < tokens.Length; i++)
        {
            if (!tokens[i].IsKeyword("CREATE") && !tokens[i].IsKeyword("ALTER")) continue;
            for (var j = i + 1; j < tokens.Length && j <= i + 8; j++)
            {
                if (tokens[j].Kind == SqlTokenKind.Identifier && RoutineKeywords.Contains(tokens[j].Text)) return true;
            }
        }
        return false;
    }

    /// <summary>A SQLite <c>$name</c> parameter: a <c>$</c> directly followed by a word.</summary>
    static bool HasDollarName(ImmutableArray<SqlToken> tokens)
    {
        for (var i = 0; i + 1 < tokens.Length; i++)
        {
            if (tokens[i].IsOperator("$") && tokens[i + 1].Kind == SqlTokenKind.Identifier && tokens[i + 1].Start == tokens[i].Start + 1)
                return true;
        }
        return false;
    }

    /// <summary>
    /// For each <c>#name</c> that is not clearly a T-SQL temporary table (after <c>FROM</c>, <c>INTO</c>, <c>JOIN</c>,
    /// … or before <c>.</c>), the rest of its line: it may be a MySQL comment.
    /// </summary>
    static List<TextSpan> PossibleHashComments(SqlText sql, string text)
    {
        var result = new List<TextSpan>();
        var tokens = sql.Tokens;
        for (var i = 0; i < tokens.Length; i++)
        {
            var t = tokens[i];
            if (t.Kind != SqlTokenKind.Identifier || t.Text[0] != '#') continue;
            var table = (i > 0 && tokens[i - 1].Kind == SqlTokenKind.Identifier && TableKeywords.Contains(tokens[i - 1].Text))
                || (i + 1 < tokens.Length && tokens[i + 1].IsOperator("."));
            if (table) continue;
            var end = text.IndexOf('\n', t.Start);
            result.Add(TextSpan.FromBounds(t.Start, end < 0 ? text.Length : end));
        }
        return result;
    }
}
