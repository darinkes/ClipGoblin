using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ClipGoblin.Core.YouTube;

/// <summary>Uploads one video file; implemented by <see cref="YouTubeUploader"/>, faked in tests.</summary>
public interface IVideoUploader
{
    Task<Uri> StartSessionAsync(VideoMetadata metadata, long fileLength, CancellationToken cancellationToken);

    Task<UploadedVideo> UploadAsync(Uri sessionUri, string filePath, IProgress<UploadProgress>? progress, CancellationToken cancellationToken);
}

/// <summary>
/// Uploads videos with YouTube's resumable upload protocol: the file goes up in chunks, and after a
/// network error the upload continues where the server says it stopped instead of starting over.
/// </summary>
public sealed class YouTubeUploader(HttpClient httpClient, Func<CancellationToken, Task<string>> getAccessToken, TimeProvider timeProvider) : IVideoUploader
{
    /// <summary>Chunks must be multiples of 256 KiB; 8 MiB keeps progress smooth without many requests.</summary>
    public const int DefaultChunkSize = 32 * 256 * 1024;

    private const int MaxRetries = 6;

    /// <summary>HTTP 308 "Resume Incomplete": the server has stored part of the file.</summary>
    private const HttpStatusCode ResumeIncomplete = (HttpStatusCode)308;

    private static readonly Uri s_uploadEndpoint =
        new("https://www.googleapis.com/upload/youtube/v3/videos?uploadType=resumable&part=snippet,status");

    public int ChunkSize { get; init; } = DefaultChunkSize;

