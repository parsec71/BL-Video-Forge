using System.Globalization;
using BLVideoForge.Infrastructure;
using BLVideoForge.Models;

namespace BLVideoForge.Services;

internal sealed class FfmpegMediaService
{
    private readonly ExternalProcessRunner _runner;
    private readonly ToolPaths _tools;
    private readonly FfmpegCapabilities _capabilities;

    public FfmpegMediaService(
        ExternalProcessRunner runner,
        ToolPaths tools,
        FfmpegCapabilities capabilities)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _capabilities = capabilities ?? throw new ArgumentNullException(nameof(capabilities));
    }

    public async Task NormalizeExternalCoverAsync(
        string inputPath,
        string outputJpegPath,
        CancellationToken cancellationToken)
    {
        var result = await RunAsync(new[]
        {
            "-y", "-nostdin", "-hide_banner", "-loglevel", "error",
            "-i", inputPath,
            "-map", "0:v:0",
            "-frames:v", "1",
            "-vf", "scale='min(1280,iw)':-2",
            "-q:v", "2",
            outputJpegPath
        }, cancellationToken).ConfigureAwait(false);

        EnsureSuccess(result, ProcessingErrorCategory.Cover, ProcessingStage.CoverPreparation,
            "Could not normalize the external cover", canFallback: false);
        EnsureArtifact(outputJpegPath, 1000, ProcessingErrorCategory.Cover,
            ProcessingStage.CoverPreparation, "The normalized external cover is empty.");
    }

    public async Task ExtractCoverFrameAsync(
        string inputPath,
        int streamIndex,
        double seconds,
        string outputJpegPath,
        CancellationToken cancellationToken)
    {
        var result = await RunAsync(new[]
        {
            "-y", "-nostdin", "-hide_banner", "-loglevel", "error",
            "-i", inputPath,
            "-ss", Number(seconds),
            "-map", $"0:{streamIndex}",
            "-frames:v", "1",
            "-vf", "scale='min(1280,iw)':-2",
            "-q:v", "2",
            outputJpegPath
        }, cancellationToken).ConfigureAwait(false);

        EnsureSuccess(result, ProcessingErrorCategory.Cover, ProcessingStage.CoverPreparation,
            "Could not extract a cover frame", canFallback: false);
        EnsureArtifact(outputJpegPath, 1000, ProcessingErrorCategory.Cover,
            ProcessingStage.CoverPreparation, "The extracted cover frame is empty.");
    }

    public async Task RemuxToMp4Async(
        string inputPath,
        int mainVideoStreamIndex,
        string outputPath,
        TrimRequest? trim,
        CancellationToken cancellationToken)
    {
        var arguments = CommonInputArguments(inputPath, trim);
        arguments.AddRange(new[]
        {
            "-map", $"0:{mainVideoStreamIndex}",
            "-map", "0:a?",
            "-map_metadata", "0",
            "-map_chapters", "0",
            "-c", "copy",
            "-avoid_negative_ts", "make_zero",
            "-movflags", "+faststart",
            outputPath
        });

        var result = await RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(result, ProcessingErrorCategory.Remux,
            trim == null ? ProcessingStage.Remux : ProcessingStage.Trim,
            trim == null ? "Could not remux the video" : "Could not trim the video in fast mode",
            canFallback: trim == null);
    }

    public async Task TranscodeToCompatibilityMp4Async(
        string inputPath,
        int mainVideoStreamIndex,
        string outputPath,
        TrimRequest? trim,
        CancellationToken cancellationToken)
    {
        if (!_capabilities.CanTranscodeCompatibilityProfile)
        {
            throw new ProcessingException(
                ProcessingErrorCategory.Capability,
                trim == null ? ProcessingStage.Transcode : ProcessingStage.Trim,
                "This FFmpeg build does not provide both libx264 and the AAC encoder.",
                isMediaSpecific: false,
                canFallback: false);
        }

        var arguments = CommonInputArguments(inputPath, trim);
        arguments.AddRange(new[]
        {
            "-map", $"0:{mainVideoStreamIndex}",
            "-map", "0:a?",
            "-map_metadata", "0",
            "-map_chapters", "0",
            "-c:v", "libx264",
            "-pix_fmt", "yuv420p",
            "-crf", "19",
            "-preset", "medium",
            "-c:a", "aac",
            "-b:a", "192k",
            "-movflags", "+faststart",
            outputPath
        });

        var result = await RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(result, ProcessingErrorCategory.Transcode,
            trim == null ? ProcessingStage.Transcode : ProcessingStage.Trim,
            trim == null ? "Could not transcode the video" : "Could not trim the video precisely",
            canFallback: false);
    }

    public async Task WriteCoverAsync(
        string inputPath,
        MediaProbeResult inputInfo,
        string coverJpegPath,
        string outputPath,
        CancellationToken cancellationToken)
    {
        var isMatroska = Path.GetExtension(inputPath)
            .Equals(".mkv", StringComparison.OrdinalIgnoreCase);
        var arguments = new List<string>
        {
            "-y", "-nostdin", "-hide_banner", "-loglevel", "error",
            "-i", inputPath
        };

        var mappedVideoCount = 0;
        var mappedAttachmentCount = 0;
        foreach (var stream in inputInfo.Streams)
        {
            if (stream.IsCover)
            {
                continue;
            }

            arguments.Add("-map");
            arguments.Add($"0:{stream.Index}");
            if (stream.IsVideo)
            {
                mappedVideoCount++;
            }
            else if (stream.IsAttachment)
            {
                mappedAttachmentCount++;
            }
        }

        if (isMatroska)
        {
            arguments.AddRange(new[]
            {
                "-map_metadata", "0",
                "-map_chapters", "0",
                "-c", "copy",
                "-attach", coverJpegPath,
                $"-metadata:s:t:{mappedAttachmentCount}", "mimetype=image/jpeg",
                $"-metadata:s:t:{mappedAttachmentCount}", "filename=cover.jpg",
                $"-metadata:s:t:{mappedAttachmentCount}", "title=Cover",
                outputPath
            });
        }
        else
        {
            arguments.InsertRange(7, new[] { "-i", coverJpegPath });
            arguments.Add("-map");
            arguments.Add("1:v:0");
            arguments.AddRange(new[]
            {
                "-map_metadata", "0",
                "-map_chapters", "0",
                "-c", "copy",
                $"-c:v:{mappedVideoCount}", "mjpeg",
                $"-disposition:v:{mappedVideoCount}", "attached_pic",
                $"-metadata:s:v:{mappedVideoCount}", "title=Cover",
                "-movflags", "+faststart",
                outputPath
            });
        }

        var result = await RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(result, ProcessingErrorCategory.Cover, ProcessingStage.DirectCover,
            "Could not write the video cover", canFallback: true);
    }

    public async Task VerifyDecodableSampleAsync(
        string inputPath,
        double durationSeconds,
        CancellationToken cancellationToken)
    {
        var sampleAt = Math.Max(0, Math.Min(durationSeconds * 0.5, Math.Max(0, durationSeconds - 0.05)));
        var result = await RunAsync(new[]
        {
            "-nostdin", "-hide_banner", "-loglevel", "error",
            "-ss", Number(sampleAt),
            "-i", inputPath,
            "-map", "0:v:0",
            "-frames:v", "1",
            "-f", "null", "NUL"
        }, cancellationToken).ConfigureAwait(false);

        EnsureSuccess(result, ProcessingErrorCategory.Validation, ProcessingStage.Validation,
            "The result could not be decoded", canFallback: true);
    }

    private static List<string> CommonInputArguments(string inputPath, TrimRequest? trim)
    {
        var arguments = new List<string>
        {
            "-y", "-nostdin", "-hide_banner", "-loglevel", "error"
        };

        if (trim != null)
        {
            arguments.Add("-ss");
            arguments.Add(Number(trim.StartSeconds));
        }

        arguments.Add("-i");
        arguments.Add(inputPath);

        if (trim != null)
        {
            arguments.Add("-t");
            arguments.Add(Number(trim.DurationSeconds));
        }

        return arguments;
    }

    private async Task<ProcessExecutionResult> RunAsync(
        IEnumerable<string> arguments,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(_tools.FfmpegPath, arguments, cancellationToken)
            .ConfigureAwait(false);
        if (result.Cancelled || cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        return result;
    }

    private static void EnsureSuccess(
        ProcessExecutionResult result,
        ProcessingErrorCategory category,
        ProcessingStage stage,
        string operation,
        bool canFallback)
    {
        if (result.ExitCode == 0)
        {
            return;
        }

        var details = string.IsNullOrWhiteSpace(result.StandardError)
            ? result.StandardOutput.Trim()
            : result.StandardError.Trim();
        if (details.Length > 2000)
        {
            details = details.Substring(details.Length - 2000);
        }

        throw new ProcessingException(
            category,
            stage,
            $"{operation} (FFmpeg exit code {result.ExitCode}). {details}",
            isMediaSpecific: IsMediaSpecificFailure(category, details),
            canFallback: canFallback);
    }

    private static bool IsMediaSpecificFailure(
        ProcessingErrorCategory category,
        string details)
    {
        if (category == ProcessingErrorCategory.Configuration ||
            category == ProcessingErrorCategory.Capability ||
            category == ProcessingErrorCategory.FileSystem ||
            category == ProcessingErrorCategory.Commit)
        {
            return false;
        }

        var environmentFailures = new[]
        {
            "permission denied",
            "access is denied",
            "no space left on device",
            "disk full",
            "read-only file system",
            "not enough space",
            "cannot create file",
            "could not open file"
        };
        return !environmentFailures.Any(marker =>
            details.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private static void EnsureArtifact(
        string path,
        long minimumLength,
        ProcessingErrorCategory category,
        ProcessingStage stage,
        string message)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length < minimumLength)
        {
            throw new ProcessingException(
                category,
                stage,
                message,
                isMediaSpecific: true,
                canFallback: false);
        }
    }

    private static string Number(double value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);
}
