using System.Text;
using BLVideoForge.Infrastructure;

namespace BLVideoForge.Core;

internal sealed class PortableSettings
{
    public string Language { get; set; } = "ru";
    public bool AllowTranscode { get; set; } = true;
    public int FolderFramePercent { get; set; } = 20;

    public static PortableSettings Load()
    {
        try
        {
            if (!File.Exists(PortablePaths.SettingsPath))
            {
                return new PortableSettings();
            }

            var settings = new PortableSettings();
            foreach (var rawLine in File.ReadAllLines(PortablePaths.SettingsPath))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                var separator = line.IndexOf('=');
                if (separator <= 0)
                {
                    continue;
                }

                var key = line.Substring(0, separator).Trim();
                var value = line.Substring(separator + 1).Trim();

                if (key.Equals("Language", StringComparison.OrdinalIgnoreCase))
                {
                    settings.Language = value;
                }
                else if (key.Equals("AllowTranscode", StringComparison.OrdinalIgnoreCase) &&
                         bool.TryParse(value, out var allowTranscode))
                {
                    settings.AllowTranscode = allowTranscode;
                }
                else if (key.Equals("FolderFramePercent", StringComparison.OrdinalIgnoreCase) &&
                         int.TryParse(value, out var folderFramePercent))
                {
                    settings.FolderFramePercent = folderFramePercent;
                }
            }

            settings.Normalize();
            return settings;
        }
        catch (Exception exception)
        {
            AppLogger.Warning(exception, "Could not read portable settings; defaults will be used");
            return new PortableSettings();
        }
    }

    public void Save()
    {
        Normalize();
        var temporaryPath = PortablePaths.SettingsPath + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            File.WriteAllLines(
                temporaryPath,
                new[]
                {
                    "# BL Video Forge portable settings",
                    "Language=" + Language,
                    "AllowTranscode=" + AllowTranscode.ToString().ToLowerInvariant(),
                    "FolderFramePercent=" + FolderFramePercent.ToString(System.Globalization.CultureInfo.InvariantCulture)
                },
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            File.Copy(temporaryPath, PortablePaths.SettingsPath, overwrite: true);
            TryDelete(temporaryPath);
        }
        catch (Exception exception)
        {
            AppLogger.Warning(exception, "Could not save portable settings");
            TryDelete(temporaryPath);
        }
    }

    private void Normalize()
    {
        Language = string.Equals(Language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "ru";
        if (FolderFramePercent < 1)
        {
            FolderFramePercent = 1;
        }
        else if (FolderFramePercent > 99)
        {
            FolderFramePercent = 99;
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
            // Best-effort cleanup only.
        }
    }
}
