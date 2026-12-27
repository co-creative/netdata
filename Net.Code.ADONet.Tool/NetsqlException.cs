namespace Net.Code.ADONet.Tool;

/// <summary>The tool could not do its work: the message is one sentence for the user, without connection details.</summary>
internal class NetsqlException(string message) : Exception(message);

/// <summary>The database rejects the SQL; the message is the database's.</summary>
internal sealed class SqlRejectedException(string message) : NetsqlException(message);

/// <summary>The database cannot analyse the SQL without running it, so nothing is known about it.</summary>
internal class SqlNotAnalyzedException(string message) : NetsqlException(message);

/// <summary>The database cannot deduce the type of a parameter; the user can supply it.</summary>
internal sealed class ParameterTypeException(IReadOnlyList<string> names) : SqlNotAnalyzedException(
    $"The database cannot deduce the type of {(names.Count == 1 ? "parameter" : "parameters")} {string.Join(", ", names.Select(n => $"'{n}'"))}.")
{
    /// <summary>The parameters whose type is needed.</summary>
    public IReadOnlyList<string> Names { get; } = names;
}
