using System.Globalization;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using BLVideoForge.Models;

namespace BLVideoForge.Services;

internal sealed class MediaProbeService
{
    private static readonly Regex CoverNamePrefix = new(
        @"^(cover|folder|poster|front)[._-]?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex CoverFileExtension = new(
        @"\.(jpe?g|png|webp)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private readonly ExternalProcessRunner _processRunner;
    private readonly string _ffprobePath;

    internal MediaProbeService(ExternalProcessRunner processRunner, ToolPaths toolPaths)
        : this(processRunner, toolPaths?.FfprobePath ?? throw new ArgumentNullException(nameof(toolPaths)))
    {
    }

    internal MediaProbeService(ExternalProcessRunner processRunner, string ffprobePath)
    {
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
        if (string.IsNullOrWhiteSpace(ffprobePath))
        {
            throw new ArgumentException("An ffprobe path is required.", nameof(ffprobePath));
        }

        _ffprobePath = Path.GetFullPath(ffprobePath);
    }

    internal async Task<MediaProbeResult> ProbeAsync(string path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("A media path is required.", nameof(path));
        }

        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The media file was not found.", fullPath);
        }

        var result = await _processRunner.RunAsync(
            _ffprobePath,
            new[] { "-v", "error", "-show_format", "-show_streams", "-of", "json", "-i", fullPath },
            cancellationToken).ConfigureAwait(false);

