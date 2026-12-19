using System.Net;
using System.Text.Json;
using Jellyfin.Plugin.SmartLists.Services.ExternalList;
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

    /// <summary>Answers each request from a path-to-response table and records the paths asked for.</summary>
    private sealed class StubApi(Dictionary<string, (HttpStatusCode Status, string Body)> responses) : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Requests { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Requests.Add(path);
            var (status, body) = responses.TryGetValue(path, out var known) ? known : (HttpStatusCode.NotFound, """{"error": "not found"}""");
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private const string TwoMovies = """{"movies": [{"id": 1, "imdb_id": "tt0770828", "title": "Man of Steel"}, {"id": 2, "imdb_id": "tt2975590", "title": "Batman v Superman"}], "shows": []}""";

    private static Task<ExternalListResult> Fetch(StubApi api, string url)
        => new MdbListProvider(api, NullLogger<MdbListProvider>.Instance).FetchListAsync(url, "key", 0, CancellationToken.None);

    // Discussion #590: the by-name items request of a "system" list comes back empty, so the list is
    // looked up first and its items are fetched by id. Both URL forms of a franchise take that route.
    [Theory]
    [InlineData("https://mdblist.com/franchises/dc-extended-universe")]
    [InlineData("https://mdblist.com/lists/system/dc-extended-universe")]
    public async Task FetchList_Franchise_LooksUpTheListIdAndFetchesItsItemsById(string url)
    {
        var api = new StubApi(new()
        {
            ["/lists/system/dc-extended-universe"] = (HttpStatusCode.OK, """[{"id": 237107, "user_name": "system"}]"""),
            ["/lists/system/dc-extended-universe/items"] = (HttpStatusCode.OK, """{"movies": [], "shows": []}"""),
            ["/lists/237107/items"] = (HttpStatusCode.OK, TwoMovies),
        });

        var result = await Fetch(api, url);

        Assert.Equal(["/lists/system/dc-extended-universe", "/lists/237107/items"], api.Requests);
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
        var api = new StubApi(new() { ["/lists/system/no-such-franchise"] = (status, body) });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://mdblist.com/franchises/no-such-franchise"));

        Assert.Equal(["/lists/system/no-such-franchise"], api.Requests);
    }

    // The same goes for every other MDBList list: a failed or unreadable items response used to come
    // back as an empty list, which emptied the smart list built from it.
    [Theory]
    [InlineData(HttpStatusCode.NotFound, """{"error": "list not found"}""")]
    [InlineData(HttpStatusCode.TooManyRequests, "")]
    [InlineData(HttpStatusCode.InternalServerError, "<html>Server Error</html>")]
    [InlineData(HttpStatusCode.OK, "<html>Bad Gateway</html>")]
    public async Task FetchList_FailedItemsRequest_Throws(HttpStatusCode status, string body)
    {
        var api = new StubApi(new() { ["/lists/jxduffy/star-wars/items"] = (status, body) });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://mdblist.com/lists/jxduffy/star-wars"));
    }

    // An ordinary list still goes by name in one request, and a list that really is empty is a result.
    [Theory]
    [InlineData(TwoMovies, 2)]
    [InlineData("""{"movies": [], "shows": []}""", 0)]
    public async Task FetchList_UserList_FetchesByNameAndAcceptsAnEmptyList(string body, int expected)
    {
        var api = new StubApi(new() { ["/lists/jxduffy/star-wars/items"] = (HttpStatusCode.OK, body) });

        var result = await Fetch(api, "https://mdblist.com/lists/jxduffy/star-wars");

        Assert.Equal(["/lists/jxduffy/star-wars/items"], api.Requests);
        Assert.Equal(expected, result.TotalItems);
    }

    // The JustWatch chart has its own endpoint and follows the same rule.
    [Fact]
    public async Task FetchList_FailedJustWatchChartRequest_Throws()
    {
        var api = new StubApi(new() { ["/justwatch/streaming-charts/movie"] = (HttpStatusCode.ServiceUnavailable, "") });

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
}
