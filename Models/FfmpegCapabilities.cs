using System.Collections.ObjectModel;

namespace BLVideoForge.Models;

internal sealed class FfmpegCapabilities
{
    private readonly HashSet<string> _demuxerSet;
    private readonly HashSet<string> _decoderSet;
    private readonly HashSet<string> _encoderSet;

    internal FfmpegCapabilities(
        string ffmpegVersion,
        string ffprobeVersion,
        IEnumerable<string> demuxers,
        IEnumerable<string> decoders,
        IEnumerable<string> encoders)
    {
        FfmpegVersion = RequireValue(ffmpegVersion, nameof(ffmpegVersion));
        FfprobeVersion = RequireValue(ffprobeVersion, nameof(ffprobeVersion));

        _demuxerSet = CreateSet(demuxers, nameof(demuxers));
        _decoderSet = CreateSet(decoders, nameof(decoders));
        _encoderSet = CreateSet(encoders, nameof(encoders));

        Demuxers = ToReadOnlySortedCollection(_demuxerSet);
        Decoders = ToReadOnlySortedCollection(_decoderSet);
        Encoders = ToReadOnlySortedCollection(_encoderSet);
    }

    internal string FfmpegVersion { get; }
    internal string FfprobeVersion { get; }
    internal IReadOnlyCollection<string> Demuxers { get; }
    internal IReadOnlyCollection<string> Decoders { get; }
    internal IReadOnlyCollection<string> Encoders { get; }

    internal bool CanEncodeLibx264 => HasEncoder("libx264");
    internal bool CanEncodeAac => HasEncoder("aac");
    internal bool CanTranscodeCompatibilityProfile => CanEncodeLibx264 && CanEncodeAac;

    internal bool HasDemuxer(string name) => Contains(_demuxerSet, name);
    internal bool HasDecoder(string name) => Contains(_decoderSet, name);
    internal bool HasEncoder(string name) => Contains(_encoderSet, name);

    private static bool Contains(HashSet<string> set, string name) =>
        !string.IsNullOrWhiteSpace(name) && set.Contains(name.Trim());

    private static string RequireValue(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("A non-empty value is required.", parameterName);
        }

        return value.Trim();
    }

    private static HashSet<string> CreateSet(IEnumerable<string> values, string parameterName)
    {
        if (values is null)
        {
            throw new ArgumentNullException(parameterName);
        }

        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                result.Add(value.Trim());
            }
        }

        if (result.Count == 0)
        {
            throw new ArgumentException("At least one capability entry is required.", parameterName);
        }

        return result;
    }

    private static IReadOnlyCollection<string> ToReadOnlySortedCollection(HashSet<string> set)
    {
        var values = set.ToList();
        values.Sort(StringComparer.OrdinalIgnoreCase);
        return new ReadOnlyCollection<string>(values);
    }
}
