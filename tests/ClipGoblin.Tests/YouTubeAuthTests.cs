using System.Net;
using System.Text;
using ClipGoblin.Core.YouTube;
using ClipGoblin.Tests.Fakes;

namespace ClipGoblin.Tests;

public class PkceTests
{
    [Fact]
    public void Challenge_matches_the_rfc_7636_example()
    {
        string challenge = Pkce.ChallengeFor("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk");

        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", challenge);
    }

    [Fact]
    public void Verifiers_are_random_and_url_safe()
    {
        var first = Pkce.Create();
        var second = Pkce.Create();

        Assert.NotEqual(first.Verifier, second.Verifier);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", first.Verifier);
    }
}

public class GoogleOAuthClientTests
{
    private static readonly YouTubeClientConfig s_client = new("client-id", "client-secret");
    private static readonly Uri s_redirect = new("http://127.0.0.1:50123/");

    [Fact]
    public void Authorization_uri_asks_for_upload_and_read_scopes_with_pkce()
    {
        var oauth = new GoogleOAuthClient(new HttpClient(), s_client, new ManualTimeProvider());
        var pkce = new Pkce("verifier", "challenge");

        // AbsoluteUri keeps the space between the scopes escaped; ToString() would show it as a plain space.
        string uri = oauth.BuildAuthorizationUri(s_redirect, pkce, "state-1").AbsoluteUri;

        Assert.StartsWith("https://accounts.google.com/o/oauth2/v2/auth?", uri);
        Assert.Contains("client_id=client-id", uri);
        Assert.Contains("redirect_uri=http%3A%2F%2F127.0.0.1%3A50123%2F", uri);
        Assert.Contains(
            "scope=https%3A%2F%2Fwww.googleapis.com%2Fauth%2Fyoutube.upload%20https%3A%2F%2Fwww.googleapis.com%2Fauth%2Fyoutube.readonly",
            uri);
        Assert.Contains("code_challenge=challenge", uri);
        Assert.Contains("code_challenge_method=S256", uri);
        Assert.Contains("state=state-1", uri);
        Assert.Contains("access_type=offline", uri);
    }

    [Fact]
    public async Task Code_exchange_sends_the_verifier_and_returns_tokens()
    {
        string? postedForm = null;
        var handler = new FakeHttpHandler(async request =>
        {
            postedForm = await request.Content!.ReadAsStringAsync();
            return Json("""{"access_token":"access-1","expires_in":3599,"refresh_token":"refresh-1","token_type":"Bearer"}""");
        });
        var clock = new ManualTimeProvider();
        var oauth = new GoogleOAuthClient(new HttpClient(handler), s_client, clock);

        OAuthTokens tokens = await oauth.ExchangeCodeAsync("code-1", new Pkce("verifier-1", "challenge"), s_redirect, CancellationToken.None);

        Assert.Equal(new OAuthTokens("access-1", clock.Now.AddSeconds(3599), "refresh-1", Scope: null), tokens);
        Assert.Contains("code=code-1", postedForm);
        Assert.Contains("code_verifier=verifier-1", postedForm);
        Assert.Contains("grant_type=authorization_code", postedForm);
    }

    [Fact]
    public async Task Refresh_keeps_the_refresh_token_and_known_permissions()
    {
        var handler = new FakeHttpHandler(_ => Task.FromResult(Json("""{"access_token":"access-2","expires_in":3599}""")));
        var oauth = new GoogleOAuthClient(new HttpClient(handler), s_client, new ManualTimeProvider());
        var previous = new OAuthTokens("access-1", DateTimeOffset.UnixEpoch, "refresh-1", GoogleOAuthClient.ReadOnlyScope);

        OAuthTokens tokens = await oauth.RefreshAsync(previous, CancellationToken.None);

        Assert.Equal("access-2", tokens.AccessToken);
        Assert.Equal("refresh-1", tokens.RefreshToken);
        Assert.True(tokens.HasScope(GoogleOAuthClient.ReadOnlyScope));
    }

    [Fact]
    public async Task Granted_permissions_are_kept_and_an_unticked_one_is_missing()
    {
        // Google's consent page lets the user untick single permissions; here the read access.
        var handler = new FakeHttpHandler(_ => Task.FromResult(Json(
            """{"access_token":"a","expires_in":3599,"refresh_token":"r","scope":"https://www.googleapis.com/auth/youtube.upload"}""")));
        var oauth = new GoogleOAuthClient(new HttpClient(handler), s_client, new ManualTimeProvider());

        OAuthTokens tokens = await oauth.ExchangeCodeAsync("code-1", new Pkce("v", "c"), s_redirect, CancellationToken.None);

        Assert.True(tokens.HasScope(GoogleOAuthClient.UploadScope));
        Assert.False(tokens.HasScope(GoogleOAuthClient.ReadOnlyScope));
    }

