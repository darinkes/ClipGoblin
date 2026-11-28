using ClipGoblin.Core;
using ClipGoblin.Core.Updates;
using Velopack;
using Velopack.Sources;

namespace ClipGoblin.Tests;

public class UpdateServiceTests
{
    [Fact]
    public async Task Copy_that_was_not_installed_with_setup_never_asks_github()
    {
        // Test runs are not a Velopack installation, like a portable or development copy.
        var source = new RecordingSource();
        var service = new VelopackUpdateService(source, isCheckEnabled: () => true);

        AvailableUpdate? update = await service.CheckAsync(CancellationToken.None);

        Assert.False(service.CanUpdate);
        Assert.Null(update);
        Assert.Equal(0, source.Requests);
    }

    [Fact]
    public void Update_checks_are_on_by_default_and_can_be_turned_off()
    {
        Assert.True(new AppSettings().CheckForUpdates);

        string path = Path.Combine(Path.GetTempPath(), $"clipgoblin-settings-{Guid.NewGuid():N}.json");
        try
        {
            SettingsStore.Save(path, new AppSettings { CheckForUpdates = false });
            Assert.False(SettingsStore.Load(path).CheckForUpdates);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Version_of_a_development_build_is_known()
    {
        var service = new VelopackUpdateService(new RecordingSource(), isCheckEnabled: () => true);

        Assert.Matches(@"^\d+\.\d+\.\d+", service.CurrentVersion);
    }

    /// <summary>Counts requests instead of talking to GitHub.</summary>
    private sealed class RecordingSource : IUpdateSource
    {
        public int Requests { get; private set; }

        public Task<VelopackAssetFeed> GetReleaseFeed(Velopack.Logging.IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalRelease = null)
        {
            Requests++;
            return Task.FromResult(new VelopackAssetFeed());
        }

        public Task DownloadReleaseEntry(Velopack.Logging.IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken = default)
        {
            Requests++;
            return Task.CompletedTask;
        }
    }
}
