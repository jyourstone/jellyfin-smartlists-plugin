using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartLists.Services.ExternalList
{
    /// <summary>
    /// Fetches list items from public Letterboxd list pages.
    /// Uses a two-step approach: scrapes the list page for film slugs,
    /// then fetches each film page to extract the TMDB ID.
    /// Supports URLs like https://letterboxd.com/{user}/list/{name}/
    /// and https://letterboxd.com/{user}/watchlist/
    /// </summary>
    public partial class LetterboxdListProvider : IExternalListProvider
    {
        private const string BaseUrl = "https://letterboxd.com";
        private const int MaxConcurrentFilmRequests = 3;
        private const int MaxPages = 50;

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<LetterboxdListProvider> _logger;

        /// <summary>
        /// In-memory cache of film slug → TMDB ID, persists across refreshes within the same Jellyfin session.
        /// Avoids re-fetching individual film pages for films already resolved.
        /// </summary>
        private static readonly ConcurrentDictionary<string, string> _slugToTmdbCache = new(StringComparer.OrdinalIgnoreCase);

        public LetterboxdListProvider(IHttpClientFactory httpClientFactory, ILogger<LetterboxdListProvider> logger)
        {
            _httpClientFactory = httpClientFactory;
            _logger = logger;
        }

        /// <summary>
        /// Gets the pause before each film page request (rate limiting). Tests replace it.
        /// </summary>
        internal Func<CancellationToken, Task> FilmRequestPause { get; init; } =
            cancellationToken => Task.Delay(TimeSpan.FromMilliseconds(350), cancellationToken);

        /// <inheritdoc />
        public bool CanHandle(string url)
        {
            return !string.IsNullOrWhiteSpace(url)
                && Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                && (uri.Host.Equals("letterboxd.com", StringComparison.OrdinalIgnoreCase)
                    || uri.Host.EndsWith(".letterboxd.com", StringComparison.OrdinalIgnoreCase));
        }

        /// <inheritdoc />
        public async Task<ExternalListResult> FetchListAsync(string url, CancellationToken cancellationToken, int maxItems = 0)
        {
            var result = new ExternalListResult();

            if (!LetterboxdUrlPattern().IsMatch(url))
            {
                throw new InvalidOperationException(
                    "Invalid Letterboxd URL. Expected formats: https://letterboxd.com/{user}/list/{name}/ or https://letterboxd.com/{user}/watchlist/");
            }

            _logger.LogInformation("Fetching Letterboxd list: {Url} (maxItems: {MaxItems})", url, maxItems);

            // Step 1: Scrape list pages for film slugs
            var filmSlugs = await FetchAllFilmSlugsAsync(url, maxItems, result, cancellationToken).ConfigureAwait(false);

            _logger.LogInformation("Found {Count} films on Letterboxd list, resolving TMDB IDs...", filmSlugs.Count);

            // Step 2: Resolve TMDB IDs for each film (with concurrency limit and caching)
            await ResolveFilmTmdbIdsAsync(filmSlugs, result, cancellationToken).ConfigureAwait(false);

            result.TotalItems = result.TmdbIds.Count;
            result.IsComplete = maxItems <= 0 || filmSlugs.Count < maxItems;
            _logger.LogInformation(
                "Fetched {Count} items with TMDB IDs from Letterboxd list {Url} ({Cached} from cache)",
                result.TotalItems,
                url,
                filmSlugs.Count - _uncachedCount);

            return result;
        }

        /// <summary>
        /// Tracks how many film pages were fetched (not cached) during the current FetchListAsync call.
        /// </summary>
        private int _uncachedCount;

        /// <summary>
        /// Fetches all film slugs from the list, handling pagination.
        /// Returns a list of (slug, position) tuples preserving list order.
        /// </summary>
        private async Task<List<string>> FetchAllFilmSlugsAsync(string url, int maxItems, ExternalListResult result, CancellationToken cancellationToken)
        {
            var slugs = new List<string>();
            var normalizedUrl = url.TrimEnd('/') + "/";
            var currentPageUrl = normalizedUrl;

            int page;
            for (page = 1; page <= MaxPages; page++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var html = await FetchPageAsync(currentPageUrl, cancellationToken).ConfigureAwait(false);

                // Extract film slugs from data-target-link attributes. A page without any (a bot-challenge page,
                // changed markup) could not be read
                var matches = FilmTargetLinkPattern().Matches(html);
                if (matches.Count == 0)
                {
                    throw new HttpRequestException(
                        string.Format(CultureInfo.InvariantCulture, "Letterboxd returned a page without any films for {0}", currentPageUrl));
                }

                foreach (Match match in matches)
                {
                    slugs.Add(match.Groups[1].Value);

                    // Stop early if we have enough slugs
                    if (maxItems > 0 && slugs.Count >= maxItems)
                    {
                        break;
                    }
                }

                // Stop pagination if we have enough slugs
                if (maxItems > 0 && slugs.Count >= maxItems)
                {
                    break;
                }

                // Check for next page
                var nextMatch = NextPagePattern().Match(html);
                if (!nextMatch.Success)
                {
                    break;
                }

                // Build next page URL from relative href
                currentPageUrl = BaseUrl + nextMatch.Groups[1].Value;
            }

            // Only the page limit ends the loop without a break, and only after a page with a next link:
            // the list goes on, and the pages read are used, so the refresh says so
            if (page > MaxPages)
            {
                result.Warning = string.Format(
                    CultureInfo.InvariantCulture,
                    "Letterboxd list {0} has more than {1} pages; only the first {1} pages were read",
                    url,
                    MaxPages);
            }

            return slugs;
        }

        /// <summary>
        /// Resolves TMDB IDs for each film slug by fetching individual film pages.
        /// Uses an in-memory cache to avoid redundant requests across refreshes.
        /// </summary>
        private async Task ResolveFilmTmdbIdsAsync(
            List<string> filmSlugs,
            ExternalListResult result,
            CancellationToken cancellationToken)
        {
            _uncachedCount = 0;
            using var semaphore = new SemaphoreSlim(MaxConcurrentFilmRequests, MaxConcurrentFilmRequests);
            var resultLock = new object();
            var tasks = new List<Task>();

            // Set by the first film page that fails, for this loop and for the film requests still pausing
            var filmFailed = new StrongBox<bool>();

            for (int i = 0; i < filmSlugs.Count; i++)
            {
                var slug = filmSlugs[i];
                var position = i;

                // Check cache first (no need for semaphore)
                if (_slugToTmdbCache.TryGetValue(slug, out var cachedTmdbId))
                {
                    lock (resultLock)
                    {
                        result.AddProviderIds(ExternalListItemKind.Movie, null, cachedTmdbId, null, position);
                    }

                    continue;
                }

                await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);

                // A film page that failed fails the fetch: start no more requests, let those in flight finish
                if (Volatile.Read(ref filmFailed.Value))
                {
                    break;
                }

                tasks.Add(FetchFilmTmdbIdAsync(slug, position, result, resultLock, semaphore, filmFailed, cancellationToken));
            }

            // Throws the first film page failure: the films resolved are not the whole list
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        /// <summary>
        /// Fetches a single film page to extract its TMDB ID. A page that cannot be fetched throws;
        /// a page without a TMDB ID leaves the film out.
        /// </summary>
        private async Task FetchFilmTmdbIdAsync(
            string slug,
            int position,
            ExternalListResult result,
            object resultLock,
            SemaphoreSlim semaphore,
            StrongBox<bool> filmFailed,
            CancellationToken cancellationToken)
        {
            try
            {
                Interlocked.Increment(ref _uncachedCount);

                // Rate-limit: small delay before each request
                await FilmRequestPause(cancellationToken).ConfigureAwait(false);

                // Another film page failed during the pause: the fetch fails anyway, so send nothing more
                if (Volatile.Read(ref filmFailed.Value))
                {
                    return;
                }

                var filmUrl = BaseUrl + "/film/" + slug + "/";
                var html = await FetchPageAsync(filmUrl, cancellationToken).ConfigureAwait(false);

                // Extract data-tmdb-id from the <body> tag
                var match = TmdbIdPattern().Match(html);
                if (match.Success)
                {
                    var tmdbId = match.Groups[1].Value;
                    _slugToTmdbCache.TryAdd(slug, tmdbId);
                    lock (resultLock)
                    {
                        result.AddProviderIds(ExternalListItemKind.Movie, null, tmdbId, null, position);
                    }
                }
                else if (FilmPagePattern().IsMatch(html))
                {
                    _logger.LogDebug("No TMDB ID found for Letterboxd film: {Slug}", slug);
                }
                else
                {
                    // Not a film page (a bot-challenge page answered with 200, changed markup): it could not be
                    // read, which is not the same as a film without a TMDB ID
                    throw new HttpRequestException(
                        string.Format(CultureInfo.InvariantCulture, "Letterboxd returned a page that is not a film page for {0}", filmUrl));
                }
            }
            catch
            {
                // Set before the permit is released below, so neither the loop nor a pausing request misses it
                Volatile.Write(ref filmFailed.Value, true);
                throw;
            }
            finally
            {
                semaphore.Release();
            }
        }

        /// <summary>
        /// Fetches a page with browser-like headers to avoid Cloudflare blocks.
        /// </summary>
        private async Task<string> FetchPageAsync(string url, CancellationToken cancellationToken)
        {
            var httpClient = _httpClientFactory.CreateClient("LetterboxdList");
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", ExternalListUserAgent.Resolve("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36"));
            request.Headers.Add("Accept-Language", "en-US,en;q=0.9");

            using var response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    string.Format(CultureInfo.InvariantCulture, "Letterboxd returned {0} for {1}", response.StatusCode, url));
            }

            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Matches Letterboxd list and watchlist URLs:
        /// https://letterboxd.com/{user}/list/{name}/
        /// https://letterboxd.com/{user}/watchlist/
        /// </summary>
        [GeneratedRegex(@"letterboxd\.com/[\w-]+/(list/[\w-]+|watchlist)", RegexOptions.IgnoreCase)]
        private static partial Regex LetterboxdUrlPattern();

        /// <summary>
        /// Extracts film slugs from data-target-link attributes: data-target-link="/film/{slug}/"
        /// </summary>
        [GeneratedRegex(@"data-target-link=""/film/([\w-]+)/""", RegexOptions.None)]
        private static partial Regex FilmTargetLinkPattern();

        /// <summary>
        /// Matches the "Next" pagination link: class="next" href="/user/list/name/page/2/"
        /// </summary>
        [GeneratedRegex(@"class=""next""\s+href=""([^""]+)""", RegexOptions.None)]
        private static partial Regex NextPagePattern();

        /// <summary>
        /// Extracts the TMDB ID from the body tag: data-tmdb-id="238"
        /// </summary>
        [GeneratedRegex(@"data-tmdb-id=""(\d+)""", RegexOptions.None)]
        private static partial Regex TmdbIdPattern();

        /// <summary>
        /// Matches what marks a page as a Letterboxd film page, with or without a TMDB ID: the body's
        /// data-type="film", or the og:url of a film. Either is enough, so one of them changing does not
        /// fail every list that holds a film without a TMDB ID.
        /// </summary>
        [GeneratedRegex(@"data-type=""film""|property=""og:url""\s+content=""https://letterboxd\.com/film/", RegexOptions.None)]
        private static partial Regex FilmPagePattern();
    }
}
