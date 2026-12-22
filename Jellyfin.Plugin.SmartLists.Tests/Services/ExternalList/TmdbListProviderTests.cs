using System.Net;
using Jellyfin.Plugin.SmartLists.Services.ExternalList;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.ExternalList;

/// <summary>
/// Issue #544: TMDB movies carry title/release_date and TV shows name/first_air_date; Missing items shows either.
/// </summary>
public class TmdbListProviderTests
{
    [Theory]
    [InlineData("Dune", null, "2021-10-22", null, "Dune", 2021)]               // movie: title + release_date
    [InlineData(null, "Severance", null, "2022-02-18", "Severance", 2022)]     // tv: name + first_air_date
    [InlineData("Movie", "Show", "1999-03-31", "2005-01-01", "Movie", 1999)]   // title and release_date preferred
    [InlineData("", "Show", "", "2005-01-01", "Show", 2005)]                   // empty values fall back
    [InlineData("X", null, "", null, "X", null)]                               // empty date
    [InlineData("X", null, "abcd-01-01", null, "X", null)]                     // not a year
    [InlineData("X", null, "202", null, "X", null)]                            // too short
    [InlineData(null, null, null, null, null, null)]
    public void GetTitleAndYear_ReadsMovieAndTvFields(
        string? title, string? name, string? releaseDate, string? firstAirDate, string? expectedTitle, int? expectedYear)
    {
        var item = new TmdbItem { Title = title, Name = name, ReleaseDate = releaseDate, FirstAirDate = firstAirDate };

        Assert.Equal((expectedTitle, expectedYear), TmdbListProvider.GetTitleAndYear(item));
    }

    // ---------------------------------------------------------------------------------
    // URL parsing
    // ---------------------------------------------------------------------------------

    [Theory]
    [InlineData("https://www.themoviedb.org/list/8136", true)]
    [InlineData("http://themoviedb.org/movie/popular", true)]
    [InlineData("https://WWW.THEMOVIEDB.ORG/tv", true)]
    [InlineData("https://themoviedb.org.evil.test/list/8136", false)]  // suffix attack
    [InlineData("https://notthemoviedb.org/list/8136", false)]         // not a subdomain
    [InlineData("https://www.tmdb.org/list/8136", false)]
    [InlineData("ftp://www.themoviedb.org/list/8136", false)]
    [InlineData("themoviedb.org/list/8136", false)]
    public void CanHandle_AcceptsOnlyTmdbHosts(string url, bool expected)
    {
        Assert.Equal(expected, new TmdbListProvider(null!, NullLogger<TmdbListProvider>.Instance).CanHandle(url));
    }

    [Theory]
    [InlineData("https://www.themoviedb.org/list/8136", "/list/8136", "UserList", ExternalListItemKind.Unknown)]
    [InlineData("https://www.themoviedb.org/list/8136-my-favourites?language=en-US", "/list/8136", "UserList", ExternalListItemKind.Unknown)]
    [InlineData("https://www.themoviedb.org/collection/10-star-wars-collection", "/collection/10", "Collection", ExternalListItemKind.Movie)]
    [InlineData("https://www.themoviedb.org/collection/10?language=de-DE", "/collection/10", "Collection", ExternalListItemKind.Movie)]
    [InlineData("https://www.themoviedb.org/trending/movie/week", "/trending/movie/week", "Paginated", ExternalListItemKind.Movie)]
    [InlineData("https://www.themoviedb.org/trending/TV/Day", "/trending/tv/day", "Paginated", ExternalListItemKind.Show)]
    [InlineData("https://www.themoviedb.org/trending/all/week", "/trending/all/week", "Paginated", ExternalListItemKind.Unknown)]
    [InlineData("https://www.themoviedb.org/movie/top-rated", "/movie/top_rated", "Paginated", ExternalListItemKind.Movie)]
    [InlineData("https://www.themoviedb.org/movie/now-playing?page=3", "/movie/now_playing", "Paginated", ExternalListItemKind.Movie)]
    [InlineData("https://www.themoviedb.org/movie/upcoming", "/movie/upcoming", "Paginated", ExternalListItemKind.Movie)]
    [InlineData("https://www.themoviedb.org/tv/airing-today", "/tv/airing_today", "Paginated", ExternalListItemKind.Show)]
    [InlineData("https://www.themoviedb.org/tv/on-the-air", "/tv/on_the_air", "Paginated", ExternalListItemKind.Show)]
    [InlineData("https://www.themoviedb.org/movie", "/movie/popular", "Paginated", ExternalListItemKind.Movie)]       // bare media page is the popular chart
    [InlineData("https://www.themoviedb.org/tv/?language=de", "/tv/popular", "Paginated", ExternalListItemKind.Show)]
    public void ResolveApiPath_MapsWebUrlsToApiPaths(string url, string apiPath, string endpointType, ExternalListItemKind itemKind)
    {
        var resolved = TmdbListProvider.ResolveApiPath(url);

        Assert.Equal((apiPath, endpointType, itemKind), (resolved.ApiPath, resolved.EndpointType.ToString(), resolved.ItemKind));
    }

