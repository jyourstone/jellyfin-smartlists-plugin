using System.Net;
using Jellyfin.Plugin.SmartLists.Services.ExternalList;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.ExternalList;

/// <summary>
/// Issue #544: Trakt items record the title and year of the wrapped (or bare) media for Missing items.
/// </summary>
public class TraktListProviderTests
{
    private static ExternalListEntry AddSingle(TraktListItem item)
    {
        var result = new ExternalListResult();
        var position = 0;

        TraktListProvider.AddItemIds(item, result, ref position);

        Assert.Equal(1, position);
        return Assert.Single(result.Entries);
    }

    [Fact]
    public void MovieWrapper_RecordsMovieKindTitleAndYear()
    {
        var entry = AddSingle(new TraktListItem
        {
            Movie = new TraktMedia { Title = "Inception", Year = 2010, Ids = new TraktIds { Imdb = "tt1375666", Tmdb = 27205 } },
        });

        Assert.Equal(new ExternalListEntry(0, ExternalListItemKind.Movie, "tt1375666", "27205", null, "Inception", 2010), entry);
    }

    [Fact]
    public void EpisodeWrapper_WinsOverItsShow()
    {
        var entry = AddSingle(new TraktListItem
        {
            Episode = new TraktMedia { Title = "Pilot", Ids = new TraktIds { Tvdb = 349232 } },
            Show = new TraktMedia { Title = "Breaking Bad", Year = 2008, Ids = new TraktIds { Tvdb = 81189 } },
        });

        Assert.Equal(new ExternalListEntry(0, ExternalListItemKind.Episode, null, null, "349232", "Pilot", null), entry);
    }

    [Fact]
    public void DirectItem_IsUnknownWithItsOwnTitleAndYear()
    {
        // /movies/popular returns bare {title, year, ids} objects.
        var entry = AddSingle(new TraktListItem
        {
            Title = "Dune",
            Year = 2021,
            Ids = new TraktIds { Imdb = "tt1160419", Tmdb = 438631 },
        });

        Assert.Equal(new ExternalListEntry(0, ExternalListItemKind.Unknown, "tt1160419", "438631", null, "Dune", 2021), entry);
    }

    // ---------------------------------------------------------------------------------
    // URL handling and failure messages. The public fetch reads the client ID from Plugin.Instance,
    // which is null in tests, so only its refusal without one is reachable through it; the paging
    // loop is reached through the internal overload that takes the client ID.
    // ---------------------------------------------------------------------------------

    [Theory]
    [InlineData("https://trakt.tv/users/u/lists/l", true)]
    [InlineData("http://www.trakt.tv/movies/trending", true)]
    [InlineData("https://TRAKT.TV/shows/popular", true)]
    [InlineData("https://app.trakt.tv/users/u/watchlist", true)]
    [InlineData("https://trakt.tv.evil.test/users/u/lists/l", false)]  // suffix attack
    [InlineData("https://nottrakt.tv/users/u/lists/l", false)]         // not a subdomain
    [InlineData("ftp://trakt.tv/users/u/lists/l", false)]
    [InlineData("trakt.tv/users/u/lists/l", false)]
    [InlineData("", false)]
    public void CanHandle_AcceptsOnlyTraktHosts(string url, bool expected)
    {
        Assert.Equal(expected, new TraktListProvider(null!, NullLogger<TraktListProvider>.Instance).CanHandle(url));
    }

    [Fact]
    public async Task FetchList_WithoutConfiguredClientId_ThrowsBeforeAnyRequest()
    {
        var api = StubHttp.Answering(_ => null);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new TraktListProvider(api, NullLogger<TraktListProvider>.Instance).FetchListAsync("https://trakt.tv/users/u/lists/l", CancellationToken.None));

