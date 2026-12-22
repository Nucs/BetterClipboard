using System.Net;
using System.Net.Http.Headers;

namespace BetterClipboard.Core.Reports;

/// <summary>What became of one report sent (<see cref="ErrorReportSender.SendAsync"/>).</summary>
public enum ErrorReportSendResult
{
    /// <summary>The Worker kept it: the report is deleted on this PC.</summary>
    Sent,

    /// <summary>
    /// The Worker refused it for good (a report it cannot take: too old, a shape it does not know): sending it again would
    /// change nothing, so it is deleted too.
    /// </summary>
    Refused,

    /// <summary>
    /// It did not arrive (no network, the Worker busy or limiting requests, a sign-in page answering for it): kept, and tried
    /// again at a later start, like every report after it.
    /// </summary>
    Failed,

    /// <summary>
    /// Something on the way turned this very report away (a company's proxy, a firewall): kept, and tried again at a later
    /// start; the reports after it may still get through.
    /// </summary>
    Blocked,
}

/// <summary>
/// Sends a report to the developer's Worker (<c>POST https://reports.nucs.dev/v1/report</c>, CLAUDE.md §2.86): the app's
/// second use of the network, after the update check (<c>UpdateClient</c>), and like it named in the README's
/// <em>Privacy</em> section.
/// </summary>
/// <remarks>
/// <para>
/// <b>What a request carries:</b> the body the user was shown (<see cref="ErrorReport.ToBodyText"/>), and a
/// <c>User-Agent</c> naming the app and its version. No cookie, no account, no token. The Worker sees the network address,
/// as every server does, and keeps only the country it names (Cloudflare's), never the address.
/// </para>
/// <para>
/// <b>Whose answer it is:</b> a report is deleted only on the Worker's own word. Every answer of the Worker is JSON; what a
/// hotel's sign-in page, a company's proxy or a firewall answers in its place is not, and the report stays kept then, at most
/// the 30 days of <see cref="ErrorReportFolder.MaxAge"/>.
/// </para>
/// <para>
/// <b>Bounds:</b> 20 seconds per request, no redirect (a report goes to the Worker or nowhere), and answers are not read past
/// their status and headers. Thread-safe: one instance serves concurrent requests.
/// </para>
/// </remarks>
public sealed class ErrorReportSender : IDisposable
{
    /// <summary>The Worker's address (its origin; the report goes to <c>/v1/report</c> under it).</summary>
    public const string DefaultOrigin = "https://reports.nucs.dev";

    /// <summary>
    /// An isolated instance's stand-in for the Worker (<c>BETTERCLIPBOARD_ERROR_REPORTS_URL</c>, an origin such as
    /// <c>http://127.0.0.1:5199</c>): tests and QA rounds send there, never to the developer. The installed app ignores it,
    /// as it ignores a stand-in update feed (<c>UpdateSource.FeedVariable</c>); an isolated instance without it neither asks
    /// nor sends.
    /// </summary>
    public const string OriginVariable = "BETTERCLIPBOARD_ERROR_REPORTS_URL";

