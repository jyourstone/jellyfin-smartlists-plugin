using System.Net;
using Jellyfin.Plugin.SmartLists.Services.ExternalList;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.ExternalList;

/// <summary>
/// Letterboxd lists are scraped from HTML: list pages give film slugs, then each film page gives its TMDB id.
/// The page markup here is hand-written from the provider's own patterns (data-target-link="/film/{slug}/",
/// class="next" href="...", data-tmdb-id="..."); none is a captured Letterboxd page. The film page's body tag
/// has the attributes of a real one (data-type="film", then data-tmdb-type and data-tmdb-id when the film has one).
///
/// The provider pauses 350 ms before each film page request; every fetch here replaces that pause.
///
/// Resolved film slugs are cached for the whole process (a static cache), so each test uses slugs no other
/// test uses.
/// </summary>
public class LetterboxdListProviderTests
{
    private static LetterboxdListProvider Provider(StubHttp api)
        => new(api, NullLogger<LetterboxdListProvider>.Instance) { FilmRequestPause = _ => Task.CompletedTask };

    private static Task<ExternalListResult> Fetch(StubHttp api, string url)
        => Provider(api).FetchListAsync(url, CancellationToken.None);

    private static string FilmPage(string? tmdbId)
        => "<html><body class=\"film\" data-type=\"film\"" + (tmdbId == null ? string.Empty : " data-tmdb-type=\"movie\" data-tmdb-id=\"" + tmdbId + "\"") + "></body></html>";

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

    private const string ChallengePage = "<html><head><title>Just a moment...</title></head><body></body></html>";

