using System.Globalization;

namespace ClipGoblin.Core.Resources;

/// <summary>Fills in texts from the *Strings classes, like the app's Texts; see design/i18n.md.</summary>
internal static class Texts
{
    /// <summary>Puts <paramref name="values"/> into the placeholders, formatted for the user's region.</summary>
    public static string Format(string text, params object?[] values)
    {
        return string.Format(CultureInfo.CurrentCulture, text, values);
    }
}
