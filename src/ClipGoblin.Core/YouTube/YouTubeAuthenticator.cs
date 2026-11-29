namespace ClipGoblin.Core.YouTube;

/// <summary>Signs in to YouTube once and hands out fresh access tokens afterwards.</summary>
public sealed class YouTubeAuthenticator(GoogleOAuthClient oauth, ITokenStore tokenStore, TimeProvider timeProvider)
{
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private OAuthTokens? _tokens = tokenStore.Load();

    public bool IsSignedIn => _tokens is not null;

    /// <summary>The sign-in includes read access to the channel; older sign-ins and users who unticked it don't.</summary>
    public bool CanReadChannel => _tokens?.HasScope(GoogleOAuthClient.ReadOnlyScope) == true;

    /// <summary>
    /// Opens Google's sign-in page in the browser via <paramref name="openBrowser"/> and waits until the
    /// user has allowed the upload. Cancel <paramref name="cancellationToken"/> if the user gives up.
    /// </summary>
    public async Task SignInAsync(Action<Uri> openBrowser, CancellationToken cancellationToken)
    {
        var pkce = Pkce.Create();
        string state = Pkce.CreateState();
        using var listener = new LoopbackRedirectListener();

        openBrowser(oauth.BuildAuthorizationUri(listener.RedirectUri, pkce, state));
        string code = await listener.WaitForCodeAsync(state, cancellationToken).ConfigureAwait(false);

        OAuthTokens tokens = await oauth.ExchangeCodeAsync(code, pkce, listener.RedirectUri, cancellationToken).ConfigureAwait(false);
        tokenStore.Save(tokens);
        _tokens = tokens;
    }

    /// <summary>
    /// Raised when the sign-in ends: the user signed out, or Google no longer accepts it. YouTube's API rules
    /// then require deleting the data ClipGoblin got from YouTube. Can be raised on a background thread.
    /// </summary>
    public event EventHandler? SignedOut;

    public async Task SignOutAsync(CancellationToken cancellationToken)
    {
        OAuthTokens? tokens = _tokens;
        _tokens = null;
        try
        {
            tokenStore.Delete();
        }
        finally
        {
            SignedOut?.Invoke(this, EventArgs.Empty);
        }

        if (tokens is not null)
        {
            await oauth.RevokeAsync(tokens.RefreshToken, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Returns a valid access token, refreshing it when it is about to expire.</summary>
    /// <exception cref="YouTubeException">Not signed in, or Google no longer accepts the sign-in.</exception>
    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            OAuthTokens tokens = _tokens ?? throw new YouTubeException("Sign in to YouTube first.", "notSignedIn");
            if (!tokens.IsAccessTokenValid(timeProvider.GetUtcNow()))
            {
                tokens = await RefreshAsync(tokens, cancellationToken).ConfigureAwait(false);
            }

            return tokens.AccessToken;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    /// <summary>Forces a refresh, e.g. after YouTube rejected a token that looked valid.</summary>
    public async Task InvalidateAccessTokenAsync(CancellationToken cancellationToken)
    {
        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_tokens is not null)
            {
                await RefreshAsync(_tokens, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private async Task<OAuthTokens> RefreshAsync(OAuthTokens tokens, CancellationToken cancellationToken)
    {
        try
        {
            OAuthTokens refreshed = await oauth.RefreshAsync(tokens, cancellationToken).ConfigureAwait(false);
            tokenStore.Save(refreshed);
            _tokens = refreshed;
            return refreshed;
        }
        catch (YouTubeException exception) when (exception.Reason == "invalid_grant")
        {
            // The user revoked access or the refresh token expired; only a new sign-in helps.
            _tokens = null;
            try
            {
                tokenStore.Delete();
            }
            finally
            {
                SignedOut?.Invoke(this, EventArgs.Empty);
            }

            throw new YouTubeException("The YouTube sign-in has expired. Please sign in again.", "notSignedIn", exception);
        }
    }
}
