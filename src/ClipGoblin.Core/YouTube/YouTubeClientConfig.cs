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
    /// Placeholder until ClipGoblin has its own Google Cloud project: fill in the "Desktop app" OAuth
    /// client from that project here. While empty, YouTube upload is only available through the
    /// environment variables, e.g. for testing with a personal client.
    /// </summary>
    private const string BuiltInClientId = "";
    private const string BuiltInClientSecret = "";

    /// <summary>
    /// The client to use: <see cref="ClientIdVariable"/> and <see cref="ClientSecretVariable"/> if set,
    /// otherwise the built-in one. Null when neither exists, so the app can hide the upload.
    /// </summary>
    public static YouTubeClientConfig? Load()
    {
        return FromEnvironment() ?? Create(BuiltInClientId, BuiltInClientSecret);
    }

    /// <summary>Reads only the environment variables; null when they are not set.</summary>
    public static YouTubeClientConfig? FromEnvironment()
    {
        return Create(
            Environment.GetEnvironmentVariable(ClientIdVariable),
            Environment.GetEnvironmentVariable(ClientSecretVariable));
    }

    private static YouTubeClientConfig? Create(string? clientId, string? clientSecret)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            return null;
        }

        return new YouTubeClientConfig(clientId.Trim(), clientSecret.Trim());
    }
}
