using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ClipGoblin.Core.YouTube;

/// <summary>
/// Receives the browser's redirect after sign-in on http://127.0.0.1:&lt;free port&gt;/, the loopback
/// flow Google recommends for desktop apps.
/// </summary>
public sealed class LoopbackRedirectListener : IDisposable
{
    private const string ClosePageHtml = """
        <!doctype html><html><head><meta charset="utf-8"><title>ClipGoblin</title></head>
        <body style="font-family:sans-serif;text-align:center;margin-top:4em">
        <h2>{0}</h2><p>You can close this tab and return to ClipGoblin.</p></body></html>
        """;

    private readonly HttpListener _listener = new();

    /// <exception cref="YouTubeException">No local port can be opened (reason "loopback"), e.g. blocked by security software.</exception>
    public LoopbackRedirectListener()
    {
        try
        {
            int port = FindFreePort();
            RedirectUri = new Uri($"http://127.0.0.1:{port}/");
            _listener.Prefixes.Add(RedirectUri.ToString());
            _listener.Start();
        }
        catch (Exception exception) when (exception is HttpListenerException or SocketException)
        {
            _listener.Close();
            throw new YouTubeException($"ClipGoblin cannot receive the sign-in from the browser: {exception.Message}", "loopback", exception);
        }
    }

    public Uri RedirectUri { get; }

    /// <summary>Waits for the redirect and returns the authorization code.</summary>
    /// <exception cref="YouTubeException">The user denied access or the answer does not belong to this sign-in.</exception>
    public async Task<string> WaitForCodeAsync(string expectedState, CancellationToken cancellationToken)
    {
        while (true)
        {
            HttpListenerContext context = await _listener.GetContextAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            string? code = context.Request.QueryString["code"];
            string? state = context.Request.QueryString["state"];
            string? error = context.Request.QueryString["error"];

            // Browsers also ask for /favicon.ico; only the redirect itself carries a state.
            if (state is null && error is null)
            {
                await RespondAsync(context, HttpStatusCode.NotFound, "Not found").ConfigureAwait(false);
                continue;
            }

            if (error is not null)
            {
                await RespondAsync(context, HttpStatusCode.OK, "Sign-in cancelled").ConfigureAwait(false);
                throw new YouTubeException($"YouTube sign-in was not completed: {error}", error);
            }

            if (state != expectedState || string.IsNullOrEmpty(code))
            {
                await RespondAsync(context, HttpStatusCode.BadRequest, "Sign-in failed").ConfigureAwait(false);
                throw new YouTubeException("The sign-in answer does not belong to this sign-in attempt.");
            }

            await RespondAsync(context, HttpStatusCode.OK, "Signed in to YouTube").ConfigureAwait(false);
            return code;
        }
    }

    public void Dispose()
    {
        _listener.Close();
    }

    private static async Task RespondAsync(HttpListenerContext context, HttpStatusCode status, string heading)
    {
        byte[] body = Encoding.UTF8.GetBytes(string.Format(System.Globalization.CultureInfo.InvariantCulture, ClosePageHtml, WebUtility.HtmlEncode(heading)));
        context.Response.StatusCode = (int)status;
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.ContentLength64 = body.Length;
        await context.Response.OutputStream.WriteAsync(body).ConfigureAwait(false);
        context.Response.Close();
    }

    private static int FindFreePort()
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        int port = ((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        return port;
    }
}
