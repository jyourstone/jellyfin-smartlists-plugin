using System.Net;
using System.Text.Json;
using Jellyfin.Plugin.SmartLists.Services.ExternalList;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.ExternalList;

/// <summary>
/// ParseMdbListUrl is internal, reached through the InternalsVisibleTo wiring in
/// Jellyfin.Plugin.SmartLists.csproj. Official lists (issue #525) use a three-segment web URL
/// whose middle segment is a media type, not part of the list slug.
/// </summary>
public class MdbListProviderTests
{
    [Theory]
    [InlineData("https://mdblist.com/lists/jxduffy/star-wars-chronological-order", "jxduffy", "star-wars-chronological-order", null)]
    [InlineData("https://mdblist.com/lists/jxduffy/star-wars-chronological-order/", "jxduffy", "star-wars-chronological-order", null)]  // trailing slash
    [InlineData("https://mdblist.com/lists/jxduffy/star-wars-chronological-order?foo=bar", "jxduffy", "star-wars-chronological-order", null)]
    [InlineData("https://mdblist.com/lists/official/shows/popular", "official", "popular", "show")]
    [InlineData("https://mdblist.com/lists/official/movies/justwatch-streaming-charts", "official", "justwatch-streaming-charts", "movie")]
    [InlineData("https://mdblist.com/lists/official/movies/justwatch-streaming-charts?locale=en_US&rank=1&provider=&genre=", "official", "justwatch-streaming-charts", "movie")]  // web-only filters ignored
    [InlineData("https://MDBLIST.COM/lists/official/SHOWS/popular", "official", "popular", "show")]  // case-insensitive
    [InlineData("https://mdblist.com/lists/official/popular", "official", "popular", null)]  // no media segment: combined list
    [InlineData("https://mdblist.com/franchises/dc-extended-universe", "system", "dc-extended-universe", null)]  // discussion #590: a franchise page is a "system" list
    [InlineData("https://mdblist.com/franchises/dc-extended-universe/?sort=score", "system", "dc-extended-universe", null)]
    [InlineData("https://MDBLIST.com/Franchises/james-bond", "system", "james-bond", null)]
    [InlineData("https://mdblist.com/lists/system/dc-extended-universe", "system", "dc-extended-universe", null)]  // the page's own "Copy list url"
    [InlineData("https://mdblist.com/franchises/", null, null, null)]
    [InlineData("https://mdblist.com/lists/jxduffy", null, null, null)]  // missing list name
    [InlineData("https://mdblist.com/lists/", null, null, null)]
    [InlineData("not-a-url", null, null, null)]
    public void ParseMdbListUrl_ExtractsUserListAndOfficialForms(string url, string? username, string? listname, string? mediaType)
    {
        Assert.Equal((username, listname, mediaType), MdbListProvider.ParseMdbListUrl(url));
    }

    // Discussion #590: a "system" list is fetched by id, read from the list details response. The API
    // returns an array holding the one list.
    [Theory]
    [InlineData("""[{"id": 237107, "user_name": "system", "slug": "dc-extended-universe", "items": 17}]""", 237107L)]
    [InlineData("[]", null)]
    [InlineData("""[{"name": "no id here"}]""", null)]
    [InlineData("""{"error": "list not found"}""", null)]
    [InlineData("""[{"id": "not-a-number"}]""", null)]
    [InlineData("<html>Bad Gateway</html>", null)]
    public void ParseListId_ReadsTheIdOfTheOneListReturned(string json, long? expected)
    {
        Assert.Equal(expected, MdbListProvider.ParseListId(json));
    }

    private const string TwoMovies = """{"movies": [{"id": 1, "imdb_id": "tt0770828", "title": "Man of Steel"}, {"id": 2, "imdb_id": "tt2975590", "title": "Batman v Superman"}], "shows": []}""";

    private static Task<ExternalListResult> Fetch(StubHttp api, string url)
        => new MdbListProvider(api, NullLogger<MdbListProvider>.Instance).FetchListAsync(url, "key", 0, CancellationToken.None);

