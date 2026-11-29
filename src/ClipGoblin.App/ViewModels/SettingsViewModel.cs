using ClipGoblin.App.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

public enum SettingsSection
{
    General,
    YouTube,
    Tags,
}

/// <summary>One entry in the settings navigation.</summary>
public sealed record SettingsSectionOption(string Name, SettingsSection Section);

/// <summary>
/// The settings page: replay folder and updates, the YouTube account and the tags. The settings themselves
/// belong to the library, which also uses them; this page only adds the navigation between the sections.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsSectionOption[] _sections =
    [
        new(SettingsStrings.SectionGeneral, SettingsSection.General),
        new(SettingsStrings.SectionYouTube, SettingsSection.YouTube),
        new(SettingsStrings.SectionTags, SettingsSection.Tags),
    ];

    public SettingsViewModel(LibraryViewModel library, LanguageSettingsViewModel language)
    {
        Library = library;
        Language = language;
        SelectedSection = _sections[0];
    }

    /// <summary>Raised when the user wants to go back to the library.</summary>
    public event Action? CloseRequested;

    public LibraryViewModel Library { get; }

    public LanguageSettingsViewModel Language { get; }

    /// <summary>YouTube only shows up when the build has a YouTube client.</summary>
    public IReadOnlyList<SettingsSectionOption> Sections => Library.YouTube.IsAvailable
        ? _sections
        : [.. _sections.Where(option => option.Section != SettingsSection.YouTube)];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGeneralShown), nameof(IsYouTubeShown), nameof(IsTagsShown))]
    public partial SettingsSectionOption SelectedSection { get; set; }

    public bool IsGeneralShown => SelectedSection.Section == SettingsSection.General;

    public bool IsYouTubeShown => SelectedSection.Section == SettingsSection.YouTube;

    public bool IsTagsShown => SelectedSection.Section == SettingsSection.Tags;

    /// <summary>Opens the page on a section, e.g. Tags from the tag menu.</summary>
    public void Show(SettingsSection section)
    {
        SelectedSection = Sections.FirstOrDefault(option => option.Section == section) ?? Sections[0];
    }

    [RelayCommand]
    private void Close()
    {
        CloseRequested?.Invoke();
    }
}
