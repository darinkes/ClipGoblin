using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using ClipGoblin.Core.Resources;

namespace ClipGoblin.Core.YouTube;

/// <summary>A video on the user's channel.</summary>
/// <param name="FileName">The name of the file it was uploaded from, when YouTube knows it.</param>
/// <param name="FileSizeBytes">The size of that file, when YouTube knows it.</param>
public sealed record ChannelVideo(string VideoId, string Title, DateTimeOffset PublishedAt, string? FileName, long? FileSizeBytes);

/// <summary>Reads the videos on the signed-in user's channel; needs the read-only YouTube permission.</summary>
public interface IChannelReader
{
    /// <summary>Every video on the channel, private and unlisted ones included.</summary>
    /// <exception cref="YouTubeException">The permission is missing, the quota is used up or YouTube failed.</exception>
    Task<IReadOnlyList<ChannelVideo>> GetVideosAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Reads the channel's uploads with the YouTube Data API: the channel's uploads playlist, 50 videos per
/// request (1 quota unit each), then the original file names of those videos (again 1 unit per 50).
/// </summary>
public sealed class YouTubeChannelReader(HttpClient httpClient, Func<CancellationToken, Task<string>> getAccessToken) : IChannelReader
{
    private const string ApiBase = "https://www.googleapis.com/youtube/v3";
    private const int PageSize = 50;

    public async Task<IReadOnlyList<ChannelVideo>> GetVideosAsync(CancellationToken cancellationToken)
    {
        ChannelListResponse channels = await GetAsync(
            $"{ApiBase}/channels?part=contentDetails&mine=true",
            YouTubeJsonContext.Default.ChannelListResponse,
            cancellationToken).ConfigureAwait(false);

        // An account without a channel has nothing uploaded.
        string? uploadsPlaylist = channels.Items?.FirstOrDefault()?.ContentDetails?.RelatedPlaylists?.Uploads;
        if (uploadsPlaylist is null)
        {
            return [];
        }

        List<PlaylistItem> items = await GetPlaylistItemsAsync(uploadsPlaylist, cancellationToken).ConfigureAwait(false);
        Dictionary<string, FileDetails> files = await GetFileDetailsAsync(items, cancellationToken).ConfigureAwait(false);
        DiagnosticLog.Write($"Channel check: {items.Count} videos in the uploads playlist, {files.Count} with file details.");

        List<ChannelVideo> videos = [];
        foreach (PlaylistItem item in items)
        {
            string? videoId = item.ContentDetails?.VideoId;
            if (videoId is null)
            {
                continue;
            }

            DiagnosticLog.Write($"  Playlist {videoId} \"{item.Snippet?.Title}\", published {item.Snippet?.PublishedAt:u}");
            FileDetails? file = files.GetValueOrDefault(videoId);
            videos.Add(new ChannelVideo(
                videoId,
                item.Snippet?.Title ?? "",
                item.Snippet?.PublishedAt ?? DateTimeOffset.MinValue,
                file?.FileName,
                ParseSize(file?.FileSize)));
        }

        return videos;
    }

    private async Task<List<PlaylistItem>> GetPlaylistItemsAsync(string playlistId, CancellationToken cancellationToken)
    {
        List<PlaylistItem> items = [];
        string? pageToken = null;
        do
        {
            string url = $"{ApiBase}/playlistItems?part=snippet,contentDetails&maxResults={PageSize}&playlistId={Uri.EscapeDataString(playlistId)}";
            if (pageToken is not null)
            {
                url += $"&pageToken={Uri.EscapeDataString(pageToken)}";
            }

            PlaylistItemListResponse page = await GetAsync(url, YouTubeJsonContext.Default.PlaylistItemListResponse, cancellationToken)
                .ConfigureAwait(false);
            items.AddRange(page.Items ?? []);
            pageToken = page.NextPageToken;
        }
        while (pageToken is not null);

        return items;
    }

