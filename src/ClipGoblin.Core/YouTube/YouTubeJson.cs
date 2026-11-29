using System.Text.Json.Serialization;

namespace ClipGoblin.Core.YouTube;

/// <summary>What ClipGoblin keeps after a sign-in. Only the refresh token must survive a restart.</summary>
/// <param name="Scope">
/// The permissions the user granted, separated by spaces. Null for sign-ins saved before ClipGoblin recorded
/// them; those only had permission to upload.
/// </param>
public sealed record OAuthTokens(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken, string? Scope = null)
{
    /// <summary>Renews the access token a minute early so it cannot expire in the middle of a request.</summary>
    private static readonly TimeSpan s_expiryMargin = TimeSpan.FromMinutes(1);

    public bool IsAccessTokenValid(DateTimeOffset now)
    {
        return now + s_expiryMargin < AccessTokenExpiresAt;
    }

    /// <summary>Google lets users untick single permissions on its consent page, so check before relying on one.</summary>
    public bool HasScope(string scope)
    {
        return Scope?.Split(' ').Contains(scope) == true;
    }
}

/// <summary>Google's token endpoint response.</summary>
internal sealed record TokenResponse(
    [property: JsonPropertyName("access_token")] string? AccessToken,
    [property: JsonPropertyName("expires_in")] int ExpiresInSeconds,
    [property: JsonPropertyName("refresh_token")] string? RefreshToken,
    [property: JsonPropertyName("scope")] string? Scope,
    [property: JsonPropertyName("error")] string? Error,
    [property: JsonPropertyName("error_description")] string? ErrorDescription);

/// <summary>The part of a YouTube video resource that an upload sends and receives.</summary>
internal sealed record VideoResource(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("snippet")] VideoSnippet? Snippet,
    [property: JsonPropertyName("status")] VideoStatus? Status);

internal sealed record VideoSnippet(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("tags")] IReadOnlyList<string> Tags,
    [property: JsonPropertyName("categoryId")] string CategoryId);

internal sealed record VideoStatus(
    [property: JsonPropertyName("privacyStatus")] string PrivacyStatus,
    [property: JsonPropertyName("selfDeclaredMadeForKids")] bool SelfDeclaredMadeForKids);

/// <summary>Google API error body: {"error": {"code": 403, "message": "...", "errors": [{"reason": "quotaExceeded"}]}}.</summary>
internal sealed record ApiErrorResponse([property: JsonPropertyName("error")] ApiError? Error);

internal sealed record ApiError(
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string? Message,
    [property: JsonPropertyName("errors")] IReadOnlyList<ApiErrorDetail>? Errors);

internal sealed record ApiErrorDetail([property: JsonPropertyName("reason")] string? Reason);

/// <summary>Source-generated serializer for the Google APIs, so they work with Native AOT.</summary>
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(OAuthTokens))]
[JsonSerializable(typeof(TokenResponse))]
[JsonSerializable(typeof(VideoResource))]
[JsonSerializable(typeof(ApiErrorResponse))]
[JsonSerializable(typeof(ChannelListResponse))]
[JsonSerializable(typeof(PlaylistItemListResponse))]
[JsonSerializable(typeof(VideoListResponse))]
internal sealed partial class YouTubeJsonContext : JsonSerializerContext;

public sealed class YouTubeException(string message, string? reason = null, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>Google's machine-readable reason, e.g. "quotaExceeded" or "uploadLimitExceeded".</summary>
    public string? Reason { get; } = reason;
}