    // Discussion #590: the by-name items request of a "system" list comes back empty, so the list is
    // looked up first and its items are fetched by id. Both URL forms of a franchise take that route.
    [Theory]
    [InlineData("https://mdblist.com/franchises/dc-extended-universe")]
    [InlineData("https://mdblist.com/lists/system/dc-extended-universe")]
    public async Task FetchList_Franchise_LooksUpTheListIdAndFetchesItsItemsById(string url)
    {
        var api = new StubHttp(new()
        {
            ["/lists/system/dc-extended-universe"] = (HttpStatusCode.OK, """[{"id": 237107, "user_name": "system"}]"""),
            ["/lists/system/dc-extended-universe/items"] = (HttpStatusCode.OK, """{"movies": [], "shows": []}"""),
            ["/lists/237107/items"] = (HttpStatusCode.OK, TwoMovies),
        });

        var result = await Fetch(api, url);

        Assert.Equal(["/lists/system/dc-extended-universe", "/lists/237107/items"], api.Paths);
        Assert.Equal(2, result.TotalItems);
        Assert.Equal(["tt0770828", "tt2975590"], result.Entries.Select(e => e.ImdbId));
    }

    // A franchise that cannot be looked up is a failed fetch, not an empty list: the exception is what
    // makes ExternalListService leave the smart lists unchanged.
    [Theory]
    [InlineData(HttpStatusCode.NotFound, """{"error": "list not found"}""")]
    [InlineData(HttpStatusCode.TooManyRequests, "")]
    [InlineData(HttpStatusCode.OK, "[]")]
    public async Task FetchList_FranchiseLookupWithoutAList_ThrowsAndAsksForNoItems(HttpStatusCode status, string body)
    {
        var api = new StubHttp(new() { ["/lists/system/no-such-franchise"] = (status, body) });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://mdblist.com/franchises/no-such-franchise"));

        Assert.Equal(["/lists/system/no-such-franchise"], api.Paths);
    }

    // The same goes for every other MDBList list: a failed or unreadable items response used to come
    // back as an empty list, which emptied the smart list built from it.
    [Theory]
    [InlineData(HttpStatusCode.NotFound, """{"error": "list not found"}""")]
    [InlineData(HttpStatusCode.TooManyRequests, "")]
    [InlineData(HttpStatusCode.InternalServerError, "<html>Server Error</html>")]
    [InlineData(HttpStatusCode.OK, "<html>Bad Gateway</html>")]
    [InlineData(HttpStatusCode.OK, "{}")]                                  // no movies, shows or episodes: not a list
    [InlineData(HttpStatusCode.OK, """{"pagination": {"has_more": false}}""")]
    [InlineData(HttpStatusCode.OK, "null")]
    public async Task FetchList_FailedItemsRequest_Throws(HttpStatusCode status, string body)
    {
        var api = new StubHttp(new() { ["/lists/jxduffy/star-wars/items"] = (status, body) });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://mdblist.com/lists/jxduffy/star-wars"));
    }

    // An ordinary list still goes by name in one request, and a list that really is empty is a result.
    [Theory]
    [InlineData(TwoMovies, 2)]
    [InlineData("""{"movies": [], "shows": []}""", 0)]
    public async Task FetchList_UserList_FetchesByNameAndAcceptsAnEmptyList(string body, int expected)
    {
        var api = new StubHttp(new() { ["/lists/jxduffy/star-wars/items"] = (HttpStatusCode.OK, body) });

        var result = await Fetch(api, "https://mdblist.com/lists/jxduffy/star-wars");

        Assert.Equal(["/lists/jxduffy/star-wars/items"], api.Paths);
        Assert.Equal(expected, result.TotalItems);
    }

