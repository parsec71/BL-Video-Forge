using System.Text;
using BLVideoForge.Core;
using BLVideoForge.Infrastructure;
using BLVideoForge.Localization;
using BLVideoForge.Models;

namespace BLVideoForge.Services;

internal sealed class FailureReportService
{
    public const string LegacyErrorDirectoryName = "_BLVideoForge_ERRORS";

    public FailureRecord RecordFailure(
        string sourcePath,
        Exception exception,
        string errorDirectory,
        bool allowMove)
    {
        var processingException = exception as ProcessingException;
        var record = new FailureRecord
        {
            Name = Path.GetFileName(sourcePath),
            OriginalPath = sourcePath,
            Category = processingException?.Category ?? ProcessingErrorCategory.FileSystem,
            Message = exception.Message
        };

        record.MoveError = Text("Исходник сохранён на месте.", "The original was left in place.");
        return record;
    }

    public string WriteReport(IReadOnlyCollection<FailureRecord> failures, string errorDirectory)
    {
        if (failures.Count == 0)
        {
            return string.Empty;
        }

        try
        {
            Directory.CreateDirectory(errorDirectory);
            if((File.GetAttributes(errorDirectory)&FileAttributes.ReparsePoint)!=0)return string.Empty;
            var reportPath = Path.Combine(
                errorDirectory,
                $"BLVideoForge_ERRORS_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}_{Guid.NewGuid():N}.txt");
            var lines = new List<string>
            {
                Text(
                    $"{AppMetadata.ProductName} v{AppMetadata.Version} — отчёт об ошибках, {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                    $"{AppMetadata.ProductName} v{AppMetadata.Version} — failure report, {DateTime.Now:yyyy-MM-dd HH:mm:ss}"),
                Text($"Автор: {AppMetadata.Author}", $"Author: {AppMetadata.Author}"),
                string.Empty
            };

            foreach (var item in failures)
            {
                lines.Add(Text($"Файл: {item.Name}", $"File: {item.Name}"));
                lines.Add(Text($"Исходный путь: {item.OriginalPath}", $"Original path: {item.OriginalPath}"));
                lines.Add(Text($"Категория: {item.Category}", $"Category: {item.Category}"));
                lines.Add(Text($"Ошибка: {item.Message}", $"Error: {item.Message}"));
                if (item.Moved)
                {
                    lines.Add(Text($"Перемещён в: {item.Destination}", $"Moved to: {item.Destination}"));
                }
                else
                {
                    lines.Add(Text("Исходник не перемещался", "Original retained"));
                    if (!string.IsNullOrWhiteSpace(item.MoveError))
                    {
                        lines.Add(Text($"Причина: {item.MoveError}", $"Reason: {item.MoveError}"));
                    }
                }

                lines.Add(string.Empty);
            }

            File.WriteAllLines(reportPath, lines, new UTF8Encoding(true));
            AppLogger.Warning($"Failure report: {reportPath}");
            return reportPath;
        }
        catch (Exception exception)
        {
            AppLogger.Warning(exception, "Could not write the failure report");
            return string.Empty;
        }
    }

    private static string Text(string russian, string english) =>
        Localizer.LanguageCode == "en" ? english : russian;
}