    [Theory]
    [InlineData("https://www.themoviedb.org/movie/550-fight-club")]          // one movie, not a chart
    [InlineData("https://www.themoviedb.org/tv/1396-breaking-bad/season/1")]
    [InlineData("https://www.themoviedb.org/collection/10abc")]
    [InlineData("https://www.themoviedb.org/list/abc")]
    [InlineData("https://www.themoviedb.org/trending/person/week")]
    [InlineData("https://www.themoviedb.org/person/287")]
    [InlineData("https://www.themoviedb.org/u/someone/lists")]
    public void ResolveApiPath_RejectsPagesThatAreNotLists(string url)
    {
        Assert.Null(TmdbListProvider.ResolveApiPath(url).ApiPath);
    }

    // media_type decides when it is movie or tv. Any other media_type takes the endpoint's fallback kind
    // rather than being guessed from its fields; without a media_type, title means movie and name means show.
    [Theory]
    [InlineData("movie", null, null, ExternalListItemKind.Unknown, ExternalListItemKind.Movie)]
    [InlineData(" TV ", null, null, ExternalListItemKind.Unknown, ExternalListItemKind.Show)]
    [InlineData("MOVIE", null, "A name", ExternalListItemKind.Show, ExternalListItemKind.Movie)]
    [InlineData("person", "A title", null, ExternalListItemKind.Unknown, ExternalListItemKind.Unknown)]
    [InlineData("person", null, null, ExternalListItemKind.Show, ExternalListItemKind.Show)]
    [InlineData(null, "Dune", null, ExternalListItemKind.Show, ExternalListItemKind.Movie)]
    [InlineData("", null, "Severance", ExternalListItemKind.Unknown, ExternalListItemKind.Show)]
    [InlineData(null, "", "", ExternalListItemKind.Movie, ExternalListItemKind.Movie)]
    [InlineData(null, null, null, ExternalListItemKind.Unknown, ExternalListItemKind.Unknown)]
    public void GetItemKind_PrefersMediaTypeThenFallbackThenFields(
        string? mediaType, string? title, string? name, ExternalListItemKind fallback, ExternalListItemKind expected)
    {
        Assert.Equal(expected, TmdbListProvider.GetItemKind(mediaType, new TmdbItem { Title = title, Name = name }, fallback));
    }

    // ---------------------------------------------------------------------------------
    // Fetching through StubHttp. Bodies follow TmdbListResponse / TmdbPageResponse /
    // TmdbCollectionResponse; none is a captured live response. FetchListAsync reads the API key from
    // Plugin.Instance (null in tests), so the static fetch helpers it dispatches to are called directly.
    // ---------------------------------------------------------------------------------

    // With no API key configured (Plugin.Instance is null in tests) the fetch fails before any request.
    [Fact]
    public async Task FetchList_WithoutConfiguredApiKey_ThrowsBeforeAnyRequest()
    {
        var api = StubHttp.Answering(_ => null);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new TmdbListProvider(api, NullLogger<TmdbListProvider>.Instance).FetchListAsync("https://www.themoviedb.org/list/8136", CancellationToken.None));

