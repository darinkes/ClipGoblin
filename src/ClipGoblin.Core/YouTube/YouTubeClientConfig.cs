using System.Reflection;

namespace ClipGoblin.Core.YouTube;

/// <summary>
/// The Google OAuth client of the app ("Desktop app" type). For installed apps Google does not treat
/// the client secret as confidential; PKCE protects the sign-in instead. It is still kept out of the
/// repository and baked into the build (see ClipGoblin.Core.csproj).
/// </summary>
public sealed record YouTubeClientConfig(string ClientId, string ClientSecret)
{
    public const string ClientIdVariable = "CLIPGOBLIN_YOUTUBE_CLIENT_ID";
    public const string ClientSecretVariable = "CLIPGOBLIN_YOUTUBE_CLIENT_SECRET";

    private const string ClientIdMetadataKey = "ClipGoblin.YouTubeClientId";
    private const string ClientSecretMetadataKey = "ClipGoblin.YouTubeClientSecret";

    /// <summary>
    /// The client to use: <see cref="ClientIdVariable"/> and <see cref="ClientSecretVariable"/> if set,
    /// otherwise the one built into the app. Null when neither exists, so the app can hide the upload.
    /// </summary>
    public static YouTubeClientConfig? Load()
    {
        return FromEnvironment() ?? BuiltIn();
    }

    /// <summary>Reads only the environment variables; null when they are not set.</summary>
    public static YouTubeClientConfig? FromEnvironment()
    {
        return Create(
            Environment.GetEnvironmentVariable(ClientIdVariable),
            Environment.GetEnvironmentVariable(ClientSecretVariable));
    }

    /// <summary>The client baked in at build time, or null for builds without one.</summary>
    public static YouTubeClientConfig? BuiltIn()
    {
        Assembly assembly = typeof(YouTubeClientConfig).Assembly;
        string? clientId = null;
        string? clientSecret = null;
        foreach (AssemblyMetadataAttribute metadata in assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (metadata.Key == ClientIdMetadataKey)
            {
                clientId = metadata.Value;
            }
            else if (metadata.Key == ClientSecretMetadataKey)
            {
                clientSecret = metadata.Value;
            }
        }

        return Create(clientId, clientSecret);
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
