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
    /// <summary>YouTube's API rules require apps to link its terms where users sign in.</summary>
    public static readonly Uri TermsOfServiceUri = new("https://www.youtube.com/t/terms");

    /// <summary>ClipGoblin's privacy policy, the same page as on Google's consent screen.</summary>
    public static readonly Uri PrivacyPolicyUri = new("https://darinkes.github.io/ClipGoblin/privacy.html");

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

    /// <summary>Raised after a successful sign-in, e.g. to check the channel right away.</summary>
    public event Action? SignedIn;

    public bool IsAvailable => _account is not null;

    public bool IsSignedIn => _account?.IsSignedIn == true;

    public bool IsSigningIn => SignInCommand.IsRunning;

    public bool CanReadChannel => _account?.CanReadChannel == true;

    /// <summary>Signed in without read access: an older sign-in, or the user unticked that permission.</summary>
    public bool NeedsNewSignIn => IsSignedIn && !CanReadChannel;

    /// <summary>The sign-in button: shown signed out, and as "Sign in again" when read access is missing.</summary>
    public bool ShowsSignIn => !IsSignedIn || NeedsNewSignIn;

    public string SignInText => NeedsNewSignIn ? "Sign in again" : "Sign in";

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

            if (NeedsNewSignIn)
            {
                return "Signed in. Sign in again and allow viewing your channel, so ClipGoblin sees which videos are still there.";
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
            SignedIn?.Invoke();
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

    [RelayCommand]
    private void OpenTermsOfService()
    {
        _openBrowser(TermsOfServiceUri);
    }

    [RelayCommand]
    private void OpenPrivacyPolicy()
    {
        _openBrowser(PrivacyPolicyUri);
    }

    private bool CanSignIn()
    {
        return IsAvailable && ShowsSignIn;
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
        OnPropertyChanged(nameof(CanReadChannel));
        OnPropertyChanged(nameof(NeedsNewSignIn));
        OnPropertyChanged(nameof(ShowsSignIn));
        OnPropertyChanged(nameof(SignInText));
        OnPropertyChanged(nameof(StatusText));
        SignInCommand.NotifyCanExecuteChanged();
        SignOutCommand.NotifyCanExecuteChanged();
    }
}