    // A list page Letterboxd refuses (403 from Cloudflare, rate limiting, an outage) fails the fetch.
    // The first request goes to the list URL with a trailing slash and browser-like headers.
    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.OK)]   // 200 without a single film (a bot-challenge page, changed markup): could not be read, not an empty list
    public async Task FetchList_FailedListPage_ThrowsAfterOneRequest(HttpStatusCode status)
    {
        var api = new StubHttp(new() { ["/dave/list/official-top-250/"] = (status, ChallengePage) });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://letterboxd.com/dave/list/official-top-250"));

        var request = Assert.Single(api.Requests);
        Assert.Equal("https://letterboxd.com/dave/list/official-top-250/", request.Uri.AbsoluteUri);
        Assert.Equal("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36", request.Header("User-Agent"));
        Assert.Equal("en-US, en; q=0.9", request.Header("Accept-Language"));  // as HttpClient formats it on the wire
    }

    // Pages are followed through the "next" link, relative to letterboxd.com, before any film page is
    // fetched. A later page that fails fails the whole fetch: the films already read are not returned
    // as if they were the whole list.
    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "")]
    [InlineData(HttpStatusCode.OK, ChallengePage)]   // 200 without films (without the fix it reaches film resolution)
    public async Task FetchList_FailedLaterListPage_ThrowsBeforeResolvingAnyFilm(HttpStatusCode status, string body)
    {
        var api = new StubHttp(new()
        {
            ["/dave/watchlist/"] = (HttpStatusCode.OK, ListPage("/dave/watchlist/page/2/", "dune-2021", "the-matrix")),
            ["/dave/watchlist/page/2/"] = (status, body),
        });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://letterboxd.com/dave/watchlist/"));

        Assert.Equal(["/dave/watchlist/", "/dave/watchlist/page/2/"], api.Paths);
        Assert.All(api.Requests, r => Assert.Equal("letterboxd.com", r.Uri.Host));
    }

    // Every list page is read, then each film page gives the film's TMDB id at its place in the list.
    // A film page that loads without a TMDB id is left out; the films after it keep their places.
    [Fact]
    public async Task FetchList_ResolvesEachFilmInListOrder()
    {
        var api = new StubHttp(new()
        {
            ["/dave/list/order/"] = (HttpStatusCode.OK, ListPage("/dave/list/order/page/2/", "order-a", "order-b")),
            ["/dave/list/order/page/2/"] = (HttpStatusCode.OK, ListPage(null, "order-c", "order-d")),
            ["/film/order-a/"] = (HttpStatusCode.OK, FilmPage("238")),
            ["/film/order-b/"] = (HttpStatusCode.OK, FilmPage(null)),
            ["/film/order-c/"] = (HttpStatusCode.OK, FilmPage("680")),
            ["/film/order-d/"] = (HttpStatusCode.OK, FilmPage("603")),
        });

        var result = await Fetch(api, "https://letterboxd.com/dave/list/order/");

        Assert.Equal(
            [new ExternalListEntry(0, ExternalListItemKind.Movie, null, "238", null, null, null),
             new ExternalListEntry(2, ExternalListItemKind.Movie, null, "680", null, null, null),
             new ExternalListEntry(3, ExternalListItemKind.Movie, null, "603", null, null, null)],
            result.Entries.OrderBy(e => e.Position));
        Assert.Equal(3, result.TotalItems);
        Assert.True(result.IsComplete);
        Assert.Equal(6, api.Requests.Count);
    }

    // A film page that cannot be fetched fails the whole fetch: the films resolved are not the whole list.
    [Fact]
    public async Task FetchList_FailedFilmPage_Throws()
    {
        var api = new StubHttp(new()
        {
            ["/dave/list/blocked/"] = (HttpStatusCode.OK, ListPage(null, "blocked-a", "blocked-b", "blocked-c")),
            ["/film/blocked-a/"] = (HttpStatusCode.OK, FilmPage("238")),
            ["/film/blocked-b/"] = (HttpStatusCode.ServiceUnavailable, string.Empty),
            ["/film/blocked-c/"] = (HttpStatusCode.OK, FilmPage("603")),
        });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://letterboxd.com/dave/list/blocked/"));

        Assert.Contains("/film/blocked-b/", api.Paths);
    }

    // A page that is not a film page (a bot-challenge page answered with 200) is a failed fetch too: read as
    // "this film has no TMDB id", every film behind the challenge would drop out of the list.
    [Fact]
    public async Task FetchList_FilmPageThatIsNotAFilmPage_Throws()
    {
        var api = new StubHttp(new()
        {
            ["/dave/list/challenged/"] = (HttpStatusCode.OK, ListPage(null, "challenged-a", "challenged-b")),
            ["/film/challenged-a/"] = (HttpStatusCode.OK, FilmPage("238")),
            ["/film/challenged-b/"] = (HttpStatusCode.OK, ChallengePage),
        });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(api, "https://letterboxd.com/dave/list/challenged/"));
    }

    // A film request still in its pause when another film page fails is never sent: after a failure (a rate
    // limit, a bot challenge) more requests only make it worse.
    [Fact]
    public async Task FetchList_FilmRequestPausingWhenAnotherFails_IsNotSent()
    {
        var api = new StubHttp(new()
        {
            ["/dave/list/pausing/"] = (HttpStatusCode.OK, ListPage(null, "pausing-a", "pausing-b")),
            ["/film/pausing-a/"] = (HttpStatusCode.OK, FilmPage("238")),
            ["/film/pausing-b/"] = (HttpStatusCode.ServiceUnavailable, string.Empty),
        });
        // The first film request stays in its pause until released; the second is sent at once and fails
        var firstPause = new TaskCompletionSource();
        var pauses = 0;
        var provider = new LetterboxdListProvider(api, NullLogger<LetterboxdListProvider>.Instance)
        {
            FilmRequestPause = _ => Interlocked.Increment(ref pauses) == 1 ? firstPause.Task : Task.CompletedTask,
        };

        var fetch = provider.FetchListAsync("https://letterboxd.com/dave/list/pausing/", CancellationToken.None);
        // The fake answers at once, so the second film has failed by the time the call comes back
        Assert.Contains("/film/pausing-b/", api.Paths);
        firstPause.SetResult();

        await Assert.ThrowsAsync<HttpRequestException>(() => fetch);
        Assert.DoesNotContain("/film/pausing-a/", api.Paths);
    }

    // The films resolved before the failure stay cached, so the next fetch asks only for the rest.
    [Fact]
    public async Task FetchList_AfterAFailedFilmPage_AsksOnlyForTheFilmsNotResolved()
    {
        const string url = "https://letterboxd.com/dave/list/retry/";
        var list = ListPage(null, "retry-a", "retry-b", "retry-c");
        var first = new StubHttp(new()
        {
            ["/dave/list/retry/"] = (HttpStatusCode.OK, list),
            ["/film/retry-a/"] = (HttpStatusCode.OK, FilmPage("238")),
            ["/film/retry-b/"] = (HttpStatusCode.OK, FilmPage("680")),
            ["/film/retry-c/"] = (HttpStatusCode.TooManyRequests, string.Empty),
        });
        var second = new StubHttp(new()
        {
            ["/dave/list/retry/"] = (HttpStatusCode.OK, list),
            ["/film/retry-c/"] = (HttpStatusCode.OK, FilmPage("603")),
        });

        await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(first, url));
        var result = await Fetch(second, url);

        Assert.Equal(["/dave/list/retry/", "/film/retry-c/"], second.Paths);
        Assert.Equal(["238", "680", "603"], result.Entries.OrderBy(e => e.Position).Select(e => e.TmdbId));
    }

    /// <summary>
    /// A list of <paramref name="pages"/> pages at <paramref name="listPath"/>, one film on each: film
    /// {prefix}{n} on page n, whose film page gives TMDB id n.
    /// </summary>
    private static StubHttp LongList(string listPath, string prefix, int pages)
        => StubHttp.Answering(r =>
        {
            for (var page = 1; page <= pages; page++)
            {
                if (r.Path == (page == 1 ? listPath : listPath + "page/" + page + "/"))
                {
                    return (HttpStatusCode.OK, ListPage(page < pages ? listPath + "page/" + (page + 1) + "/" : null, prefix + page));
                }

                if (r.Path == "/film/" + prefix + page + "/")
                {
                    return (HttpStatusCode.OK, FilmPage(page.ToString()));
                }
            }

            return null;
        });

    // A list longer than 50 pages is read up to page 50 and used, but no longer silently: the refresh is told
    // that only the first 50 pages were read. The result still counts as complete, so it is reused in the run.
    [Fact]
    public async Task FetchList_LongerThan50Pages_ReadsThe50PagesAndWarns()
    {
        const string url = "https://letterboxd.com/dave/list/pagelimit-over/";
        var api = LongList("/dave/list/pagelimit-over/", "pagelimit-over-", 51);

        var result = await Fetch(api, url);

        Assert.Equal(
            "Letterboxd list https://letterboxd.com/dave/list/pagelimit-over/ has more than 50 pages; only the first 50 pages were read",
            result.Warning);
        Assert.True(result.IsComplete);
        Assert.Equal(50, api.Paths.Count(p => p.StartsWith("/dave/list/pagelimit-over/", StringComparison.Ordinal)));
        Assert.DoesNotContain("/dave/list/pagelimit-over/page/51/", api.Paths);
        Assert.DoesNotContain("/film/pagelimit-over-51/", api.Paths);
        Assert.Contains("50", result.Entries.Select(e => e.TmdbId));
        Assert.Equal(50, result.TotalItems);
    }

    // A list of exactly 50 pages is read whole: page 50 has no next link, so nothing is left out.
    [Fact]
    public async Task FetchList_Exactly50Pages_DoesNotWarn()
    {
        var api = LongList("/dave/list/pagelimit-exact/", "pagelimit-exact-", 50);

        var result = await Fetch(api, "https://letterboxd.com/dave/list/pagelimit-exact/");

        Assert.Null(result.Warning);
        Assert.Equal(50, result.TotalItems);
    }

    // A fetch limited to a number of films stops when it has them, here on page 50 of a longer list: the
    // limit asked for, not the page limit, ended it.
    [Fact]
    public async Task FetchList_StoppedByMaxItems_DoesNotWarn()
    {
        var api = LongList("/dave/list/pagelimit-capped/", "pagelimit-capped-", 60);

        var result = await Provider(api).FetchListAsync("https://letterboxd.com/dave/list/pagelimit-capped/", CancellationToken.None, maxItems: 50);

        Assert.Null(result.Warning);
        Assert.False(result.IsComplete);
        Assert.DoesNotContain("/dave/list/pagelimit-capped/page/51/", api.Paths);
    }
}