        if (result.Cancelled)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            var details = string.IsNullOrWhiteSpace(result.StandardError)
                ? "ffprobe did not return JSON."
                : result.StandardError.Trim();
            throw new InvalidDataException(
                $"ffprobe could not read the media file (exit code {result.ExitCode}). {details}");
        }

        var document = Deserialize(result.StandardOutput);
        var streams = new List<MediaStreamInfo>();
        foreach (var stream in document.Streams ?? Array.Empty<ProbeStreamDocument>())
        {
            var tags = CopyTags(stream.Tags);
            var attachedPicture = stream.Disposition?.AttachedPicture == 1;
            var isCover = IsCoverStream(stream.CodecType, attachedPicture, tags);
            var duration = ParsePositiveDouble(stream.Duration);
            if (duration <= 0 && stream.DurationTimestamp.HasValue)
            {
                duration = stream.DurationTimestamp.Value * ParseRate(stream.TimeBase);
            }

            streams.Add(new MediaStreamInfo(
                stream.Index,
                stream.CodecType ?? string.Empty,
                stream.CodecName ?? string.Empty,
                stream.PixelFormat ?? string.Empty,
                stream.Width,
                stream.Height,
                duration,
                stream.AverageFrameRate ?? string.Empty,
                stream.RealFrameRate ?? string.Empty,
                ParseRate(stream.AverageFrameRate),
                ParseRate(stream.RealFrameRate),
                attachedPicture,
                isCover,
                tags));
        }

        var mainVideo = streams.FirstOrDefault(stream => stream.IsVideo && !stream.IsCover);
        if (mainVideo is null)
        {
            throw new InvalidDataException("ffprobe did not find a non-cover video stream.");
        }

        var durationSeconds = ParsePositiveDouble(document.Format?.Duration);
        if (durationSeconds <= 0)
        {
            durationSeconds = streams
                .Where(stream => stream.IsVideo)
                .Select(stream => stream.DurationSeconds)
                .DefaultIfEmpty(0)
                .Max();
        }

        if (durationSeconds <= 0)
        {
            throw new InvalidDataException("ffprobe could not determine a positive video duration.");
        }

        var formatNames = (document.Format?.FormatName ?? string.Empty)
            .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);

        return new MediaProbeResult(fullPath, durationSeconds, formatNames, streams, mainVideo);
    }

    internal static bool IsCoverStream(
        string? codecType,
        bool attachedPicture,
        IReadOnlyDictionary<string, string>? tags)
    {
        if (string.Equals(codecType, "video", StringComparison.OrdinalIgnoreCase) && attachedPicture)
        {
            return true;
        }

        if (!string.Equals(codecType, "attachment", StringComparison.OrdinalIgnoreCase) || tags is null)
        {
            return false;
        }

        tags.TryGetValue("mimetype", out var mimeType);
        tags.TryGetValue("filename", out var fileName);

        return (!string.IsNullOrWhiteSpace(mimeType) &&
                mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) ||
               (!string.IsNullOrWhiteSpace(fileName) &&
                (CoverNamePrefix.IsMatch(fileName) || CoverFileExtension.IsMatch(fileName)));
    }

    internal static double ParseRate(string? rate)
    {
        if (string.IsNullOrWhiteSpace(rate) || rate == "0/0")
        {
            return 0;
        }

        var parts = rate!.Split('/');
        if (parts.Length == 2 &&
            double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var numerator) &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var denominator) &&
            denominator != 0)
        {
            return Math.Abs(numerator / denominator);
        }

        return double.TryParse(rate, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? Math.Abs(value)
            : 0;
    }

    private static ProbeDocument Deserialize(string json)
    {
        try
        {
            var serializer = new DataContractJsonSerializer(
                typeof(ProbeDocument),
                new DataContractJsonSerializerSettings
                {
                    UseSimpleDictionaryFormat = true
                });
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
            return serializer.ReadObject(stream) as ProbeDocument
                   ?? throw new SerializationException("The ffprobe JSON document was empty.");
        }
        catch (Exception exception) when (
            exception is SerializationException ||
            exception is InvalidCastException)
        {
            throw new InvalidDataException("ffprobe returned invalid JSON.", exception);
        }
    }

    private static Dictionary<string, string> CopyTags(IDictionary<string, string>? tags)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (tags is null)
        {
            return result;
        }

        foreach (var pair in tags)
        {
            result[pair.Key] = pair.Value ?? string.Empty;
        }

        return result;
    }

    private static double ParsePositiveDouble(string? value)
    {
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
               parsed > 0
            ? parsed
            : 0;
    }

    [DataContract]
    private sealed class ProbeDocument
    {
        [DataMember(Name = "format")]
        internal ProbeFormatDocument? Format { get; set; }

        [DataMember(Name = "streams")]
        internal ProbeStreamDocument[]? Streams { get; set; }
    }

    [DataContract]
    private sealed class ProbeFormatDocument
    {
        [DataMember(Name = "duration")]
        internal string? Duration { get; set; }

        [DataMember(Name = "format_name")]
        internal string? FormatName { get; set; }
    }

    [DataContract]
    private sealed class ProbeStreamDocument
    {
        [DataMember(Name = "index")]
        internal int Index { get; set; }

        [DataMember(Name = "codec_type")]
        internal string? CodecType { get; set; }

        [DataMember(Name = "codec_name")]
        internal string? CodecName { get; set; }

        [DataMember(Name = "pix_fmt")]
        internal string? PixelFormat { get; set; }

        [DataMember(Name = "width")]
        internal int Width { get; set; }

        [DataMember(Name = "height")]
        internal int Height { get; set; }

        [DataMember(Name = "duration")]
        internal string? Duration { get; set; }

        [DataMember(Name = "duration_ts")]
        internal long? DurationTimestamp { get; set; }

        [DataMember(Name = "time_base")]
        internal string? TimeBase { get; set; }

        [DataMember(Name = "avg_frame_rate")]
        internal string? AverageFrameRate { get; set; }

        [DataMember(Name = "r_frame_rate")]
        internal string? RealFrameRate { get; set; }

        [DataMember(Name = "disposition")]
        internal ProbeDispositionDocument? Disposition { get; set; }

        [DataMember(Name = "tags")]
        internal Dictionary<string, string>? Tags { get; set; }
    }

    [DataContract]
    private sealed class ProbeDispositionDocument
    {
        [DataMember(Name = "attached_pic")]
        internal int AttachedPicture { get; set; }
    }
}