        Assert.Contains("client ID", ex.Message, StringComparison.Ordinal);
        Assert.Empty(api.Requests);
    }

    [Theory]
    [InlineData("https://trakt.tv/users/sean/lists/star-wars-in-order", "/users/sean/lists/star-wars-in-order/items")]
    [InlineData("https://trakt.tv/users/sean/lists/star-wars-in-order/?sort=rank,asc", "/users/sean/lists/star-wars-in-order/items")]
    [InlineData("https://trakt.tv/users/sean/lists/123456?display=movie", "/users/sean/lists/123456/items")]
    [InlineData("https://trakt.tv/users/sean/lists/watchlist", "/users/sean/lists/watchlist/items")]   // a list named watchlist is still a list
    [InlineData("https://trakt.tv/users/sean/watchlist", "/users/sean/watchlist")]
    [InlineData("https://trakt.tv/users/sean/watchlist?type=movies", "/users/sean/watchlist")]
    [InlineData("https://trakt.tv/movies/trending", "/movies/trending")]
    [InlineData("https://trakt.tv/SHOWS/Popular", "/shows/popular")]
    [InlineData("https://trakt.tv/movies/watched", "/movies/watched/weekly")]
    [InlineData("https://trakt.tv/shows/played", "/shows/played/weekly")]
    [InlineData("https://trakt.tv/shows/collected", "/shows/collected/weekly")]
    [InlineData("https://trakt.tv/movies/anticipated", "/movies/anticipated")]
    [InlineData("https://trakt.tv/movies/boxoffice", "/movies/boxoffice")]
    [InlineData("https://trakt.tv/shows/boxoffice", null)]                  // box office is movies only
    [InlineData("https://trakt.tv/movies/recommended", null)]
    [InlineData("https://trakt.tv/users/sean/lists", null)]                 // the user's list index, not a list
    [InlineData("https://trakt.tv/movies/tron-legacy-2010", null)]          // one movie
    public void ResolveApiPath_MapsWebUrlsToApiPaths(string url, string? expected)
    {
        Assert.Equal(expected, TraktListProvider.ResolveApiPath(url));
    }

    // Trakt answers a rejected client ID with 403 and a VIP-only endpoint with 426; the message names the fix.
    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "Trakt rejected the client ID")]
    [InlineData(HttpStatusCode.UpgradeRequired, "This Trakt endpoint (/users/u/lists/l/items) requires a Trakt VIP subscription.")]
    [InlineData(HttpStatusCode.NotFound, "Trakt API returned NotFound for /users/u/lists/l/items")]
    [InlineData(HttpStatusCode.Unauthorized, "Trakt API returned Unauthorized for /users/u/lists/l/items")]
    public void DescribeFailure_NamesWhatToFix(HttpStatusCode status, string expected)
    {
        Assert.Contains(expected, TraktListProvider.DescribeFailure(status, "/users/u/lists/l/items"), StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------
    // The paging loop through StubHttp. Bodies follow TraktListItem (list items wrap the media
    // under "movie"/"show"/"episode"); none is a captured live response.
    // ---------------------------------------------------------------------------------

    private const string ItemsPath = "/users/u/lists/l/items";

    private static Task<ExternalListResult> Fetch(StubHttp api)
        => new TraktListProvider(api, NullLogger<TraktListProvider>.Instance).FetchListAsync("https://trakt.tv/users/u/lists/l", "client-id", 0, CancellationToken.None);

    private static string Movie(string imdbId)
        => "{\"type\":\"movie\",\"movie\":{\"title\":\"T\",\"year\":2010,\"ids\":{\"imdb\":\"" + imdbId + "\"}}}";

    private static StubResponse Page(int pageCount, params string[] items)
        => new(HttpStatusCode.OK, "[" + string.Join(",", items) + "]", new Dictionary<string, string> { ["X-Pagination-Page-Count"] = pageCount.ToString(System.Globalization.CultureInfo.InvariantCulture) });

    // Pages follow X-Pagination-Page-Count, each request carrying the client ID.
    [Fact]
    public async Task FetchList_ReadsEveryPageInOrder()
    {
        var api = StubHttp.Answering(r => r.Path != ItemsPath ? null : r.Query("page") switch
        {
            "1" => Page(2, Movie("tt1"), Movie("tt2")),
            "2" => Page(2, Movie("tt3")),
            _ => null,
        });

        var result = await Fetch(api);

        Assert.All(api.Requests, r => Assert.Equal("client-id", r.Header("trakt-api-key")));
        Assert.Equal(["tt1", "tt2", "tt3"], result.Entries.Select(e => e.ImdbId));
        Assert.Equal(3, result.TotalItems);
        Assert.True(result.IsComplete);
    }

    // A list Trakt returns with no items is an empty result.
    [Fact]
    public async Task FetchList_EmptyList_IsAnEmptyResult()
    {
        var api = new StubHttp(new() { [ItemsPath] = (HttpStatusCode.OK, "[]") });

        var result = await Fetch(api);

        Assert.Single(api.Requests);
        Assert.Equal(0, result.TotalItems);
        Assert.True(result.IsComplete);
    }

    // A later page that fails fails the whole fetch: the pages already read are not the whole list. A status
    // that is not transient fails at once, without asking again.
    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task FetchList_FailedLaterPage_Throws(HttpStatusCode status)
    {
        var api = StubHttp.Answering(r => r.Path != ItemsPath ? null : r.Query("page") == "1" ? Page(2, Movie("tt1")) : new StubResponse(status));

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api));

        Assert.Equal(2, api.Requests.Count);
    }

    /// <summary>
    /// A two-page list whose <paramref name="failingPage"/> is answered <paramref name="failures"/> times
    /// with <paramref name="status"/> and Retry-After: 0 (so a retry waits nothing) before its real page.
    /// </summary>
    private static StubHttp ListWithTransientPage(string failingPage, HttpStatusCode status, int failures)
    {
        var failed = 0;
        return StubHttp.Answering(r =>
            r.Path != ItemsPath ? null
            : r.Query("page") == failingPage && failed++ < failures
                ? new StubResponse(status, string.Empty, new Dictionary<string, string> { ["Retry-After"] = "0" })
                : r.Query("page") switch
                {
                    "1" => Page(2, Movie("tt1")),
                    "2" => Page(2, Movie("tt2")),
                    _ => null,
                });
    }

    // A page answered with a transient status (rate limited, or the service briefly unavailable) is asked
    // for once more, each time with the client ID: one such answer no longer fails a long chart crawl.
    [Theory]
    [InlineData("1", HttpStatusCode.ServiceUnavailable, new[] { "1", "1", "2" })]
    [InlineData("1", HttpStatusCode.TooManyRequests, new[] { "1", "1", "2" })]
    [InlineData("2", HttpStatusCode.ServiceUnavailable, new[] { "1", "2", "2" })]
    [InlineData("2", HttpStatusCode.TooManyRequests, new[] { "1", "2", "2" })]
    [InlineData("2", HttpStatusCode.BadGateway, new[] { "1", "2", "2" })]
    [InlineData("2", HttpStatusCode.GatewayTimeout, new[] { "1", "2", "2" })]
    public async Task FetchList_TransientPage_IsAskedForOnceMore(string failingPage, HttpStatusCode status, string[] expectedPages)
    {
        var api = ListWithTransientPage(failingPage, status, failures: 1);

        var result = await Fetch(api);

        Assert.Equal(expectedPages, api.Requests.Select(r => r.Query("page")));
        Assert.All(api.Requests, r => Assert.Equal("client-id", r.Header("trakt-api-key")));
        Assert.Equal(["tt1", "tt2"], result.Entries.Select(e => e.ImdbId));
        Assert.True(result.IsComplete);
    }

    // Only once: a page that answers a transient status again fails the fetch as before.
    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task FetchList_TransientPageTwice_Throws(HttpStatusCode status)
    {
        var api = ListWithTransientPage("2", status, failures: 2);

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api));

        Assert.Equal(["1", "2", "2"], api.Requests.Select(r => r.Query("page")));
    }

    // A 200 page that is not the expected JSON (an HTML error or challenge page, or a null body with no
    // list in it) fails the fetch, on the first page or a later one, instead of reading as an empty or
    // shortened list.
    [Theory]
    [InlineData("<html>Bad Gateway</html>", false)]
    [InlineData("<html>Bad Gateway</html>", true)]
    [InlineData("null", false)]
    [InlineData("null", true)]
    public async Task FetchList_UnreadablePage_Throws(string body, bool onLaterPage)
    {
        var unreadable = new StubResponse(HttpStatusCode.OK, body);
        var api = StubHttp.Answering(r => r.Path != ItemsPath ? null : onLaterPage && r.Query("page") == "1" ? Page(2, Movie("tt1")) : unreadable);

        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => Fetch(api));

        Assert.Equal(onLaterPage ? 2 : 1, api.Requests.Count);
    }
}