    [Fact]
    public async Task Rejected_refresh_reports_googles_reason()
    {
        var handler = new FakeHttpHandler(_ => Task.FromResult(Json(
            """{"error":"invalid_grant","error_description":"Token has been expired or revoked."}""", HttpStatusCode.BadRequest)));
        var oauth = new GoogleOAuthClient(new HttpClient(handler), s_client, new ManualTimeProvider());

        YouTubeException exception = await Assert.ThrowsAsync<YouTubeException>(
            () => oauth.RefreshAsync(new OAuthTokens("access-1", DateTimeOffset.UnixEpoch, "refresh-1"), CancellationToken.None));

        Assert.Equal("invalid_grant", exception.Reason);
    }

    internal static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}

public class YouTubeAuthenticatorTests
{
    private static readonly YouTubeClientConfig s_client = new("client-id", "client-secret");

    [Fact]
    public async Task Valid_access_token_is_used_without_a_request()
    {
        var clock = new ManualTimeProvider();
        var store = new MemoryTokenStore(new OAuthTokens("access-1", clock.Now.AddMinutes(30), "refresh-1"));
        var handler = new FakeHttpHandler(_ => throw new InvalidOperationException("No request expected."));
        var authenticator = new YouTubeAuthenticator(new GoogleOAuthClient(new HttpClient(handler), s_client, clock), store, clock);

        string token = await authenticator.GetAccessTokenAsync(CancellationToken.None);

        Assert.Equal("access-1", token);
    }

    [Fact]
    public async Task Expired_access_token_is_refreshed_and_saved()
    {
        var clock = new ManualTimeProvider();
        var store = new MemoryTokenStore(new OAuthTokens("access-1", clock.Now.AddSeconds(30), "refresh-1"));
        var handler = new FakeHttpHandler(_ => Task.FromResult(GoogleOAuthClientTests.Json("""{"access_token":"access-2","expires_in":3599}""")));
        var authenticator = new YouTubeAuthenticator(new GoogleOAuthClient(new HttpClient(handler), s_client, clock), store, clock);

        string token = await authenticator.GetAccessTokenAsync(CancellationToken.None);

        Assert.Equal("access-2", token);
        Assert.Equal("access-2", store.Tokens?.AccessToken);
    }

    [Fact]
    public async Task Revoked_sign_in_signs_out()
    {
        var clock = new ManualTimeProvider();
        var store = new MemoryTokenStore(new OAuthTokens("access-1", clock.Now, "refresh-1"));
        var handler = new FakeHttpHandler(_ => Task.FromResult(GoogleOAuthClientTests.Json("""{"error":"invalid_grant"}""", HttpStatusCode.BadRequest)));
        var authenticator = new YouTubeAuthenticator(new GoogleOAuthClient(new HttpClient(handler), s_client, clock), store, clock);
        int signOuts = 0;
        authenticator.SignedOut += (_, _) => signOuts++;

        YouTubeException exception = await Assert.ThrowsAsync<YouTubeException>(() => authenticator.GetAccessTokenAsync(CancellationToken.None));

        Assert.Equal("notSignedIn", exception.Reason);
        Assert.False(authenticator.IsSignedIn);
        Assert.Null(store.Tokens);
        Assert.Equal(1, signOuts);
    }

    [Fact]
    public async Task Sign_out_revokes_the_token_and_reports_it()
    {
        var clock = new ManualTimeProvider();
        var store = new MemoryTokenStore(new OAuthTokens("access-1", clock.Now.AddMinutes(30), "refresh-1"));
        var handler = new FakeHttpHandler(_ => Task.FromResult(GoogleOAuthClientTests.Json("{}")));
        var authenticator = new YouTubeAuthenticator(new GoogleOAuthClient(new HttpClient(handler), s_client, clock), store, clock);
        int signOuts = 0;
        authenticator.SignedOut += (_, _) => signOuts++;

        await authenticator.SignOutAsync(TestContext.Current.CancellationToken);

        Assert.False(authenticator.IsSignedIn);
        Assert.Null(store.Tokens);
        Assert.Equal(1, signOuts);
        Assert.Equal("https://oauth2.googleapis.com/revoke", Assert.Single(handler.Requests).RequestUri?.GetLeftPart(UriPartial.Path));
    }

