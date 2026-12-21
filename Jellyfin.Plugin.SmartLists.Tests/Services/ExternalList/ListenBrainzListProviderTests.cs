using System.Net;
using System.Text.Json;
using Jellyfin.Plugin.SmartLists.Services.ExternalList;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.ExternalList;

/// <summary>
/// ListenBrainz playlists through StubHttp. Response bodies follow ListenBrainzModels (JSPF playlist.track[],
/// identifier arrays, the MusicBrainz track and playlist extensions); none is a captured live response.
/// The optional user token is read from Plugin.Instance, which is null in tests, so every request here is anonymous.
/// </summary>
public class ListenBrainzListProviderTests
{
    private const string Mbid = "8a4b1d1e-0c58-4a5f-9c43-3c4e6f1a2b3c";
    private const string Rec1 = "11111111-2222-3333-4444-555555555555";
    private const string Rec2 = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
    private const string Weekly = "0f0e0d0c-0b0a-4909-8807-060504030201";
    private const string OlderWeekly = "12345678-90ab-4cde-8f01-234567890abc";
    private const string Daily = "fedcba98-7654-4321-8fed-cba987654321";

    private static readonly string PlaylistPath = "/1/playlist/" + Mbid;

    private static Task<ExternalListResult> Fetch(StubHttp api, string url, int maxItems = 0)
        => new ListenBrainzListProvider(api, NullLogger<ListenBrainzListProvider>.Instance).FetchListAsync(url, CancellationToken.None, maxItems);

    private static string Playlist(params string[] tracks) => "{\"playlist\":{\"title\":\"A playlist\",\"track\":[" + string.Join(",", tracks) + "]}}";

    private static string Track(string title, string? creator = null, string[]? identifiers = null, string[]? artists = null)
        => "{\"title\":\"" + title + "\""
            + (creator == null ? string.Empty : ",\"creator\":\"" + creator + "\"")
            + (identifiers == null ? string.Empty : ",\"identifier\":[" + string.Join(",", identifiers.Select(i => "\"" + i + "\"")) + "]")
            + (artists == null ? string.Empty : ",\"extension\":{\"https://musicbrainz.org/doc/jspf#track\":{\"additional_metadata\":{\"artists\":["
                + string.Join(",", artists.Select(a => "{\"artist_credit_name\":\"" + a + "\"}")) + "]}}}")
            + "}";

    private static string CreatedFor(params (string? Identifier, string? SourcePatch)[] playlists)
        => "{\"playlists\":[" + string.Join(",", playlists.Select(p => p.Identifier == null ? "{\"playlist\":null}"
            : "{\"playlist\":{\"identifier\":\"" + p.Identifier + "\""
                + (p.SourcePatch == null ? string.Empty
                    : ",\"extension\":{\"https://musicbrainz.org/doc/jspf#playlist\":{\"additional_metadata\":{\"algorithm_metadata\":{\"source_patch\":\"" + p.SourcePatch + "\"}}}}")
                + "}}")) + "]}";

    [Theory]
    [InlineData("https://listenbrainz.org/playlist/x", true)]
    [InlineData("http://www.listenbrainz.org/playlist/x", true)]
    [InlineData("https://API.LISTENBRAINZ.ORG/1/playlist/x", true)]
    [InlineData("https://beta.listenbrainz.org/playlist/x", false)]          // only the three known hosts, no wildcard
    [InlineData("https://listenbrainz.org.evil.test/playlist/x", false)]
    [InlineData("ftp://listenbrainz.org/playlist/x", false)]
    [InlineData("listenbrainz.org/playlist/x", false)]
    [InlineData("", false)]
    public void CanHandle_AcceptsOnlyListenBrainzHosts(string url, bool expected)
    {
        Assert.Equal(expected, new ListenBrainzListProvider(null!, NullLogger<ListenBrainzListProvider>.Instance).CanHandle(url));
    }

