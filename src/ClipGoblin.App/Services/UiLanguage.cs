using System.Globalization;

namespace ClipGoblin.App.Services;

/// <summary>
/// Picks the language of the user interface. Texts come from the Resources\*Strings.resx files and follow
/// <see cref="CultureInfo.CurrentUICulture"/>; dates, numbers and sizes keep following the user's Windows
/// region settings (<see cref="CultureInfo.CurrentCulture"/>), as in other Windows apps.
/// </summary>
public static class UiLanguage
{
    /// <summary>English comes first: it is the fallback for every language ClipGoblin doesn't have.</summary>
    public static IReadOnlyList<CultureInfo> Supported { get; } = [CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("de")];

    /// <summary>The Windows display language, remembered before <see cref="Apply"/> replaces it.</summary>
    public static CultureInfo WindowsLanguage { get; } = CultureInfo.CurrentUICulture;

    /// <summary>The language the user interface runs in since <see cref="Apply"/>.</summary>
    public static CultureInfo Current { get; private set; } = Supported[0];

    /// <param name="setting">The saved choice ("en", "de"), or null to follow <paramref name="windowsLanguage"/>.</param>
    public static CultureInfo Resolve(string? setting, CultureInfo windowsLanguage)
    {
        return Find(setting) ?? Find(windowsLanguage.TwoLetterISOLanguageName) ?? Supported[0];
    }

    /// <summary>Switches the texts to <paramref name="language"/>; call it before the first window is created.</summary>
    public static void Apply(CultureInfo language)
    {
        Current = language;
        CultureInfo.DefaultThreadCurrentUICulture = language;
        CultureInfo.CurrentUICulture = language;
    }

    private static CultureInfo? Find(string? code)
    {
        return Supported.FirstOrDefault(language => string.Equals(language.Name, code, StringComparison.OrdinalIgnoreCase));
    }
}
