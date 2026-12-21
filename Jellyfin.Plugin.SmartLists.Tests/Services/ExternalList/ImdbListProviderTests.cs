using System.Net;
using System.Text.Json;
using Jellyfin.Plugin.SmartLists.Services.ExternalList;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.ExternalList;

/// <summary>
/// Issue #544: ReadTitleAndYear returns nulls for missing or null parts rather than failing the list fetch.
/// </summary>
public class ImdbListProviderTests
{
    [Theory]
    [InlineData("""{"id":"tt1160419","titleText":{"text":"Dune"},"releaseYear":{"year":2021}}""", "Dune", 2021)]
    [InlineData("""{"id":"tt1160419","releaseYear":{"year":2021}}""", null, 2021)]                          // missing titleText
    [InlineData("""{"id":"tt1160419","titleText":{"text":"Dune"},"releaseYear":null}""", "Dune", null)]      // null releaseYear
    [InlineData("""{"id":"tt1160419","titleText":{"text":"Dune"},"releaseYear":{"year":null}}""", "Dune", null)] // null year
    [InlineData("""{"id":"tt1160419","titleText":null,"releaseYear":{"year":"2021"}}""", null, null)]      // null / wrong types
    [InlineData("""{"id":"tt1160419","titleText":{"text":null}}""", null, null)]
    public void ReadTitleAndYear_ReturnsNullsForMissingParts(string json, string? expectedTitle, int? expectedYear)
    {
        using var document = JsonDocument.Parse(json);

        Assert.Equal((expectedTitle, expectedYear), ImdbListProvider.ReadTitleAndYear(document.RootElement));
    }

    [Theory]
    [InlineData("""{"titleType":{"id":"movie","canHaveEpisodes":false}}""", ExternalListItemKind.Movie)]
    [InlineData("""{"titleType":{"id":"tvMovie","canHaveEpisodes":false}}""", ExternalListItemKind.Movie)]
    [InlineData("""{"titleType":{"id":"tvSeries","canHaveEpisodes":true}}""", ExternalListItemKind.Show)]
    [InlineData("""{"titleType":{"id":"tvMiniSeries","canHaveEpisodes":true}}""", ExternalListItemKind.Show)]
    [InlineData("""{"titleType":{"id":"tvEpisode","canHaveEpisodes":false}}""", ExternalListItemKind.Episode)]
    [InlineData("""{"titleType":{"id":"videoGame","canHaveEpisodes":false}}""", ExternalListItemKind.Unknown)]
    [InlineData("""{"titleType":null}""", ExternalListItemKind.Unknown)]
    [InlineData("""{"id":"tt1160419"}""", ExternalListItemKind.Unknown)]
    public void ReadKind_MapsTitleType(string json, ExternalListItemKind expected)
    {
        using var document = JsonDocument.Parse(json);

        Assert.Equal(expected, ImdbListProvider.ReadKind(document.RootElement));
    }

    // The IMDb title type is display-only: a library item Jellyfin doesn't class as a movie (a Video in a
    // mixed library) must still match an IMDb entry typed Movie, in rule matching and in Missing items.
    [Fact]
    public void DisplayKind_ShowsInEntriesButDoesNotNarrowMatching()
    {
        var result = new ExternalListResult();
        result.AddProviderIds(ExternalListItemKind.Unknown, "tt0111161", (string?)null, null, 0, "The Shawshank Redemption", 1994, ExternalListItemKind.Movie);

        Assert.Equal(ExternalListItemKind.Movie, Assert.Single(result.Entries).Kind);
        Assert.True(result.TryGetPosition(ExternalListItemKind.Unknown, "tt0111161", null, null, out var position));
        Assert.Equal(0, position);

        var (missing, total) = MissingItemsCalculator.Compute(result, [new LibraryItemIds(ExternalListItemKind.Unknown, "tt0111161", null, null)]);
        Assert.Empty(missing);
        Assert.Equal(1, total);
    }

    // ---------------------------------------------------------------------------------
    // Fetching through StubHttp. IMDb is one GraphQL endpoint, so the stub answers by the query in the
    // POST body. Response bodies are written from the fields ImdbListProvider reads
    // (data.chartTitles / data.list.items / data.advancedTitleSearch / data.titles, edges, pageInfo);
    // none is a captured live response.
    // ---------------------------------------------------------------------------------

