using BLVideoForge.Models;

namespace BLVideoForge.Services;

internal sealed class MediaValidationService
{
    private readonly MediaProbeService _probe;
    private readonly FfmpegMediaService _ffmpeg;

    public MediaValidationService(MediaProbeService probe, FfmpegMediaService ffmpeg)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _ffmpeg = ffmpeg ?? throw new ArgumentNullException(nameof(ffmpeg));
    }

    public async Task<MediaProbeResult> ValidateAsync(
        MediaProbeResult contract,
        string outputPath,
        double expectedDurationSeconds,
        bool requireSameEssentialStreams,
        bool requireCover,
        bool requireCompatibilityProfile,
        CancellationToken cancellationToken)
    {
        var file = new FileInfo(outputPath);
        if (!file.Exists)
        {
            throw ValidationFailure("The output file was not created.");
        }

        if (file.Length < 4096)
        {
            throw ValidationFailure("The output file is suspiciously small.");
        }

        MediaProbeResult output;
        try
        {
            output = await _probe.ProbeAsync(outputPath, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw ValidationFailure("ffprobe could not verify the output file.", exception);
        }

        var tolerance = Math.Max(1.0, expectedDurationSeconds * 0.02);
        if (Math.Abs(output.DurationSeconds - expectedDurationSeconds) > tolerance)
        {
            throw ValidationFailure(
                $"Duration verification failed: expected {expectedDurationSeconds:N2} s, " +
                $"got {output.DurationSeconds:N2} s.");
        }

        if (requireSameEssentialStreams)
        {
            foreach (var type in new[] { "video", "audio", "subtitle" })
            {
                var expectedCount = CountEssentialStreams(contract, type);
                var actualCount = CountEssentialStreams(output, type);
                if (expectedCount != actualCount)
                {
                    throw ValidationFailure(
                        $"Streams of type '{type}' were not preserved: " +
                        $"expected {expectedCount}, got {actualCount}.");
                }
            }
        }
        else
        {
            var expectedAudio = CountEssentialStreams(contract, "audio");
            var actualAudio = CountEssentialStreams(output, "audio");
            if (expectedAudio != actualAudio)
            {
                throw ValidationFailure(
                    $"Audio streams were not preserved: expected {expectedAudio}, got {actualAudio}.");
            }
        }

        if (requireCover && !output.CoverStreams.Any())
        {
            throw ValidationFailure("ffprobe did not find an embedded cover in the result.");
        }

        if (requireCompatibilityProfile)
        {
            ValidateCompatibilityProfile(output);
        }

        await _ffmpeg.VerifyDecodableSampleAsync(
            outputPath,
            output.DurationSeconds,
            cancellationToken).ConfigureAwait(false);

        return output;
    }

    private static int CountEssentialStreams(MediaProbeResult probe, string type) =>
        probe.Streams.Count(stream =>
            !stream.IsCover && string.Equals(stream.CodecType, type, StringComparison.OrdinalIgnoreCase));

    private static void ValidateCompatibilityProfile(MediaProbeResult output)
    {
        if (!output.FormatNames.Any(format =>
                format.Equals("mp4", StringComparison.OrdinalIgnoreCase) ||
                format.Equals("mov", StringComparison.OrdinalIgnoreCase)))
        {
            throw ValidationFailure("The compatibility result is not an MP4 container.");
        }

        if (!output.MainVideoStream.CodecName.Equals("h264", StringComparison.OrdinalIgnoreCase))
        {
            throw ValidationFailure(
                $"The compatibility video codec is '{output.MainVideoStream.CodecName}', not H.264.");
        }

        if (!output.MainVideoStream.PixelFormat.Equals("yuv420p", StringComparison.OrdinalIgnoreCase))
        {
            throw ValidationFailure(
                $"The compatibility pixel format is '{output.MainVideoStream.PixelFormat}', not yuv420p.");
        }

        var incompatibleAudio = output.Streams.FirstOrDefault(stream =>
            stream.IsAudio && !stream.CodecName.Equals("aac", StringComparison.OrdinalIgnoreCase));
        if (incompatibleAudio != null)
        {
            throw ValidationFailure(
                $"The compatibility audio codec is '{incompatibleAudio.CodecName}', not AAC.");
        }
    }

    private static ProcessingException ValidationFailure(string message, Exception? inner = null) =>
        new(
            ProcessingErrorCategory.Validation,
            ProcessingStage.Validation,
            message,
            isMediaSpecific: true,
            canFallback: true,
            innerException: inner);
}
