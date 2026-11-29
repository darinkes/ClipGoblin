using System.Net;
using ClipGoblin.Core.YouTube;
using ClipGoblin.Tests.Fakes;

namespace ClipGoblin.Tests;

public class YouTubeChannelReaderTests
{
    [Fact]
    public async Task Reads_every_page_of_uploads_with_their_file_names()
    {
        // Arrange
        List<string> requested = [];
        var handler = new FakeHttpHandler(request =>
        {
            string url = request.RequestUri!.ToString();
            requested.Add(url);
            Assert.Equal("Bearer token-1", request.Headers.Authorization?.ToString());
            return Task.FromResult(GoogleOAuthClientTests.Json(AnswerFor(url)));
        });
        var reader = new YouTubeChannelReader(new HttpClient(handler), _ => Task.FromResult("token-1"));

        // Act
        IReadOnlyList<ChannelVideo> videos = await reader.GetVideosAsync(CancellationToken.None);

        // Assert
        Assert.Equal(["vid1", "vid2"], videos.Select(video => video.VideoId));
        Assert.Equal("Clutch ace", videos[0].Title);
        Assert.Equal("Fortnite 2026.11.29 - 10.00.00.01.DVR.mp4", videos[0].FileName);
        Assert.Equal(123456789012L, videos[0].FileSizeBytes);
        Assert.Null(videos[1].FileName);
        Assert.Equal(4, requested.Count);
        Assert.Contains("pageToken=page2", requested[2]);
    }

    [Fact]
    public async Task Missing_read_permission_is_reported_as_such()
    {
        // Arrange
        var handler = new FakeHttpHandler(_ => Task.FromResult(GoogleOAuthClientTests.Json(
            """{"error":{"code":403,"message":"Request had insufficient authentication scopes.","errors":[{"reason":"insufficientPermissions"}]}}""",
            HttpStatusCode.Forbidden)));
        var reader = new YouTubeChannelReader(new HttpClient(handler), _ => Task.FromResult("token-1"));

        // Act
        YouTubeException exception = await Assert.ThrowsAsync<YouTubeException>(() => reader.GetVideosAsync(CancellationToken.None));

        // Assert
        Assert.Equal("insufficientPermissions", exception.Reason);
    }

    [Fact]
    public async Task Account_without_a_channel_has_no_videos()
    {
        // Arrange
        var handler = new FakeHttpHandler(_ => Task.FromResult(GoogleOAuthClientTests.Json("""{"items":[]}""")));
        var reader = new YouTubeChannelReader(new HttpClient(handler), _ => Task.FromResult("token-1"));

        // Act
        IReadOnlyList<ChannelVideo> videos = await reader.GetVideosAsync(CancellationToken.None);

        // Assert
        Assert.Empty(videos);
    }

    private static string AnswerFor(string url)
    {
        if (url.Contains("/channels?"))
        {
            return """{"items":[{"contentDetails":{"relatedPlaylists":{"uploads":"UUplaylist"}}}]}""";
        }

        if (url.Contains("/playlistItems?") && !url.Contains("pageToken"))
        {
            return """
                {"nextPageToken":"page2","items":[{"snippet":{"title":"Clutch ace","publishedAt":"2026-11-29T09:00:00Z"},
                 "contentDetails":{"videoId":"vid1"}}]}
                """;
        }

        if (url.Contains("/playlistItems?"))
        {
            return """{"items":[{"snippet":{"title":"Other","publishedAt":"2026-11-28T09:00:00Z"},"contentDetails":{"videoId":"vid2"}}]}""";
        }

        // fileDetails: YouTube only knows the file of the first video.
        return """{"items":[{"id":"vid1","fileDetails":{"fileName":"Fortnite 2026.11.29 - 10.00.00.01.DVR.mp4","fileSize":"123456789012"}}]}""";
    }
}