    private const string Endpoint = "https://caching.graphql.imdb.com/";

    private static string QueryOf(StubRequest request)
    {
        using var body = JsonDocument.Parse(request.Body!);
        return body.RootElement.GetProperty("query").GetString()!;
    }

    /// <summary>A GraphQL endpoint answering by query text; an unknown query or another URL is unexpected.</summary>
    private static StubHttp GraphQl(Func<string, StubResponse?> answer)
        => StubHttp.Answering(r => r.Method == HttpMethod.Post && r.Uri.AbsoluteUri == Endpoint ? answer(QueryOf(r)) : null);

    private static Task<ExternalListResult> Fetch(StubHttp api, string url, int maxItems = 0)
        => new ImdbListProvider(api, NullLogger<ImdbListProvider>.Instance).FetchListAsync(url, CancellationToken.None, maxItems);

    private static string ChartPage(string edges, bool hasNextPage, string? endCursor = null)
        => "{\"data\":{\"chartTitles\":{\"edges\":[" + edges + "],\"pageInfo\":{\"hasNextPage\":" + (hasNextPage ? "true" : "false")
            + ",\"endCursor\":" + (endCursor == null ? "null" : "\"" + endCursor + "\"") + "}}}}";

    private static string Node(string id, string? title = null, string? typeId = null, bool episodes = false)
        => "{\"node\":{\"id\":\"" + id + "\""
            + (title == null ? string.Empty : ",\"titleText\":{\"text\":\"" + title + "\"}")
            + (typeId == null ? string.Empty : ",\"titleType\":{\"id\":\"" + typeId + "\",\"canHaveEpisodes\":" + (episodes ? "true" : "false") + "}")
            + "}}";

    [Theory]
    [InlineData("https://www.imdb.com/list/ls000000001/", true)]
    [InlineData("https://m.imdb.com/chart/top/", true)]
    [InlineData("http://IMDB.com/chart/top/", true)]
    [InlineData("https://imdb.com.evil.test/chart/top/", false)]  // suffix attack
    [InlineData("https://fakeimdb.com/chart/top/", false)]        // not a subdomain
    [InlineData("ftp://www.imdb.com/chart/top/", false)]
    [InlineData("www.imdb.com/chart/top/", false)]
    [InlineData("", false)]
    public void CanHandle_AcceptsOnlyImdbHosts(string url, bool expected)
    {
        Assert.Equal(expected, new ImdbListProvider(null!, NullLogger<ImdbListProvider>.Instance).CanHandle(url));
    }

    // Anything that is not a list, chart or event page is refused before a request is made.
    [Theory]
    [InlineData("https://www.imdb.com/title/tt0111161/")]
    [InlineData("https://www.imdb.com/list/abc/")]                     // list id must be ls + digits
    [InlineData("https://www.imdb.com/event/ev0000003/22/1/")]         // year must have four digits
    [InlineData("https://www.imdb.com/user/ur0000001/watchlist")]
    [InlineData("https://www.imdb.com/chart/boxoffice/")]              // a chart IMDb has but the provider does not map
    public async Task FetchList_UnsupportedUrl_ThrowsWithoutARequest(string url)
    {
        var api = GraphQl(_ => null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Fetch(api, url));

        Assert.Empty(api.Requests);
    }

