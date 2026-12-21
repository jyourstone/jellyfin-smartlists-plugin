using System.Net;

namespace Jellyfin.Plugin.SmartLists.Tests.Support;

/// <summary>
/// A fake HTTP backend for the external list providers: an <see cref="HttpMessageHandler"/> that is also
/// the <see cref="IHttpClientFactory"/> the providers take, so every client a provider creates ends here.
///
/// Every request is recorded (method, URL, headers, body) for tests to assert on what was asked for. A
/// request the responder has no answer for is recorded in <see cref="Unexpected"/> and fails with
/// <see cref="UnexpectedRequestException"/> rather than with an invented response.
///
/// Nothing here talks to a real service: each test writes its response bodies by hand, shaped after the
/// provider's own model classes and parsing code.
/// </summary>
internal sealed class StubHttp : HttpMessageHandler, IHttpClientFactory
{
    private readonly Func<StubRequest, StubResponse?> _respond;
    private readonly object _gate = new();
    private readonly List<StubRequest> _requests = [];
    private readonly List<StubRequest> _unexpected = [];

    private StubHttp(Func<StubRequest, StubResponse?> respond)
    {
        _respond = respond;
    }

    /// <summary>
    /// Answers from a table keyed by path ("/lists/a/b/items") or by path and query
    /// ("/3/list/1?api_key=k&amp;page=2"). A path-and-query key wins over a path key.
    /// </summary>
    public StubHttp(Dictionary<string, StubResponse> routes)
        : this(request => routes.TryGetValue(request.PathAndQuery, out var response) || routes.TryGetValue(request.Path, out response) ? response : null)
    {
    }

    /// <summary>Answers each request with what <paramref name="respond"/> returns; null means unexpected.</summary>
    public static StubHttp Answering(Func<StubRequest, StubResponse?> respond) => new(respond);

    /// <summary>Gets every request received, in order.</summary>
    public IReadOnlyList<StubRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>Gets the path of every request received, in order.</summary>
    public IReadOnlyList<string> Paths => [.. Requests.Select(r => r.Path)];

    /// <summary>Gets the requests the responder had no answer for.</summary>
    public IReadOnlyList<StubRequest> Unexpected
    {
        get
        {
            lock (_gate)
            {
                return [.. _unexpected];
            }
        }
    }

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in request.Headers.NonValidated)
        {
            headers[header.Key] = header.Value.ToString();
        }

        string? body = null;
        if (request.Content != null)
        {
            foreach (var header in request.Content.Headers.NonValidated)
            {
                headers[header.Key] = header.Value.ToString();
            }

            body = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }

        var recorded = new StubRequest(request.Method, request.RequestUri!, headers, body);
        var response = _respond(recorded);
        lock (_gate)
        {
            _requests.Add(recorded);
            if (response == null)
            {
                _unexpected.Add(recorded);
            }
        }

        if (response == null)
        {
            throw new UnexpectedRequestException(recorded);
        }

        var message = new HttpResponseMessage(response.Status) { Content = new StringContent(response.Body), RequestMessage = request };
        foreach (var (name, value) in response.Headers ?? new Dictionary<string, string>())
        {
            message.Headers.TryAddWithoutValidation(name, value);
        }

        return message;
    }
}

/// <summary>One request as <see cref="StubHttp"/> received it.</summary>
internal sealed record StubRequest(HttpMethod Method, Uri Uri, IReadOnlyDictionary<string, string> Headers, string? Body)
{
    public string Path => Uri.AbsolutePath;

    public string PathAndQuery => Uri.PathAndQuery;

    /// <summary>Gets the query parameter names in the order sent.</summary>
    public IReadOnlyList<string> QueryNames => [.. QueryPairs().Select(p => p.Name)];

    /// <summary>Gets a header value (case-insensitive name), or null when it was not sent.</summary>
    public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;

    /// <summary>Gets the unescaped value of the first query parameter with this exact name, or null.</summary>
    public string? Query(string name) => QueryPairs().Where(p => p.Name == name).Select(p => p.Value).FirstOrDefault();

    private IEnumerable<(string Name, string Value)> QueryPairs()
    {
        foreach (var pair in Uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=', StringComparison.Ordinal);
            yield return separator < 0
                ? (Uri.UnescapeDataString(pair), string.Empty)
                : (Uri.UnescapeDataString(pair[..separator]), Uri.UnescapeDataString(pair[(separator + 1)..]));
        }
    }
}

/// <summary>A canned response. A (status, body) tuple converts to one.</summary>
internal sealed record StubResponse(HttpStatusCode Status, string Body = "", IReadOnlyDictionary<string, string>? Headers = null)
{
    public static implicit operator StubResponse((HttpStatusCode Status, string Body) response) => new(response.Status, response.Body);
}

/// <summary>Thrown for a request the test did not expect. Deliberately not an HttpRequestException.</summary>
internal sealed class UnexpectedRequestException(StubRequest request)
    : Exception($"StubHttp has no response for {request.Method} {request.Uri}")
{
    public StubRequest Request { get; } = request;
}
