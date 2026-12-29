using BLVideoForge.Models;

namespace BLVideoForge.Services;

internal sealed class ToolLocator
{
    private readonly string _baseDirectory;

    internal ToolLocator(string? baseDirectory = null)
    {
        var directory = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : baseDirectory;
        _baseDirectory = Path.GetFullPath(directory!).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
    }

    internal ToolPaths Locate()
    {
        var paths=ToolSetup.Paths();
        if(!ToolSetup.Valid(paths))throw new IOException("Check tools.txt / Проверьте tools.txt");
        return new ToolPaths(_baseDirectory,paths[0],paths[1],paths[2]);
    }
}
