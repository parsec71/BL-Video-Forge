namespace BLVideoForge.Models;

internal sealed class ProcessExecutionResult
{
    internal ProcessExecutionResult(
        int exitCode,
        bool cancelled,
        string standardOutput,
        string standardError,
        TimeSpan elapsed)
    {
        ExitCode = exitCode;
        Cancelled = cancelled;
        StandardOutput = standardOutput ?? string.Empty;
        StandardError = standardError ?? string.Empty;
        Elapsed = elapsed;
    }

    internal int ExitCode { get; }
    internal bool Cancelled { get; }
    internal string StandardOutput { get; }
    internal string StandardError { get; }
    internal TimeSpan Elapsed { get; }
    internal bool Succeeded => !Cancelled && ExitCode == 0;
}
