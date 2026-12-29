using BLVideoForge.Infrastructure;
using BLVideoForge.Models;

namespace BLVideoForge.Services;

internal sealed class FileCommitService
{
    public string CommitNewFile(string temporaryPath, string preferredPath, TempArtifactScope artifacts)
    {
        var destination = GetUniqueDestinationPath(preferredPath);

        try
        {
            File.Move(temporaryPath, destination);
            artifacts.Forget(temporaryPath);
            ExplorerNotifier.NotifyCreated(destination);
            return destination;
        }
        catch (Exception exception)
        {
            throw new ProcessingException(
                ProcessingErrorCategory.Commit,
                ProcessingStage.Commit,
                $"Could not save the new video file: {exception.Message}",
                isMediaSpecific: false,
                canFallback: false,
                innerException: exception);
        }
    }

    public async Task CommitReplacementAsync(
        string originalPath,
        string candidatePath,
        TempArtifactScope artifacts,
        Func<string, CancellationToken, Task> verifyCommittedFileAsync,
        CancellationToken cancellationToken)
    {
        var original = Path.GetFullPath(originalPath);
        var candidate = Path.GetFullPath(candidatePath);
        EnsureSameDirectory(original, candidate);

        var originalInfo = new FileInfo(original);
        var creationTimeUtc = originalInfo.CreationTimeUtc;
        var lastWriteTimeUtc = originalInfo.LastWriteTimeUtc;
        var lastAccessTimeUtc = originalInfo.LastAccessTimeUtc;
        var attributes = originalInfo.Attributes;

        var backup = original + ".blvf_backup_" + artifacts.JobId;
        var displacedCandidate = Path.Combine(
            Path.GetDirectoryName(original)!,
            $"~BLVF_failed-commit_{artifacts.JobId}{Path.GetExtension(original)}");
        artifacts.Register(displacedCandidate);

        var replacementStarted = false;
        var completed = false;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                File.Replace(candidate, original, backup, ignoreMetadataErrors: true);
                replacementStarted = true;
            }
            catch (PlatformNotSupportedException)
            {
                MoveWithBackupFallback(original, candidate, backup);
                replacementStarted = true;
            }
            catch (IOException)
            {
                MoveWithBackupFallback(original, candidate, backup);
                replacementStarted = true;
            }

            artifacts.Forget(candidate);
            cancellationToken.ThrowIfCancellationRequested();
            await verifyCommittedFileAsync(original, cancellationToken).ConfigureAwait(false);

            File.SetCreationTimeUtc(original, creationTimeUtc);
            File.SetLastWriteTimeUtc(original, lastWriteTimeUtc);
            File.SetLastAccessTimeUtc(original, lastAccessTimeUtc);
            File.SetAttributes(original, attributes);

            TryDeleteOwnedBackup(backup);
            ExplorerNotifier.NotifyUpdated(original);
            completed = true;
        }
        catch (OperationCanceledException)
        {
            if (replacementStarted && !completed)
            {
                RollBackReplacement(original, backup, displacedCandidate);
            }

            throw;
        }
        catch (Exception exception)
        {
            Exception? rollbackException = null;
            if (replacementStarted && !completed)
            {
                try
                {
                    RollBackReplacement(original, backup, displacedCandidate);
                }
                catch (Exception failure)
                {
                    rollbackException = failure;
                }
            }

            var message = rollbackException == null
                ? $"Could not safely replace the original file: {exception.Message}"
                : $"Replacement failed and automatic rollback also failed. Original backup: {backup}. " +
                  $"Replacement error: {exception.Message}. Rollback error: {rollbackException.Message}";

            throw new ProcessingException(
                ProcessingErrorCategory.Commit,
                ProcessingStage.Commit,
                message,
                isMediaSpecific: false,
                canFallback: false,
                innerException: exception);
        }
    }

    public static string GetUniqueDestinationPath(string path)
    {
        if (!File.Exists(path))
        {
            return path;
        }

        var directory = Path.GetDirectoryName(path)!;
        var baseName = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);

        for (var index = 2; index < int.MaxValue; index++)
        {
            var candidate = Path.Combine(directory, $"{baseName} ({index}){extension}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new IOException("Could not generate a unique destination path.");
    }

    private static void EnsureSameDirectory(string original, string candidate)
    {
        var originalDirectory = Path.GetDirectoryName(original);
        var candidateDirectory = Path.GetDirectoryName(candidate);
        if (!string.Equals(originalDirectory, candidateDirectory, StringComparison.OrdinalIgnoreCase))
        {
            throw new ProcessingException(
                ProcessingErrorCategory.Commit,
                ProcessingStage.Commit,
                "The replacement candidate must be on the same directory and volume as the original.",
                isMediaSpecific: false,
                canFallback: false);
        }
    }

    private static void MoveWithBackupFallback(string original, string candidate, string backup)
    {
        if (File.Exists(backup))
        {
            throw new IOException($"A transaction backup already exists: {backup}");
        }

        File.Move(original, backup);
        try
        {
            File.Move(candidate, original);
        }
        catch
        {
            if (!File.Exists(original) && File.Exists(backup))
            {
                File.Move(backup, original);
            }

            throw;
        }
    }

    private static void RollBackReplacement(string original, string backup, string displacedCandidate)
    {
        if (!File.Exists(backup))
        {
            throw new IOException($"The original backup is missing: {backup}");
        }

        if (File.Exists(original))
        {
            if (File.Exists(displacedCandidate))
            {
                throw new IOException($"The rollback recovery path is already occupied: {displacedCandidate}");
            }

            File.Move(original, displacedCandidate);
        }

        File.Move(backup, original);

        try
        {
            if (File.Exists(displacedCandidate))
            {
                File.Delete(displacedCandidate);
            }
        }
        catch (Exception exception)
        {
            AppLogger.Warning(exception, $"The rejected replacement was left at: {displacedCandidate}");
        }

        ExplorerNotifier.NotifyUpdated(original);
    }

    private static void TryDeleteOwnedBackup(string backup)
    {
        try
        {
            if (File.Exists(backup))
            {
                File.Delete(backup);
            }
        }
        catch (Exception exception)
        {
            AppLogger.Warning(exception, $"The transaction backup was not deleted: {backup}");
        }
    }
}