    /// <summary>
    /// Starts an upload session. The returned URI stays valid for about a week, so it can be stored
    /// to resume the upload after the app was closed.
    /// </summary>
    public async Task<Uri> StartSessionAsync(VideoMetadata metadata, long fileLength, CancellationToken cancellationToken)
    {
        string? error = metadata.Validate();
        if (error is not null)
        {
            throw new ArgumentException(error, nameof(metadata));
        }

        using HttpResponseMessage response = await SendWithRetriesAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, s_uploadEndpoint)
                {
                    Content = JsonContent.Create(metadata.ToResource(), YouTubeJsonContext.Default.VideoResource),
                };
                request.Headers.Add("X-Upload-Content-Length", fileLength.ToString(System.Globalization.CultureInfo.InvariantCulture));
                request.Headers.Add("X-Upload-Content-Type", "video/*");
                return request;
            },
            cancellationToken).ConfigureAwait(false);

        await ThrowOnErrorAsync(response, cancellationToken).ConfigureAwait(false);
        return response.Headers.Location ?? throw new YouTubeException("YouTube did not return an upload address.");
    }

    /// <summary>Sends the file, or the rest of it if the session already has a part.</summary>
    public async Task<UploadedVideo> UploadAsync(
        Uri sessionUri,
        string filePath,
        IProgress<UploadProgress>? progress,
        CancellationToken cancellationToken)
    {
        await using FileStream file = File.OpenRead(filePath);
        long totalBytes = file.Length;
        long offset = await QueryUploadedBytesAsync(sessionUri, totalBytes, cancellationToken).ConfigureAwait(false);
        byte[] buffer = new byte[ChunkSize];
        int failures = 0;

        while (true)
        {
            progress?.Report(new UploadProgress(offset, totalBytes));
            file.Position = offset;
            int length = await file.ReadAtLeastAsync(buffer, (int)Math.Min(ChunkSize, totalBytes - offset), throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);

            HttpResponseMessage response;
            try
            {
                response = await SendChunkAsync(sessionUri, buffer, offset, length, totalBytes, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException) when (failures < MaxRetries)
            {
                failures++;
                await DelayAsync(failures, cancellationToken).ConfigureAwait(false);
                offset = await QueryUploadedBytesAsync(sessionUri, totalBytes, cancellationToken).ConfigureAwait(false);
                continue;
            }

            using (response)
            {
                if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created)
                {
                    progress?.Report(new UploadProgress(totalBytes, totalBytes));
                    return await ReadUploadedVideoAsync(response, cancellationToken).ConfigureAwait(false);
                }

                if (response.StatusCode == ResumeIncomplete)
                {
                    failures = 0;
                    offset = ParseUploadedBytes(response);
                    continue;
                }

                if (IsTransient(response.StatusCode) && failures < MaxRetries)
                {
                    failures++;
                    await DelayAsync(failures, cancellationToken).ConfigureAwait(false);
                    offset = await QueryUploadedBytesAsync(sessionUri, totalBytes, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                await ThrowOnErrorAsync(response, cancellationToken).ConfigureAwait(false);
                throw new YouTubeException($"Unexpected answer from YouTube: HTTP {(int)response.StatusCode}.");
            }
        }
    }

    private async Task<HttpResponseMessage> SendChunkAsync(
        Uri sessionUri,
        byte[] buffer,
        long offset,
        int length,
        long totalBytes,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, sessionUri)
        {
            Content = new ByteArrayContent(buffer, 0, length),
        };
        request.Content.Headers.ContentRange = new ContentRangeHeaderValue(offset, offset + length - 1, totalBytes);
        await AuthorizeAsync(request, cancellationToken).ConfigureAwait(false);
        return await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asks the server how many bytes it already has ("Content-Range: bytes */total").</summary>
    private async Task<long> QueryUploadedBytesAsync(Uri sessionUri, long totalBytes, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await SendWithRetriesAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Put, sessionUri) { Content = new ByteArrayContent([]) };
                request.Content.Headers.ContentRange = new ContentRangeHeaderValue(totalBytes);
                return request;
            },
            cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == ResumeIncomplete)
        {
            return ParseUploadedBytes(response);
        }

        if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created)
        {
            // Everything arrived; the next chunk request will return the video.
            return totalBytes;
        }

        await ThrowOnErrorAsync(response, cancellationToken).ConfigureAwait(false);
        throw new YouTubeException($"Unexpected answer from YouTube: HTTP {(int)response.StatusCode}.");
    }

    /// <summary>Sends a request, retrying network errors and transient server errors with backoff.</summary>
    private async Task<HttpResponseMessage> SendWithRetriesAsync(Func<HttpRequestMessage> createRequest, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            using HttpRequestMessage request = createRequest();
            await AuthorizeAsync(request, cancellationToken).ConfigureAwait(false);
            try
            {
                HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (!IsTransient(response.StatusCode) || attempt > MaxRetries)
                {
                    return response;
                }

                response.Dispose();
            }
            catch (HttpRequestException) when (attempt <= MaxRetries)
            {
                // Retried below.
            }

            await DelayAsync(attempt, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task AuthorizeAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string accessToken = await getAccessToken(cancellationToken).ConfigureAwait(false);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
    }

    /// <summary>Exponential backoff: 1, 2, 4, ... seconds, at most a minute.</summary>
    private Task DelayAsync(int attempt, CancellationToken cancellationToken)
    {
        double seconds = Math.Min(60, Math.Pow(2, attempt - 1));
        return Task.Delay(TimeSpan.FromSeconds(seconds), timeProvider, cancellationToken);
    }

    private static bool IsTransient(HttpStatusCode status)
    {
        return status is HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
    }

    /// <summary>Reads "Range: bytes=0-12345"; without a Range header the server has nothing yet.</summary>
    private static long ParseUploadedBytes(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Range", out IEnumerable<string>? values))
        {
            return 0;
        }

        string range = values.First();
        int dash = range.LastIndexOf('-');
        bool parsed = long.TryParse(range.AsSpan(dash + 1), System.Globalization.CultureInfo.InvariantCulture, out long lastByte);
        return parsed ? lastByte + 1 : 0;
    }

    private static async Task<UploadedVideo> ReadUploadedVideoAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        VideoResource? video = await response.Content.ReadFromJsonAsync(YouTubeJsonContext.Default.VideoResource, cancellationToken).ConfigureAwait(false);
        string videoId = video?.Id ?? throw new YouTubeException("YouTube did not return the video id.");
        return new UploadedVideo(videoId);
    }

    private static async Task ThrowOnErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        ApiError? error = null;
        try
        {
            ApiErrorResponse? body = await response.Content.ReadFromJsonAsync(YouTubeJsonContext.Default.ApiErrorResponse, cancellationToken).ConfigureAwait(false);
            error = body?.Error;
        }
        catch (JsonException)
        {
            // Not a Google error body; the status code is all there is.
        }

        string? reason = error?.Errors?.FirstOrDefault()?.Reason;
        string message = reason switch
        {
            "quotaExceeded" => "YouTube's daily upload quota for ClipGoblin is used up. Please try again tomorrow.",
            "uploadLimitExceeded" => "Your YouTube account has reached its upload limit for now.",
            _ => $"YouTube rejected the upload: {error?.Message ?? $"HTTP {(int)response.StatusCode}"}",
        };
        throw new YouTubeException(message, reason ?? ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
