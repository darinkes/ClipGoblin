using System.Globalization;
using ClipGoblin.App.Services;
using ClipGoblin.App.ViewModels;
using ClipGoblin.Core;

namespace ClipGoblin.Tests;

public sealed class UiLanguageTests
{
    private static readonly CultureInfo s_germanWindows = CultureInfo.GetCultureInfo("de-AT");
    private static readonly CultureInfo s_frenchWindows = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly CultureInfo s_english = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo s_german = CultureInfo.GetCultureInfo("de");

    [Fact]
    public void Resolve_without_a_choice_follows_Windows()
    {
        Assert.Equal(s_german, UiLanguage.Resolve(null, s_germanWindows));
    }

    [Fact]
    public void Resolve_falls_back_to_English_for_languages_ClipGoblin_does_not_have()
    {
        Assert.Equal(s_english, UiLanguage.Resolve(null, s_frenchWindows));
    }

    [Fact]
    public void Resolve_prefers_the_choice_in_the_settings()
    {
        Assert.Equal(s_english, UiLanguage.Resolve("en", s_germanWindows));
    }

    [Fact]
    public void Resolve_ignores_a_language_this_version_does_not_know()
    {
        // A newer version may have saved a language this one lacks.
        Assert.Equal(s_german, UiLanguage.Resolve("fr", s_germanWindows));
    }

    [Fact]
    public void Language_list_names_each_language_in_itself()
    {
        // Arrange and act
        LanguageSettingsViewModel language = Create(new AppSettings(), s_germanWindows, s_german);

        // Assert
        Assert.Equal(["Same as Windows (Deutsch)", "English", "Deutsch"], language.Options.Select(option => option.Name));
        Assert.Null(language.SelectedOption.Code);
        Assert.False(language.IsRestartNeeded);
    }

    [Fact]
    public void Choosing_another_language_saves_it_and_offers_a_restart()
    {
        // Arrange
        var settings = new AppSettings();
        int saved = 0;
        int restarted = 0;
        var language = new LanguageSettingsViewModel(settings, () => saved++, () => restarted++, s_germanWindows, s_german);

        // Act
        language.SelectedOption = language.Options.Single(option => option.Code == "en");
        bool restartOffered = language.IsRestartNeeded;
        language.RestartCommand.Execute(null);

        // Assert
        Assert.Equal("en", settings.Language);
        Assert.Equal(1, saved);
        Assert.True(restartOffered);
        Assert.Equal(1, restarted);
    }

    [Fact]
    public void Choosing_the_language_already_shown_needs_no_restart()
    {
        // Arrange: German Windows, German shown because it follows Windows.
        LanguageSettingsViewModel language = Create(new AppSettings(), s_germanWindows, s_german);

        // Act
        language.SelectedOption = language.Options.Single(option => option.Code == "de");

        // Assert
        Assert.False(language.IsRestartNeeded);
    }

    private static LanguageSettingsViewModel Create(AppSettings settings, CultureInfo windows, CultureInfo running)
    {
        return new LanguageSettingsViewModel(settings, () => { }, () => { }, windows, running);
    }
}
