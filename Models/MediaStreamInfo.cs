using System.Collections.ObjectModel;

namespace BLVideoForge.Models;

internal sealed class MediaStreamInfo
{
    private readonly IReadOnlyDictionary<string, string> _tags;

    internal MediaStreamInfo(
        int index,
        string codecType,
        string codecName,
        string pixelFormat,
        int width,
        int height,
        double durationSeconds,
        string averageFrameRateText,
        string realFrameRateText,
        double averageFrameRate,
        double realFrameRate,
        bool attachedPicture,
        bool isCover,
        IDictionary<string, string>? tags)
    {
        Index = index;
        CodecType = codecType ?? string.Empty;
        CodecName = codecName ?? string.Empty;
        PixelFormat = pixelFormat ?? string.Empty;
        Width = width;
        Height = height;
        DurationSeconds = durationSeconds;
        AverageFrameRateText = averageFrameRateText ?? string.Empty;
        RealFrameRateText = realFrameRateText ?? string.Empty;
        AverageFrameRate = averageFrameRate;
        RealFrameRate = realFrameRate;
        AttachedPicture = attachedPicture;
        IsCover = isCover;

        var copiedTags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (tags is not null)
        {
            foreach (var pair in tags)
            {
                copiedTags[pair.Key] = pair.Value ?? string.Empty;
            }
        }

        _tags = new ReadOnlyDictionary<string, string>(copiedTags);
    }

    internal int Index { get; }
    internal string CodecType { get; }
    internal string CodecName { get; }
    internal string PixelFormat { get; }
    internal int Width { get; }
    internal int Height { get; }
    internal double DurationSeconds { get; }
    internal string AverageFrameRateText { get; }
    internal string RealFrameRateText { get; }
    internal double AverageFrameRate { get; }
    internal double RealFrameRate { get; }
    internal bool AttachedPicture { get; }
    internal bool IsCover { get; }
    internal IReadOnlyDictionary<string, string> Tags => _tags;

    internal bool IsVideo => string.Equals(CodecType, "video", StringComparison.OrdinalIgnoreCase);
    internal bool IsAudio => string.Equals(CodecType, "audio", StringComparison.OrdinalIgnoreCase);
    internal bool IsSubtitle => string.Equals(CodecType, "subtitle", StringComparison.OrdinalIgnoreCase);
    internal bool IsAttachment => string.Equals(CodecType, "attachment", StringComparison.OrdinalIgnoreCase);

    internal string GetTag(string name) =>
        !string.IsNullOrWhiteSpace(name) && _tags.TryGetValue(name, out var value)
            ? value
            : string.Empty;
}
