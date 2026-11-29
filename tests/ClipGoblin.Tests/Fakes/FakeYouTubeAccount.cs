using ClipGoblin.App.Services;
using ClipGoblin.Core.YouTube;

namespace ClipGoblin.Tests.Fakes;

/// <summary>A YouTube account whose sign-in only finishes when the test says so.</summary>
internal sealed class FakeYouTubeAccount : IYouTubeAccount
{
    private TaskCompletionSource? _signIn;

    public bool IsSignedIn { get; set; }

    public bool CanReadChannel { get; set; } = true;

    public Uri? OpenedUri { get; private set; }

    public async Task SignInAsync(Action<Uri> openBrowser, CancellationToken cancellationToken)
    {
        OpenedUri = new Uri("https://accounts.google.com/o/oauth2/v2/auth?fake");
        openBrowser(OpenedUri);
        _signIn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using (cancellationToken.Register(() => _signIn.TrySetCanceled(cancellationToken)))
        {
            await _signIn.Task;
        }

        IsSignedIn = true;
    }

    public event EventHandler? SignedOut;

    public Task SignOutAsync(CancellationToken cancellationToken)
    {
        IsSignedIn = false;
        SignedOut?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    /// <summary>Google no longer accepts the sign-in, noticed on some request in the background.</summary>
    public void ExpireSignIn()
    {
        IsSignedIn = false;
        SignedOut?.Invoke(this, EventArgs.Empty);
    }

    public void CompleteSignIn()
    {
        _signIn?.TrySetResult();
    }

    public void FailSignIn(string message)
    {
        _signIn?.TrySetException(new YouTubeException(message, "access_denied"));
    }
}
