namespace BLVideoForge.Models;

internal enum TrimMode
{
    FastStreamCopy,
    ExactTranscode
}

internal enum ProcessingStage
{
    None,
    Probe,
    Trim,
    CoverPreparation,
    DirectCover,
    Remux,
    Transcode,
    Validation,
    Commit
}

internal enum ProcessingErrorCategory
{
    Configuration,
    Capability,
    UnsupportedInput,
    MediaDecode,
    Remux,
    Transcode,
    Cover,
    Validation,
    FileSystem,
    Commit,
    Cancelled
}

internal sealed class TrimRequest
{
    public TrimRequest(double startSeconds, double endSeconds, TrimMode mode)
    {
        StartSeconds = startSeconds;
        EndSeconds = endSeconds;
        Mode = mode;
    }

    public double StartSeconds { get; }
    public double EndSeconds { get; }
    public double DurationSeconds => EndSeconds - StartSeconds;
    public TrimMode Mode { get; }
}

internal sealed class ProcessingOptions
{
    public bool ReplaceSource { get; set; }
    public string InputPath { get; set; } = string.Empty;
    public bool UseFolderPercentage { get; set; }
    public int FramePercent { get; set; } = 20;
    public double? SelectedFrameSeconds { get; set; }
    public bool AllowCompatibilityTranscode { get; set; } = true;
    public string? PreparedExternalCoverJpegPath { get; set; }
    public TrimRequest? Trim { get; set; }
}

internal sealed class VideoProcessingResult
{
    public string OriginalPath { get; set; } = string.Empty;
    public string FinalPath { get; set; } = string.Empty;
    public ProcessingStage FinalStage { get; set; }
    public bool OriginalReplaced { get; set; }
    public bool UsedTranscode { get; set; }
}

internal sealed class ProcessingProgress
{
    public ProcessingProgress(ProcessingStage stage, int percent, string message)
    {
        Stage = stage;
        Percent = Math.Max(0, Math.Min(100, percent));
        Message = message ?? string.Empty;
    }

    public ProcessingStage Stage { get; }
    public int Percent { get; }
    public string Message { get; }
}

internal sealed class ProcessingException : Exception
{
    public ProcessingException(
        ProcessingErrorCategory category,
        ProcessingStage stage,
        string message,
        bool isMediaSpecific,
        bool canFallback,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Category = category;
        Stage = stage;
        IsMediaSpecific = isMediaSpecific;
        CanFallback = canFallback;
    }

    public ProcessingErrorCategory Category { get; }
    public ProcessingStage Stage { get; }
    public bool IsMediaSpecific { get; }
    public bool CanFallback { get; }
}

internal sealed class FailureRecord
{
    public string Name { get; set; } = string.Empty;
    public string OriginalPath { get; set; } = string.Empty;
    public ProcessingErrorCategory Category { get; set; }
    public string Message { get; set; } = string.Empty;
    public bool Moved { get; set; }
    public string Destination { get; set; } = string.Empty;
    public string MoveError { get; set; } = string.Empty;
}

internal sealed class BatchProgress
{
    public int Current { get; set; }
    public int Total { get; set; }
    public int OverallPercent { get; set; }
    public int FilePercent { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public bool IsScanning { get; set; }
}

internal sealed class BatchProcessingResult
{
    public int Succeeded { get; set; }
    public int Failed { get; set; }
    public bool Cancelled { get; set; }
    public string FailureReportPath { get; set; } = string.Empty;
    public string ErrorDirectory { get; set; } = string.Empty;
    public List<FailureRecord> Failures { get; } = new();
    public List<VideoProcessingResult> Results { get; } = new();
}
