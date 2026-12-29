using System.Data.Common;
using System.Globalization;
using System.Text;

using Net.Code.ADONet.Tool.Database;

namespace Net.Code.ADONet.Tool.Commands;

/// <summary>
/// <c>netsql query</c>: runs SQL and writes the rows. The only command that runs the SQL it is given. What the SQL may do is up
/// to the connection.
/// </summary>
internal static class QueryCommand
{
    public const int DefaultMaxRows = 1000;

    // about what a pipe or a file takes at once
    private const int BufferSize = 32 * 1024;

    /// <summary>Runs the SQL once; there is no retry, because that could repeat a change.</summary>
    /// <param name="database">The database.</param>
    /// <param name="sql">The SQL, sent as it is; for SQL Server split at <c>GO</c>.</param>
    /// <param name="maxRows">The rows of a table; null to write CSV with all rows.</param>
    /// <param name="output">Gets the rows.</param>
    /// <param name="messages">Gets the numbers of affected rows.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public static async Task RunAsync(IDatabase database, string sql, int? maxRows, TextWriter output, TextWriter messages, CancellationToken cancellationToken)
    {
        var batches = database.SplitsAtGo ? BatchSplitter.Split(sql) : [sql];
        if (batches.All(string.IsNullOrWhiteSpace)) throw new NetsqlException("The SQL is empty.");
        await using var connection = await database.ConnectAsync(cancellationToken);
        var results = 0;
        for (var i = 0; i < batches.Count; i++)
        {
            try
            {
                results = await RunBatchAsync(connection, batches[i], results, maxRows, output, messages, cancellationToken);
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
            // SQLite's driver has an InvalidOperationException for a parameter without a value
            catch (Exception e) when (e is DbException or InvalidOperationException)
            {
                var message = database.Explain(e);
                throw new NetsqlException(batches.Count == 1 ? message : $"Batch {i + 1} of {batches.Count} failed, and the batches after it did not run: {message}");
            }
        }
    }

    private static async Task<int> RunBatchAsync(DbConnection connection, string sql, int results, int? maxRows, TextWriter output, TextWriter messages, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        // the user can cancel it
        command.CommandTimeout = 0;
        var before = results;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        do
        {
            if (reader.FieldCount == 0) continue;
            results++;
            if (maxRows is { } max)
            {
                if (results > 1) await output.WriteAsync('\n');
                await WriteTableAsync(reader, max, output, cancellationToken);
            }
            else
            {
                if (results > 1) throw new NetsqlException("The SQL returns more than one result, and CSV holds only one; leave out --csv, or run one query at a time.");
                await WriteCsvAsync(reader, output, cancellationToken);
            }
        }
        // also after the last result: a statement behind it runs only when the reader gets there
        while (await reader.NextResultAsync(cancellationToken));
        await reader.CloseAsync();
        if (reader.RecordsAffected > 0 || (reader.RecordsAffected == 0 && results == before))
            await messages.WriteLineAsync($"({Rows(reader.RecordsAffected)} affected)");
        return results;
    }

    private static async Task WriteTableAsync(DbDataReader reader, int maxRows, TextWriter output, CancellationToken cancellationToken)
    {
        var names = Enumerable.Range(0, reader.FieldCount).Select(i => Printable(reader.GetName(i))).ToArray();
        var widths = names.Select(n => n.Length).ToArray();
        var isNumber = new bool?[names.Length];
        List<string[]> rows = [];
        var more = false;
        while (await reader.ReadAsync(cancellationToken))
        {
            if (rows.Count == maxRows)
            {
                more = true;
                break;
            }
            var row = new string[names.Length];
            for (var i = 0; i < row.Length; i++)
            {
                var (text, number) = ValueText.Read(reader, i);
                if (text is not null) isNumber[i] = number && isNumber[i] is not false;
                row[i] = text is null ? "NULL" : Printable(text);
                widths[i] = Math.Max(widths[i], row[i].Length);
            }
            rows.Add(row);
        }

        var table = new StringBuilder();
        Append(names);
        Append([.. widths.Select(w => new string('-', w))]);
        rows.ForEach(Append);
        table.Append(more ? $"(the first {Rows(maxRows)}; there are more, see --max-rows)\n" : $"({Rows(rows.Count)})\n");
        await output.WriteAsync(table, cancellationToken);

        void Append(string[] cells)
        {
            var line = string.Join("  ", cells.Select((cell, i) => isNumber[i] is true ? cell.PadLeft(widths[i]) : cell.PadRight(widths[i])));
            table.Append(line.AsSpan().TrimEnd(' ')).Append('\n');
        }
    }

    private static async Task WriteCsvAsync(DbDataReader reader, TextWriter output, CancellationToken cancellationToken)
    {
        var csv = new StringBuilder();
        csv.AppendJoin(',', Enumerable.Range(0, reader.FieldCount).Select(i => Quoted(reader.GetName(i)))).Append("\r\n");
        try
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                csv.AppendJoin(',', Enumerable.Range(0, reader.FieldCount).Select(i => ValueText.Read(reader, i).Text is { } text ? Quoted(text) : "").ToArray()).Append("\r\n");
                if (csv.Length < BufferSize) continue;
                await output.WriteAsync(csv, cancellationToken);
                csv.Clear();
            }
        }
        finally
        {
            // also the rows before an error
            await output.WriteAsync(csv, CancellationToken.None);
        }
    }

    /// <summary>A field of RFC 4180. An empty text has quotes, which tell it from <c>NULL</c>.</summary>
    private static string Quoted(string text)
        => text.Length == 0 || text.AsSpan().ContainsAny(",\"\r\n") ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;

    /// <summary>The text on one line, and without characters that could send a command to the terminal.</summary>
    private static string Printable(string text) => !text.Any(char.IsControl) ? text : string.Concat(text.Select(c => c switch
    {
        '\n' => "\\n",
        '\r' => "\\r",
        '\t' => "\\t",
        _ when char.IsControl(c) => $"\\u{(int)c:x4}",
        _ => c.ToString(),
    }));

    private static string Rows(int count) => string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? "row" : "rows")}");
}
