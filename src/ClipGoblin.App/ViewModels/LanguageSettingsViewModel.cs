using System.Globalization;
using ClipGoblin.App.Resources;
using ClipGoblin.App.Services;
using ClipGoblin.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

/// <summary>One entry in the language list; a null code follows Windows.</summary>
public sealed record LanguageOption(string? Code, string Name);

/// <summary>
/// The language choice in Settings > General. Windows apps rarely switch language while they run, and every
/// text would have to be rebound to do it; so the choice is saved at once and applies after a restart.
/// </summary>
public sealed partial class LanguageSettingsViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly Action _restart;
    private readonly CultureInfo _windowsLanguage;
    private readonly CultureInfo _runningLanguage;

    /// <param name="restart">Closes ClipGoblin and starts it again.</param>
    /// <param name="windowsLanguage">The Windows display language, for the "Same as Windows" entry.</param>
    /// <param name="runningLanguage">The language the texts are shown in right now.</param>
    public LanguageSettingsViewModel(
        AppSettings settings, Action saveSettings, Action restart, CultureInfo windowsLanguage, CultureInfo runningLanguage)
    {
        _settings = settings;
        _saveSettings = saveSettings;
        _restart = restart;
        _windowsLanguage = windowsLanguage;
        _runningLanguage = runningLanguage;

        // Languages are listed under their own names, so anyone finds theirs whatever is shown right now.
        CultureInfo windowsChoice = UiLanguage.Resolve(null, windowsLanguage);
        Options =
        [
            new LanguageOption(null, string.Format(CultureInfo.CurrentCulture, SettingsStrings.LanguageSameAsWindows, OwnName(windowsChoice))),
            .. UiLanguage.Supported.Select(language => new LanguageOption(language.Name, OwnName(language))),
        ];
        SelectedOption = Options.FirstOrDefault(option => option.Code == settings.Language) ?? Options[0];
    }

    public IReadOnlyList<LanguageOption> Options { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRestartNeeded))]
    public partial LanguageOption SelectedOption { get; set; }

    /// <summary>The chosen language differs from the one the texts are shown in.</summary>
    public bool IsRestartNeeded => !UiLanguage.Resolve(SelectedOption.Code, _windowsLanguage).Equals(_runningLanguage);

    partial void OnSelectedOptionChanged(LanguageOption value)
    {
        if (_settings.Language != value.Code)
        {
            _settings.Language = value.Code;
            _saveSettings();
        }
    }

    [RelayCommand]
    private void Restart()
    {
        _restart();
    }

    /// <summary>"Deutsch", "English": the native name, capitalised (.NET writes some in lower case).</summary>
    private static string OwnName(CultureInfo language)
    {
        string name = language.NativeName;
        return name.Length == 0 ? name : char.ToUpper(name[0], language) + name[1..];
    }
}
