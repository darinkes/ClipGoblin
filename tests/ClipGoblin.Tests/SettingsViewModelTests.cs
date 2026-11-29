using System.Globalization;
using ClipGoblin.App.Services;
using ClipGoblin.App.ViewModels;
using ClipGoblin.Core;
using ClipGoblin.Tests.Fakes;

namespace ClipGoblin.Tests;

public sealed class SettingsViewModelTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("clipgoblin-settings").FullName;
    private readonly AppServices _services;

    public SettingsViewModelTests()
    {
        _services = new AppServices(new AppPaths(Path.Combine(_root, "data")));
    }

    public void Dispose()
    {
        _services.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Without_YouTube_the_settings_have_no_YouTube_section()
    {
        // Arrange and act
        SettingsViewModel settings = CreateSettings(account: null);

        // Assert
        Assert.Equal(["General", "Tags"], settings.Sections.Select(section => section.Name));
        Assert.True(settings.IsGeneralShown);
    }

    [Fact]
    public void Sections_switch_and_closing_asks_the_window()
    {
        // Arrange
        SettingsViewModel settings = CreateSettings(new FakeYouTubeAccount());
        int closed = 0;
        settings.CloseRequested += () => closed++;

        // Act
        settings.Show(SettingsSection.Tags);
        bool tagsShown = settings.IsTagsShown;
        settings.CloseCommand.Execute(null);

        // Assert
        Assert.Equal(["General", "YouTube", "Tags"], settings.Sections.Select(section => section.Name));
        Assert.True(tagsShown);
        Assert.False(settings.IsGeneralShown);
        Assert.Equal(1, closed);
    }

    private SettingsViewModel CreateSettings(IYouTubeAccount? account)
    {
        var library = new LibraryViewModel(
            _services,
            new MediaLoader(_services, new InlineUiDispatcher()),
            new NotUsedDialogs(),
            new InlineUiDispatcher(),
            new YouTubeAccountViewModel(account, _ => { }),
            uploads: null);
        var english = CultureInfo.GetCultureInfo("en");
        var language = new LanguageSettingsViewModel(_services.Settings, () => { }, () => { }, english, english);
        return new SettingsViewModel(library, language);
    }

    private sealed class NotUsedDialogs : IDialogService
    {
        public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDestructive) => throw new NotSupportedException();

        public Task<string?> PromptAsync(string title, string message, string initialText) => throw new NotSupportedException();

        public Task<string?> PickFolderAsync(string title, string? startPath) => throw new NotSupportedException();

        public Task ShowErrorAsync(string title, string message) => throw new NotSupportedException();

        public Task ShowExportClipAsync(ExportClipViewModel exportClip) => throw new NotSupportedException();

        public Task<bool> ShowUploadAsync(UploadDialogViewModel upload) => throw new NotSupportedException();

        public void OpenInBrowser(Uri uri) => throw new NotSupportedException();

        public Task CopyToClipboardAsync(string text) => throw new NotSupportedException();
    }
}
