namespace BLVideoForge.Core;

internal static class PortablePaths
{
    private static string? _baseDirectory;

    public static string BaseDirectory => _baseDirectory
        ?? throw new InvalidOperationException("Portable paths have not been initialized.");

    public static string SettingsPath => Path.Combine(BaseDirectory, "BLVideoForge.settings.ini");
    public static string StartupLogPath => Path.Combine(BaseDirectory, "BLVideoForge_startup.log");
    public static string MainLogDirectory => Path.Combine(BaseDirectory, "logs");
    public static string FfmpegPath => Path.Combine(BaseDirectory, "ffmpeg.exe");
    public static string FfprobePath => Path.Combine(BaseDirectory, "ffprobe.exe");
    public static string MpvPath => Path.Combine(BaseDirectory, "mpv", "mpv.exe");

    public static void Initialize()
    {
        _baseDirectory = AppContext.BaseDirectory.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
    }
}
