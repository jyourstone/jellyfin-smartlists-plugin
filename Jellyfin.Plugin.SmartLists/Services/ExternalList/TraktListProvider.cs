using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartLists.Services.ExternalList
{
    /// <summary>
    /// Fetches list items from the Trakt API.
    /// Supports user lists, watchlists, and chart/trending endpoints.
    /// URLs like https://trakt.tv/users/{user}/lists/{list} or https://trakt.tv/movies/trending
    /// </summary>
    public partial class TraktListProvider : IExternalListProvider
    {
        private const string ApiBaseUrl = "https://api.trakt.tv";
        private const int PageSize = 100;

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<TraktListProvider> _logger;

        public TraktListProvider(IHttpClientFactory httpClientFactory, ILogger<TraktListProvider> logger)
        {
            _httpClientFactory = httpClientFactory;
            _logger = logger;
        }

        /// <inheritdoc />
        public bool CanHandle(string url)
        {
            return !string.IsNullOrWhiteSpace(url)
                && Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                && (uri.Host.Equals("trakt.tv", StringComparison.OrdinalIgnoreCase)
                    || uri.Host.EndsWith(".trakt.tv", StringComparison.OrdinalIgnoreCase));
        }

        /// <inheritdoc />
        public Task<ExternalListResult> FetchListAsync(string url, CancellationToken cancellationToken, int maxItems = 0)
        {
            var clientId = Plugin.Instance?.Configuration?.TraktClientId ?? string.Empty;
            if (string.IsNullOrWhiteSpace(clientId))
            {
                throw new InvalidOperationException(
                    "Trakt client ID is not configured. Set the client ID in Settings > External Lists.");
            }

            return FetchListAsync(url, clientId, maxItems, cancellationToken);
        }

        /// <summary>
        /// Fetches the list with the given client ID, under the <see cref="IExternalListProvider.FetchListAsync"/> contract.
        /// </summary>
        internal async Task<ExternalListResult> FetchListAsync(string url, string clientId, int maxItems, CancellationToken cancellationToken)
        {
            var result = new ExternalListResult();

            // Determine which API endpoint to call based on the URL
            var apiPath = ResolveApiPath(url);
            if (apiPath == null)
            {
                throw new InvalidOperationException(
                    "Invalid Trakt URL. Supported formats: https://trakt.tv/users/{user}/lists/{list}, " +
                    "https://trakt.tv/users/{user}/watchlist, " +
                    "https://trakt.tv/movies/trending, https://trakt.tv/shows/popular, etc.");
            }

            _logger.LogInformation("Fetching Trakt list: {Url} -> {ApiPath}", url, apiPath);

            var httpClient = _httpClientFactory.CreateClient("TraktList");
            int page = 1;
            int totalFetched = 0;
            int position = 0;

            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var requestUrl = $"{ApiBaseUrl}{apiPath}?page={page}&limit={PageSize}&extended=full";

                    // A transient status (429, 502, 503, 504) is asked for once more: a chart has no page cap
                    using var response = await ExternalListRetry.SendAsync(
                        () => SendPageRequestAsync(httpClient, requestUrl, clientId, cancellationToken),
                        cancellationToken).ConfigureAwait(false);

                    // Also on a later page: the pages already read returned as complete would drop the rest from the smart list
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new HttpRequestException(DescribeFailure(response.StatusCode, apiPath));
                    }

                    var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    // A null body holds no list: not an empty list or the end of one
                    var items = JsonSerializer.Deserialize<TraktListItem[]>(json)
                        ?? throw new JsonException("Trakt returned no list items for " + apiPath);

                    if (items.Length == 0)
                    {
                        break;
                    }

                    foreach (var item in items)
                    {
                        AddItemIds(item, result, ref position);
                        totalFetched++;
                    }

                    // Stop early if we have enough items
                    if (maxItems > 0 && position >= maxItems)
                    {
                        break;
                    }

                    // Check pagination headers
                    if (response.Headers.TryGetValues("X-Pagination-Page-Count", out var pageCountValues))
                    {
                        var pageCountStr = string.Join("", pageCountValues);
                        if (int.TryParse(pageCountStr, CultureInfo.InvariantCulture, out var totalPages) && page >= totalPages)
                        {
                            break;
                        }
                    }
                    else if (items.Length < PageSize)
                    {
                        break;
                    }

                    page++;
                }
            }
            catch (OperationCanceledException)
            {
                _logger.LogDebug("Trakt fetch cancelled for {Url}", url);
                throw;
            }

            result.TotalItems = totalFetched;
            result.IsComplete = maxItems <= 0 || totalFetched < maxItems;
            _logger.LogInformation(
                "Fetched {Count} items from Trakt {Url} (IMDb: {ImdbCount}, TMDB: {TmdbCount}, TVDB: {TvdbCount})",
                totalFetched, url, result.ImdbIds.Count, result.TmdbIds.Count, result.TvdbIds.Count);

            return result;
        }

        /// <summary>
        /// Sends one page request with the Trakt headers.
        /// </summary>
        private static async Task<HttpResponseMessage> SendPageRequestAsync(HttpClient httpClient, string requestUrl, string clientId, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, requestUrl);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.Add("trakt-api-version", "2");
            request.Headers.Add("trakt-api-key", clientId);
            request.Headers.TryAddWithoutValidation("User-Agent", ExternalListUserAgent.Resolve("JellyfinSmartLists/1.0"));

            return await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Turns a Trakt error status into a message that says what the user actually needs to fix.
        /// Trakt uses 403 for a rejected client ID and 426 for VIP-only endpoints, so a bare status
        /// name leaves the user guessing (and wrongly suspecting their list is private).
        /// </summary>
        internal static string DescribeFailure(HttpStatusCode statusCode, string apiPath)
        {
            return statusCode switch
            {
                HttpStatusCode.Forbidden =>
                    "Trakt rejected the client ID (invalid API key or unapproved app). Check the client ID in Settings > External Lists - note that even public lists require one.",
                HttpStatusCode.UpgradeRequired =>
                    $"This Trakt endpoint ({apiPath}) requires a Trakt VIP subscription.",
                _ => $"Trakt API returned {statusCode} for {apiPath}",
            };
        }

        internal static void AddItemIds(TraktListItem item, ExternalListResult result, ref int position)
        {
            // Items can be wrapped (list items) or direct (trending/popular)
            var kind = ExternalListItemKind.Unknown;
            var ids = item.Ids;
            TraktMedia? media = null;
            if (item.Episode?.Ids != null)
            {
                kind = ExternalListItemKind.Episode;
                ids = item.Episode.Ids;
                media = item.Episode;
            }
            else if (item.Movie?.Ids != null)
            {
                kind = ExternalListItemKind.Movie;
                ids = item.Movie.Ids;
                media = item.Movie;
            }
            else if (item.Show?.Ids != null)
            {
                kind = ExternalListItemKind.Show;
                ids = item.Show.Ids;
                media = item.Show;
            }

            if (ids == null)
            {
                return;
            }

            // TryAdd keeps first/lowest position for duplicates
            result.AddProviderIds(kind, ids.Imdb, ids.Tmdb, ids.Tvdb, position, media?.Title ?? item.Title, media?.Year ?? item.Year);
            position++;
        }

        /// <summary>
        /// Resolves a trakt.tv URL to the corresponding API path.
        /// </summary>
        internal static string? ResolveApiPath(string url)
        {
            // User list: https://trakt.tv/users/{user}/lists/{list}
            var userListMatch = UserListPattern().Match(url);
            if (userListMatch.Success)
            {
                var user = userListMatch.Groups[1].Value;
                var list = userListMatch.Groups[2].Value;
                return $"/users/{Uri.EscapeDataString(user)}/lists/{Uri.EscapeDataString(list)}/items";
            }

            // User watchlist: https://trakt.tv/users/{user}/watchlist
            var watchlistMatch = WatchlistPattern().Match(url);
            if (watchlistMatch.Success)
            {
                var user = watchlistMatch.Groups[1].Value;
                return $"/users/{Uri.EscapeDataString(user)}/watchlist";
            }

            // Chart endpoints: https://trakt.tv/movies/trending, /shows/popular, etc.
            var chartMatch = ChartPattern().Match(url);
            if (chartMatch.Success)
            {
                var mediaType = chartMatch.Groups[1].Value.ToLowerInvariant();
                var chartType = chartMatch.Groups[2].Value.ToLowerInvariant();

                // Map URL chart types to API paths
                return chartType switch
                {
                    "trending" => $"/{mediaType}/trending",
                    "popular" => $"/{mediaType}/popular",
                    "watched" => $"/{mediaType}/watched/weekly",
                    "played" => $"/{mediaType}/played/weekly",
                    "collected" => $"/{mediaType}/collected/weekly",
                    "anticipated" => $"/{mediaType}/anticipated",
                    "boxoffice" when mediaType == "movies" => "/movies/boxoffice",
                    _ => null
                };
            }

            return null;
        }

        /// <summary>
        /// Matches Trakt user list URLs: https://trakt.tv/users/{user}/lists/{list}
        /// </summary>
        [GeneratedRegex(@"trakt\.tv/users/([^/]+)/lists/([^/?#]+)", RegexOptions.IgnoreCase)]
        private static partial Regex UserListPattern();

        /// <summary>
        /// Matches Trakt watchlist URLs: https://trakt.tv/users/{user}/watchlist
        /// </summary>
        [GeneratedRegex(@"trakt\.tv/users/([^/]+)/watchlist", RegexOptions.IgnoreCase)]
        private static partial Regex WatchlistPattern();

        /// <summary>
        /// Matches Trakt chart URLs: https://trakt.tv/movies/trending, /shows/popular, etc.
        /// </summary>
        [GeneratedRegex(@"trakt\.tv/(movies|shows)/(trending|popular|watched|played|collected|anticipated|boxoffice)", RegexOptions.IgnoreCase)]
        private static partial Regex ChartPattern();
    }
}
