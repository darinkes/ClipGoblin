using ClipGoblin.App.Services;
using ClipGoblin.Core.YouTube;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

/// <summary>
/// The YouTube account area: whether uploading is set up at all, and signing in and out.
/// Signing in happens in the browser; meanwhile the app shows that it is waiting and can be cancelled.
/// </summary>
public sealed partial class YouTubeAccountViewModel : ObservableObject
{
    private readonly IYouTubeAccount? _account;
    private readonly Action<Uri> _openBrowser;

    /// <param name="account">Null when no YouTube client is configured; then all YouTube features stay hidden.</param>
    /// <param name="openBrowser">Opens a web page in the user's browser.</param>
    public YouTubeAccountViewModel(IYouTubeAccount? account, Action<Uri> openBrowser)
    {
        _account = account;
        _openBrowser = openBrowser;

        // IsRunning only turns false after SignInAsync's task has completed, i.e. after its finally block.
        // Refreshing on that change is the only point where the final state ("Signed in") is visible.
        SignInCommand.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SignInCommand.IsRunning))
            {
                RaiseStateChanged();
            }
        };
    }

    public bool IsAvailable => _account is not null;

    public bool IsSignedIn => _account?.IsSignedIn == true;

    public bool IsSigningIn => SignInCommand.IsRunning;

    [ObservableProperty]
    public partial string? ErrorText { get; set; }

    public string StatusText
    {
        get
        {
            if (IsSigningIn)
            {
                return "Finish signing in in your browser…";
            }

            return IsSignedIn ? "Signed in to YouTube" : "Not signed in";
        }
    }

    [RelayCommand(CanExecute = nameof(CanSignIn), IncludeCancelCommand = true)]
    private async Task SignInAsync(CancellationToken cancellationToken)
    {
        ErrorText = null;
        RaiseStateChanged();
        try
        {
            await _account!.SignInAsync(_openBrowser, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // The user cancelled; nothing to report.
        }
        catch (Exception e) when (e is YouTubeException or HttpRequestException)
        {
            ErrorText = e.Message;
        }
        finally
        {
            RaiseStateChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanSignOut))]
    private async Task SignOutAsync()
    {
        ErrorText = null;
        try
        {
            await _account!.SignOutAsync(CancellationToken.None);
        }
        catch (Exception e) when (e is YouTubeException or HttpRequestException or IOException)
        {
            ErrorText = e.Message;
        }
        finally
        {
            RaiseStateChanged();
        }
    }

    private bool CanSignIn()
    {
        return IsAvailable && !IsSignedIn;
    }

    private bool CanSignOut()
    {
        return IsAvailable && IsSignedIn && !IsSigningIn;
    }

    /// <summary>Sign-in state lives in the account, so every dependent property is refreshed together.</summary>
    private void RaiseStateChanged()
    {
        OnPropertyChanged(nameof(IsSignedIn));
        OnPropertyChanged(nameof(IsSigningIn));
        OnPropertyChanged(nameof(StatusText));
        SignInCommand.NotifyCanExecuteChanged();
        SignOutCommand.NotifyCanExecuteChanged();
    }
}
