using System.Globalization;
using System.Reflection;
using System.Resources;

namespace BLVideoForge.Localization;

internal static class Localizer
{
    private static readonly ResourceManager RussianResources = new(
        "BLVideoForge.Localization.StringsRu",
        Assembly.GetExecutingAssembly());

    private static readonly ResourceManager EnglishResources = new(
        "BLVideoForge.Localization.StringsEn",
        Assembly.GetExecutingAssembly());

    private static CultureInfo _culture = CultureInfo.GetCultureInfo("ru-RU");

    public static event EventHandler? LanguageChanged;

    public static string LanguageCode => _culture.TwoLetterISOLanguageName == "en" ? "en" : "ru";
    public static CultureInfo Culture => _culture;

    public static void SetLanguage(string? languageCode)
    {
        var next = string.Equals(languageCode, "en", StringComparison.OrdinalIgnoreCase)
            ? CultureInfo.GetCultureInfo("en-US")
            : CultureInfo.GetCultureInfo("ru-RU");

        if (Equals(_culture, next))
        {
            return;
        }

        _culture = next;
        CultureInfo.CurrentUICulture = next;
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    public static string Get(string key)
    {
        var selectedResources = LanguageCode == "en" ? EnglishResources : RussianResources;
        return selectedResources.GetString(key, CultureInfo.InvariantCulture)
            ?? RussianResources.GetString(key, CultureInfo.InvariantCulture)
            ?? $"[{key}]";
    }

    public static string Format(string key, params object?[] arguments) =>
        string.Format(_culture, Get(key), arguments);
}
