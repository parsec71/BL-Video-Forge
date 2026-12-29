using System.Text.RegularExpressions;
using BLVideoForge.Models;

namespace BLVideoForge.Services;

internal sealed class FfmpegCapabilityService
{
    private static readonly Regex DemuxerLine = new(
        @"^\s*D\S*\s+(\S+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex CodecLine = new(
        @"^\s*[A-Z][A-Z.]{5}\s+(\S+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly ExternalProcessRunner _processRunner;

    internal FfmpegCapabilityService(ExternalProcessRunner processRunner)
    {
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
    }

    internal async Task<FfmpegCapabilities> InspectAsync(
        ToolPaths toolPaths,
        CancellationToken cancellationToken)
    {
        if (toolPaths is null)
        {
            throw new ArgumentNullException(nameof(toolPaths));
        }

        var ffmpegVersionResult = await RunRequiredAsync(
            toolPaths.FfmpegPath,
            new[] { "-hide_banner", "-version" },
            "FFmpeg version",
            cancellationToken).ConfigureAwait(false);

        var ffprobeVersionResult = await RunRequiredAsync(
            toolPaths.FfprobePath,
            new[] { "-hide_banner", "-version" },
            "ffprobe version",
            cancellationToken).ConfigureAwait(false);

        var demuxerResult = await RunRequiredAsync(
            toolPaths.FfmpegPath,
            new[] { "-hide_banner", "-demuxers" },
            "FFmpeg demuxers",
            cancellationToken).ConfigureAwait(false);

        var decoderResult = await RunRequiredAsync(
            toolPaths.FfmpegPath,
            new[] { "-hide_banner", "-decoders" },
            "FFmpeg decoders",
            cancellationToken).ConfigureAwait(false);

        var encoderResult = await RunRequiredAsync(
            toolPaths.FfmpegPath,
            new[] { "-hide_banner", "-encoders" },
            "FFmpeg encoders",
            cancellationToken).ConfigureAwait(false);

        var demuxers = ParseDemuxers(CombineOutput(demuxerResult));
        var decoders = ParseCodecs(CombineOutput(decoderResult));
        var encoders = ParseCodecs(CombineOutput(encoderResult));

        if (demuxers.Count == 0 || decoders.Count == 0 || encoders.Count == 0)
        {
            throw new InvalidOperationException(
                "FFmpeg returned a capability list, but it could not be parsed.");
        }

        return new FfmpegCapabilities(
            FirstNonEmptyLine(CombineOutput(ffmpegVersionResult)),
            FirstNonEmptyLine(CombineOutput(ffprobeVersionResult)),
            demuxers,
            decoders,
            encoders);
    }

    internal static IReadOnlyCollection<string> ParseDemuxers(string output)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in SplitLines(output))
        {
            var match = DemuxerLine.Match(line);
            if (!match.Success || match.Groups[1].Value == "=")
            {
                continue;
            }

            foreach (var alias in match.Groups[1].Value.Split(','))
            {
                if (!string.IsNullOrWhiteSpace(alias))
                {
                    result.Add(alias.Trim());
                }
            }
        }

        return result;
    }

    internal static IReadOnlyCollection<string> ParseCodecs(string output)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in SplitLines(output))
        {
            var match = CodecLine.Match(line);
            if (match.Success && match.Groups[1].Value != "=")
            {
                result.Add(match.Groups[1].Value.Trim());
            }
        }

        return result;
    }

    private async Task<ProcessExecutionResult> RunRequiredAsync(
        string filePath,
        IEnumerable<string> arguments,
        string description,
        CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(filePath, arguments, cancellationToken)
            .ConfigureAwait(false);

        if (result.Cancelled)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (result.ExitCode != 0)
        {
            var details = string.IsNullOrWhiteSpace(result.StandardError)
                ? result.StandardOutput
                : result.StandardError;
            throw new InvalidOperationException(
                $"Could not read {description}; exit code {result.ExitCode}. {details.Trim()}");
        }

        if (string.IsNullOrWhiteSpace(result.StandardOutput) &&
            string.IsNullOrWhiteSpace(result.StandardError))
        {
            throw new InvalidOperationException($"{description} returned no output.");
        }

        return result;
    }

    private static string CombineOutput(ProcessExecutionResult result) =>
        string.Concat(result.StandardOutput, Environment.NewLine, result.StandardError);

    private static string FirstNonEmptyLine(string output)
    {
        var line = SplitLines(output).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        if (line is null)
        {
            throw new InvalidOperationException("The tool did not return a version line.");
        }

        return line.Trim();
    }

    private static IEnumerable<string> SplitLines(string? value) =>
        (value ?? string.Empty).Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
}