    [Fact]
    public async Task Sign_in_through_the_loopback_redirect()
    {
        var clock = new ManualTimeProvider();
        var store = new MemoryTokenStore(null);
        var google = new FakeHttpHandler(_ => Task.FromResult(GoogleOAuthClientTests.Json(
            """{"access_token":"access-1","expires_in":3599,"refresh_token":"refresh-1"}""")));
        var authenticator = new YouTubeAuthenticator(new GoogleOAuthClient(new HttpClient(google), s_client, clock), store, clock);

        // Play the browser: follow the sign-in page straight back to the redirect address.
        using var browser = new HttpClient();
        await authenticator.SignInAsync(
            authorizationUri =>
            {
                Dictionary<string, string> query = ParseQuery(authorizationUri);
                string redirect = $"{query["redirect_uri"]}?state={Uri.EscapeDataString(query["state"])}&code=code-1";
                _ = browser.GetAsync(redirect);
            },
            TestContext.Current.CancellationToken);

        Assert.True(authenticator.IsSignedIn);
        Assert.Equal("refresh-1", store.Tokens?.RefreshToken);
    }

    [Fact]
    public async Task Denied_sign_in_is_reported()
    {
        var clock = new ManualTimeProvider();
        var authenticator = new YouTubeAuthenticator(new GoogleOAuthClient(new HttpClient(), s_client, clock), new MemoryTokenStore(null), clock);

        using var browser = new HttpClient();
        YouTubeException exception = await Assert.ThrowsAsync<YouTubeException>(() => authenticator.SignInAsync(
            authorizationUri =>
            {
                Dictionary<string, string> query = ParseQuery(authorizationUri);
                _ = browser.GetAsync($"{query["redirect_uri"]}?error=access_denied&state={Uri.EscapeDataString(query["state"])}");
            },
            TestContext.Current.CancellationToken));

        Assert.Equal("access_denied", exception.Reason);
        Assert.False(authenticator.IsSignedIn);
    }

    private static Dictionary<string, string> ParseQuery(Uri uri)
    {
        return uri.Query.TrimStart('?').Split('&')
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(parts => parts[0], parts => Uri.UnescapeDataString(parts[1]));
    }

    private sealed class MemoryTokenStore(OAuthTokens? tokens) : ITokenStore
    {
        public OAuthTokens? Tokens { get; private set; } = tokens;

        public OAuthTokens? Load() => Tokens;

        public void Save(OAuthTokens tokens) => Tokens = tokens;

        public void Delete() => Tokens = null;
    }

    [Fact]
    public async Task Cancelled_sign_in_stops_listening()
    {
        var clock = new ManualTimeProvider();
        var authenticator = new YouTubeAuthenticator(new GoogleOAuthClient(new HttpClient(), s_client, clock), new MemoryTokenStore(null), clock);
        using var cancellation = new CancellationTokenSource();
        Uri? redirect = null;

        Task signIn = authenticator.SignInAsync(
            authorizationUri =>
            {
                redirect = new Uri(ParseQuery(authorizationUri)["redirect_uri"]);
                cancellation.Cancel();
            },
            cancellation.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => signIn);
        Assert.False(authenticator.IsSignedIn);

        // The port is closed again, so a late browser redirect goes nowhere.
        using var browser = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        await Assert.ThrowsAnyAsync<Exception>(() => browser.GetAsync(redirect, TestContext.Current.CancellationToken));
    }
}

public sealed class ProtectedTokenStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"clipgoblin-tokens-{Guid.NewGuid():N}.bin");

    public void Dispose()
    {
        File.Delete(_path);
    }

    [Fact]
    public void Tokens_survive_a_restart_and_are_not_stored_in_plain_text()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI is Windows-only.");
        var tokens = new OAuthTokens("access-secret", new DateTimeOffset(2026, 11, 28, 13, 0, 0, TimeSpan.Zero), "refresh-secret");

        new ProtectedTokenStore(_path).Save(tokens);
        OAuthTokens? loaded = new ProtectedTokenStore(_path).Load();

        Assert.Equal(tokens, loaded);
        Assert.DoesNotContain("refresh-secret", Encoding.UTF8.GetString(File.ReadAllBytes(_path)));
    }

    [Fact]
    public void Unwritable_location_is_a_youtube_error()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI is Windows-only.");
        string missingFolder = Path.Combine(Path.GetTempPath(), $"clipgoblin-missing-{Guid.NewGuid():N}", "tokens.bin");
        var tokens = new OAuthTokens("access", DateTimeOffset.UnixEpoch, "refresh");

        YouTubeException exception = Assert.Throws<YouTubeException>(() => new ProtectedTokenStore(missingFolder).Save(tokens));

        Assert.Equal("tokenStorage", exception.Reason);
    }

    [Fact]
    public void Corrupt_file_means_signed_out()
    {
        File.WriteAllText(_path, "not encrypted");

        Assert.Null(new ProtectedTokenStore(_path).Load());
    }
}
