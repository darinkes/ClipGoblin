namespace ClipGoblin.Core.YouTube;

/// <summary>
/// The Google OAuth client of the app ("Desktop app" type). For installed apps Google does not treat
/// the client secret as confidential; PKCE protects the sign-in instead.
/// </summary>
public sealed record YouTubeClientConfig(string ClientId, string ClientSecret)
{
    public const string ClientIdVariable = "CLIPGOBLIN_YOUTUBE_CLIENT_ID";
    public const string ClientSecretVariable = "CLIPGOBLIN_YOUTUBE_CLIENT_SECRET";

    /// <summary>
    /// Reads the client from <see cref="ClientIdVariable"/> and <see cref="ClientSecretVariable"/>,
    /// or returns null when they are not set, so the app can hide the upload instead of failing.
    /// </summary>
    public static YouTubeClientConfig? FromEnvironment()
    {
        string? clientId = Environment.GetEnvironmentVariable(ClientIdVariable);
        string? clientSecret = Environment.GetEnvironmentVariable(ClientSecretVariable);
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            return null;
        }

        return new YouTubeClientConfig(clientId.Trim(), clientSecret.Trim());
    }
}
