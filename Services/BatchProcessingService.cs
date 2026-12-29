using BLVideoForge.Infrastructure;
using BLVideoForge.Localization;
using BLVideoForge.Models;

namespace BLVideoForge.Services;

internal sealed class BatchProcessingService
{
    private readonly MediaProbeService _probe;
    private readonly VideoProcessingPipeline _pipeline;
    private readonly ExternalCoverPreparationService _coverPreparation;
    private readonly FailureReportService _failureReports;

    public BatchProcessingService(
        MediaProbeService probe,
        VideoProcessingPipeline pipeline,
        ExternalCoverPreparationService coverPreparation,
        FailureReportService failureReports)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _coverPreparation = coverPreparation ?? throw new ArgumentNullException(nameof(coverPreparation));
        _failureReports = failureReports ?? throw new ArgumentNullException(nameof(failureReports));
    }

    public async Task<IReadOnlyList<string>> ScanFolderAsync(
        string rootPath,
        IProgress<BatchProgress>? progress,
        CancellationToken cancellationToken)
    {
        var root = Path.GetFullPath(rootPath);
        var errorDirectory = Path.Combine(root, FailureReportService.LegacyErrorDirectoryName);
        var errorPrefix = errorDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        string[] candidates;
        try
        {
            candidates = ScanPlainFiles(root, cancellationToken)
                .Where(path => !path.StartsWith(errorPrefix, StringComparison.OrdinalIgnoreCase))
                .Where(path => !IsTemporaryOrGenerated(path))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception exception)
        {
            throw new ProcessingException(
                ProcessingErrorCategory.FileSystem,
                ProcessingStage.Probe,
                $"Could not scan the selected folder: {exception.Message}",
                isMediaSpecific: false,
                canFallback: false,
                innerException: exception);
        }

        var videos = new List<string>();
        for (var index = 0; index < candidates.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = candidates[index];
            progress?.Report(new BatchProgress
            {
                Current = index + 1,
                Total = candidates.Length,
                OverallPercent = candidates.Length == 0 ? 0 : (index + 1) * 100 / candidates.Length,
                FileName = Path.GetFileName(path),
                Message = Text("Поиск видео...", "Scanning for video..."),
                IsScanning = true
            });

            try
            {
                await _probe.ProbeAsync(path, cancellationToken).ConfigureAwait(false);
                videos.Add(path);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Dynamic discovery: arbitrary non-video files are expected and ignored.
            }
        }

        return videos;
    }

    public async Task<BatchProcessingResult> ProcessAsync(
        IReadOnlyList<string> inputPaths,
        int framePercent,
        bool allowTranscode,
        string? externalCoverPath,
        IProgress<BatchProgress>? progress,
        CancellationToken cancellationToken,
        string? workingRootOverride = null)
    {
        var result = new BatchProcessingResult();
        if (inputPaths.Count == 0)
        {
            return result;
        }

        var workingRoot = string.IsNullOrWhiteSpace(workingRootOverride)
            ? GetCommonWorkingRoot(inputPaths)
            : Path.GetFullPath(workingRootOverride);
        result.ErrorDirectory = Path.Combine(
            workingRoot,
            FailureReportService.LegacyErrorDirectoryName);

        using var preparedCover = await _coverPreparation.PrepareAsync(
            externalCoverPath,
            cancellationToken,
            workingRoot).ConfigureAwait(false);

        for (var index = 0; index < inputPaths.Count; index++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                result.Cancelled = true;
                break;
            }

            var inputPath = inputPaths[index];
            var zeroBasedIndex = index;
            var current = index + 1;
            var perFileProgress = new Progress<ProcessingProgress>(item =>
            {
                var overall = (int)Math.Round(
                    ((zeroBasedIndex + (item.Percent / 100.0)) / inputPaths.Count) * 100.0);
                progress?.Report(new BatchProgress
                {
                    Current = current,
                    Total = inputPaths.Count,
                    OverallPercent = Math.Max(0, Math.Min(100, overall)),
                    FilePercent = item.Percent,
                    FileName = Path.GetFileName(inputPath),
                    Message = item.Message,
                    IsScanning = false
                });
            });

            try
            {
                var itemResult = await _pipeline.ProcessAsync(
                    new ProcessingOptions
                    {
                        InputPath = inputPath,
                        UseFolderPercentage = true,
                        FramePercent = framePercent,
                        AllowCompatibilityTranscode = allowTranscode,
                        PreparedExternalCoverJpegPath = preparedCover?.Path
                    },
                    perFileProgress,
                    cancellationToken).ConfigureAwait(false);
                result.Results.Add(itemResult);
                result.Succeeded++;
            }
            catch (OperationCanceledException)
            {
                result.Cancelled = true;
                break;
            }
            catch (Exception exception)
            {
                result.Failed++;
                AppLogger.Error($"Processing failed: {inputPath}: {exception.Message}");

                var processingException = exception as ProcessingException;
                var sourceStillReadable = false;
                if (processingException?.IsMediaSpecific == true && File.Exists(inputPath))
                {
                    try
                    {
                        await _probe.ProbeAsync(inputPath, cancellationToken).ConfigureAwait(false);
                        sourceStillReadable = true;
                    }
                    catch (OperationCanceledException)
                    {
                        result.Cancelled = true;
                    }
                    catch
                    {
                        // Never move an original that ffprobe no longer confirms as readable.
                    }
                }

                result.Failures.Add(_failureReports.RecordFailure(
                    inputPath,
                    exception,
                    result.ErrorDirectory,
                    allowMove: sourceStillReadable));

                if (result.Cancelled)
                {
                    break;
                }
            }
        }

        result.FailureReportPath = _failureReports.WriteReport(
            result.Failures,
            result.ErrorDirectory);
        return result;
    }

    private static IEnumerable<string> ScanPlainFiles(string root, CancellationToken token)
    {
        var todo = new Stack<string>();
        todo.Push(root);
        while(todo.Count>0) {
            token.ThrowIfCancellationRequested();
            var dir=todo.Pop();
            if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)continue;
            foreach(var entry in Directory.EnumerateFileSystemEntries(dir)) {
                token.ThrowIfCancellationRequested();
                var attr=File.GetAttributes(entry);
                if((attr&FileAttributes.ReparsePoint)!=0)continue;
                if((attr&FileAttributes.Directory)==0)yield return entry;
                else if(!string.Equals(Path.GetFileName(entry),FailureReportService.LegacyErrorDirectoryName,StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(Path.GetFileName(entry),"_VideoIconChanger_ERRORS",StringComparison.OrdinalIgnoreCase))todo.Push(entry);
            }
        }
    }

    private static bool IsTemporaryOrGenerated(string path)
    {
        var name = Path.GetFileName(path);
        return System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileNameWithoutExtension(name),@"_(normalized|slice)( \(\d+\))?$",System.Text.RegularExpressions.RegexOptions.IgnoreCase) ||
               name.StartsWith("~BLVF_", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("~VIC_", StringComparison.OrdinalIgnoreCase) ||
               name.IndexOf("_new_icon", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf(".blvf_backup_", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string GetCommonWorkingRoot(IReadOnlyList<string> paths)
    {
        if (paths.Count == 1)
        {
            return Path.GetDirectoryName(Path.GetFullPath(paths[0]))!;
        }

        var directories = paths.Select(path =>
                Path.GetDirectoryName(Path.GetFullPath(path))!.TrimEnd(Path.DirectorySeparatorChar))
            .ToArray();
        var segments = directories[0].Split(Path.DirectorySeparatorChar);
        var length = segments.Length;
        foreach (var directory in directories.Skip(1))
        {
            var other = directory.Split(Path.DirectorySeparatorChar);
            length = Math.Min(length, other.Length);
            var index = 0;
            while (index < length &&
                   segments[index].Equals(other[index], StringComparison.OrdinalIgnoreCase))
            {
                index++;
            }

            length = index;
        }

        if (length == 1 && segments[0].EndsWith(":", StringComparison.Ordinal))
        {
            return segments[0] + Path.DirectorySeparatorChar;
        }

        return length == 0
            ? Path.GetPathRoot(directories[0])!
            : string.Join(Path.DirectorySeparatorChar.ToString(), segments.Take(length));
    }

    private static string Text(string russian, string english) =>
        Localizer.LanguageCode == "en" ? english : russian;
}
