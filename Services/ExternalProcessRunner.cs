using System.Diagnostics;
using System.Text;
using BLVideoForge.Models;

namespace BLVideoForge.Services;

internal sealed class ExternalProcessRunner
{
    private readonly object _sync = new();
    private Process? _currentProcess;

    internal Process? CurrentProcess
    {
        get
        {
            lock (_sync)
            {
                return _currentProcess;
            }
        }
    }

    internal async Task<ProcessExecutionResult> RunAsync(
        string filePath,
        IEnumerable<string> arguments,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("An executable path is required.", nameof(filePath));
        }

        if (arguments is null)
        {
            throw new ArgumentNullException(nameof(arguments));
        }

        cancellationToken.ThrowIfCancellationRequested();

        var argumentList = arguments.ToList();
        if (argumentList.Any(argument => argument is null))
        {
            throw new ArgumentException("Process arguments cannot contain null values.", nameof(arguments));
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = filePath,
            Arguments = BuildArgumentString(argumentList),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false, false),
            StandardErrorEncoding = new UTF8Encoding(false, false)
        };

        using var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };

        var stopwatch = Stopwatch.StartNew();
        var exitCompletion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        process.Exited += (_, _) => exitCompletion.TrySetResult(GetExitCode(process));

        if (!process.Start())
        {
            throw new InvalidOperationException($"Could not start process '{filePath}'.");
        }

        SetCurrentProcess(process);
        var standardOutputTask = process.StandardOutput.ReadToEndAsync();
        var standardErrorTask = process.StandardError.ReadToEndAsync();
        var cancellationRequested = 0;

        try
        {
            using (cancellationToken.Register(() =>
                   {
                       Interlocked.Exchange(ref cancellationRequested, 1);
                       TryKill(process);
                   }))
            {
                var exitCode = await exitCompletion.Task.ConfigureAwait(false);
                await Task.WhenAll(standardOutputTask, standardErrorTask).ConfigureAwait(false);
                stopwatch.Stop();

                var wasCancelled = Volatile.Read(ref cancellationRequested) != 0 ||
                                   cancellationToken.IsCancellationRequested;
                return new ProcessExecutionResult(
                    exitCode,
                    wasCancelled,
                    standardOutputTask.Result,
                    standardErrorTask.Result,
                    stopwatch.Elapsed);
            }
        }
        finally
        {
            ClearCurrentProcess(process);
            stopwatch.Stop();
        }
    }

    internal void KillCurrentProcess()
    {
        Process? process;
        lock (_sync)
        {
            process = _currentProcess;
        }

        if (process is not null)
        {
            TryKill(process);
        }
    }

    internal static string BuildArgumentString(IEnumerable<string> arguments) =>
        string.Join(" ", arguments.Select(QuoteWindowsArgument));

    internal static string QuoteWindowsArgument(string argument)
    {
        if (argument is null)
        {
            throw new ArgumentNullException(nameof(argument));
        }

        if (argument.Length == 0)
        {
            return "\"\"";
        }

        if (!argument.Any(character => char.IsWhiteSpace(character) || character == '"'))
        {
            return argument;
        }

        var builder = new StringBuilder(argument.Length + 2);
        builder.Append('"');
        var backslashes = 0;

        foreach (var character in argument)
        {
            if (character == '\\')
            {
                backslashes++;
                continue;
            }

            if (character == '"')
            {
                builder.Append('\\', (backslashes * 2) + 1);
                builder.Append('"');
                backslashes = 0;
                continue;
            }

            builder.Append('\\', backslashes);
            backslashes = 0;
            builder.Append(character);
        }

        // Backslashes immediately before the closing quote must be doubled.
        builder.Append('\\', backslashes * 2);
        builder.Append('"');
        return builder.ToString();
    }

    private void SetCurrentProcess(Process process)
    {
        lock (_sync)
        {
            _currentProcess = process;
        }
    }

    private void ClearCurrentProcess(Process process)
    {
        lock (_sync)
        {
            if (ReferenceEquals(_currentProcess, process))
            {
                _currentProcess = null;
            }
        }
    }

    private static int GetExitCode(Process process)
    {
        try
        {
            return process.ExitCode;
        }
        catch
        {
            return -1;
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
        catch
        {
            // The process may have exited between HasExited and Kill.
        }
    }
}