    /// <summary>How long one request may take in all.</summary>
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);

    /// <summary>The client; its handler follows no redirect.</summary>
    private readonly HttpClient http;

    /// <summary>Creates a sender.</summary>
    /// <param name="origin">The Worker's origin (<see cref="DefaultOrigin"/>, or a test's stand-in).</param>
    /// <param name="appVersion">The running app's version, for the <c>User-Agent</c> (<c>BetterClipboard/0.2.16</c>).</param>
    /// <param name="handler">A handler to send through instead of the network (tests); the sender disposes it. <see langword="null"/> uses the system's network stack and proxy.</param>
    /// <exception cref="ArgumentNullException"><paramref name="origin"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="origin"/> is not an absolute http(s) address.</exception>
    public ErrorReportSender(Uri origin, string appVersion, HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(origin);
        if (!origin.IsAbsoluteUri || (origin.Scheme != Uri.UriSchemeHttps && origin.Scheme != Uri.UriSchemeHttp))
        {
            throw new ArgumentException("The error report Worker's address must be an absolute http(s) address.", nameof(origin));
        }

        Endpoint = new Uri(origin, "/v1/report");
        http = new HttpClient(handler ?? CreateNetworkHandler(), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };

        // Without validation, as the update client does: a development version is a fine product token.
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"BetterClipboard/{(string.IsNullOrWhiteSpace(appVersion) ? "0.0.0" : appVersion.Trim())}");
    }

    /// <summary>Where reports go (<c>&lt;origin&gt;/v1/report</c>).</summary>
    public Uri Endpoint { get; }

    /// <summary>
    /// The origin a copy sends to: <see cref="DefaultOrigin"/> for the installed app; for an isolated instance only its
    /// stand-in (<see cref="OriginVariable"/>), and none without one.
    /// </summary>
    /// <param name="isolatedInstance">Whether this copy is an isolated instance (<c>AppPaths.InstanceScope</c> set).</param>
    /// <param name="variable">The value of <see cref="OriginVariable"/>; <see langword="null"/> when unset.</param>
    /// <returns>The origin, or <see langword="null"/> when this copy sends nothing (and asks nothing).</returns>
    public static Uri? OriginFor(bool isolatedInstance, string? variable)
    {
        if (!isolatedInstance)
        {
            return new Uri(DefaultOrigin);
        }

        return Uri.TryCreate(variable?.Trim(), UriKind.Absolute, out var standIn) && (standIn.Scheme == Uri.UriSchemeHttp || standIn.Scheme == Uri.UriSchemeHttps)
            ? standIn
            : null;
    }

    /// <summary>Sends one report's body (see the class remarks). Never throws for a network failure: it says so instead.</summary>
    /// <param name="body">The body (<see cref="ErrorReport.ToBody"/>).</param>
    /// <param name="cancellationToken">Cancels the request (the app exiting).</param>
    /// <returns>What became of the report (<see cref="ReadAnswer"/>); <see cref="ErrorReportSendResult.Failed"/> without an answer.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="body"/> is <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task<ErrorReportSendResult> SendAsync(byte[] body, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            return ReadAnswer(response.StatusCode, response.Content.Headers.ContentType?.MediaType);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Our own time limit, not the caller's cancel: the network was too slow, which a later start may not be.
            return ErrorReportSendResult.Failed;
        }
        catch (HttpRequestException)
        {
            return ErrorReportSendResult.Failed;
        }
    }

    /// <summary>
    /// What an answer means. Only two kinds end a report's life, and both must be the Worker's own words, which are always
    /// JSON (<c>cloudflare/bc-reports/src/worker.js</c>): "I have it", and "I can never take this one".
    /// </summary>
    /// <remarks>
    /// Reading any 2xx as "arrived" and any 4xx as "never" lost reports: behind a hotel's sign-in page every request gets a
    /// web page with a 200, and a proxy answers 403 or 407 for addresses it does not know.
    /// </remarks>
    /// <param name="status">The answer's status.</param>
    /// <param name="mediaType">What it says it holds, without parameters; <see langword="null"/> when it does not say.</param>
    /// <returns>
    /// <see cref="ErrorReportSendResult.Sent"/> for the Worker's 2xx; <see cref="ErrorReportSendResult.Refused"/> for its 400
    /// (not a report it knows), 413 and 415; <see cref="ErrorReportSendResult.Blocked"/> for a 4xx that is not the Worker's;
    /// <see cref="ErrorReportSendResult.Failed"/> for everything else: a later start may find it different.
    /// </returns>
    internal static ErrorReportSendResult ReadAnswer(HttpStatusCode status, string? mediaType)
    {
        bool workers = string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase);
        return (int)status switch
        {
            >= 200 and < 300 => workers ? ErrorReportSendResult.Sent : ErrorReportSendResult.Failed,
            400 or 413 or 415 when workers => ErrorReportSendResult.Refused,

            // Nothing about this report: the proxy wants the user's password (407), a time limit (408), or too many reports
            // from this address or today (429). The next one would fare the same.
            407 or 408 or 429 => ErrorReportSendResult.Failed,

            // The Worker's other 4xx are about its address or how it is asked, which no report can change.
            >= 400 and < 500 => workers ? ErrorReportSendResult.Failed : ErrorReportSendResult.Blocked,
            _ => ErrorReportSendResult.Failed,
        };
    }

    /// <inheritdoc/>
    public void Dispose() => http.Dispose();

    /// <summary>The network stack: the system's proxy (with the account's credentials for the proxy only), no redirects, no cookies.</summary>
    /// <returns>The handler.</returns>
    private static SocketsHttpHandler CreateNetworkHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(15),

        // A few requests at a start, then nothing for days: never hold a connection in between.
        PooledConnectionLifetime = TimeSpan.FromMinutes(1),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(15),
        DefaultProxyCredentials = CredentialCache.DefaultCredentials,
    };
}
