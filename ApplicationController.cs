using System.Drawing;
using BLVideoForge.Core;
using BLVideoForge.Infrastructure;
using BLVideoForge.Localization;
using BLVideoForge.Models;
using BLVideoForge.Services;
using BLVideoForge.UI;

namespace BLVideoForge;

internal sealed class ApplicationController : IDisposable
{
    private readonly MainForm _form;
    private readonly PortableSettings _settings;
    private readonly ToolPaths _tools;
    private readonly FfmpegCapabilities _capabilities;
    private readonly ExternalProcessRunner _processRunner;
    private readonly MediaProbeService _probe;
    private readonly FfmpegMediaService _ffmpeg;
    private readonly VideoProcessingPipeline _pipeline;
    private readonly ExternalCoverPreparationService _coverPreparation;
    private readonly BatchProcessingService _batch;
    private readonly FailureReportService _failureReports;
    private readonly MpvClient _mpv;

    private CancellationTokenSource? _operationCancellation;
    private CancellationTokenSource? _mediaLoadCancellation;
    private MediaProbeResult? _currentMedia;
    private bool _pollingPlayer;
    private bool _disposed;

    public ApplicationController(
        MainForm form,
        PortableSettings settings,
        ToolPaths tools,
        FfmpegCapabilities capabilities,
        ExternalProcessRunner processRunner)
    {
        _form = form ?? throw new ArgumentNullException(nameof(form));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _capabilities = capabilities ?? throw new ArgumentNullException(nameof(capabilities));
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));

        _probe = new MediaProbeService(_processRunner, _tools);
        _ffmpeg = new FfmpegMediaService(_processRunner, _tools, _capabilities);
        var validator = new MediaValidationService(_probe, _ffmpeg);
        _pipeline = new VideoProcessingPipeline(
            _probe,
            _ffmpeg,
            validator,
            new FileCommitService(),
            _capabilities);
        _coverPreparation = new ExternalCoverPreparationService(_ffmpeg);
        _failureReports = new FailureReportService();
        _batch = new BatchProcessingService(
            _probe,
            _pipeline,
            _coverPreparation,
            _failureReports);
        _mpv = new MpvClient(_tools.MpvPath);
    }

    public void Initialize()
    {
        ThrowIfDisposed();
        _form.SetTranscodeCapability(_capabilities.CanTranscodeCompatibilityProfile);
        _form.AppendLog($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [INFO] " +
                        $"{AppMetadata.ProductName} v{AppMetadata.Version} started.");
        _form.AppendLog($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [INFO] {_capabilities.FfmpegVersion}");
        _form.AppendLog($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [INFO] {_capabilities.FfprobeVersion}");

        AppLogger.EntryWritten += HandleLogEntry;
        _form.TargetSelected += HandleTargetSelected;
        _form.StartRequested += HandleStartRequested;
        _form.CancelRequested += HandleCancelRequested;
        _form.PlayPauseRequested += HandlePlayPauseRequested;
        _form.SoundChanged += HandleSoundChanged;
        _form.PlayerSeekRequested += HandlePlayerSeekRequested;
        _form.PreviousFrameRequested += HandlePreviousFrameRequested;
        _form.NextFrameRequested += HandleNextFrameRequested;
        _form.ChooseFrameRequested += HandleChooseFrameRequested;
        _form.SliceStartRequested += HandleSlicePointChanged;
        _form.SliceEndRequested += HandleSlicePointChanged;
        _form.SliceCleared += HandleSlicePointChanged;
        _form.PlayerPositionPollRequested += HandlePlayerPositionPollRequested;
    }

    private void HandleLogEntry(object? sender, LogEventArgs args) => _form.AppendLog(args.ToString());

    private async void HandleTargetSelected(object? sender, TargetPathEventArgs args)
    {
        try
        {
            CancelMediaLoad();
            _currentMedia = null;
            await _mpv.QuitAsync().ConfigureAwait(true);

            if (args.Mode != TargetMode.File)
            {
                _form.SetMediaReady(false);
                return;
            }

            _mediaLoadCancellation = new CancellationTokenSource();
            var token = _mediaLoadCancellation.Token;
            _form.SetMediaLoading(true);
            AppLogger.Info("Checking selected file: " + args.Path);

            var media = await _probe.ProbeAsync(args.Path, token).ConfigureAwait(true);
            _currentMedia = media;
            await _mpv.StartAsync(_form.VideoHostHandle, token).ConfigureAwait(true);
            var mpvDuration = await _mpv.LoadAsync(args.Path, token).ConfigureAwait(true);
            await _mpv.SetMutedAsync(!_form.SoundEnabled, token).ConfigureAwait(true);

            var duration = media.DurationSeconds > 0 ? media.DurationSeconds : mpvDuration;
            _form.SetMediaReady(true, duration);
            _form.SetPlayerStateText(Text("Готово — portable mpv", "Ready — portable mpv"));
            AppLogger.Info($"Selected video ready: {args.Path}; duration={duration:N3}s");
        }
        catch (OperationCanceledException)
        {
            // A newer selection or application shutdown superseded this load.
        }
        catch (Exception exception)
        {
            _currentMedia = null;
            _form.SetMediaReady(false);
            _form.SetStatusText(Text(
                "FFmpeg/ffprobe не смог прочитать выбранный файл как видео.",
                "FFmpeg/ffprobe could not read the selected file as video."));
            AppLogger.Warning(exception, "Could not prepare selected media");
            ShowError(
                Text(
                    "Файл не удалось открыть как видео. Исходник не изменён.",
                    "The file could not be opened as video. The source was not changed."),
                exception);
        }
    }

    private async void HandleStartRequested(object? sender, EventArgs args)
    {
        if (_operationCancellation != null)
        {
            return;
        }

        if (!ConfirmProcessing())
        {
            return;
        }

        _operationCancellation = new CancellationTokenSource();
        var token = _operationCancellation.Token;
        _form.ClearLog();
        _form.SetProcessing(true);

        try
        {
            if (_form.TargetMode == TargetMode.Folder)
            {
                await ProcessFolderAsync(token).ConfigureAwait(true);
            }
            else if (_form.TargetMode == TargetMode.File)
            {
                await ProcessSingleFileAsync(token).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            _form.SetStatusText(Text("Операция отменена.", "Operation cancelled."));
            AppLogger.Warning("Operation cancelled by the user.");
        }
        catch (Exception exception)
        {
            _form.SetStatusText(Text("Обработка завершилась ошибкой.", "Processing failed."));
            AppLogger.Error(exception.Message);
            ShowError(Text("Обработка не завершена.", "Processing was not completed."), exception);
        }
        finally
        {
            _operationCancellation.Dispose();
            _operationCancellation = null;
            _form.SetProcessing(false, preserveStatus: true);

        }
    }

    private async Task ProcessFolderAsync(CancellationToken cancellationToken)
    {
        var root = _form.TargetPath;
        var scanProgress = new Progress<BatchProgress>(item =>
        {
            _form.SetProgressAndStatus(item.OverallPercent, 100, string.Format(
                Localizer.Culture,
                Text("Поиск видео ({0} из {1}): {2}", "Scanning ({0} of {1}): {2}"),
                item.Current,
                item.Total,
                item.FileName));
        });

        var files = await _batch.ScanFolderAsync(root, scanProgress, cancellationToken)
            .ConfigureAwait(true);
        if (files.Count == 0)
        {
            _form.SetProgressAndStatus(0, 0, Text(
                "Читаемые видеофайлы не найдены.",
                "No readable video files were found."));

            return;
        }

        var progress = new Progress<BatchProgress>(item =>
        {
            _form.SetProgressAndStatus(item.OverallPercent, 100, string.Format(
                Localizer.Culture,
                Text("Обработка ({0} из {1}): {2}\r\n{3}",
                     "Processing ({0} of {1}): {2}\r\n{3}"),
                item.Current,
                item.Total,
                item.FileName,
                LocalizeStageMessage(item.Message)));
        });

        var result = await _batch.ProcessAsync(
            files,
            _form.FolderFramePercent,
            _form.AllowTranscode,
            _form.ExternalCoverPath,
            progress,
            cancellationToken,
            workingRootOverride: root).ConfigureAwait(true);
        ShowBatchSummary(result);
    }

    private async Task ProcessSingleFileAsync(CancellationToken cancellationToken)
    {
        var inputPath = _form.TargetPath;
        if (_currentMedia == null)
        {
            _currentMedia = await _probe.ProbeAsync(inputPath, cancellationToken).ConfigureAwait(true);
        }

        TrimRequest? trim = null;
        if (_form.SliceStartSeconds.HasValue || _form.SliceEndSeconds.HasValue)
        {
            if (!_form.SliceStartSeconds.HasValue || !_form.SliceEndSeconds.HasValue)
            {
                throw new ProcessingException(
                    ProcessingErrorCategory.Configuration,
                    ProcessingStage.Trim,
                    Text(
                        "Для обрезки нужно поставить обе точки: начало и конец.",
                        "Both trim points must be set: start and end."),
                    isMediaSpecific: false,
                    canFallback: false);
            }

            trim = new TrimRequest(
                _form.SliceStartSeconds.Value,
                _form.SliceEndSeconds.Value,
                _form.ExactSlice ? TrimMode.ExactTranscode : TrimMode.FastStreamCopy);
        }

        await _mpv.QuitAsync().ConfigureAwait(true);
        using var preparedCover = await _coverPreparation.PrepareAsync(
            _form.ExternalCoverPath,
            cancellationToken,
            Path.GetDirectoryName(inputPath)).ConfigureAwait(true);

        var progress = new Progress<ProcessingProgress>(item =>
        {
            _form.SetProgressAndStatus(item.Percent, 100, LocalizeStageMessage(item.Message));
        });

        try
        {
            var result = await _pipeline.ProcessAsync(
                new ProcessingOptions
                {
                    InputPath = inputPath,
                    UseFolderPercentage = false,
                    FramePercent = 20,
                    ReplaceSource = _replace,
                    SelectedFrameSeconds = _form.SelectedFrameSeconds,
                    AllowCompatibilityTranscode = _form.AllowTranscode,
                    PreparedExternalCoverJpegPath = preparedCover?.Path,
                    Trim = trim
                },
                progress,
                cancellationToken).ConfigureAwait(true);

            _form.SetProgressAndStatus(100, 100, Text(
                $"Готово: {Path.GetFileName(result.FinalPath)}",
                $"Done: {Path.GetFileName(result.FinalPath)}"));

        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            var processingException = exception as ProcessingException;
            var sourceStillReadable = false;
            if (processingException?.IsMediaSpecific == true && File.Exists(inputPath))
            {
                try
                {
                    await _probe.ProbeAsync(inputPath, cancellationToken).ConfigureAwait(true);
                    sourceStillReadable = true;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Never move an original unless ffprobe still verifies it.
                }
            }

            var errorDirectory = Path.Combine(
                Path.GetDirectoryName(inputPath)!,
                FailureReportService.LegacyErrorDirectoryName);
            var failure = _failureReports.RecordFailure(
                inputPath,
                exception,
                errorDirectory,
                sourceStillReadable);
            var report = _failureReports.WriteReport(new[] { failure }, errorDirectory);

            var reportText = string.IsNullOrWhiteSpace(report)
                ? string.Empty
                : Text($"\r\n\r\nОтчёт:\r\n{report}", $"\r\n\r\nReport:\r\n{report}");
            throw new ProcessingException(
                processingException?.Category ?? ProcessingErrorCategory.FileSystem,
                processingException?.Stage ?? ProcessingStage.None,
                exception.Message + reportText,
                processingException?.IsMediaSpecific ?? false,
                canFallback: false,
                innerException: exception);
        }
        finally
        {
            if (File.Exists(inputPath) && !cancellationToken.IsCancellationRequested)
            {
                await ReloadCurrentFileBestEffortAsync(inputPath).ConfigureAwait(true);
            }
        }
    }

    private void HandleCancelRequested(object? sender, EventArgs args)
    {
        if (_operationCancellation == null)
        {
            return;
        }

        _form.SetCancelling();
        _operationCancellation.Cancel();
        _processRunner.KillCurrentProcess();
    }

    private async void HandlePlayPauseRequested(object? sender, EventArgs args)
    {
        await RunPlayerActionAsync(async token =>
        {
            var paused = await _mpv.GetPausedAsync(token).ConfigureAwait(true);
            await _mpv.SetPausedAsync(!paused, token).ConfigureAwait(true);
            _form.SetMediaPlaying(paused);
        }).ConfigureAwait(true);
    }

    private async void HandleSoundChanged(object? sender, EventArgs args)
    {
        await RunPlayerActionAsync(token =>
            _mpv.SetMutedAsync(!_form.SoundEnabled, token)).ConfigureAwait(true);
    }

    private async void HandlePlayerSeekRequested(object? sender, PlayerSeekEventArgs args)
    {
        await RunPlayerActionAsync(async token =>
        {
            await _mpv.SeekAsync(args.Seconds, args.Exact, token).ConfigureAwait(true);
            _form.UpdatePlayerPosition(args.Seconds);
        }).ConfigureAwait(true);
    }

    private async void HandlePreviousFrameRequested(object? sender, EventArgs args) =>
        await StepFrameAsync(forward: false).ConfigureAwait(true);

    private async void HandleNextFrameRequested(object? sender, EventArgs args) =>
        await StepFrameAsync(forward: true).ConfigureAwait(true);

    private async Task StepFrameAsync(bool forward)
    {
        await RunPlayerActionAsync(async token =>
        {
            await _mpv.SetPausedAsync(true, token).ConfigureAwait(true);
            await _mpv.StepFrameAsync(forward, token).ConfigureAwait(true);
            await Task.Delay(40, token).ConfigureAwait(true);
            var position = await _mpv.GetPositionAsync(token).ConfigureAwait(true);
            _form.SetMediaPlaying(false);
            _form.UpdatePlayerPosition(position);
        }).ConfigureAwait(true);
    }

    private async void HandleChooseFrameRequested(object? sender, EventArgs args)
    {
        if (_currentMedia == null || !File.Exists(_form.TargetPath))
        {
            return;
        }

        var previewPath = Path.Combine(
            Path.GetDirectoryName(_form.TargetPath)!,
            $"~BLVF_preview_{Guid.NewGuid():N}.jpg");
        try
        {
            _form.SetSelectingFrame(true);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await _mpv.SetPausedAsync(true, timeout.Token).ConfigureAwait(true);
            var seconds = await _mpv.GetPositionAsync(timeout.Token).ConfigureAwait(true);
            await _ffmpeg.ExtractCoverFrameAsync(
                _form.TargetPath,
                _currentMedia.MainVideoStream.Index,
                seconds,
                previewPath,
                timeout.Token).ConfigureAwait(true);

            using var source = Image.FromFile(previewPath);
            using var preview = new Bitmap(source);
            _form.SetSelectedFrame(seconds, preview);
            _form.SetMediaPlaying(false);
            AppLogger.Info($"Frame selected: {seconds:N3}s; {_form.TargetPath}");
        }
        catch (Exception exception)
        {
            _form.SetSelectingFrame(false);
            AppLogger.Warning(exception, "Could not select the current frame");
            ShowError(Text("Не удалось выбрать текущий кадр.", "Could not select the current frame."), exception);
        }
        finally
        {
            TryDelete(previewPath);
        }
    }

    private void HandleSlicePointChanged(object? sender, EventArgs args)
    {
        var start = _form.SliceStartSeconds;
        var end = _form.SliceEndSeconds;
        if (start.HasValue && end.HasValue && end.Value <= start.Value)
        {
            _form.SetStatusText(Text(
                "Конец участка должен быть позже начала.",
                "The trim end must be later than the start."));
        }
    }

    private async void HandlePlayerPositionPollRequested(object? sender, EventArgs args)
    {
        if (_pollingPlayer || !_mpv.IsRunning)
        {
            return;
        }

        _pollingPlayer = true;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
            var position = await _mpv.GetPositionAsync(timeout.Token).ConfigureAwait(true);
            _form.UpdatePlayerPosition(position, _currentMedia?.DurationSeconds);
        }
        catch (Exception exception) when (!(exception is OperationCanceledException))
        {
            AppLogger.Warning(exception, "mpv position polling failed");
        }
        finally
        {
            _pollingPlayer = false;
        }
    }

    private async Task RunPlayerActionAsync(Func<CancellationToken, Task> action)
    {
        if (!_mpv.IsRunning || _operationCancellation != null)
        {
            return;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await action(timeout.Token).ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            AppLogger.Warning(exception, "mpv command failed");
            _form.SetPlayerStateText(Text("Ошибка связи с mpv", "mpv communication error"));
        }
    }

    private async Task ReloadCurrentFileBestEffortAsync(string inputPath)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            _currentMedia = await _probe.ProbeAsync(inputPath, timeout.Token).ConfigureAwait(true);
            await _mpv.StartAsync(_form.VideoHostHandle, timeout.Token).ConfigureAwait(true);
            await _mpv.LoadAsync(inputPath, timeout.Token).ConfigureAwait(true);
            await _mpv.SetMutedAsync(!_form.SoundEnabled, timeout.Token).ConfigureAwait(true);
            _form.SetMediaReady(true, _currentMedia.DurationSeconds);
        }
        catch (Exception exception)
        {
            _currentMedia = null;
            _form.SetMediaReady(false);
            AppLogger.Warning(exception, "Could not reload the media after processing");
        }
    }

    private bool _replace;
    private bool ConfirmProcessing()
    {
        _replace = _form.TargetMode == TargetMode.File && Control.ModifierKeys.HasFlag(Keys.Shift);
        if (!_replace) return true;
        return MessageBox.Show(_form, Text("Заменить исходник после проверки, если формат допускает замену? Обрезка и MOV всегда сохраняются отдельно.", "Replace the source after validation if the format allows it? Trims and MOV always create a copy."), AppMetadata.ProductName, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    }

    private void ShowBatchSummary(BatchProcessingResult result)
    {
        var status = result.Cancelled
            ? Text(
                $"Процесс отменён. Успешно: {result.Succeeded}; ошибок: {result.Failed}.",
                $"Process cancelled. Successful: {result.Succeeded}; errors: {result.Failed}.")
            : result.Failed > 0
                ? Text(
                    $"Завершено с ошибками. Успешно: {result.Succeeded}; ошибок: {result.Failed}.",
                    $"Completed with errors. Successful: {result.Succeeded}; errors: {result.Failed}.")
                : Text(
                    $"Успешно завершено. Обработано: {result.Succeeded}.",
                    $"Completed successfully. Processed: {result.Succeeded}.");
        _form.SetProgressAndStatus(100, 100, status);

        var details = status;
        if (result.Failures.Count > 0)
        {
            var shown = result.Failures.Take(24).Select(item => item.Name).ToArray();
            details += Text("\r\n\r\nПроблемные файлы:\r\n", "\r\n\r\nFailed files:\r\n") +
                       string.Join("\r\n", shown);
            if (result.Failures.Count > shown.Length)
            {
                details += Text(
                    $"\r\n... и ещё {result.Failures.Count - shown.Length}.",
                    $"\r\n... and {result.Failures.Count - shown.Length} more.");
            }

            if (!string.IsNullOrWhiteSpace(result.FailureReportPath))
            {
                details += Text(
                    $"\r\n\r\nПолный отчёт:\r\n{result.FailureReportPath}",
                    $"\r\n\r\nFull report:\r\n{result.FailureReportPath}");
            }
        }

        _form.AppendLog(details);
    }

    private static string LocalizeStageMessage(string message)
    {
        if (Localizer.LanguageCode == "en")
        {
            return message;
        }

        if (message.StartsWith("Checking:", StringComparison.OrdinalIgnoreCase))
            return "Проверка:" + message.Substring("Checking:".Length);
        if (message.StartsWith("Trimming", StringComparison.OrdinalIgnoreCase))
            return "Обрезка" + message.Substring("Trimming".Length);
        if (message.StartsWith("Preparing cover at", StringComparison.OrdinalIgnoreCase))
            return "Подготовка обложки, кадр" + message.Substring("Preparing cover at".Length);
        if (message == "Using external cover") return "Используется внешняя обложка";
        if (message == "Writing cover directly") return "Обычная запись обложки";
        if (message == "Repairing the MP4 container without re-encoding")
            return "Ремонт контейнера MP4 без перекодирования";
        if (message == "Transcoding to MP4 H.264/AAC") return "Перекодирование в MP4 H.264/AAC";
        if (message == "Saving verified result") return "Сохранение проверенного результата";
        if (message.StartsWith("Done:", StringComparison.OrdinalIgnoreCase))
            return "Готово:" + message.Substring("Done:".Length);
        return message;
    }

    private static string Text(string russian, string english) =>
        Localizer.LanguageCode == "en" ? english : russian;

    private void ShowError(string heading, Exception exception)
    {
        _form.SetStatusText(heading);
        _form.AppendLog(heading + " " + exception.Message);
    }

    private void CancelMediaLoad()
    {
        _mediaLoadCancellation?.Cancel();
        _mediaLoadCancellation?.Dispose();
        _mediaLoadCancellation = null;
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
        catch
        {
            // Best effort for a disposable preview image.
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(ApplicationController));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        AppLogger.EntryWritten -= HandleLogEntry;
        CancelMediaLoad();
        _operationCancellation?.Cancel();
        _operationCancellation?.Dispose();
        _operationCancellation = null;
        _mpv.Dispose();
    }
}
