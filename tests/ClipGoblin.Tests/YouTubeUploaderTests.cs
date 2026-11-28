using System.Net;
using System.Text.Json;
using ClipGoblin.Core.YouTube;
using ClipGoblin.Tests.Fakes;

namespace ClipGoblin.Tests;

public class VideoMetadataTests
{
    [Theory]
    [InlineData("", "The title must not be empty.")]
    [InlineData("Ace <clutch>", "Title and description cannot contain < or >.")]
    public void Invalid_titles_are_explained(string title, string expectedError)
    {
        var metadata = new VideoMetadata(title, "", [], VideoPrivacy.Private);

        Assert.Equal(expectedError, metadata.Validate());
    }

    [Fact]
    public void Too_long_title_is_rejected()
    {
        var metadata = new VideoMetadata(new string('a', VideoMetadata.MaxTitleLength + 1), "", [], VideoPrivacy.Private);

        Assert.NotNull(metadata.Validate());
    }

    [Fact]
    public void Normal_clip_is_valid()
    {
        var metadata = new VideoMetadata("Battlefield V ace", "Clipped with ClipGoblin", ["Battlefield V"], VideoPrivacy.Unlisted);

        Assert.Null(metadata.Validate());
    }
}

public sealed class YouTubeUploaderTests : IDisposable
{
    private const int ChunkSize = 256 * 1024;
    private static readonly Uri s_sessionUri = new("https://upload.example/session-1");
    private static readonly VideoMetadata s_metadata = new("Ace", "A clip", ["Game"], VideoPrivacy.Unlisted);

    private readonly string _file = Path.Combine(Path.GetTempPath(), $"clipgoblin-upload-{Guid.NewGuid():N}.mp4");
    private readonly byte[] _content;

    public YouTubeUploaderTests()
    {
        // Two and a half chunks, so the last chunk is a partial one.
        _content = new byte[(ChunkSize * 5) / 2];
        new Random(42).NextBytes(_content);
        File.WriteAllBytes(_file, _content);
    }

    public void Dispose()
    {
        File.Delete(_file);
    }

    [Fact]
    public async Task Session_start_sends_the_metadata_and_returns_the_upload_address()
    {
        string? body = null;
        var handler = new FakeHttpHandler(async request =>
        {
            body = await request.Content!.ReadAsStringAsync();
            Assert.Equal("Bearer token-1", request.Headers.Authorization?.ToString());
            Assert.Equal("1000", request.Headers.GetValues("X-Upload-Content-Length").Single());
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            response.Headers.Location = s_sessionUri;
            return response;
        });

        Uri session = await CreateUploader(handler).StartSessionAsync(s_metadata, 1000, CancellationToken.None);

        Assert.Equal(s_sessionUri, session);
        using var json = JsonDocument.Parse(body!);
        Assert.Equal("Ace", json.RootElement.GetProperty("snippet").GetProperty("title").GetString());
        Assert.Equal("20", json.RootElement.GetProperty("snippet").GetProperty("categoryId").GetString());
        Assert.Equal("unlisted", json.RootElement.GetProperty("status").GetProperty("privacyStatus").GetString());
        Assert.False(json.RootElement.GetProperty("status").GetProperty("selfDeclaredMadeForKids").GetBoolean());
    }

    [Fact]
    public async Task File_is_sent_in_chunks_and_returns_the_video()
    {
        var server = new FakeResumableServer(_content.Length);
        var progress = new List<UploadProgress>();

        UploadedVideo video = await CreateUploader(new FakeHttpHandler(server.RespondAsync))
            .UploadAsync(s_sessionUri, _file, new SynchronousProgress<UploadProgress>(progress.Add), CancellationToken.None);

        Assert.Equal("video-1", video.VideoId);
        Assert.Equal(new Uri("https://youtu.be/video-1"), video.WatchUri);
        Assert.Equal(_content, server.Received.ToArray());
        Assert.Equal(1, progress[^1].Fraction);
    }

    [Fact]
    public async Task Upload_resumes_where_the_server_stopped_after_errors()
    {
        var server = new FakeResumableServer(_content.Length)
        {
            // The second chunk fails once with a network error, the third once with a server error.
            FailChunkWithNetworkError = 2,
            FailChunkWithServerError = 3,
        };

        UploadedVideo video = await CreateUploader(new FakeHttpHandler(server.RespondAsync))
            .UploadAsync(s_sessionUri, _file, null, CancellationToken.None);

        Assert.Equal("video-1", video.VideoId);
        Assert.Equal(_content, server.Received.ToArray());
    }

    [Fact]
    public async Task Interrupted_upload_continues_from_the_stored_part()
    {
        var server = new FakeResumableServer(_content.Length);
        server.Received.Write(_content, 0, ChunkSize);

        await CreateUploader(new FakeHttpHandler(server.RespondAsync)).UploadAsync(s_sessionUri, _file, null, CancellationToken.None);

        Assert.Equal(_content, server.Received.ToArray());
        Assert.Equal(2, server.ChunkRequests);
    }

    [Fact]
    public async Task Quota_error_is_explained()
    {
        var handler = new FakeHttpHandler(_ => Task.FromResult(GoogleOAuthClientTests.Json(
            """{"error":{"code":403,"message":"quota","errors":[{"reason":"quotaExceeded"}]}}""", HttpStatusCode.Forbidden)));

        YouTubeException exception = await Assert.ThrowsAsync<YouTubeException>(
            () => CreateUploader(handler).StartSessionAsync(s_metadata, 1000, CancellationToken.None));

        Assert.Equal("quotaExceeded", exception.Reason);
        Assert.Contains("quota", exception.Message);
    }

    private static YouTubeUploader CreateUploader(FakeHttpHandler handler)
    {
        return new YouTubeUploader(new HttpClient(handler), _ => Task.FromResult("token-1"), new ManualTimeProvider())
        {
            ChunkSize = ChunkSize,
        };
    }

    /// <summary>Behaves like YouTube's resumable upload endpoint for one session.</summary>
    private sealed class FakeResumableServer(long totalBytes)
    {
        public MemoryStream Received { get; } = new();

        public int ChunkRequests { get; private set; }

        public int FailChunkWithNetworkError { get; init; }

        public int FailChunkWithServerError { get; init; }

        public async Task<HttpResponseMessage> RespondAsync(HttpRequestMessage request)
        {
            Assert.Equal(s_sessionUri, request.RequestUri);
            byte[] body = await request.Content!.ReadAsByteArrayAsync();

            // A status query has an empty body and "bytes */total".
            if (body.Length == 0)
            {
                return Received.Length == totalBytes ? Done() : Incomplete();
            }

            ChunkRequests++;
            if (ChunkRequests == FailChunkWithNetworkError)
            {
                throw new HttpRequestException("Connection reset.");
            }

            if (ChunkRequests == FailChunkWithServerError)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            long from = request.Content.Headers.ContentRange!.From!.Value;
            Assert.Equal(Received.Length, from);
            Received.Write(body);
            return Received.Length == totalBytes ? Done() : Incomplete();
        }

        private HttpResponseMessage Incomplete()
        {
            var response = new HttpResponseMessage((HttpStatusCode)308);
            if (Received.Length > 0)
            {
                response.Headers.TryAddWithoutValidation("Range", $"bytes=0-{Received.Length - 1}");
            }

            return response;
        }

        private static HttpResponseMessage Done()
        {
            return GoogleOAuthClientTests.Json("""{"id":"video-1","snippet":{"title":"Ace","description":"","tags":[],"categoryId":"20"}}""");
        }
    }

    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
