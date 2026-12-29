namespace BLVideoForge.Models;

internal enum TargetMode
{
    None,
    File,
    Folder
}

/// <summary>
/// UI-facing state only. Media services update this state through MainForm's
/// internal methods; full and granular render helpers keep control mutations
/// on the UI thread without repainting unrelated regions.
/// </summary>
internal sealed class AppState
{
    public TargetMode TargetMode { get; set; }
    public string TargetPath { get; set; } = string.Empty;

    public bool IsLoadingMedia { get; set; }
    public bool IsSelectingFrame { get; set; }
    public bool IsProcessing { get; set; }
    public bool MediaReady { get; set; }
    public bool MediaPlaying { get; set; }
    public bool UserScrubbing { get; set; }
    public bool CanTranscode { get; set; } = true;

    public string ExternalCoverPath { get; set; } = string.Empty;
    public double PlayerDurationSeconds { get; set; }
    public double PlayerPositionSeconds { get; set; }
    public double? SelectedFrameSeconds { get; set; }
    public double? SliceStartSeconds { get; set; }
    public double? SliceEndSeconds { get; set; }

    public int ProgressCurrent { get; set; }
    public int ProgressTotal { get; set; }

    public string StatusResourceKey { get; set; } = "Main.Status.Waiting";
    public object[] StatusArguments { get; set; } = new object[0];
    public string? StatusTextOverride { get; set; }

    public string PlayerStateResourceKey { get; set; } = "Main.Player.SelectFile";
    public object[] PlayerStateArguments { get; set; } = new object[0];
    public string? PlayerStateTextOverride { get; set; }

    public bool HasExternalCover => !string.IsNullOrWhiteSpace(ExternalCoverPath);
    public bool HasSelectedFrame => SelectedFrameSeconds.HasValue;
}