    // The POST carries the query as JSON and the headers IMDb's edge requires (Referer or
    // x-imdb-client-name, else 403), with the default browser User-Agent when no override is set.
    [Fact]
    public async Task FetchList_SendsGraphQlPostWithTheRequiredHeaders()
    {
        var api = GraphQl(_ => (HttpStatusCode.OK, ChartPage(string.Empty, hasNextPage: false)));

        await Fetch(api, "https://www.imdb.com/chart/top/");

        var request = Assert.Single(api.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.StartsWith("application/json", request.Header("Content-Type"), StringComparison.Ordinal);
        Assert.Equal("https://www.imdb.com/", request.Header("Referer"));
        Assert.Equal("jellyfin-smartlists", request.Header("x-imdb-client-name"));
        Assert.StartsWith("Mozilla/5.0 (Windows NT 10.0; Win64; x64)", request.Header("User-Agent"), StringComparison.Ordinal);
        Assert.Null(request.Header("Authorization"));
        Assert.Contains("chartTitles(chart:{chartType:TOP_RATED_MOVIES},first:250)", QueryOf(request), StringComparison.Ordinal);
    }

    // Chart slugs map to IMDb chart types whatever their case; the URL's query string is ignored.
    [Theory]
    [InlineData("https://www.imdb.com/chart/TopTV/", "TOP_RATED_TV_SHOWS")]
    [InlineData("https://www.imdb.com/chart/moviemeter/?ref_=nv_mv_mpm", "MOST_POPULAR_MOVIES")]
    [InlineData("https://www.imdb.com/chart/tvmeter", "MOST_POPULAR_TV_SHOWS")]
    [InlineData("https://www.imdb.com/chart/bottom/", "LOWEST_RATED_MOVIES")]
    [InlineData("https://www.imdb.com/chart/top-english-movies/", "TOP_RATED_ENGLISH_MOVIES")]
    public async Task FetchList_Chart_AsksForTheMappedChartType(string url, string chartType)
    {
        var api = GraphQl(_ => (HttpStatusCode.OK, ChartPage(string.Empty, hasNextPage: false)));

        await Fetch(api, url);

        Assert.Contains("chartType:" + chartType + "}", QueryOf(Assert.Single(api.Requests)), StringComparison.Ordinal);
    }

    // Pages follow endCursor. Rows without an id take no position, a repeated id keeps its first
    // position, and the title type only labels the entry: matching stays type-agnostic.
    [Fact]
    public async Task FetchList_Chart_PagesThroughEndCursorInOrder()
    {
        var page1 = ChartPage(
            Node("tt0111161", "The Shawshank Redemption", "movie") + ",{\"node\":{\"id\":\"\"}},{\"node\":{\"id\":null}},"
            + Node("tt0903747", "Breaking Bad", "tvSeries", episodes: true),
            hasNextPage: true,
            endCursor: "c1");
        var page2 = ChartPage(Node("tt0111161", "The Shawshank Redemption", "movie") + "," + Node("tt0068646"), hasNextPage: false);
        var api = GraphQl(query => query.Contains("after:\"c1\"", StringComparison.Ordinal) ? (HttpStatusCode.OK, page2)
            : query.Contains("after:", StringComparison.Ordinal) ? null
            : (HttpStatusCode.OK, page1));

        var result = await Fetch(api, "https://www.imdb.com/chart/top/");

        Assert.Equal(2, api.Requests.Count);
        Assert.Equal(
            [(0, "tt0111161", ExternalListItemKind.Movie), (1, "tt0903747", ExternalListItemKind.Show), (2, "tt0111161", ExternalListItemKind.Movie), (3, "tt0068646", ExternalListItemKind.Unknown)],
            result.Entries.Select(e => (e.Position, e.ImdbId!, e.Kind)));
        Assert.Equal(0, result.ImdbIds["tt0111161"]);
        Assert.True(result.TryGetPosition(ExternalListItemKind.Movie, "tt0903747", null, null, out var showPosition));
        Assert.Equal(1, showPosition);
        Assert.Equal(3, result.TotalItems);  // distinct ids
        Assert.True(result.IsComplete);
    }

    // A page that claims more but brings nothing ends paging rather than asking again forever.
    [Fact]
    public async Task FetchList_Chart_EmptyPageWithHasNextPage_StopsPaging()
    {
        var api = GraphQl(_ => (HttpStatusCode.OK, ChartPage(string.Empty, hasNextPage: true, endCursor: "c1")));

        await Fetch(api, "https://www.imdb.com/chart/top/");

        Assert.Single(api.Requests);
    }

    [Fact]
    public async Task FetchList_Chart_MaxItemsLimitsTheRequestAndMarksThePartialResult()
    {
        var api = GraphQl(_ => (HttpStatusCode.OK, ChartPage(Node("tt1") + "," + Node("tt2"), hasNextPage: true, endCursor: "c1")));

        var result = await Fetch(api, "https://www.imdb.com/chart/top/", maxItems: 2);

        Assert.Contains(",first:2)", QueryOf(Assert.Single(api.Requests)), StringComparison.Ordinal);
        Assert.False(result.IsComplete);
    }

    // Every failure is thrown, on the first page or a later one: an empty or half list would replace
    // the smart list's contents.
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task FetchList_ErrorStatus_Throws(HttpStatusCode status)
    {
        var api = GraphQl(_ => (status, string.Empty));

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://www.imdb.com/list/ls000000001/"));
    }

    [Fact]
    public async Task FetchList_ErrorStatusOnALaterPage_Throws()
    {
        var api = GraphQl(query => query.Contains("after:", StringComparison.Ordinal)
            ? (HttpStatusCode.ServiceUnavailable, string.Empty)
            : (HttpStatusCode.OK, ChartPage(Node("tt1"), hasNextPage: true, endCursor: "c1")));

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://www.imdb.com/chart/top/"));

        Assert.Equal(2, api.Requests.Count);
    }

    // GraphQL reports errors in a 200 response; the first message is surfaced.
    [Fact]
    public async Task FetchList_GraphQlErrors_ThrowWithTheMessage()
    {
        var api = GraphQl(_ => (HttpStatusCode.OK, """{"errors":[{"message":"Rate limit hit"},{"message":"second"}],"data":null}"""));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://www.imdb.com/chart/top/"));

        Assert.Contains("Rate limit hit", ex.Message, StringComparison.Ordinal);
    }

    // An empty errors array is not an error.
    [Fact]
    public async Task FetchList_EmptyErrorsArray_IsReadAsData()
    {
        var api = GraphQl(_ => (HttpStatusCode.OK, ChartPage(Node("tt1"), hasNextPage: false).Insert(1, "\"errors\":[],")));

        var result = await Fetch(api, "https://www.imdb.com/chart/top/");

        Assert.Equal("tt1", Assert.Single(result.Entries).ImdbId);
    }

    // A body that is not the expected JSON fails the fetch rather than reading as an empty list.
    [Theory]
    [InlineData("<html>Service Unavailable</html>")]
    [InlineData("""{"data":null}""")]
    [InlineData("""{"data":{"chartTitles":{"edges":null}}}""")]
    public async Task FetchList_UnreadableBody_Throws(string body)
    {
        var api = GraphQl(_ => (HttpStatusCode.OK, body));

        var error = await Assert.ThrowsAnyAsync<Exception>(() => Fetch(api, "https://www.imdb.com/chart/top/"));

        // The body was fetched and could not be read: not the fake refusing a request it did not expect
        Assert.IsNotType<UnexpectedRequestException>(error);
        Assert.Single(api.Requests);
    }

    // A user list skips rows that are not titles (the "... on Title" fragment leaves them empty) and
    // null rows, and pages through endCursor.
    [Fact]
    public async Task FetchList_UserList_ReadsTitleRowsAcrossPages()
    {
        const string page1 = """
            {"data":{"list":{"items":{"edges":[
              {"node":{"item":{"id":"tt1160419","titleText":{"text":"Dune"},"releaseYear":{"year":2021},"titleType":{"id":"movie","canHaveEpisodes":false}}}},
              {"node":{"item":null}},
              {"node":{"item":{}}},
              {"node":{"item":{"id":"tt0903747","titleType":{"id":"tvSeries","canHaveEpisodes":true}}}}
            ],"pageInfo":{"hasNextPage":true,"endCursor":"p2"}}}}}
            """;
        const string page2 = """
            {"data":{"list":{"items":{"edges":[
              {"node":{"item":{"id":"tt0959621","titleType":{"id":"tvEpisode","canHaveEpisodes":false}}}}
            ],"pageInfo":{"hasNextPage":false,"endCursor":null}}}}}
            """;
        var api = GraphQl(query => !query.Contains("list(id:\"ls000000001\")", StringComparison.Ordinal) ? null
            : query.Contains("after:\"p2\"", StringComparison.Ordinal) ? (HttpStatusCode.OK, page2)
            : (HttpStatusCode.OK, page1));

        var result = await Fetch(api, "https://www.imdb.com/list/ls000000001/?sort=list_order,asc");

        Assert.Equal(2, api.Requests.Count);
        Assert.Equal(
            [new ExternalListEntry(0, ExternalListItemKind.Movie, "tt1160419", null, null, "Dune", 2021),
             new ExternalListEntry(1, ExternalListItemKind.Show, "tt0903747", null, null, null, null),
             new ExternalListEntry(2, ExternalListItemKind.Episode, "tt0959621", null, null, null, null)],
            result.Entries);
        Assert.Equal(3, result.TotalItems);
    }

    // IMDb answers a private or deleted list, or a wrong id, with "list": null. That is a failed fetch, not
    // an empty list, on the first page or a later one.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FetchList_UserListNotReturned_Throws(bool onLaterPage)
    {
        const string page1 = """{"data":{"list":{"items":{"edges":[{"node":{"item":{"id":"tt1160419"}}}],"pageInfo":{"hasNextPage":true,"endCursor":"p2"}}}}}""";
        const string noList = """{"data":{"list":null}}""";
        var api = GraphQl(query => (HttpStatusCode.OK, onLaterPage && !query.Contains("after:\"p2\"", StringComparison.Ordinal) ? page1 : noList));

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://www.imdb.com/list/ls000000001/"));

        Assert.Equal(onLaterPage ? 2 : 1, api.Requests.Count);
    }

    // A list that exists but holds no titles is an empty result.
    [Fact]
    public async Task FetchList_UserListWithoutItems_IsAnEmptyResult()
    {
        var api = GraphQl(_ => (HttpStatusCode.OK, """{"data":{"list":{"items":{"edges":[],"pageInfo":{"hasNextPage":false,"endCursor":null}}}}}"""));

        var result = await Fetch(api, "https://www.imdb.com/list/ls000000001/");

        Assert.Equal(0, result.TotalItems);
        Assert.True(result.IsComplete);
    }

    private static string SearchPage(IEnumerable<string> ids, bool hasNextPage, string? endCursor = null)
        => "{\"data\":{\"advancedTitleSearch\":{\"edges\":["
            + string.Join(",", ids.Select(id => "{\"node\":{\"title\":{\"id\":\"" + id + "\"}}}"))
            + "],\"pageInfo\":{\"hasNextPage\":" + (hasNextPage ? "true" : "false")
            + ",\"endCursor\":" + (endCursor == null ? "null" : "\"" + endCursor + "\"") + "}}}}";

    private static string Title(string id, params (int? Year, string? Category)[] nominations)
        => "{\"id\":\"" + id + "\",\"titleText\":{\"text\":\"Title " + id + "\"},\"awardNominations\":{\"edges\":["
            + string.Join(",", nominations.Select(n => "{\"node\":{\"award\":{"
                + string.Join(",", new[]
                {
                    n.Year == null ? null : "\"year\":" + n.Year,  // a null Year leaves the field out
                    n.Category == null ? null : "\"category\":{\"text\":\"" + n.Category + "\"}",
                }.OfType<string>())
                + "}}}"))
            + "]}}";

    // An event page: phase 1 searches nominees in a release window ending in the award year, phase 2
    // keeps the titles with a nomination dated that year. The output follows the phase 2 order.
    [Fact]
    public async Task FetchList_Event_KeepsOnlyTitlesNominatedInTheAwardYear()
    {
        var titles = "{\"data\":{\"titles\":["
            + Title("tt1", (2022, null)) + ","
            + "null,"
            + Title("tt2", (2021, null)) + ","
            + Title("tt3", (2021, null), (2022, null)) + ","
            + Title("tt4") + ","
            + Title("tt5", (null, null))   // an award without a year
            + "]}}";
        var api = GraphQl(query =>
            query.StartsWith("{advancedTitleSearch", StringComparison.Ordinal)
                ? query.Contains("after:\"s2\"", StringComparison.Ordinal)
                    ? (HttpStatusCode.OK, SearchPage(["tt5"], hasNextPage: false))
                    : (HttpStatusCode.OK, SearchPage(["tt1", "tt2", "tt3", "tt4"], hasNextPage: true, endCursor: "s2"))
            : query.StartsWith("{titles(ids:[\"tt1\",\"tt2\",\"tt3\",\"tt4\",\"tt5\"])", StringComparison.Ordinal) ? (HttpStatusCode.OK, titles)
            : null);

        var result = await Fetch(api, "https://www.imdb.com/event/ev0000003/2022/1/");

        var search = QueryOf(api.Requests[0]);
        Assert.Contains("anyEventNominations:[{eventId:\"ev0000003\"}]", search, StringComparison.Ordinal);
        Assert.Contains("releaseDateRange:{start:\"2020-01-01\",end:\"2022-12-31\"}", search, StringComparison.Ordinal);
        var verify = QueryOf(api.Requests[2]);
        Assert.Contains("filter:{events:[\"ev0000003\"]}", verify, StringComparison.Ordinal);
        Assert.DoesNotContain("category", verify, StringComparison.Ordinal);
        Assert.Equal(3, api.Requests.Count);
        Assert.Equal([(0, "tt1"), (1, "tt3")], result.Entries.Select(e => (e.Position, e.ImdbId!)));
        Assert.Equal("Title tt1", result.Entries[0].Title);
        Assert.Equal(2, result.TotalItems);
    }

    // A category fragment keeps only nominations in that category in the award year: the fragment may
    // carry an event prefix, but a longer category name that merely starts the same way does not match.
    [Theory]
    [InlineData("#oscar_best_sound")]
    [InlineData("#OSCAR_BEST_SOUND")]
    [InlineData("#best_sound_")]
    public async Task FetchList_EventCategoryFragment_FiltersByCategoryInTheSameNomination(string fragment)
    {
        var titles = "{\"data\":{\"titles\":["
            + Title("tt1", (2022, "Best Sound")) + ","
            + Title("tt2", (2022, "Best Sound Editing")) + ","
            + Title("tt3", (2022, null)) + ","
            + Title("tt4", (2021, "Best Sound"), (2022, "Best Picture")) + ","
            + Title("tt5", (2022, "Best Picture"), (2022, "Best  Sound!"))
            + "]}}";
        var api = GraphQl(query => query.StartsWith("{advancedTitleSearch", StringComparison.Ordinal)
            ? (HttpStatusCode.OK, SearchPage(["tt1", "tt2", "tt3", "tt4", "tt5"], hasNextPage: false))
            : (HttpStatusCode.OK, titles));

        var result = await Fetch(api, "https://www.imdb.com/event/ev0000003/2022/1/" + fragment);

        Assert.Contains("award{year category{text}}", QueryOf(api.Requests[1]), StringComparison.Ordinal);
        Assert.Equal(["tt1", "tt5"], result.Entries.Select(e => e.ImdbId));
    }

    // No nominees in the window: nothing to verify, so no second query with an empty id list.
    [Fact]
    public async Task FetchList_EventWithoutCandidates_SendsNoVerifyQuery()
    {
        var api = GraphQl(query => query.StartsWith("{advancedTitleSearch", StringComparison.Ordinal)
            ? (HttpStatusCode.OK, SearchPage([], hasNextPage: false))
            : null);

        var result = await Fetch(api, "https://www.imdb.com/event/ev0000003/2022/1/");

        Assert.Single(api.Requests);
        Assert.Equal(0, result.TotalItems);
    }

    // Candidates are verified in batches of 50, so the 51st title is asked for in a second query.
    [Fact]
    public async Task FetchList_Event_VerifiesCandidatesInBatchesOfFifty()
    {
        var ids = Enumerable.Range(1, 51).Select(i => "tt" + i.ToString("D7", System.Globalization.CultureInfo.InvariantCulture)).ToList();
        var api = GraphQl(query =>
        {
            if (query.StartsWith("{advancedTitleSearch", StringComparison.Ordinal))
            {
                return (HttpStatusCode.OK, SearchPage(ids, hasNextPage: false));
            }

            var batch = ids.Where(id => query.Contains("\"" + id + "\"", StringComparison.Ordinal)).ToList();
            return (HttpStatusCode.OK, "{\"data\":{\"titles\":[" + string.Join(",", batch.Select(id => Title(id, (2022, null)))) + "]}}");
        });

        var result = await Fetch(api, "https://www.imdb.com/event/ev0000003/2022/1/");

        Assert.Equal(3, api.Requests.Count);
        Assert.Equal(50, QueryOf(api.Requests[1]).Split("\"tt", StringSplitOptions.None).Length - 1);
        Assert.Equal(ids, result.Entries.Select(e => e.ImdbId));
    }
}
