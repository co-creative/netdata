namespace Net.Code.ADONet.Tool.Commands;

/// <summary>The exit codes of <c>netsql</c>, the same for every command.</summary>
internal static class ExitCodes
{
    /// <summary>The command did its work and found nothing wrong.</summary>
    public const int Success = 0;

    /// <summary><c>check</c> found problems.</summary>
    public const int ProblemsFound = 1;

    /// <summary>The command could not do its work: a usage error, no connection, or SQL that cannot be described.</summary>
    public const int CouldNotRun = 2;
}
