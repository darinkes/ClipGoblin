using System.Net.Http.Json;
using System.Text.Json;
using ClipGoblin.Core.Resources;

namespace ClipGoblin.Core.YouTube;

/// <summary>Talks to Google's OAuth 2.0 endpoints for installed apps.</summary>
public sealed class GoogleOAuthClient(HttpClient httpClient, YouTubeClientConfig client, TimeProvider timeProvider)
{
    public const string UploadScope = "https://www.googleapis.com/auth/youtube.upload";

    /// <summary>Read access to the channel, to see which videos are still there. Optional for the user.</summary>
    public const string ReadOnlyScope = "https://www.googleapis.com/auth/youtube.readonly";

    private static readonly Uri s_authorizationEndpoint = new("https://accounts.google.com/o/oauth2/v2/auth");
    private static readonly Uri s_tokenEndpoint = new("https://oauth2.googleapis.com/token");
    private static readonly Uri s_revokeEndpoint = new("https://oauth2.googleapis.com/revoke");

    /// <summary>The page the user signs in on. "consent" makes Google always return a refresh token.</summary>
    public Uri BuildAuthorizationUri(Uri redirectUri, Pkce pkce, string state)
    {
        var query = new Dictionary<string, string>
        {
            ["client_id"] = client.ClientId,
            ["redirect_uri"] = redirectUri.ToString(),
            ["response_type"] = "code",
            ["scope"] = $"{UploadScope} {ReadOnlyScope}",
            ["code_challenge"] = pkce.Challenge,
            ["code_challenge_method"] = Pkce.Method,
            ["state"] = state,
            ["access_type"] = "offline",
            ["prompt"] = "consent",
        };
        string queryString = string.Join("&", query.Select(pair => $"{pair.Key}={Uri.EscapeDataString(pair.Value)}"));
        return new Uri($"{s_authorizationEndpoint}?{queryString}");
    }

    public Task<OAuthTokens> ExchangeCodeAsync(string code, Pkce pkce, Uri redirectUri, CancellationToken cancellationToken)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = client.ClientId,
            ["client_secret"] = client.ClientSecret,
            ["code"] = code,
            ["code_verifier"] = pkce.Verifier,
            ["grant_type"] = "authorization_code",
            ["redirect_uri"] = redirectUri.ToString(),
        };
        return RequestTokensAsync(form, previous: null, cancellationToken);
    }

    /// <param name="previous">The current sign-in; its refresh token and permissions carry over.</param>
    public Task<OAuthTokens> RefreshAsync(OAuthTokens previous, CancellationToken cancellationToken)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = client.ClientId,
            ["client_secret"] = client.ClientSecret,
            ["refresh_token"] = previous.RefreshToken,
            ["grant_type"] = "refresh_token",
        };
        return RequestTokensAsync(form, previous, cancellationToken);
    }

    /// <summary>Invalidates the refresh token at Google. Failures are ignored: signing out locally must always work.</summary>
    public async Task RevokeAsync(string refreshToken, CancellationToken cancellationToken)
    {
        try
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = refreshToken });
            using HttpResponseMessage response = await httpClient.PostAsync(s_revokeEndpoint, content, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            // Offline: the token stays valid at Google until the user removes the app's access there.
        }
    }

    private async Task<OAuthTokens> RequestTokensAsync(
        Dictionary<string, string> form,
        OAuthTokens? previous,
        CancellationToken cancellationToken)
    {
        using var content = new FormUrlEncodedContent(form);
        using HttpResponseMessage response = await httpClient.PostAsync(s_tokenEndpoint, content, cancellationToken).ConfigureAwait(false);

        TokenResponse? body;
        try
        {
            body = await response.Content.ReadFromJsonAsync(YouTubeJsonContext.Default.TokenResponse, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException exception)
        {
            throw new YouTubeException(Texts.Format(CoreStrings.SignInHttpError, (int)response.StatusCode), innerException: exception);
        }

        if (!response.IsSuccessStatusCode || body?.AccessToken is null)
        {
            // "invalid_grant" means the refresh token was revoked or expired: the user must sign in again.
            string message = body?.ErrorDescription ?? body?.Error ?? $"HTTP {(int)response.StatusCode}";
            throw new YouTubeException(Texts.Format(CoreStrings.SignInFailed, message), body?.Error);
        }

        // A refresh does not return a new refresh token; the old one stays valid. The granted permissions
        // normally come with every answer, but keep the known ones if they are missing.
        string? refreshToken = body.RefreshToken ?? previous?.RefreshToken;
        if (refreshToken is null)
        {
            throw new YouTubeException(CoreStrings.NoRefreshToken);
        }

        DateTimeOffset expiresAt = timeProvider.GetUtcNow().AddSeconds(body.ExpiresInSeconds);
        return new OAuthTokens(body.AccessToken, expiresAt, refreshToken, body.Scope ?? previous?.Scope);
    }
}