    // An error envelope sent with status 200 is a failed request too, not an empty list or chart.
    [Theory]
    [InlineData("https://mdblist.com/lists/jxduffy/star-wars", "/lists/jxduffy/star-wars/items")]
    [InlineData("https://mdblist.com/lists/official/movies/justwatch-streaming-charts", "/justwatch/streaming-charts/movie")]
    public async Task FetchList_ErrorEnvelopeWithStatus200_Throws(string url, string path)
    {
        var api = new StubHttp(new() { [path] = (HttpStatusCode.OK, """{"error": "Invalid API key!"}""") });

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, url));

        Assert.Contains("Invalid API key!", ex.Message, StringComparison.Ordinal);
    }

    // A URL on mdblist.com that is not a list the provider can read fails before any request, like every
    // other provider's unsupported URL, instead of reading as an empty list.
    [Theory]
    [InlineData("https://mdblist.com/lists/jxduffy")]
    [InlineData("https://mdblist.com/")]
    [InlineData("https://mdblist.com/movie/tt0770828")]
    public async Task FetchList_UnparseableUrl_ThrowsWithoutARequest(string url)
    {
        var api = StubHttp.Answering(_ => null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Fetch(api, url));

        Assert.Empty(api.Requests);
    }

    // The JustWatch chart has its own endpoint and follows the same rule.
    [Fact]
    public async Task FetchList_FailedJustWatchChartRequest_Throws()
    {
        var api = new StubHttp(new() { ["/justwatch/streaming-charts/movie"] = (HttpStatusCode.ServiceUnavailable, "") });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://mdblist.com/lists/official/movies/justwatch-streaming-charts"));
    }

    // The JustWatch official page is a live chart; its website filters share names with the chart API.
    [Theory]
    [InlineData("https://mdblist.com/lists/official/movies/justwatch-streaming-charts", "")]
    [InlineData("https://mdblist.com/lists/official/movies/justwatch-streaming-charts?locale=en_US&rank=1&provider=&genre=", "&locale=en_US&rank=1")]  // empty values dropped
    [InlineData("https://mdblist.com/lists/official/movies/justwatch-streaming-charts?locale=de_DE&rank=7&provider=nfx&genre=act", "&locale=de_DE&rank=7&provider=nfx&genre=act")]
    [InlineData("https://mdblist.com/lists/official/movies/justwatch-streaming-charts?LOCALE=en_GB&apikey=x&foo=bar", "&locale=en_GB")]  // unknown keys dropped, key case-insensitive
    [InlineData("https://mdblist.com/lists/official/movies/justwatch-streaming-charts?provider=a%26b", "&provider=a%26b")]  // value re-escaped
    [InlineData("not-a-url", "")]
    public void BuildJustWatchChartQuery_ForwardsOnlyKnownNonEmptyFilters(string url, string expected)
    {
        Assert.Equal(expected, MdbListProvider.BuildJustWatchChartQuery(url));
    }

    // Issue #544: each item records its title and release year for the Missing items view.
    [Fact]
    public void AddItemIds_RecordsTitleAndYearAndPrefersTopLevelIds()
    {
        var result = new ExternalListResult();
        var position = 4;
        var item = new MdbListItem
        {
            Title = "Iron Man",
            ReleaseYear = 2008,
            ImdbId = "tt0371746",
            TvdbId = 111,
            Ids = new MdbListItemIds { Imdb = "tt9999999", Tmdb = 1726, Tvdb = 222 },
        };

        MdbListProvider.AddItemIds(item, result, ref position, ExternalListItemKind.Movie);

        Assert.Equal(5, position);
        Assert.Equal(
            new ExternalListEntry(4, ExternalListItemKind.Movie, "tt0371746", "1726", "111", "Iron Man", 2008),
            Assert.Single(result.Entries));
    }

    // Issue #565: an episode-only list comes back with empty movies/shows and an "episodes" array whose
    // entries have no "ids" object; the top-level "id" is the TMDB episode id.
    [Fact]
    public void AddWrapperItems_ReadsEpisodeOnlyList()
    {
        const string json = """
            {
              "movies": [],
              "shows": [],
              "seasons": [],
              "episodes": [
                {"id": 62247, "rank": 1, "show_id": 456, "mediatype": "episode", "imdb_id": null, "tvdb_id": null, "title": "Treehouse of Horror", "release_year": 1990, "season_number": 2, "episode_number": 3, "parent_title": "The Simpsons"},
                {"id": 62266, "rank": 2, "show_id": 456, "mediatype": "episode", "imdb_id": null, "tvdb_id": null, "title": "Treehouse of Horror II", "release_year": 1991, "season_number": 3, "episode_number": 7, "parent_title": "The Simpsons"}
              ],
              "pagination": {"offset": 0, "limit": 1000, "total": 2, "has_more": false}
            }
            """;
        var result = new ExternalListResult();
        var position = 0;

        MdbListProvider.AddWrapperItems(JsonSerializer.Deserialize<MdbListResponse>(json), result, ref position);

        Assert.Equal(2, position);
        Assert.Equal(
            new ExternalListEntry(0, ExternalListItemKind.Episode, null, "62247", null, "Treehouse of Horror", 1990),
            result.Entries[0]);
        Assert.True(result.TryGetPosition(ExternalListItemKind.Episode, null, "62266", null, out var episodePosition));
        Assert.Equal(1, episodePosition);
        Assert.False(result.TryGetPosition(ExternalListItemKind.Movie, null, "62247", null, out _));
    }

    [Fact]
    public void AddWrapperItems_KeepsMoviesShowsAndEpisodesInOrder()
    {
        var wrapper = new MdbListResponse
        {
            Movies = [new MdbListItem { Title = "Iron Man", Ids = new MdbListItemIds { Tmdb = 1726 } }],
            Shows = [new MdbListItem { Title = "Lost", Ids = new MdbListItemIds { Tvdb = 73739 } }],
            Episodes = [new MdbListItem { Id = 62247, Title = "Treehouse of Horror" }],
        };
        var result = new ExternalListResult();
        var position = 0;

        MdbListProvider.AddWrapperItems(wrapper, result, ref position);

        Assert.Equal(
            [(0, ExternalListItemKind.Movie), (1, ExternalListItemKind.Show), (2, ExternalListItemKind.Episode)],
            result.Entries.Select(e => (e.Position, e.Kind)));
    }

    // There is no Season kind to match against, so season rows take no list position.
    [Fact]
    public void AddWrapperItems_SkipsSeasons()
    {
        const string json = """{"seasons": [{"id": 3624, "title": "Season 1"}], "episodes": [{"id": 62247, "title": "Treehouse of Horror"}]}""";
        var result = new ExternalListResult();
        var position = 0;

        MdbListProvider.AddWrapperItems(JsonSerializer.Deserialize<MdbListResponse>(json), result, ref position);

        Assert.Equal(1, position);
        Assert.Equal(ExternalListItemKind.Episode, Assert.Single(result.Entries).Kind);
    }

    [Fact]
    public void AddWrapperItems_NullWrapperAddsNothing()
    {
        var result = new ExternalListResult();
        var position = 0;

        MdbListProvider.AddWrapperItems(null, result, ref position);

        Assert.Equal(0, position);
    }

    // Paging follows next_cursor until it is absent (offset is deprecated). The response shapes are the API's own:
    // a middle page carries next_cursor, the last page drops it.
    [Theory]
    [InlineData("""{"offset": 0, "limit": 1000, "total": 1043, "has_more": true, "next_cursor": "abc"}""", null, null, "abc")]
    [InlineData("""{"offset": 0, "limit": 1000, "total": 1043, "has_more": false}""", null, "abc", null)]  // last page
    [InlineData("""{"has_more": true, "next_cursor": "abc"}""", null, "abc", null)]  // repeated cursor would loop
    [InlineData("""{"has_more": true, "next_cursor": ""}""", null, null, null)]
    [InlineData("""{"has_more": true, "next_cursor": "abc"}""", "xyz", null, "abc")]  // body wins over header
    [InlineData(null, "xyz", "abc", "xyz")]  // flat-array page: header only
    [InlineData(null, null, "abc", null)]
    public void GetNextCursor_FollowsNextCursorUntilAbsent(string? paginationJson, string? headerCursor, string? currentCursor, string? expected)
    {
        var pagination = paginationJson == null ? null : JsonSerializer.Deserialize<MdbListPagination>(paginationJson);

        Assert.Equal(expected, MdbListProvider.GetNextCursor(pagination, headerCursor, currentCursor));
    }

    // The top-level "id" is a TMDB id only for episodes; ids.tmdb wins when both are present.
    [Fact]
    public void AddItemIds_UsesTopLevelIdAsTmdbOnlyForEpisodes()
    {
        var result = new ExternalListResult();
        var position = 0;

        MdbListProvider.AddItemIds(new MdbListItem { Id = 5, ImdbId = "tt0371746" }, result, ref position, ExternalListItemKind.Movie);
        MdbListProvider.AddItemIds(
            new MdbListItem { Id = 2, Ids = new MdbListItemIds { Tmdb = 1 } },
            result, ref position, ExternalListItemKind.Episode);

        Assert.Null(result.Entries[0].TmdbId);
        Assert.Equal("1", result.Entries[1].TmdbId);
    }

    // ---------------------------------------------------------------------------------
    // Fetching through StubHttp. Response bodies follow MdbListResponse / MdbListItem /
    // MdbListJustWatchChartResponse; none is a captured live response.
    // ---------------------------------------------------------------------------------

    [Theory]
    [InlineData("https://mdblist.com/lists/a/b", true)]
    [InlineData("http://www.mdblist.com/lists/a/b", true)]
    [InlineData("https://MDBLIST.COM/lists/a/b", true)]
    [InlineData("https://api.mdblist.com/lists/a/b/items", true)]
    [InlineData("https://mdblist.com.evil.test/lists/a/b", false)]  // suffix attack
    [InlineData("https://notmdblist.com/lists/a/b", false)]          // not a subdomain
    [InlineData("https://evil.test/mdblist.com/lists/a/b", false)]   // host is evil.test
    [InlineData("ftp://mdblist.com/lists/a/b", false)]
    [InlineData("mdblist.com/lists/a/b", false)]                     // no scheme
    [InlineData("   ", false)]
    public void CanHandle_AcceptsOnlyMdbListHosts(string url, bool expected)
    {
        Assert.Equal(expected, new MdbListProvider(null!, NullLogger<MdbListProvider>.Instance).CanHandle(url));
    }

    // With no API key configured (Plugin.Instance is null in tests) the fetch fails before any request,
    // instead of asking MDBList anonymously and reading its refusal as an empty list.
    [Fact]
    public async Task FetchList_WithoutConfiguredApiKey_ThrowsBeforeAnyRequest()
    {
        var api = new StubHttp(new());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new MdbListProvider(api, NullLogger<MdbListProvider>.Instance).FetchListAsync("https://mdblist.com/lists/a/b", CancellationToken.None));

        Assert.Contains("API key", ex.Message, StringComparison.Ordinal);
        Assert.Empty(api.Requests);
    }

    // The key travels only as the escaped apikey query parameter. An official list's media segment
    // becomes the mediatype filter, and is not part of the list path.
    [Fact]
    public async Task FetchList_OfficialList_SendsEscapedKeyAndMediaTypeFilterOnly()
    {
        const string key = "k&y z/1";
        var api = new StubHttp(new()
        {
            ["/lists/official/popular/items"] = (HttpStatusCode.OK, """{"movies": [], "shows": [{"title": "Lost", "release_year": 2004, "ids": {"imdb": "tt0411008", "tvdb": 73739}}]}"""),
        });

        var result = await new MdbListProvider(api, NullLogger<MdbListProvider>.Instance)
            .FetchListAsync("https://mdblist.com/lists/official/shows/popular", key, 0, CancellationToken.None);

        var request = Assert.Single(api.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("api.mdblist.com", request.Uri.Host);
        Assert.Equal(["apikey", "limit", "mediatype"], request.QueryNames);
        Assert.Equal(key, request.Query("apikey"));
        Assert.Equal("show", request.Query("mediatype"));
        Assert.DoesNotContain(request.Headers, h => h.Key == "Authorization" || h.Value.Contains("k&y", StringComparison.Ordinal));
        Assert.Equal(
            new ExternalListEntry(0, ExternalListItemKind.Show, "tt0411008", null, "73739", "Lost", 2004),
            Assert.Single(result.Entries));
    }

    private static StubResponse? ItemsPages(StubRequest request, string firstPage, string secondPage)
        => request.Path != "/lists/u/l/items" ? null : request.Query("cursor") switch
        {
            null => (HttpStatusCode.OK, firstPage),
            "c2" => (HttpStatusCode.OK, secondPage),
            _ => null,
        };

    // Paging follows next_cursor and keeps counting positions across pages. A repeated id keeps its
    // first position for matching, while Entries keeps both rows.
    [Fact]
    public async Task FetchList_FollowsNextCursorAcrossPagesInOrder()
    {
        const string page1 = """{"movies": [{"imdb_id": "tt0770828", "title": "Man of Steel"}, {"ids": {"tmdb": 209112}, "title": "Batman v Superman"}], "shows": [], "pagination": {"has_more": true, "next_cursor": "c2"}}""";
        const string page2 = """{"movies": [{"imdb_id": "tt0770828", "title": "Man of Steel again"}], "shows": [{"ids": {"tvdb": 73739}, "title": "Lost"}], "pagination": {"has_more": false}}""";
        var api = StubHttp.Answering(r => ItemsPages(r, page1, page2));

        var result = await Fetch(api, "https://mdblist.com/lists/u/l");

        Assert.Equal([null, "c2"], api.Requests.Select(r => r.Query("cursor")));
        Assert.All(api.Requests, r => Assert.Equal("key", r.Query("apikey")));
        Assert.Equal(
            [(0, ExternalListItemKind.Movie), (1, ExternalListItemKind.Movie), (2, ExternalListItemKind.Movie), (3, ExternalListItemKind.Show)],
            result.Entries.Select(e => (e.Position, e.Kind)));
        Assert.Equal(0, result.ImdbIds["tt0770828"]);
        Assert.Equal(4, result.TotalItems);
        Assert.True(result.IsComplete);
    }

    // The older flat-array format carries the cursor in the X-Next-Cursor header and a mediatype per row.
    [Fact]
    public async Task FetchList_FlatArrayPages_FollowHeaderCursorAndReadEachRowsMediaType()
    {
        const string page1 = """[{"imdb_id": "tt1", "mediatype": "movie"}, {"imdb_id": "tt2", "mediatype": " SHOWS "}, {"imdb_id": "tt3", "mediatype": "series"}, {"imdb_id": "tt4", "mediatype": "tv"}]""";
        const string page2 = """[{"id": 62247, "mediatype": "Episode"}, {"imdb_id": "tt6", "mediatype": "season"}, {"imdb_id": "tt7"}, {"title": "no ids at all", "mediatype": "movie"}, {"imdb_id": "tt9", "mediatype": "movie"}]""";
        var api = StubHttp.Answering(r => r.Path != "/lists/u/l/items" ? null : r.Query("cursor") switch
        {
            null => new StubResponse(HttpStatusCode.OK, page1, new Dictionary<string, string> { ["X-Next-Cursor"] = "c2" }),
            "c2" => new StubResponse(HttpStatusCode.OK, page2),
            _ => null,
        });

        var result = await Fetch(api, "https://mdblist.com/lists/u/l");

        Assert.Equal(2, api.Requests.Count);
        Assert.Equal(
            [ExternalListItemKind.Movie, ExternalListItemKind.Show, ExternalListItemKind.Show, ExternalListItemKind.Show,
             ExternalListItemKind.Episode, ExternalListItemKind.Unknown, ExternalListItemKind.Unknown, ExternalListItemKind.Movie],
            result.Entries.Select(e => e.Kind));

        // The row without any id adds no entry but still takes its position
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 8], result.Entries.Select(e => e.Position));
        Assert.Equal("62247", result.Entries[4].TmdbId);
        Assert.Equal(9, result.TotalItems);
    }

    // maxItems stops paging once enough rows are in, and the result says it is partial.
    [Theory]
    [InlineData(2, 1, false)]
    [InlineData(4, 2, true)]   // the list ran out first
    public async Task FetchList_MaxItems_StopsPagingOnceReached(int maxItems, int expectedRequests, bool expectedComplete)
    {
        const string page1 = """{"movies": [{"imdb_id": "tt1"}, {"imdb_id": "tt2"}], "pagination": {"next_cursor": "c2"}}""";
        const string page2 = """{"movies": [{"imdb_id": "tt3"}]}""";
        var api = StubHttp.Answering(r => ItemsPages(r, page1, page2));

        var result = await new MdbListProvider(api, NullLogger<MdbListProvider>.Instance)
            .FetchListAsync("https://mdblist.com/lists/u/l", "key", maxItems, CancellationToken.None);

        Assert.Equal(expectedRequests, api.Requests.Count);
        Assert.Equal(expectedComplete, result.IsComplete);
    }

    // A later page that fails or cannot be read fails the whole fetch: half a list returned as complete
    // would drop the rest of the items from the smart list.
    [Theory]
    [InlineData(HttpStatusCode.BadGateway, "")]
    [InlineData(HttpStatusCode.OK, "<html>Bad Gateway</html>")]
    [InlineData(HttpStatusCode.OK, "{}")]   // used to read as the end of the list
    public async Task FetchList_FailedLaterPage_Throws(HttpStatusCode status, string body)
    {
        const string page1 = """{"movies": [{"imdb_id": "tt1"}], "pagination": {"next_cursor": "c2"}}""";
        var api = StubHttp.Answering(r => r.Query("cursor") == "c2" ? new StubResponse(status, body) : ItemsPages(r, page1, ""));

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://mdblist.com/lists/u/l"));

        Assert.Equal(2, api.Requests.Count);
    }

    // Any other error while reading a later page fails the fetch too, instead of returning the pages
    // before it as the whole list. Here a null row makes reading the page throw.
    [Fact]
    public async Task FetchList_LaterPageThatThrowsWhileRead_Throws()
    {
        const string page1 = """{"movies": [{"imdb_id": "tt1"}], "pagination": {"next_cursor": "c2"}}""";
        var api = StubHttp.Answering(r => ItemsPages(r, page1, """{"movies": [null]}"""));

        await Assert.ThrowsAsync<NullReferenceException>(() => Fetch(api, "https://mdblist.com/lists/u/l"));

        Assert.Equal(2, api.Requests.Count);
    }

    // The JustWatch chart: a row without its own mediatype takes the chart's, a row with one keeps it.
    [Fact]
    public async Task FetchList_JustWatchChart_ReadsResultsWithTheChartMediaTypeAsFallback()
    {
        const string chart = """{"results": [{"title": "Dune", "release_year": 2021, "imdb_id": "tt1160419", "ids": {"tmdb": 438631}}, {"title": "Severance", "mediatype": "show", "ids": {"tvdb": 371980}}]}""";
        var api = new StubHttp(new() { ["/justwatch/streaming-charts/movie"] = (HttpStatusCode.OK, chart) });

        var result = await Fetch(api, "https://mdblist.com/lists/official/movies/justwatch-streaming-charts?locale=de_DE&genre=");

        var request = Assert.Single(api.Requests);
        Assert.Equal(["apikey", "locale"], request.QueryNames);
        Assert.Equal("de_DE", request.Query("locale"));
        Assert.Equal(
            [new ExternalListEntry(0, ExternalListItemKind.Movie, "tt1160419", "438631", null, "Dune", 2021),
             new ExternalListEntry(1, ExternalListItemKind.Show, null, null, "371980", "Severance", null)],
            result.Entries);
        Assert.Equal(2, result.TotalItems);
        Assert.True(result.IsComplete);
    }

    [Theory]
    [InlineData("<html>Bad Gateway</html>")]
    [InlineData("{}")]   // no results: not a chart
    public async Task FetchList_UnreadableJustWatchChart_Throws(string body)
    {
        var api = new StubHttp(new() { ["/justwatch/streaming-charts/show"] = (HttpStatusCode.OK, body) });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://mdblist.com/lists/official/shows/justwatch-streaming-charts"));
    }
}
