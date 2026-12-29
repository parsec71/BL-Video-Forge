using System.Collections.ObjectModel;

namespace BLVideoForge.Models;

internal sealed class MediaProbeResult
{
    internal MediaProbeResult(
        string path,
        double durationSeconds,
        IEnumerable<string> formatNames,
        IEnumerable<MediaStreamInfo> streams,
        MediaStreamInfo mainVideoStream)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("A media path is required.", nameof(path));
        }

        if (durationSeconds <= 0 || double.IsNaN(durationSeconds) || double.IsInfinity(durationSeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(durationSeconds));
        }

        Path = System.IO.Path.GetFullPath(path);
        DurationSeconds = durationSeconds;

        var formatList = (formatNames ?? throw new ArgumentNullException(nameof(formatNames)))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        FormatNames = new ReadOnlyCollection<string>(formatList);

        var streamList = (streams ?? throw new ArgumentNullException(nameof(streams))).ToList();
        Streams = new ReadOnlyCollection<MediaStreamInfo>(streamList);

        MainVideoStream = mainVideoStream ?? throw new ArgumentNullException(nameof(mainVideoStream));
        if (!MainVideoStream.IsVideo || MainVideoStream.IsCover || !streamList.Contains(MainVideoStream))
        {
            throw new ArgumentException("The main stream must be a non-cover video stream from Streams.", nameof(mainVideoStream));
        }

        FrameRate = MainVideoStream.AverageFrameRate > 0
            ? MainVideoStream.AverageFrameRate
            : MainVideoStream.RealFrameRate;
    }

    internal string Path { get; }
    internal double DurationSeconds { get; }
    internal TimeSpan Duration => TimeSpan.FromSeconds(DurationSeconds);
    internal IReadOnlyList<string> FormatNames { get; }
    internal IReadOnlyList<MediaStreamInfo> Streams { get; }
    internal MediaStreamInfo MainVideoStream { get; }
    internal double FrameRate { get; }

    internal IEnumerable<MediaStreamInfo> CoverStreams => Streams.Where(stream => stream.IsCover);
}
