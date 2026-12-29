using BLVideoForge.Models;

namespace BLVideoForge.Services;

internal sealed class ExternalCoverPreparationService
{
    private static readonly HashSet<string> AllowedExtensions = new(
        new[] { ".jpg", ".jpeg", ".png", ".webp", ".bmp" },
        StringComparer.OrdinalIgnoreCase);

    private readonly FfmpegMediaService _ffmpeg;

    public ExternalCoverPreparationService(FfmpegMediaService ffmpeg)
    {
        _ffmpeg = ffmpeg ?? throw new ArgumentNullException(nameof(ffmpeg));
    }

    public async Task<PreparedCoverLease?> PrepareAsync(
        string? sourcePath,
        CancellationToken cancellationToken,
        string? workingDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return null;
        }

        var source = Path.GetFullPath(sourcePath);
        if (!File.Exists(source))
        {
            throw new ProcessingException(
                ProcessingErrorCategory.Cover,
                ProcessingStage.CoverPreparation,
                "The selected external cover file was not found.",
                isMediaSpecific: false,
                canFallback: false);
        }

        if (!AllowedExtensions.Contains(Path.GetExtension(source)))
        {
            throw new ProcessingException(
                ProcessingErrorCategory.Cover,
                ProcessingStage.CoverPreparation,
                "The external cover must be JPG, JPEG, PNG, WEBP or BMP.",
                isMediaSpecific: false,
                canFallback: false);
        }

        var outputDirectory = string.IsNullOrWhiteSpace(workingDirectory)
            ? Path.GetDirectoryName(source)!
            : Path.GetFullPath(workingDirectory);
        if (!Directory.Exists(outputDirectory))
        {
            throw new ProcessingException(
                ProcessingErrorCategory.FileSystem,
                ProcessingStage.CoverPreparation,
                "The working directory for the external cover does not exist.",
                isMediaSpecific: false,
                canFallback: false);
        }

        var output = Path.Combine(
            outputDirectory,
            $"~BLVF_external-cover_{Guid.NewGuid():N}.jpg");
        try
        {
            await _ffmpeg.NormalizeExternalCoverAsync(source, output, cancellationToken)
                .ConfigureAwait(false);
            return new PreparedCoverLease(output);
        }
        catch
        {
            TryDelete(output);
            throw;
        }
    }

    internal sealed class PreparedCoverLease : IDisposable
    {
        private bool _disposed;

        internal PreparedCoverLease(string path)
        {
            Path = path;
        }

        internal string Path { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            TryDelete(Path);
        }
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
            // Best effort. Startup recovery also removes stale ~BLVF_ files.
        }
    }
}