        Assert.Contains("API key", ex.Message, StringComparison.Ordinal);
        Assert.Empty(api.Requests);
    }

    private static StubHttp Pages(string path, params string[] bodies)
        => StubHttp.Answering(r => r.Path == "/3" + path && int.TryParse(r.Query("page"), out var page) && page >= 1 && page <= bodies.Length
            ? (HttpStatusCode.OK, bodies[page - 1])
            : null);

    // A user list pages by total_pages, also past a short page. Rows without a positive id take no position;
    // a repeated id keeps its first position. The key goes only in the api_key query parameter.
    [Fact]
    public async Task FetchUserList_ReadsEveryPageInOrder()
    {
        const string key = "k+y&z";
        var api = Pages(
            "/list/8136",
            """{"items": [{"id": 550, "title": "Fight Club", "release_date": "1999-10-15", "media_type": "movie"}, {"id": 0, "title": "zero"}, {"title": "no id"}, {"id": 1396, "name": "Breaking Bad", "first_air_date": "2008-01-20", "media_type": "tv"}], "total_pages": 2}""",
            """{"items": [{"id": 550, "title": "Fight Club", "media_type": "movie"}, {"id": 1399, "name": "Game of Thrones"}], "total_pages": 2}""");
        var result = new ExternalListResult();

        await TmdbListProvider.FetchUserListAsync(api.CreateClient("TmdbList"), "/list/8136", key, result, 0, CancellationToken.None);

        Assert.Equal(["1", "2"], api.Requests.Select(r => r.Query("page")));
        Assert.All(api.Requests, r =>
        {
            Assert.Equal("api.themoviedb.org", r.Uri.Host);
            Assert.Equal(["api_key", "page"], r.QueryNames);
            Assert.Equal(key, r.Query("api_key"));
            Assert.Null(r.Header("Authorization"));
        });
        Assert.Equal(
            [new ExternalListEntry(0, ExternalListItemKind.Movie, null, "550", null, "Fight Club", 1999),
             new ExternalListEntry(1, ExternalListItemKind.Show, null, "1396", null, "Breaking Bad", 2008),
             new ExternalListEntry(2, ExternalListItemKind.Movie, null, "550", null, "Fight Club", null),
             new ExternalListEntry(3, ExternalListItemKind.Show, null, "1399", null, "Game of Thrones", null)],
            result.Entries);
        Assert.Equal(0, result.TmdbIds["550"]);
        Assert.Equal(4, result.TotalItems);
    }

    // Without total_pages a user list stops after the first page, while a chart keeps paging until a page
    // comes back empty.
    [Fact]
    public async Task FetchUserList_WithoutTotalPages_StopsAfterTheFirstPage()
    {
        var api = Pages("/list/1", """{"items": [{"id": 1, "title": "A"}]}""", """{"items": [{"id": 2, "title": "B"}]}""");

        await TmdbListProvider.FetchUserListAsync(api.CreateClient("TmdbList"), "/list/1", "k", new ExternalListResult(), 0, CancellationToken.None);

        Assert.Single(api.Requests);
    }

    [Fact]
    public async Task FetchPaginated_WithoutTotalPages_PagesUntilAnEmptyPage()
    {
        var api = Pages(
            "/movie/popular",
            """{"page": 1, "results": [{"id": 603, "title": "The Matrix"}, {"id": 1396, "name": "Breaking Bad"}]}""",
            """{"page": 2, "results": [{"id": 604, "title": "The Matrix Reloaded"}]}""",
            """{"page": 3, "results": []}""");
        var result = new ExternalListResult();

        await TmdbListProvider.FetchPaginatedAsync(api.CreateClient("TmdbList"), "/movie/popular", "k", result, 500, 0, ExternalListItemKind.Movie, CancellationToken.None);

        Assert.Equal(3, api.Requests.Count);
        Assert.Equal(
            [("603", ExternalListItemKind.Movie), ("1396", ExternalListItemKind.Show), ("604", ExternalListItemKind.Movie)],
            result.Entries.Select(e => (e.TmdbId!, e.Kind)));
        Assert.Equal(3, result.TotalItems);
    }

    [Fact]
    public async Task FetchPaginated_StopsAtTotalPagesAndAtMaxPages()
    {
        const string full = """{"results": [{"id": 1, "title": "A"}], "total_pages": 2}""";
        var byTotalPages = Pages("/tv/popular", full, full, full);
        var byMaxPages = Pages("/tv/popular", """{"results": [{"id": 1, "title": "A"}]}""", """{"results": [{"id": 2, "title": "B"}]}""", """{"results": [{"id": 3, "title": "C"}]}""");

        await TmdbListProvider.FetchPaginatedAsync(byTotalPages.CreateClient("TmdbList"), "/tv/popular", "k", new ExternalListResult(), 500, 0, ExternalListItemKind.Show, CancellationToken.None);
        await TmdbListProvider.FetchPaginatedAsync(byMaxPages.CreateClient("TmdbList"), "/tv/popular", "k", new ExternalListResult(), 2, 0, ExternalListItemKind.Show, CancellationToken.None);

        Assert.Equal(2, byTotalPages.Requests.Count);
        Assert.Equal(2, byMaxPages.Requests.Count);
    }

    [Fact]
    public async Task FetchPaginated_MaxItemsStopsAfterThePageThatReachesIt()
    {
        var api = Pages("/movie/popular", """{"results": [{"id": 1, "title": "A"}, {"id": 2, "title": "B"}, {"id": 3, "title": "C"}], "total_pages": 9}""");

        await TmdbListProvider.FetchPaginatedAsync(api.CreateClient("TmdbList"), "/movie/popular", "k", new ExternalListResult(), 500, 2, ExternalListItemKind.Movie, CancellationToken.None);

        Assert.Single(api.Requests);
    }

    // A first page that fails is a failed fetch, whichever endpoint it is. A status that is not transient
    // fails at once, without asking again.
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task FailedFirstRequest_Throws(HttpStatusCode status)
    {
        var api = StubHttp.Answering(_ => new StubResponse(status, """{"success": false, "status_code": 7, "status_message": "Invalid API key"}"""));
        var client = api.CreateClient("TmdbList");

        await Assert.ThrowsAsync<HttpRequestException>(() => TmdbListProvider.FetchUserListAsync(client, "/list/1", "k", new ExternalListResult(), 0, CancellationToken.None));
        await Assert.ThrowsAsync<HttpRequestException>(() => TmdbListProvider.FetchPaginatedAsync(client, "/movie/popular", "k", new ExternalListResult(), 500, 0, ExternalListItemKind.Movie, CancellationToken.None));
        await Assert.ThrowsAsync<HttpRequestException>(() => TmdbListProvider.FetchCollectionAsync(client, "/collection/10", "k", new ExternalListResult(), 0, CancellationToken.None));

        Assert.Equal(3, api.Requests.Count);
    }

    // A later page that fails is a failed fetch too: the pages already read are not the whole list, and
    // returning them as complete would drop the rest from the smart list.
    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task FailedLaterPage_Throws(HttpStatusCode status)
    {
        var userList = StubHttp.Answering(r => r.Query("page") == "1"
            ? new StubResponse(HttpStatusCode.OK, """{"items": [{"id": 550, "title": "Fight Club"}], "total_pages": 2}""")
            : new StubResponse(status));
        var chart = StubHttp.Answering(r => r.Query("page") == "1"
            ? new StubResponse(HttpStatusCode.OK, """{"page": 1, "results": [{"id": 603, "title": "The Matrix"}], "total_pages": 2}""")
            : new StubResponse(status));

        await Assert.ThrowsAsync<HttpRequestException>(() => TmdbListProvider.FetchUserListAsync(userList.CreateClient("TmdbList"), "/list/1", "k", new ExternalListResult(), 0, CancellationToken.None));
        await Assert.ThrowsAsync<HttpRequestException>(() => TmdbListProvider.FetchPaginatedAsync(chart.CreateClient("TmdbList"), "/movie/popular", "k", new ExternalListResult(), 500, 0, ExternalListItemKind.Movie, CancellationToken.None));

        Assert.Equal(["1", "2"], userList.Requests.Select(r => r.Query("page")));
        Assert.Equal(["1", "2"], chart.Requests.Select(r => r.Query("page")));
    }

    /// <summary>
    /// A two-page chart whose <paramref name="failingPage"/> is answered <paramref name="failures"/> times
    /// with <paramref name="status"/> and Retry-After: 0 (so a retry waits nothing) before its real page.
    /// </summary>
    private static StubHttp ChartWithTransientPage(string failingPage, HttpStatusCode status, int failures)
    {
        var failed = 0;
        return StubHttp.Answering(r =>
            r.Query("page") == failingPage && failed++ < failures
                ? new StubResponse(status, string.Empty, new Dictionary<string, string> { ["Retry-After"] = "0" })
                : r.Query("page") switch
                {
                    "1" => new StubResponse(HttpStatusCode.OK, """{"page": 1, "results": [{"id": 603, "title": "The Matrix"}], "total_pages": 2}"""),
                    "2" => new StubResponse(HttpStatusCode.OK, """{"page": 2, "results": [{"id": 604, "title": "The Matrix Reloaded"}], "total_pages": 2}"""),
                    _ => null,
                });
    }

    private static Task FetchChart(StubHttp api, ExternalListResult result)
        => TmdbListProvider.FetchPaginatedAsync(api.CreateClient("TmdbList"), "/movie/popular", "k", result, 500, 0, ExternalListItemKind.Movie, CancellationToken.None);

    // A page answered with a transient status (rate limited, or the service briefly unavailable) is asked
    // for once more: one such answer no longer fails a chart crawl of up to 500 pages.
    [Theory]
    [InlineData("1", HttpStatusCode.ServiceUnavailable, new[] { "1", "1", "2" })]
    [InlineData("1", HttpStatusCode.TooManyRequests, new[] { "1", "1", "2" })]
    [InlineData("2", HttpStatusCode.ServiceUnavailable, new[] { "1", "2", "2" })]
    [InlineData("2", HttpStatusCode.TooManyRequests, new[] { "1", "2", "2" })]
    [InlineData("2", HttpStatusCode.BadGateway, new[] { "1", "2", "2" })]
    [InlineData("2", HttpStatusCode.GatewayTimeout, new[] { "1", "2", "2" })]
    public async Task TransientPage_IsAskedForOnceMore(string failingPage, HttpStatusCode status, string[] expectedPages)
    {
        var api = ChartWithTransientPage(failingPage, status, failures: 1);
        var result = new ExternalListResult();

        await FetchChart(api, result);

        Assert.Equal(expectedPages, api.Requests.Select(r => r.Query("page")));
        Assert.Equal(["603", "604"], result.Entries.Select(e => e.TmdbId));
    }

    // Only once: a page that answers a transient status again fails the fetch as before.
    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task TransientPageTwice_Throws(HttpStatusCode status)
    {
        var api = ChartWithTransientPage("2", status, failures: 2);

        await Assert.ThrowsAsync<HttpRequestException>(() => FetchChart(api, new ExternalListResult()));

        Assert.Equal(["1", "2", "2"], api.Requests.Select(r => r.Query("page")));
    }

    // A 200 answer without its items, results or parts array is not an empty list, whichever endpoint it is.
    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    public async Task FirstAnswerWithoutItsArray_Throws(string body)
    {
        var client = StubHttp.Answering(_ => (HttpStatusCode.OK, body)).CreateClient("TmdbList");

        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => TmdbListProvider.FetchUserListAsync(client, "/list/1", "k", new ExternalListResult(), 0, CancellationToken.None));
        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => TmdbListProvider.FetchPaginatedAsync(client, "/movie/popular", "k", new ExternalListResult(), 500, 0, ExternalListItemKind.Movie, CancellationToken.None));
        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => TmdbListProvider.FetchCollectionAsync(client, "/collection/10", "k", new ExternalListResult(), 0, CancellationToken.None));
    }

    // On a later page it used to end the list early, returning the pages before it as the whole list.
    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    public async Task LaterPageWithoutItsArray_Throws(string body)
    {
        var userList = StubHttp.Answering(r => r.Query("page") == "1"
            ? new StubResponse(HttpStatusCode.OK, """{"items": [{"id": 550, "title": "Fight Club"}], "total_pages": 2}""")
            : new StubResponse(HttpStatusCode.OK, body));
        var chart = StubHttp.Answering(r => r.Query("page") == "1"
            ? new StubResponse(HttpStatusCode.OK, """{"page": 1, "results": [{"id": 603, "title": "The Matrix"}], "total_pages": 2}""")
            : new StubResponse(HttpStatusCode.OK, body));

        var ex = await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => TmdbListProvider.FetchUserListAsync(userList.CreateClient("TmdbList"), "/list/1", "k", new ExternalListResult(), 0, CancellationToken.None));
        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => TmdbListProvider.FetchPaginatedAsync(chart.CreateClient("TmdbList"), "/movie/popular", "k", new ExternalListResult(), 500, 0, ExternalListItemKind.Movie, CancellationToken.None));

        Assert.Contains("TMDB", ex.Message, StringComparison.Ordinal);
        Assert.Equal(["1", "2"], userList.Requests.Select(r => r.Query("page")));
        Assert.Equal(["1", "2"], chart.Requests.Select(r => r.Query("page")));
    }

    // A list TMDB returns with no items is an empty result, not a failure.
    [Fact]
    public async Task FetchUserList_EmptyList_IsAnEmptyResult()
    {
        var api = Pages("/list/1", """{"items": [], "total_pages": 1, "total_results": 0}""");
        var result = new ExternalListResult();

        await TmdbListProvider.FetchUserListAsync(api.CreateClient("TmdbList"), "/list/1", "k", result, 0, CancellationToken.None);

        Assert.Equal(0, result.TotalItems);
        Assert.Empty(result.Entries);
    }

    [Fact]
    public async Task UnreadableFirstPage_Throws()
    {
        var api = StubHttp.Answering(_ => (HttpStatusCode.OK, "<html>Bad Gateway</html>"));

        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(
            () => TmdbListProvider.FetchUserListAsync(api.CreateClient("TmdbList"), "/list/1", "k", new ExternalListResult(), 0, CancellationToken.None));
    }

    // A collection is one request with no page parameter; its parts are movies in the order given.
    // TotalItems counts every valid part, also when maxItems keeps fewer.
    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 1)]
    public async Task FetchCollection_ReadsPartsAsMoviesInOrder(int maxItems, int expectedEntries)
    {
        var api = new StubHttp(new()
        {
            ["/3/collection/10"] = (HttpStatusCode.OK, """{"id": 10, "name": "Star Wars Collection", "parts": [{"id": 11, "title": "Star Wars", "release_date": "1977-05-25", "media_type": "tv"}, {"id": 0, "title": "zero"}, {"id": 1891, "title": "The Empire Strikes Back", "release_date": "1980-05-20"}]}"""),
        });
        var result = new ExternalListResult();

        await TmdbListProvider.FetchCollectionAsync(api.CreateClient("TmdbList"), "/collection/10", "k", result, maxItems, CancellationToken.None);

        Assert.Equal(["api_key"], Assert.Single(api.Requests).QueryNames);
        Assert.Equal(
            new[] { new ExternalListEntry(0, ExternalListItemKind.Movie, null, "11", null, "Star Wars", 1977), new ExternalListEntry(1, ExternalListItemKind.Movie, null, "1891", null, "The Empire Strikes Back", 1980) }.Take(expectedEntries),
            result.Entries);
        Assert.Equal(2, result.TotalItems);
    }
}
