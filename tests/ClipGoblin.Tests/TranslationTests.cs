using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;

namespace ClipGoblin.Tests;

/// <summary>
/// Keeps the translations complete and in one voice: every English text has a German one with the same
/// placeholders, German speaks to the player as "du", and nothing is left in English by accident.
/// </summary>
public sealed partial class TranslationTests
{
    private static readonly CultureInfo s_german = CultureInfo.GetCultureInfo("de");

    /// <summary>Texts that are the same in both languages on purpose: names and terms German gamers use as they are.</summary>
    private static readonly HashSet<string> s_sameInGerman = new(StringComparer.Ordinal)
    {
        "OK",
        "YouTube",
        "Tags",
        "TAGS",
        "Name",
        "Name A–Z",
        "Name Z–A",
        "UPDATES",
        "Gold",
        "Replay",
        "Highlight",
        "Clip",
        "Start",
        "Preset",
        "Uploads",
    };

    public static TheoryData<string> ResourceClasses()
    {
        return new TheoryData<string>(FindResourceClasses().Select(type => type.FullName!));
    }

    [Theory]
    [MemberData(nameof(ResourceClasses))]
    public void Every_text_has_a_German_translation(string resourceClass)
    {
        // Arrange
        (Dictionary<string, string> english, Dictionary<string, string> german) = Load(resourceClass);

        // Act
        string[] missing = [.. english.Keys.Where(key => string.IsNullOrWhiteSpace(german.GetValueOrDefault(key)))];
        string[] orphaned = [.. german.Keys.Where(key => !english.ContainsKey(key))];

        // Assert
        Assert.Empty(missing);
        Assert.Empty(orphaned);
    }

    [Theory]
    [MemberData(nameof(ResourceClasses))]
    public void Translations_keep_the_placeholders(string resourceClass)
    {
        // Arrange
        (Dictionary<string, string> english, Dictionary<string, string> german) = Load(resourceClass);

        // Act
        string[] different =
        [
            .. english.Keys.Where(key => german.ContainsKey(key) && Placeholders(english[key]) != Placeholders(german[key])),
        ];

        // Assert
        Assert.Empty(different);
    }

    [Theory]
    [MemberData(nameof(ResourceClasses))]
    public void German_says_du_not_Sie(string resourceClass)
    {
        // Arrange
        (_, Dictionary<string, string> german) = Load(resourceClass);

        // Act: "Sie" and "Ihr…" in capitals are the formal address (a lower-case "sie" means "they").
        string[] formal = [.. german.Where(entry => FormalAddress().IsMatch(entry.Value)).Select(entry => $"{entry.Key}: {entry.Value}")];

        // Assert
        Assert.Empty(formal);
    }

    [Theory]
    [MemberData(nameof(ResourceClasses))]
    public void German_texts_are_not_left_in_English(string resourceClass)
    {
        // Arrange
        (Dictionary<string, string> english, Dictionary<string, string> german) = Load(resourceClass);

        // Act
        string[] untranslated =
        [
            .. english.Keys.Where(key => german.GetValueOrDefault(key) == english[key] && !s_sameInGerman.Contains(english[key])),
        ];

        // Assert
        Assert.Empty(untranslated);
    }

    private static IEnumerable<Type> FindResourceClasses()
    {
        // Found through ordinary types: dotnet format can't see the generated text classes from this project.
        Assembly[] assemblies = [typeof(App.Services.UiLanguage).Assembly, typeof(Core.AppSettings).Assembly];
        return assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.Namespace?.EndsWith(".Resources", StringComparison.Ordinal) == true
                && type.GetProperty("ResourceManager", BindingFlags.Public | BindingFlags.Static) is not null)
            .OrderBy(type => type.FullName, StringComparer.Ordinal);
    }

    private static (Dictionary<string, string> English, Dictionary<string, string> German) Load(string resourceClass)
    {
        Type type = FindResourceClasses().Single(candidate => candidate.FullName == resourceClass);
        var manager = (ResourceManager)type.GetProperty("ResourceManager")!.GetValue(null)!;
        return (Read(manager, CultureInfo.InvariantCulture), Read(manager, s_german));
    }

    /// <summary>Only the texts of that one language, without falling back to English.</summary>
    private static Dictionary<string, string> Read(ResourceManager manager, CultureInfo culture)
    {
        ResourceSet? set = manager.GetResourceSet(culture, createIfNotExists: true, tryParents: false);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        if (set is null)
        {
            return texts;
        }

        foreach (DictionaryEntry entry in set)
        {
            texts[(string)entry.Key] = (string)entry.Value!;
        }

        return texts;
    }

    private static string Placeholders(string text)
    {
        return string.Join(",", PlaceholderPattern().Matches(text).Select(match => match.Groups[1].Value).Order(StringComparer.Ordinal));
    }

    [GeneratedRegex(@"\{(\d+)[^}]*\}")]
    private static partial Regex PlaceholderPattern();

    [GeneratedRegex(@"\b(Sie|Ihnen|Ihr|Ihre|Ihren|Ihrem|Ihrer|Ihres)\b")]
    private static partial Regex FormalAddress();
}
