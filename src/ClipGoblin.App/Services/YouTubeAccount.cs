using ClipGoblin.Core.YouTube;

namespace ClipGoblin.App.Services;

/// <summary>The YouTube sign-in as the UI sees it; lets view models be tested without Google.</summary>
public interface IYouTubeAccount
{
    bool IsSignedIn { get; }

    /// <summary>The sign-in includes read access to the channel, needed to see which videos are still there.</summary>
    bool CanReadChannel { get; }

    /// <summary>Opens Google's sign-in page via <paramref name="openBrowser"/> and waits for the user to finish.</summary>
    Task SignInAsync(Action<Uri> openBrowser, CancellationToken cancellationToken);

    Task SignOutAsync(CancellationToken cancellationToken);
}

/// <summary>Adapts <see cref="YouTubeAuthenticator"/> to <see cref="IYouTubeAccount"/>.</summary>
public sealed class YouTubeAccount(YouTubeAuthenticator authenticator) : IYouTubeAccount
{
    public bool IsSignedIn => authenticator.IsSignedIn;

    public bool CanReadChannel => authenticator.CanReadChannel;

    public Task SignInAsync(Action<Uri> openBrowser, CancellationToken cancellationToken)
    {
        return authenticator.SignInAsync(openBrowser, cancellationToken);
    }

    public Task SignOutAsync(CancellationToken cancellationToken)
    {
        return authenticator.SignOutAsync(cancellationToken);
    }
}