    // Every static playlist URL form asks the API for the same lowercased MBID, with metadata, anonymously.
    [Theory]
    [InlineData("https://listenbrainz.org/playlist/8A4B1D1E-0C58-4A5F-9C43-3C4E6F1A2B3C")]
    [InlineData("https://listenbrainz.org/playlist/8a4b1d1e-0c58-4a5f-9c43-3c4e6f1a2b3c/")]
    [InlineData("https://api.listenbrainz.org/1/playlist/8a4b1d1e-0c58-4a5f-9c43-3c4e6f1a2b3c")]
    [InlineData("https://listenbrainz.org/playlist/?path=8a4b1d1e-0c58-4a5f-9c43-3c4e6f1a2b3c")]
    [InlineData("https://www.listenbrainz.org/playlist?foo=bar&PATH=8A4B1D1E-0C58-4A5F-9C43-3C4E6F1A2B3C")]
    public async Task FetchList_StaticPlaylistUrl_RequestsThePlaylistByLowercaseMbid(string url)
    {
        var api = new StubHttp(new() { [PlaylistPath] = (HttpStatusCode.OK, Playlist()) });

        await Fetch(api, url);

        var request = Assert.Single(api.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("api.listenbrainz.org", request.Uri.Host);
        Assert.Equal("true", request.Query("fetch_metadata"));
        Assert.Equal("application/json", request.Header("Accept"));
        Assert.StartsWith("JellyfinSmartLists/", request.Header("User-Agent"), StringComparison.Ordinal);
        Assert.EndsWith("(+https://github.com/jyourstone/jellyfin-smartlists-plugin)", request.Header("User-Agent"), StringComparison.Ordinal);
        Assert.Null(request.Header("Authorization"));
    }

    [Theory]
    [InlineData("https://listenbrainz.org/playlist/not-a-uuid")]
    [InlineData("https://listenbrainz.org/playlist/?path=not-a-uuid")]
    [InlineData("https://listenbrainz.org/playlist/8a4b1d1e-0c58-4a5f-9c43-3c4e6f1a2b3c/extra")]
    [InlineData("https://listenbrainz.org/user/bob/playlists")]
    [InlineData("https://listenbrainz.org/syndication-feed/user/bob/recommendations")]                          // no type
    [InlineData("https://listenbrainz.org/syndication-feed/user/bob/recommendations?recommendation_type=")]
    [InlineData("https://listenbrainz.org/syndication-feed/user/bob/recommendations?recommendation_type=%20")]
    [InlineData("listenbrainz.org/playlist/8a4b1d1e-0c58-4a5f-9c43-3c4e6f1a2b3c")]                               // not absolute
    public async Task FetchList_UnsupportedUrl_ThrowsWithoutARequest(string url)
    {
        var api = StubHttp.Answering(_ => null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Fetch(api, url));

        Assert.Empty(api.Requests);
    }

    // Each track is matched by its recording MBID (the first identifier under /recording/ whose tail is a
    // UUID) and by title|artist. The artists are the MusicBrainz credit names when present - the JSPF
    // creator string is only the fallback.
    [Fact]
    public async Task FetchList_ReadsRecordingMbidsAndArtistsInListOrder()
    {
        var api = new StubHttp(new()
        {
            [PlaylistPath] = (HttpStatusCode.OK, Playlist(
                Track("Song A", "Creator Credit", ["https://musicbrainz.org/artist/" + Daily, "https://musicbrainz.org/recording/" + Rec1.ToUpperInvariant()], ["Artist A", "  ", "B"]),
                Track("Song B", "Band B", ["https://musicbrainz.org/recording/not-a-uuid", "https://musicbrainz.org/recording/" + Rec2 + "/"]),
                Track("Song C", "Creator C"))),
        });

        var result = await Fetch(api, "https://listenbrainz.org/playlist/" + Mbid);

        Assert.Equal(new Dictionary<string, int> { [Rec1] = 0, [Rec2] = 1 }, result.MusicRecordingIds);
        Assert.True(result.TryGetMusicPosition(null, "Song A", ["B"], out var a));
        Assert.Equal(0, a);
        Assert.False(result.TryGetMusicPosition(null, "Song A", ["Creator Credit"], out _));
        Assert.True(result.TryGetMusicPosition(null, "Song C", ["Creator C"], out var c));
        Assert.Equal(2, c);
        Assert.Empty(result.Entries);
        Assert.Equal(3, result.TotalItems);
        Assert.True(result.IsComplete);
    }

    [Theory]
    [InlineData(2, 2, false)]
    [InlineData(3, 3, true)]
    public async Task FetchList_MaxItems_KeepsTheFirstTracks(int maxItems, int expectedTotal, bool expectedComplete)
    {
        var api = new StubHttp(new()
        {
            [PlaylistPath] = (HttpStatusCode.OK, Playlist(Track("One", "X"), Track("Two", "X"), Track("Three", "X"))),
        });

        var result = await Fetch(api, "https://listenbrainz.org/playlist/" + Mbid, maxItems);

        Assert.Equal(expectedTotal, result.TotalItems);
        Assert.Equal(expectedComplete, result.IsComplete);
        Assert.Equal(expectedTotal == 3, result.TryGetMusicPosition(null, "Three", ["X"], out _));
    }

    // A feed URL resolves to the newest generated playlist of its type: entries are newest-first, the type
    // compares case-insensitively, and an entry whose identifier has no MBID tail is passed over.
    [Fact]
    public async Task FetchList_SyndicationFeed_ResolvesTheLatestPlaylistOfItsType()
    {
        var api = StubHttp.Answering(r => r.Path switch
        {
            "/1/user/rob%20b/playlists/createdfor" => (HttpStatusCode.OK, CreatedFor(
                (null, null),
                ("https://listenbrainz.org/playlist/" + Daily, "daily-jams"),
                ("https://listenbrainz.org/playlist/not-a-uuid", "weekly-jams"),
                ("https://listenbrainz.org/playlist/" + Weekly.ToUpperInvariant() + "/", "weekly-jams"),
                ("https://listenbrainz.org/playlist/" + OlderWeekly, "weekly-jams"))),
            "/1/playlist/" + Weekly => (HttpStatusCode.OK, Playlist(Track("Song", "Artist"))),
            _ => null,
        });

        var result = await Fetch(api, "https://listenbrainz.org/syndication-feed/user/rob%20b/recommendations?recommendation_type=Weekly-Jams");

        Assert.Equal(["/1/user/rob%20b/playlists/createdfor", "/1/playlist/" + Weekly], api.Paths);
        Assert.Equal("25", api.Requests[0].Query("count"));
        Assert.Equal(1, result.TotalItems);
    }

    // No playlist of the type is a failure, not an empty list: weekly playlists may simply not exist yet.
    [Theory]
    [InlineData("""{"playlists":[]}""")]
    [InlineData("{}")]
    [InlineData(null)] // Only a playlist of another type
    public async Task FetchList_SyndicationFeedWithoutAPlaylistOfItsType_Throws(string? createdFor)
    {
        var body = createdFor ?? CreatedFor(("https://listenbrainz.org/playlist/" + Daily, "daily-jams"));
        var api = new StubHttp(new() { ["/1/user/bob/playlists/createdfor"] = (HttpStatusCode.OK, body) });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Fetch(api, "https://listenbrainz.org/syndication-feed/user/bob/recommendations?recommendation_type=weekly-jams"));

        Assert.Contains("'weekly-jams'", ex.Message, StringComparison.Ordinal);
        Assert.Single(api.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task FetchList_FailedCreatedForRequest_Throws(HttpStatusCode status)
    {
        var api = new StubHttp(new() { ["/1/user/bob/playlists/createdfor"] = (status, string.Empty) });

        await Assert.ThrowsAsync<HttpRequestException>(
            () => Fetch(api, "https://listenbrainz.org/syndication-feed/user/bob/recommendations?recommendation_type=weekly-jams"));
    }

    // A playlist that is refused points at the user token; any other failure is an HTTP failure.
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, typeof(InvalidOperationException))]
    [InlineData(HttpStatusCode.Forbidden, typeof(InvalidOperationException))]
    [InlineData(HttpStatusCode.NotFound, typeof(InvalidOperationException))]
    [InlineData(HttpStatusCode.InternalServerError, typeof(HttpRequestException))]
    [InlineData(HttpStatusCode.ServiceUnavailable, typeof(HttpRequestException))]
    public async Task FetchList_FailedPlaylistRequest_Throws(HttpStatusCode status, Type expected)
    {
        var api = new StubHttp(new() { [PlaylistPath] = (status, """{"code": 404, "error": "Cannot find playlist"}""") });

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => Fetch(api, "https://listenbrainz.org/playlist/" + Mbid));

