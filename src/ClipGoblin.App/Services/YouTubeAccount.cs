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

    /// <summary>
    /// The sign-in ended: the user signed out, or Google no longer accepts it (e.g. access removed on Google's
    /// page). May be raised on a background thread.
    /// </summary>
    event EventHandler? SignedOut;
}

/// <summary>Adapts <see cref="YouTubeAuthenticator"/> to <see cref="IYouTubeAccount"/>.</summary>
public sealed class YouTubeAccount(YouTubeAuthenticator authenticator) : IYouTubeAccount
{
    public event EventHandler? SignedOut
    {
        add => authenticator.SignedOut += value;
        remove => authenticator.SignedOut -= value;
    }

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
