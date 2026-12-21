using System.Net;
using Jellyfin.Plugin.SmartLists.Services.ExternalList;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.ExternalList;

/// <summary>
/// Letterboxd lists are scraped from HTML: list pages give film slugs, then each film page gives its TMDB id.
/// The page markup here is hand-written from the provider's own patterns (data-target-link="/film/{slug}/",
/// class="next" href="...", data-tmdb-id="..."); none is a captured Letterboxd page.
///
/// PRECONDITION: resolving a film page waits a real 350 ms rate-limit delay first, with no seam to skip it,
/// so these tests stop before film resolution: every list fetch here either fails on a list page or is
/// refused before any request.
/// </summary>
public class LetterboxdListProviderTests
{
    private static Task<ExternalListResult> Fetch(StubHttp api, string url)
        => new LetterboxdListProvider(api, NullLogger<LetterboxdListProvider>.Instance).FetchListAsync(url, CancellationToken.None);

    private static string ListPage(string? nextHref, params string[] slugs)
        => "<html><body><ul class=\"poster-list\">"
            + string.Concat(slugs.Select(s => "<li><div class=\"film-poster\" data-film-id=\"1\" data-target-link=\"/film/" + s + "/\"></div></li>"))
            + "</ul>"
            + (nextHref == null ? string.Empty : "<div class=\"paginate-nextprev\"><a class=\"next\" href=\"" + nextHref + "\">Older</a></div>")
            + "</body></html>";

    [Theory]
    [InlineData("https://letterboxd.com/dave/list/x/", true)]
    [InlineData("http://www.letterboxd.com/dave/watchlist/", true)]
    [InlineData("https://LETTERBOXD.COM/dave/list/x/", true)]
    [InlineData("https://boxd.it/abc", false)]                          // Letterboxd's short links are not followed
    [InlineData("https://letterboxd.com.evil.test/dave/list/x/", false)]
    [InlineData("https://notletterboxd.com/dave/list/x/", false)]
    [InlineData("ftp://letterboxd.com/dave/list/x/", false)]
    [InlineData("letterboxd.com/dave/list/x/", false)]
    public void CanHandle_AcceptsOnlyLetterboxdHosts(string url, bool expected)
    {
        Assert.Equal(expected, new LetterboxdListProvider(null!, NullLogger<LetterboxdListProvider>.Instance).CanHandle(url));
    }

    [Theory]
    [InlineData("https://letterboxd.com/film/dune-2021/")]
    [InlineData("https://letterboxd.com/dave/films/")]
    [InlineData("https://letterboxd.com/dave/list/")]       // no list name
    [InlineData("https://letterboxd.com/dave/lists/")]      // the user's list index
    [InlineData("https://letterboxd.com/dave/")]
    public async Task FetchList_UnsupportedUrl_ThrowsWithoutARequest(string url)
    {
        var api = StubHttp.Answering(_ => null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Fetch(api, url));

        Assert.Empty(api.Requests);
    }

    // A list page Letterboxd refuses (403 from Cloudflare, rate limiting, an outage) fails the fetch.
    // The first request goes to the list URL with a trailing slash and browser-like headers.
    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task FetchList_RefusedListPage_ThrowsAfterOneRequest(HttpStatusCode status)
    {
        var api = new StubHttp(new() { ["/dave/list/official-top-250/"] = (status, "<html>Just a moment...</html>") });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://letterboxd.com/dave/list/official-top-250"));

        var request = Assert.Single(api.Requests);
        Assert.Equal("https://letterboxd.com/dave/list/official-top-250/", request.Uri.AbsoluteUri);
        Assert.Equal("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36", request.Header("User-Agent"));
        Assert.Equal("en-US, en; q=0.9", request.Header("Accept-Language"));  // as HttpClient formats it on the wire
    }

    // Pages are followed through the "next" link, relative to letterboxd.com, before any film page is
    // fetched. A later page that fails fails the whole fetch: the films already read are not returned
    // as if they were the whole list.
    [Fact]
    public async Task FetchList_FailedLaterListPage_ThrowsBeforeResolvingAnyFilm()
    {
        var api = new StubHttp(new()
        {
            ["/dave/watchlist/"] = (HttpStatusCode.OK, ListPage("/dave/watchlist/page/2/", "dune-2021", "the-matrix")),
            ["/dave/watchlist/page/2/"] = (HttpStatusCode.ServiceUnavailable, string.Empty),
        });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://letterboxd.com/dave/watchlist/"));

        Assert.Equal(["/dave/watchlist/", "/dave/watchlist/page/2/"], api.Paths);
        Assert.All(api.Requests, r => Assert.Equal("letterboxd.com", r.Uri.Host));
    }

    private const string ChallengePage = "<html><head><title>Just a moment...</title></head><body></body></html>";

    // A list page that answers 200 without a single film (a bot-challenge page, changed markup) is a page
    // that could not be read, not an empty list: the fetch fails instead of emptying the smart list.
    [Fact]
    public async Task FetchList_ListPageWithoutFilms_Throws()
    {
        var api = new StubHttp(new() { ["/dave/list/official-top-250/"] = (HttpStatusCode.OK, ChallengePage) });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://letterboxd.com/dave/list/official-top-250"));

        Assert.Single(api.Requests);
    }

    // The same on a later page: the films already read are not returned as if they were the whole list.
    // (Before the fix this test reaches film resolution and waits the provider's 350 ms delay once.)
    [Fact]
    public async Task FetchList_LaterListPageWithoutFilms_ThrowsBeforeResolvingAnyFilm()
    {
        var api = new StubHttp(new()
        {
            ["/dave/watchlist/"] = (HttpStatusCode.OK, ListPage("/dave/watchlist/page/2/", "dune-2021")),
            ["/dave/watchlist/page/2/"] = (HttpStatusCode.OK, ChallengePage),
        });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://letterboxd.com/dave/watchlist/"));

        Assert.Equal(["/dave/watchlist/", "/dave/watchlist/page/2/"], api.Paths);
    }
}