        Assert.IsType(expected, ex);
        if (expected == typeof(InvalidOperationException))
        {
            Assert.Contains("user token", ex.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task FetchList_UnreadablePlaylist_Throws()
    {
        var api = new StubHttp(new() { [PlaylistPath] = (HttpStatusCode.OK, "<html>Bad Gateway</html>") });

        await Assert.ThrowsAnyAsync<JsonException>(() => Fetch(api, "https://listenbrainz.org/playlist/" + Mbid));
    }

    // A 200 answer without a playlist object is not an empty playlist: it fails the fetch.
    [Theory]
    [InlineData("{}")]
    [InlineData("""{"playlist":null}""")]
    [InlineData("""{"code":404,"error":"Cannot find playlist"}""")]
    public async Task FetchList_ResponseWithoutAPlaylist_Throws(string body)
    {
        var api = new StubHttp(new() { [PlaylistPath] = (HttpStatusCode.OK, body) });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://listenbrainz.org/playlist/" + Mbid));
    }

    // A playlist with no tracks is an empty result.
    [Fact]
    public async Task FetchList_PlaylistWithoutTracks_IsAnEmptyResult()
    {
        var api = new StubHttp(new() { [PlaylistPath] = (HttpStatusCode.OK, Playlist()) });

        var result = await Fetch(api, "https://listenbrainz.org/playlist/" + Mbid);

        Assert.Equal(0, result.TotalItems);
        Assert.True(result.IsComplete);
    }

    // Rate limited: one retry after the advertised reset window. The window here is 0 s, so nothing waits.
    [Fact]
    public async Task FetchList_RateLimitedOnce_RetriesAndSucceeds()
    {
        var calls = 0;
        var api = StubHttp.Answering(r => r.Path != PlaylistPath ? null
            : ++calls == 1 ? new StubResponse(HttpStatusCode.TooManyRequests, string.Empty, new Dictionary<string, string> { ["X-RateLimit-Reset-In"] = "0" })
            : new StubResponse(HttpStatusCode.OK, Playlist(Track("Song", "Artist"))));

        var result = await Fetch(api, "https://listenbrainz.org/playlist/" + Mbid);

        Assert.Equal(2, api.Requests.Count);
        Assert.Equal(1, result.TotalItems);
    }

    [Fact]
    public async Task FetchList_RateLimitedTwice_Throws()
    {
        var api = StubHttp.Answering(r => r.Path != PlaylistPath ? null
            : new StubResponse(HttpStatusCode.TooManyRequests, string.Empty, new Dictionary<string, string> { ["X-RateLimit-Reset-In"] = "0" }));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Fetch(api, "https://listenbrainz.org/playlist/" + Mbid));

        Assert.Contains("rate limit", ex.Message, StringComparison.Ordinal);
        Assert.Equal(2, api.Requests.Count);
    }
}
