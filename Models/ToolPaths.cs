namespace BLVideoForge.Models;

internal sealed class ToolPaths
{
    internal ToolPaths(string baseDirectory, string ffmpegPath, string ffprobePath, string mpvPath)
    {
        BaseDirectory = RequirePath(baseDirectory, nameof(baseDirectory));
        FfmpegPath = RequirePath(ffmpegPath, nameof(ffmpegPath));
        FfprobePath = RequirePath(ffprobePath, nameof(ffprobePath));
        MpvPath = RequirePath(mpvPath, nameof(mpvPath));
    }

    internal string BaseDirectory { get; }
    internal string FfmpegPath { get; }
    internal string FfprobePath { get; }
    internal string MpvPath { get; }

    private static string RequirePath(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("A non-empty path is required.", parameterName);
        }

        return Path.GetFullPath(value);
    }
}
