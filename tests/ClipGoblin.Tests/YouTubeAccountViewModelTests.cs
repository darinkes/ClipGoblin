using ClipGoblin.App.ViewModels;
using ClipGoblin.Tests.Fakes;

namespace ClipGoblin.Tests;

public class YouTubeAccountViewModelTests
{
    private readonly FakeYouTubeAccount _account = new();
    private readonly List<Uri> _openedPages = [];

    [Fact]
    public void Without_a_configured_client_YouTube_is_hidden()
    {
        // Arrange and act
        var viewModel = new YouTubeAccountViewModel(account: null, _openedPages.Add);

        // Assert
        Assert.False(viewModel.IsAvailable);
        Assert.False(viewModel.SignInCommand.CanExecute(null));
    }

    [Fact]
    public void Sign_in_that_Google_ends_in_the_background_shows_as_signed_out()
    {
        // Arrange: signed in, then the access is removed on Google's page.
        _account.IsSignedIn = true;
        var viewModel = new YouTubeAccountViewModel(_account, _openedPages.Add);
        List<string?> changed = [];
        viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Act: the next request to Google notices it.
        _account.ExpireSignIn();

        // Assert
        Assert.False(viewModel.IsSignedIn);
        Assert.Equal("Not signed in", viewModel.StatusText);
        Assert.Contains(nameof(YouTubeAccountViewModel.StatusText), changed);
        Assert.False(viewModel.SignOutCommand.CanExecute(null));
        Assert.True(viewModel.SignInCommand.CanExecute(null));
    }

    [Fact]
    public void Sign_in_without_read_access_offers_to_sign_in_again()
    {
        // Arrange: signed in before ClipGoblin asked for read access.
        _account.IsSignedIn = true;
        _account.CanReadChannel = false;

        // Act
        var viewModel = new YouTubeAccountViewModel(_account, _openedPages.Add);

        // Assert
        Assert.True(viewModel.NeedsNewSignIn);
        Assert.True(viewModel.ShowsSignIn);
        Assert.Equal("Sign in again", viewModel.SignInText);
        Assert.True(viewModel.SignInCommand.CanExecute(null));
        Assert.StartsWith("Signed in. Sign in again", viewModel.StatusText);
    }

    [Fact]
    public async Task Sign_in_opens_the_browser_waits_and_then_shows_signed_in()
    {
        // Arrange
        var viewModel = new YouTubeAccountViewModel(_account, _openedPages.Add);

        // Act
        Task signIn = viewModel.SignInCommand.ExecuteAsync(null);
        string whileWaiting = viewModel.StatusText;
        _account.CompleteSignIn();
        await signIn;

        // Assert
        Assert.Equal("Finish signing in in your browser…", whileWaiting);
        Assert.Equal([_account.OpenedUri!], _openedPages);
        Assert.True(viewModel.IsSignedIn);
        Assert.Equal("Signed in to YouTube", viewModel.StatusText);
        Assert.True(viewModel.SignOutCommand.CanExecute(null));
        Assert.False(viewModel.SignInCommand.CanExecute(null));
    }

    [Fact]
    public async Task Ui_is_notified_of_the_final_state_after_sign_in()
    {
        // Arrange: record what a binding would see, i.e. values read when a change is announced.
        var viewModel = new YouTubeAccountViewModel(_account, _openedPages.Add);
        string? shownStatus = null;
        bool? shownSigningIn = null;
        bool shownCanSignOut = false;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(YouTubeAccountViewModel.StatusText))
            {
                shownStatus = viewModel.StatusText;
            }
            else if (e.PropertyName == nameof(YouTubeAccountViewModel.IsSigningIn))
            {
                shownSigningIn = viewModel.IsSigningIn;
            }
        };
        viewModel.SignOutCommand.CanExecuteChanged += (_, _) => shownCanSignOut = viewModel.SignOutCommand.CanExecute(null);

        // The command clears IsRunning in its own continuation, which may run after the awaited
        // execution task; so wait for that change instead, it is what the fix reacts to.
        var stoppedRunning = new TaskCompletionSource();
        viewModel.SignInCommand.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(viewModel.SignInCommand.IsRunning) && !viewModel.SignInCommand.IsRunning)
            {
                stoppedRunning.TrySetResult();
            }
        };

        // Act
        _ = viewModel.SignInCommand.ExecuteAsync(null);
        _account.CompleteSignIn();
        await stoppedRunning.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        // Assert: the last announced state is the final one, not "waiting for the browser".
        Assert.Equal("Signed in to YouTube", shownStatus);
        Assert.False(shownSigningIn);
        Assert.True(shownCanSignOut);
    }

    [Fact]
    public async Task Cancelling_sign_in_returns_quietly_to_not_signed_in()
    {
        // Arrange
        var viewModel = new YouTubeAccountViewModel(_account, _openedPages.Add);
        Task signIn = viewModel.SignInCommand.ExecuteAsync(null);

        // Act
        viewModel.SignInCancelCommand.Execute(null);
        await signIn;

        // Assert
        Assert.False(viewModel.IsSignedIn);
        Assert.False(viewModel.IsSigningIn);
        Assert.Null(viewModel.ErrorText);
        Assert.True(viewModel.SignInCommand.CanExecute(null));
    }

    [Fact]
    public async Task Failed_sign_in_shows_the_reason()
    {
        // Arrange
        var viewModel = new YouTubeAccountViewModel(_account, _openedPages.Add);
        Task signIn = viewModel.SignInCommand.ExecuteAsync(null);

        // Act
        _account.FailSignIn("YouTube sign-in was not completed: access_denied");
        await signIn;

        // Assert
        Assert.False(viewModel.IsSignedIn);
        Assert.Equal("YouTube sign-in was not completed: access_denied", viewModel.ErrorText);
    }

    [Fact]
    public async Task Sign_out_returns_to_not_signed_in()
    {
        // Arrange
        var viewModel = new YouTubeAccountViewModel(_account, _openedPages.Add);
        Task signIn = viewModel.SignInCommand.ExecuteAsync(null);
        _account.CompleteSignIn();
        await signIn;

        // Act
        await viewModel.SignOutCommand.ExecuteAsync(null);

        // Assert
        Assert.False(viewModel.IsSignedIn);
        Assert.Equal("Not signed in", viewModel.StatusText);
    }

    [Fact]
    public void The_terms_and_privacy_links_open_in_the_browser()
    {
        // Arrange
        var viewModel = new YouTubeAccountViewModel(_account, _openedPages.Add);

        // Act
        viewModel.OpenTermsOfServiceCommand.Execute(null);
        viewModel.OpenPrivacyPolicyCommand.Execute(null);

        // Assert
        Assert.Equal(
            [new Uri("https://www.youtube.com/t/terms"), new Uri("https://darinkes.github.io/ClipGoblin/privacy.html")],
            _openedPages);
    }
}
