using BLVideoForge.Infrastructure;
using BLVideoForge.Models;

namespace BLVideoForge.Services;

internal sealed class VideoProcessingPipeline
{
    private readonly MediaProbeService _probe;
    private readonly FfmpegMediaService _ffmpeg;
    private readonly MediaValidationService _validator;
    private readonly FileCommitService _commit;
    private readonly FfmpegCapabilities _capabilities;

    public VideoProcessingPipeline(
        MediaProbeService probe,
        FfmpegMediaService ffmpeg,
        MediaValidationService validator,
        FileCommitService commit,
        FfmpegCapabilities capabilities)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _ffmpeg = ffmpeg ?? throw new ArgumentNullException(nameof(ffmpeg));
        _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        _commit = commit ?? throw new ArgumentNullException(nameof(commit));
        _capabilities = capabilities ?? throw new ArgumentNullException(nameof(capabilities));
    }

    public async Task<VideoProcessingResult> ProcessAsync(
        ProcessingOptions options,
        IProgress<ProcessingProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (options == null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        var inputPath = Path.GetFullPath(options.InputPath ?? string.Empty);
        if (!File.Exists(inputPath))
        {
            throw new ProcessingException(
                ProcessingErrorCategory.FileSystem,
                ProcessingStage.Probe,
                "The source video file was not found.",
                isMediaSpecific: false,
                canFallback: false);
        }

        var snapshot = new FileInfo(inputPath);
        if ((snapshot.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Select a regular video file / Выберите обычный видеофайл");
        var stamp = snapshot.LastWriteTimeUtc;
        var size = snapshot.Length;
        using var artifacts = new TempArtifactScope();
        var directory = Path.GetDirectoryName(inputPath)!;
        var originalExtension = Path.GetExtension(inputPath).ToLowerInvariant();

        Report(progress, ProcessingStage.Probe, 2, $"Checking: {Path.GetFileName(inputPath)}");
        var originalInfo = await ProbeForPipelineAsync(inputPath, cancellationToken)
            .ConfigureAwait(false);

        var workPath = inputPath;
        var workInfo = originalInfo;
        var usedTranscode = false;

        ValidateOptions(options, originalInfo);

        if (options.Trim != null)
        {
            var trim = options.Trim;
            var trimPath = artifacts.CreateAdjacentPath(
                directory,
                trim.Mode == TrimMode.ExactTranscode ? "trim-exact" : "trim-fast",
                ".mp4");

            Report(progress, ProcessingStage.Trim, 10,
                $"Trimming {trim.StartSeconds:N3}-{trim.EndSeconds:N3} s");
            AppLogger.Info(
                $"Trim {trim.Mode}: {inputPath}; {trim.StartSeconds:N3}-{trim.EndSeconds:N3} s");

            if (trim.Mode == TrimMode.ExactTranscode)
            {
                await _ffmpeg.TranscodeToCompatibilityMp4Async(
                    inputPath,
                    originalInfo.MainVideoStream.Index,
                    trimPath,
                    trim,
                    cancellationToken).ConfigureAwait(false);
                usedTranscode = true;
            }
            else
            {
                await _ffmpeg.RemuxToMp4Async(
                    inputPath,
                    originalInfo.MainVideoStream.Index,
                    trimPath,
                    trim,
                    cancellationToken).ConfigureAwait(false);
            }

            workInfo = await _validator.ValidateAsync(
                originalInfo,
                trimPath,
                trim.DurationSeconds,
                requireSameEssentialStreams: false,
                requireCover: false,
                requireCompatibilityProfile: trim.Mode == TrimMode.ExactTranscode,
                cancellationToken).ConfigureAwait(false);
            workPath = trimPath;
        }

        var coverPath = options.PreparedExternalCoverJpegPath;
        if (string.IsNullOrWhiteSpace(coverPath))
        {
            coverPath = artifacts.CreateAdjacentPath(directory, "cover", ".jpg");
            var seek = CalculateCoverSeek(options, originalInfo, workInfo);
            Report(progress, ProcessingStage.CoverPreparation, 25,
                $"Preparing cover at {seek:N3} s");
            await _ffmpeg.ExtractCoverFrameAsync(
                workPath,
                workInfo.MainVideoStream.Index,
                seek,
                coverPath,
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            coverPath = Path.GetFullPath(coverPath);
            if (!File.Exists(coverPath))
            {
                throw new ProcessingException(
                    ProcessingErrorCategory.Cover,
                    ProcessingStage.CoverPreparation,
                    "The prepared external cover is missing.",
                    isMediaSpecific: false,
                    canFallback: false);
            }

            Report(progress, ProcessingStage.CoverPreparation, 25, "Using external cover");
        }

        var finalTemporaryPath = string.Empty;
        var finalStage = ProcessingStage.None;
        var directFailure = default(Exception);

        if (IsDirectCoverContainer(workPath))
        {
            var extension = Path.GetExtension(workPath).ToLowerInvariant();
            var directPath = artifacts.CreateAdjacentPath(directory, "direct", extension);
            try
            {
                Report(progress, ProcessingStage.DirectCover, 40, "Writing cover directly");
                await _ffmpeg.WriteCoverAsync(
                    workPath,
                    workInfo,
                    coverPath,
                    directPath,
                    cancellationToken).ConfigureAwait(false);
                await _validator.ValidateAsync(
                    workInfo,
                    directPath,
                    workInfo.DurationSeconds,
                    requireSameEssentialStreams: true,
                    requireCover: true,
                    requireCompatibilityProfile: usedTranscode,
                    cancellationToken).ConfigureAwait(false);
                finalTemporaryPath = directPath;
                finalStage = ProcessingStage.DirectCover;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                directFailure = exception;
                AppLogger.Warning(exception, "Direct cover write failed; trying MP4 remux");
                TryDelete(directPath);
            }
        }

        Exception? remuxFailure = null;
        if (finalTemporaryPath.Length == 0)
        {
            var remuxPath = artifacts.CreateAdjacentPath(directory, "remux", ".mp4");
            var remuxCoveredPath = artifacts.CreateAdjacentPath(directory, "remux-covered", ".mp4");
            try
            {
                Report(progress, ProcessingStage.Remux, 55, "Repairing the MP4 container without re-encoding");
                await _ffmpeg.RemuxToMp4Async(
                    workPath,
                    workInfo.MainVideoStream.Index,
                    remuxPath,
                    trim: null,
                    cancellationToken).ConfigureAwait(false);
                var remuxInfo = await _validator.ValidateAsync(
                    workInfo,
                    remuxPath,
                    workInfo.DurationSeconds,
                    requireSameEssentialStreams: false,
                    requireCover: false,
                    requireCompatibilityProfile: usedTranscode,
                    cancellationToken).ConfigureAwait(false);

                await _ffmpeg.WriteCoverAsync(
                    remuxPath,
                    remuxInfo,
                    coverPath,
                    remuxCoveredPath,
                    cancellationToken).ConfigureAwait(false);
                await _validator.ValidateAsync(
                    remuxInfo,
                    remuxCoveredPath,
                    remuxInfo.DurationSeconds,
                    requireSameEssentialStreams: true,
                    requireCover: true,
                    requireCompatibilityProfile: usedTranscode,
                    cancellationToken).ConfigureAwait(false);

                finalTemporaryPath = remuxCoveredPath;
                finalStage = ProcessingStage.Remux;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                remuxFailure = exception;
                AppLogger.Warning(exception, "MP4 remux did not produce a verified result");
                TryDelete(remuxPath);
                TryDelete(remuxCoveredPath);
            }
        }

        if (finalTemporaryPath.Length == 0)
        {
            if (usedTranscode)
            {
                throw BuildCascadeFailure(
                    "The precisely trimmed compatibility file could not be finalized without a second transcode.",
                    directFailure,
                    remuxFailure);
            }

            if (!options.AllowCompatibilityTranscode)
            {
                throw BuildCascadeFailure(
                    "Direct processing and remux failed, and compatibility transcode is disabled.",
                    directFailure,
                    remuxFailure);
            }

            if (!_capabilities.CanTranscodeCompatibilityProfile)
            {
                throw new ProcessingException(
                    ProcessingErrorCategory.Capability,
                    ProcessingStage.Transcode,
                    "Direct processing and remux failed, but this FFmpeg build does not provide libx264 and AAC encoders.",
                    isMediaSpecific: false,
                    canFallback: false,
                    innerException: remuxFailure ?? directFailure);
            }

            var transcodePath = artifacts.CreateAdjacentPath(directory, "transcode", ".mp4");
            var transcodeCoveredPath = artifacts.CreateAdjacentPath(directory, "transcode-covered", ".mp4");
            Report(progress, ProcessingStage.Transcode, 70, "Transcoding to MP4 H.264/AAC");

            await _ffmpeg.TranscodeToCompatibilityMp4Async(
                workPath,
                workInfo.MainVideoStream.Index,
                transcodePath,
                trim: null,
                cancellationToken).ConfigureAwait(false);
            var transcodeInfo = await _validator.ValidateAsync(
                workInfo,
                transcodePath,
                workInfo.DurationSeconds,
                requireSameEssentialStreams: false,
                requireCover: false,
                requireCompatibilityProfile: true,
                cancellationToken).ConfigureAwait(false);
            usedTranscode = true;

            await _ffmpeg.WriteCoverAsync(
                transcodePath,
                transcodeInfo,
                coverPath,
                transcodeCoveredPath,
                cancellationToken).ConfigureAwait(false);
            await _validator.ValidateAsync(
                transcodeInfo,
                transcodeCoveredPath,
                transcodeInfo.DurationSeconds,
                requireSameEssentialStreams: true,
                requireCover: true,
                requireCompatibilityProfile: true,
                cancellationToken).ConfigureAwait(false);

            finalTemporaryPath = transcodeCoveredPath;
            finalStage = ProcessingStage.Transcode;
        }

        cancellationToken.ThrowIfCancellationRequested();
        Report(progress, ProcessingStage.Commit, 92, "Saving verified result");

        var isTrim = options.Trim != null;
        snapshot.Refresh();
        if (!snapshot.Exists || (snapshot.Attributes & FileAttributes.ReparsePoint)!=0 || snapshot.Length!=size || snapshot.LastWriteTimeUtc!=stamp)
            throw new IOException("Source changed / Исходник изменён");
        var canReplaceOriginal = options.ReplaceSource && !isTrim && CanSafelyReplaceOriginal(
            originalExtension,
            Path.GetExtension(finalTemporaryPath),
            finalStage);

        string finalPath;
        if (canReplaceOriginal)
        {
            await _commit.CommitReplacementAsync(
                inputPath,
                finalTemporaryPath,
                artifacts,
                async (committedPath, token) =>
                {
                    await _validator.ValidateAsync(
                        originalInfo,
                        committedPath,
                        originalInfo.DurationSeconds,
                        requireSameEssentialStreams: !usedTranscode && finalStage == ProcessingStage.DirectCover,
                        requireCover: true,
                        requireCompatibilityProfile: usedTranscode,
                        token).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
            finalPath = inputPath;
        }
        else
        {
            var suffix = isTrim ? "_slice.mp4" : "_normalized" + Path.GetExtension(finalTemporaryPath);
            var preferredPath = Path.Combine(
                directory,
                Path.GetFileNameWithoutExtension(inputPath) + suffix);
            finalPath = _commit.CommitNewFile(finalTemporaryPath, preferredPath, artifacts);
        }

        Report(progress, ProcessingStage.Commit, 100, $"Done: {Path.GetFileName(finalPath)}");
        AppLogger.Info($"Completed: {inputPath} -> {finalPath}; stage={finalStage}");

        return new VideoProcessingResult
        {
            OriginalPath = inputPath,
            FinalPath = finalPath,
            FinalStage = finalStage,
            OriginalReplaced = canReplaceOriginal,
            UsedTranscode = usedTranscode
        };
    }

    private async Task<MediaProbeResult> ProbeForPipelineAsync(
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _probe.ProbeAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new ProcessingException(
                ProcessingErrorCategory.MediaDecode,
                ProcessingStage.Probe,
                $"ffprobe could not confirm a readable video: {exception.Message}",
                isMediaSpecific: true,
                canFallback: false,
                innerException: exception);
        }
    }

    private static void ValidateOptions(ProcessingOptions options, MediaProbeResult info)
    {
        if (options.FramePercent < 1 || options.FramePercent > 99)
        {
            throw new ProcessingException(
                ProcessingErrorCategory.Configuration,
                ProcessingStage.CoverPreparation,
                "The folder frame percentage must be between 1 and 99.",
                isMediaSpecific: false,
                canFallback: false);
        }

        if (options.Trim == null)
        {
            return;
        }

        var trim = options.Trim;
        if (trim.StartSeconds < 0 ||
            trim.EndSeconds <= trim.StartSeconds ||
            trim.EndSeconds > info.DurationSeconds + 0.001)
        {
            throw new ProcessingException(
                ProcessingErrorCategory.Configuration,
                ProcessingStage.Trim,
                "The trim points are invalid for this video.",
                isMediaSpecific: false,
                canFallback: false);
        }
    }

    private static double CalculateCoverSeek(
        ProcessingOptions options,
        MediaProbeResult original,
        MediaProbeResult work)
    {
        double seek;
        if (options.SelectedFrameSeconds.HasValue)
        {
            seek = options.SelectedFrameSeconds.Value;
            if (options.Trim != null)
            {
                seek -= options.Trim.StartSeconds;
                if (seek < 0 || seek >= work.DurationSeconds)
                {
                    seek = work.DurationSeconds * 0.20;
                    AppLogger.Warning(
                        "The selected frame lies outside the trim range; using 20% of the trimmed clip.");
                }
            }
            else if (seek < 0 || seek >= original.DurationSeconds)
            {
                throw new ProcessingException(
                    ProcessingErrorCategory.Configuration,
                    ProcessingStage.CoverPreparation,
                    "The selected frame lies outside the video duration.",
                    isMediaSpecific: false,
                    canFallback: false);
            }
        }
        else
        {
            seek = work.DurationSeconds * (options.FramePercent / 100.0);
        }

        var upper = Math.Max(0.001, work.DurationSeconds - Math.Min(0.10, work.DurationSeconds / 10.0));
        return Math.Max(0, Math.Min(seek, upper));
    }

    private static bool IsDirectCoverContainer(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".m4v", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".mkv", StringComparison.OrdinalIgnoreCase);
    }

    private static bool CanSafelyReplaceOriginal(
        string originalExtension,
        string resultExtension,
        ProcessingStage finalStage)
    {
        if (originalExtension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) &&
            resultExtension.Equals(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return finalStage == ProcessingStage.DirectCover &&
               (originalExtension.Equals(".m4v", StringComparison.OrdinalIgnoreCase) ||
                originalExtension.Equals(".mkv", StringComparison.OrdinalIgnoreCase)) &&
               originalExtension.Equals(resultExtension, StringComparison.OrdinalIgnoreCase);
    }

    private static ProcessingException BuildCascadeFailure(
        string message,
        Exception? directFailure,
        Exception? remuxFailure)
    {
        var details = new List<string>();
        if (directFailure != null)
        {
            details.Add("direct: " + directFailure.Message);
        }

        if (remuxFailure != null)
        {
            details.Add("remux: " + remuxFailure.Message);
        }

        var fullMessage = details.Count == 0
            ? message
            : message + " " + string.Join(" | ", details);
        return new ProcessingException(
            ProcessingErrorCategory.Remux,
            ProcessingStage.Remux,
            fullMessage,
            isMediaSpecific: true,
            canFallback: false,
            innerException: remuxFailure ?? directFailure);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception)
        {
            AppLogger.Warning(exception, $"Could not delete failed temporary result: {path}");
        }
    }

    private static void Report(
        IProgress<ProcessingProgress>? progress,
        ProcessingStage stage,
        int percent,
        string message) =>
        progress?.Report(new ProcessingProgress(stage, percent, message));
}
