using BLVideoForge.Infrastructure;

namespace BLVideoForge.Services;

internal sealed class TempArtifactScope : IDisposable
{
    private readonly object _sync = new();
    private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public TempArtifactScope()
    {
        JobId = Guid.NewGuid().ToString("N");
    }

    public string JobId { get; }

    public string CreateAdjacentPath(string directory, string role, string extension)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new ArgumentException("A target directory is required.", nameof(directory));
        }

        var safeRole = new string(role.Where(character => char.IsLetterOrDigit(character) || character == '-').ToArray());
        if (safeRole.Length == 0)
        {
            safeRole = "artifact";
        }

        if (!extension.StartsWith(".", StringComparison.Ordinal))
        {
            extension = "." + extension;
        }

        var path = Path.Combine(directory, $"~BLVF_{safeRole}_{JobId}{extension}");
        Register(path);
        return path;
    }

    public void Register(string path)
    {
        ThrowIfDisposed();
        var fullPath = Path.GetFullPath(path);
        var fileName = Path.GetFileName(fullPath);
        if (!fileName.StartsWith("~BLVF_", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Temporary artifacts must use the ~BLVF_ prefix.");
        }

        lock (_sync)
        {
            _paths.Add(fullPath);
        }
    }

    public void Forget(string path)
    {
        var fullPath = Path.GetFullPath(path);
        lock (_sync)
        {
            _paths.Remove(fullPath);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        string[] paths;
        lock (_sync)
        {
            paths = _paths.ToArray();
            _paths.Clear();
        }

        foreach (var path in paths)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception exception)
            {
                AppLogger.Warning(exception, $"Could not delete temporary artifact: {path}");
            }
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(TempArtifactScope));
        }
    }
}
