using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using BLVideoForge.Infrastructure;

namespace BLVideoForge.Services;

internal sealed class MpvClient : IDisposable
{
    private readonly string _mpvPath;
    private readonly SemaphoreSlim _commandLock = new(1, 1);
    private Process? _process;
    private string? _pipeName;
    private int _requestId;
    private bool _disposed;

    public MpvClient(string mpvPath)
    {
        if (string.IsNullOrWhiteSpace(mpvPath))
        {
            throw new ArgumentException("An mpv path is required.", nameof(mpvPath));
        }

        _mpvPath = Path.GetFullPath(mpvPath);
    }

    public bool IsRunning => _process != null && !HasExited(_process);

    public async Task<string> StartAsync(IntPtr videoHostHandle, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        if (videoHostHandle == IntPtr.Zero)
        {
            throw new ArgumentException("The video host window handle is not available.", nameof(videoHostHandle));
        }

        if (IsRunning)
        {
            var existingVersion = await GetStringPropertyAsync("mpv-version", cancellationToken)
                .ConfigureAwait(false);
            return existingVersion ?? "mpv";
        }

        StopProcess();
        _pipeName = $"BLVideoForge_mpv_{Process.GetCurrentProcess().Id}_{Guid.NewGuid():N}";
        var arguments = new[]
        {
            "--no-config",
            "--idle=yes",
            "--force-window=yes",
            "--keep-open=yes",
            "--terminal=no",
            "--input-default-bindings=no",
            "--input-vo-keyboard=no",
            "--osc=no",
            "--osd-level=0",
            "--pause=yes",
            "--mute=yes",
            "--hr-seek-framedrop=no",
            $"--wid={videoHostHandle.ToInt64().ToString(CultureInfo.InvariantCulture)}",
            $"--input-ipc-server=\\\\.\\pipe\\{_pipeName}"
        };

        var startInfo = new ProcessStartInfo
        {
            FileName = _mpvPath,
            Arguments = ExternalProcessRunner.BuildArgumentString(arguments),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            WorkingDirectory = Path.GetDirectoryName(_mpvPath)!
        };

        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };
        process.OutputDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data))
            {
                AppLogger.Info("mpv: " + args.Data);
            }
        };
        process.ErrorDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data))
            {
                AppLogger.Warning("mpv: " + args.Data);
            }
        };

        if (!process.Start())
        {
            process.Dispose();
            throw new InvalidOperationException("Could not start portable mpv.exe.");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _process = process;

        var deadline = DateTime.UtcNow.AddSeconds(6);
        Exception? lastError = null;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (process.HasExited)
            {
                throw new InvalidOperationException(
                    $"mpv exited during startup with code {process.ExitCode}.");
            }

            try
            {
                var version = await GetStringPropertyAsync("mpv-version", cancellationToken)
                    .ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(version))
                {
                    AppLogger.Info("mpv started: " + version);
                    return version!;
                }
            }
            catch (Exception exception) when (!(exception is OperationCanceledException))
            {
                lastError = exception;
            }

            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }

        StopProcess();
        throw new TimeoutException(
            "mpv started, but its IPC channel did not respond.",
            lastError);
    }

    public async Task<double> LoadAsync(string mediaPath, CancellationToken cancellationToken)
    {
        EnsureRunning();
        await CommandAsync(new object[] { "loadfile", Path.GetFullPath(mediaPath), "replace" }, cancellationToken)
            .ConfigureAwait(false);
        await SetPropertyAsync("pause", true, cancellationToken).ConfigureAwait(false);

        var deadline = DateTime.UtcNow.AddSeconds(12);
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureRunning();

            var duration = await GetDoublePropertyAsync("duration", cancellationToken)
                .ConfigureAwait(false);
            var idle = await GetBoolPropertyAsync("idle-active", cancellationToken)
                .ConfigureAwait(false);
            if (duration.GetValueOrDefault() > 0 && idle != true)
            {
                return duration!.Value;
            }

            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException("mpv did not confirm video loading in time.");
    }

    public Task SetPausedAsync(bool paused, CancellationToken cancellationToken) =>
        SetPropertyAsync("pause", paused, cancellationToken);

    public Task SetMutedAsync(bool muted, CancellationToken cancellationToken) =>
        SetPropertyAsync("mute", muted, cancellationToken);

    public async Task<bool> GetPausedAsync(CancellationToken cancellationToken) =>
        await GetBoolPropertyAsync("pause", cancellationToken).ConfigureAwait(false) ?? true;

    public async Task<double> GetPositionAsync(CancellationToken cancellationToken) =>
        await GetDoublePropertyAsync("time-pos", cancellationToken).ConfigureAwait(false) ?? 0;

    public async Task<double> GetDurationAsync(CancellationToken cancellationToken) =>
        await GetDoublePropertyAsync("duration", cancellationToken).ConfigureAwait(false) ?? 0;

    public Task SeekAsync(double seconds, bool exact, CancellationToken cancellationToken) =>
        CommandAsync(new object[]
        {
            "seek",
            Math.Max(0, seconds),
            exact ? "absolute+exact" : "absolute"
        }, cancellationToken);

    public Task StepFrameAsync(bool forward, CancellationToken cancellationToken) =>
        CommandAsync(new object[] { forward ? "frame-step" : "frame-back-step" }, cancellationToken);

    public async Task StopPlaybackAsync(CancellationToken cancellationToken)
    {
        if (!IsRunning)
        {
            return;
        }

        await CommandAsync(new object[] { "stop" }, cancellationToken).ConfigureAwait(false);
    }

    public async Task QuitAsync()
    {
        if (!IsRunning)
        {
            StopProcess();
            return;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await CommandAsync(new object[] { "quit" }, timeout.Token).ConfigureAwait(false);
            if (_process != null)
            {
                await Task.Run(() => _process.WaitForExit(1000)).ConfigureAwait(false);
            }
        }
        catch
        {
            // Forced shutdown below is intentional during application exit.
        }
        finally
        {
            StopProcess();
        }
    }

    private async Task SetPropertyAsync(
        string property,
        object value,
        CancellationToken cancellationToken)
    {
        await CommandAsync(new object[] { "set_property", property, value }, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<string?> GetStringPropertyAsync(
        string property,
        CancellationToken cancellationToken)
    {
        var reply = await CommandAsync(
                new object[] { "get_property", property },
                cancellationToken,
                allowPropertyUnavailable: true)
            .ConfigureAwait(false);
        return reply.Data?.ToString();
    }

    private async Task<double?> GetDoublePropertyAsync(
        string property,
        CancellationToken cancellationToken)
    {
        var reply = await CommandAsync(
                new object[] { "get_property", property },
                cancellationToken,
                allowPropertyUnavailable: true)
            .ConfigureAwait(false);
        if (reply.Data == null)
        {
            return null;
        }

        return double.TryParse(
            Convert.ToString(reply.Data, CultureInfo.InvariantCulture),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var value)
            ? value
            : null;
    }

    private async Task<bool?> GetBoolPropertyAsync(
        string property,
        CancellationToken cancellationToken)
    {
        var reply = await CommandAsync(
                new object[] { "get_property", property },
                cancellationToken,
                allowPropertyUnavailable: true)
            .ConfigureAwait(false);
        if (reply.Data is bool value)
        {
            return value;
        }

        return bool.TryParse(reply.Data?.ToString(), out var parsed) ? parsed : null;
    }

    private async Task<MpvReply> CommandAsync(
        object[] command,
        CancellationToken cancellationToken,
        bool allowPropertyUnavailable = false)
    {
        ThrowIfDisposed();
        EnsureRunning();
        var pipeName = _pipeName ?? throw new InvalidOperationException("mpv IPC is not initialized.");

        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var requestId = Interlocked.Increment(ref _requestId);
            var request = BuildRequest(command, requestId) + "\n";

            using var pipe = new NamedPipeClientStream(
                ".",
                pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous);
            await Task.Run(() => pipe.Connect(1500), cancellationToken).ConfigureAwait(false);

            var bytes = new UTF8Encoding(false).GetBytes(request);
            await pipe.WriteAsync(bytes, 0, bytes.Length, cancellationToken).ConfigureAwait(false);
            await pipe.FlushAsync(cancellationToken).ConfigureAwait(false);

            using var reader = new StreamReader(
                pipe,
                new UTF8Encoding(false, false),
                detectEncodingFromByteOrderMarks: false,
                bufferSize: 4096,
                leaveOpen: true);
            var replyTask = reader.ReadLineAsync();
            var timeoutTask = Task.Delay(2000, cancellationToken);
            var completed = await Task.WhenAny(replyTask, timeoutTask).ConfigureAwait(false);
            if (completed != replyTask)
            {
                cancellationToken.ThrowIfCancellationRequested();
                throw new TimeoutException("Timed out waiting for an mpv IPC response.");
            }

            var line = await replyTask.ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(line))
            {
                throw new IOException("mpv closed the IPC connection without a response.");
            }

            var reply = DeserializeReply(line);
            if (!string.Equals(reply.Error, "success", StringComparison.OrdinalIgnoreCase) &&
                !(allowPropertyUnavailable &&
                  string.Equals(reply.Error, "property unavailable", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(
                    $"mpv rejected the command: {reply.Error ?? "unknown error"}.");
            }

            return reply;
        }
        finally
        {
            _commandLock.Release();
        }
    }

    private static string BuildRequest(IEnumerable<object> command, int requestId) =>
        "{\"command\":[" + string.Join(",", command.Select(ToJsonValue)) +
        $"],\"request_id\":{requestId.ToString(CultureInfo.InvariantCulture)}}}";

    private static string ToJsonValue(object? value)
    {
        if (value == null)
        {
            return "null";
        }

        if (value is bool boolean)
        {
            return boolean ? "true" : "false";
        }

        if (value is byte || value is sbyte || value is short || value is ushort ||
            value is int || value is uint || value is long || value is ulong ||
            value is float || value is double || value is decimal)
        {
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "0";
        }

        return "\"" + EscapeJson(value.ToString() ?? string.Empty) + "\"";
    }

    private static string EscapeJson(string value)
    {
        var builder = new StringBuilder(value.Length + 8);
        foreach (var character in value)
        {
            switch (character)
            {
                case '\\': builder.Append("\\\\"); break;
                case '"': builder.Append("\\\""); break;
                case '\b': builder.Append("\\b"); break;
                case '\f': builder.Append("\\f"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                default:
                    if (character < 32)
                    {
                        builder.Append("\\u");
                        builder.Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(character);
                    }
                    break;
            }
        }

        return builder.ToString();
    }

    private static MpvReply DeserializeReply(string json)
    {
        var serializer = new DataContractJsonSerializer(typeof(MpvReply));
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return serializer.ReadObject(stream) as MpvReply
               ?? throw new SerializationException("mpv returned an empty IPC response.");
    }

    private void EnsureRunning()
    {
        if (!IsRunning)
        {
            throw new InvalidOperationException("Portable mpv is not running.");
        }
    }

    private static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch
        {
            return true;
        }
    }

    private void StopProcess()
    {
        var process = _process;
        _process = null;
        _pipeName = null;
        if (process == null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill();
                process.WaitForExit(1000);
            }
        }
        catch
        {
            // Best effort during shutdown.
        }
        finally
        {
            process.Dispose();
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(MpvClient));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopProcess();
        _commandLock.Dispose();
    }

    [DataContract]
    private sealed class MpvReply
    {
        [DataMember(Name = "data")]
        internal object? Data { get; set; }

        [DataMember(Name = "error")]
        internal string? Error { get; set; }

        [DataMember(Name = "request_id")]
        internal int RequestId { get; set; }
    }
}