    /// <summary>The original file names; YouTube only shows them to the video's owner.</summary>
    private async Task<Dictionary<string, FileDetails>> GetFileDetailsAsync(List<PlaylistItem> items, CancellationToken cancellationToken)
    {
        List<string> videoIds = [.. items.Select(item => item.ContentDetails?.VideoId).OfType<string>()];
        Dictionary<string, FileDetails> files = [];
        foreach (string[] batch in videoIds.Chunk(PageSize))
        {
            string ids = string.Join(",", batch);
            VideoListResponse page = await GetAsync(
                $"{ApiBase}/videos?part=fileDetails,status&maxResults={PageSize}&id={Uri.EscapeDataString(ids)}",
                YouTubeJsonContext.Default.VideoListResponse,
                cancellationToken).ConfigureAwait(false);
            DiagnosticLog.Write($"  videos.list: asked for {batch.Length}, got {page.Items?.Count ?? 0}");
            foreach (VideoFileItem video in page.Items ?? [])
            {
                DiagnosticLog.Write(
                    $"  Video {video.Id}: upload status {video.Status?.UploadStatus ?? "none"}, file \"{video.FileDetails?.FileName}\", {video.FileDetails?.FileSize ?? "no"} bytes");
                if (video.Id is not null && video.FileDetails is not null)
                {
                    files[video.Id] = video.FileDetails;
                }
            }
        }

        return files;
    }

    private async Task<T> GetAsync<T>(string url, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken)
        where T : class
    {
        string accessToken = await getAccessToken(cancellationToken).ConfigureAwait(false);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw await ToExceptionAsync(response, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            T? body = await response.Content.ReadFromJsonAsync(typeInfo, cancellationToken).ConfigureAwait(false);
            return body ?? throw new YouTubeException(CoreStrings.EmptyAnswer);
        }
        catch (JsonException exception)
        {
            throw new YouTubeException(CoreStrings.UnknownAnswer, innerException: exception);
        }
    }

    private static async Task<YouTubeException> ToExceptionAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        ApiErrorResponse? error = null;
        try
        {
            error = await response.Content.ReadFromJsonAsync(YouTubeJsonContext.Default.ApiErrorResponse, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            // Not Google's error format; the status code has to do.
        }

        string? reason = error?.Error?.Errors?.FirstOrDefault()?.Reason;
        if (response.StatusCode == HttpStatusCode.Forbidden && reason is "insufficientPermissions" or null)
        {
            reason = "insufficientPermissions";
        }

        string message = error?.Error?.Message ?? $"HTTP {(int)response.StatusCode}";
        return new YouTubeException(Texts.Format(CoreStrings.ChannelReadFailed, message), reason);
    }

    private static long? ParseSize(string? size)
    {
        return long.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out long bytes) ? bytes : null;
    }
}

internal sealed record ChannelListResponse([property: JsonPropertyName("items")] IReadOnlyList<ChannelItem>? Items);

internal sealed record ChannelItem([property: JsonPropertyName("contentDetails")] ChannelContentDetails? ContentDetails);

internal sealed record ChannelContentDetails([property: JsonPropertyName("relatedPlaylists")] RelatedPlaylists? RelatedPlaylists);

internal sealed record RelatedPlaylists([property: JsonPropertyName("uploads")] string? Uploads);

internal sealed record PlaylistItemListResponse(
    [property: JsonPropertyName("items")] IReadOnlyList<PlaylistItem>? Items,
    [property: JsonPropertyName("nextPageToken")] string? NextPageToken);

internal sealed record PlaylistItem(
    [property: JsonPropertyName("snippet")] PlaylistItemSnippet? Snippet,
    [property: JsonPropertyName("contentDetails")] PlaylistItemContentDetails? ContentDetails);

internal sealed record PlaylistItemSnippet(
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("publishedAt")] DateTimeOffset? PublishedAt);

internal sealed record PlaylistItemContentDetails([property: JsonPropertyName("videoId")] string? VideoId);

internal sealed record VideoListResponse([property: JsonPropertyName("items")] IReadOnlyList<VideoFileItem>? Items);

internal sealed record VideoFileItem(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("fileDetails")] FileDetails? FileDetails,
    [property: JsonPropertyName("status")] VideoUploadState? Status);

/// <summary>Only written to the diagnostic log so far.</summary>
internal sealed record VideoUploadState([property: JsonPropertyName("uploadStatus")] string? UploadStatus);

/// <summary>The size comes as a string, because it is a 64-bit number.</summary>
internal sealed record FileDetails(
    [property: JsonPropertyName("fileName")] string? FileName,
    [property: JsonPropertyName("fileSize")] string? FileSize);
