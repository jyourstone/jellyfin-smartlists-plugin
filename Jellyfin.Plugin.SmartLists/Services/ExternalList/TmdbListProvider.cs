using System;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartLists.Services.ExternalList
{
    /// <summary>
    /// Fetches list items from the TMDB API (api.themoviedb.org/3).
    /// Supports user lists, collections, popular, top-rated, trending, and other chart endpoints.
    /// URLs like https://www.themoviedb.org/list/8136 or https://www.themoviedb.org/movie/popular
    /// </summary>
    public partial class TmdbListProvider : IExternalListProvider
    {
        private const string ApiBaseUrl = "https://api.themoviedb.org/3";
        private const int MaxPages = 500; // Safety limit to prevent runaway pagination

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<TmdbListProvider> _logger;

        public TmdbListProvider(IHttpClientFactory httpClientFactory, ILogger<TmdbListProvider> logger)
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
                && (uri.Host.Equals("themoviedb.org", StringComparison.OrdinalIgnoreCase)
                    || uri.Host.EndsWith(".themoviedb.org", StringComparison.OrdinalIgnoreCase));
        }

        /// <inheritdoc />
        public async Task<ExternalListResult> FetchListAsync(string url, CancellationToken cancellationToken, int maxItems = 0)
        {
            var tmdbApiKey = Plugin.Instance?.Configuration?.TmdbApiKey ?? string.Empty;
            if (string.IsNullOrWhiteSpace(tmdbApiKey))
            {
                throw new InvalidOperationException(
                    "TMDB API key is not configured. Set the API key in Settings > External Lists.");
            }

            var result = new ExternalListResult();

            var (apiPath, endpointType, itemKind) = ResolveApiPath(url);
            if (apiPath == null)
            {
                throw new InvalidOperationException(
                    "Invalid TMDB URL. Supported formats: https://www.themoviedb.org/list/{id}, " +
                    "https://www.themoviedb.org/collection/{id}, " +
                    "https://www.themoviedb.org/movie/popular, https://www.themoviedb.org/tv/top-rated, " +
                    "https://www.themoviedb.org/trending/movie/week, etc.");
            }

            _logger.LogInformation("Fetching TMDB list: {Url} -> {ApiPath}", url, apiPath);

            var httpClient = _httpClientFactory.CreateClient("TmdbList");

            if (endpointType == TmdbEndpointType.UserList)
            {
                await FetchUserListAsync(httpClient, apiPath, tmdbApiKey, result, maxItems, cancellationToken).ConfigureAwait(false);
            }
            else if (endpointType == TmdbEndpointType.Collection)
            {
                await FetchCollectionAsync(httpClient, apiPath, tmdbApiKey, result, maxItems, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await FetchPaginatedAsync(httpClient, apiPath, tmdbApiKey, result, MaxPages, maxItems, itemKind, cancellationToken).ConfigureAwait(false);
            }

            result.IsComplete = maxItems <= 0 || result.TotalItems < maxItems;
            _logger.LogInformation(
                "Fetched {Count} items from TMDB {Url} (TMDB IDs: {TmdbCount})",
                result.TotalItems, url, result.TmdbIds.Count);

            return result;
        }

        internal static async Task FetchUserListAsync(
            HttpClient httpClient,
            string apiPath,
            string tmdbApiKey,
            ExternalListResult result,
            int maxItems,
            CancellationToken cancellationToken)
        {
            int page = 1;
            int totalFetched = 0;
            int position = 0;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var requestUrl = $"{ApiBaseUrl}{apiPath}?api_key={Uri.EscapeDataString(tmdbApiKey)}&page={page}";
                using var response = await httpClient.GetAsync(requestUrl, cancellationToken).ConfigureAwait(false);

                // Also on a later page: the pages already read returned as complete would drop the rest from the smart list
                if (!response.IsSuccessStatusCode)
                {
                    throw new HttpRequestException(
                        $"TMDB API returned {response.StatusCode} for {apiPath}");
                }

                var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var listResponse = JsonSerializer.Deserialize<TmdbListResponse>(json);

                if (listResponse?.Items == null || listResponse.Items.Length == 0)
                {
                    break;
                }

                foreach (var item in listResponse.Items)
                {
                    if (item.Id is int id and > 0)
                    {
                        // TryAdd keeps first/lowest position for duplicates
                        var (title, year) = GetTitleAndYear(item);
                        result.AddProviderIds(GetItemKind(item.MediaType, item), null, id, null, position, title, year);
                        totalFetched++;
                        position++;
                    }
                }

                // Stop early if we have enough items
                if (maxItems > 0 && position >= maxItems)
                {
                    break;
                }

                if (listResponse.TotalPages == null || page >= listResponse.TotalPages)
                {
                    break;
                }

                page++;
            }

            result.TotalItems = totalFetched;
        }

        internal static async Task FetchPaginatedAsync(
            HttpClient httpClient,
            string apiPath,
            string tmdbApiKey,
            ExternalListResult result,
            int maxPages,
            int maxItems,
            ExternalListItemKind fallbackKind,
            CancellationToken cancellationToken)
        {
            int totalFetched = 0;
            int position = 0;

            for (int page = 1; page <= maxPages; page++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var requestUrl = $"{ApiBaseUrl}{apiPath}?api_key={Uri.EscapeDataString(tmdbApiKey)}&page={page}";
                using var response = await httpClient.GetAsync(requestUrl, cancellationToken).ConfigureAwait(false);

                // Also on a later page: the pages already read returned as complete would drop the rest from the smart list
                if (!response.IsSuccessStatusCode)
                {
                    throw new HttpRequestException(
                        $"TMDB API returned {response.StatusCode} for {apiPath}");
                }

                var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var pageResponse = JsonSerializer.Deserialize<TmdbPageResponse>(json);

                if (pageResponse?.Results == null || pageResponse.Results.Length == 0)
                {
                    break;
                }

                foreach (var item in pageResponse.Results)
                {
                    if (item.Id is int id and > 0)
                    {
                        // TryAdd keeps first/lowest position for duplicates
                        var (title, year) = GetTitleAndYear(item);
                        result.AddProviderIds(GetItemKind(item.MediaType, item, fallbackKind), null, id, null, position, title, year);
                        totalFetched++;
                        position++;
                    }
                }

                // Stop early if we have enough items
                if (maxItems > 0 && position >= maxItems)
                {
                    break;
                }

                if (pageResponse.TotalPages != null && page >= pageResponse.TotalPages)
                {
                    break;
                }
            }

            result.TotalItems = totalFetched;
        }

        internal static async Task FetchCollectionAsync(
            HttpClient httpClient,
            string apiPath,
            string tmdbApiKey,
            ExternalListResult result,
            int maxItems,
            CancellationToken cancellationToken)
        {
            var requestUrl = $"{ApiBaseUrl}{apiPath}?api_key={Uri.EscapeDataString(tmdbApiKey)}";
            using var response = await httpClient.GetAsync(requestUrl, cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"TMDB API returned {response.StatusCode} for {apiPath}");
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var collectionResponse = JsonSerializer.Deserialize<TmdbCollectionResponse>(json);

            if (collectionResponse?.Parts == null || collectionResponse.Parts.Length == 0)
            {
                result.TotalItems = 0;
                return;
            }

            result.TotalItems = 0;
            foreach (var part in collectionResponse.Parts)
            {
                if (part.Id is int _ and > 0)
                {
                    result.TotalItems++;
                }
            }

            var position = 0;
            foreach (var item in collectionResponse.Parts)
            {
                if (maxItems > 0 && position >= maxItems)
                {
                    break;
                }

                if (item.Id is int id and > 0)
                {
                    var (title, year) = GetTitleAndYear(item);
                    result.AddProviderIds(ExternalListItemKind.Movie, null, id, null, position, title, year);
                    position++;
                }
            }
        }

        /// <summary>
        /// Resolves a themoviedb.org URL to the corresponding API path.
        /// Returns the API path and endpoint type.
        /// </summary>
        internal static (string? ApiPath, TmdbEndpointType EndpointType, ExternalListItemKind ItemKind) ResolveApiPath(string url)
        {
            // User list: https://www.themoviedb.org/list/{id}
            var listMatch = UserListPattern().Match(url);
            if (listMatch.Success)
            {
                return ($"/list/{listMatch.Groups[1].Value}", TmdbEndpointType.UserList, ExternalListItemKind.Unknown);
            }

            // Collection: https://www.themoviedb.org/collection/{id}
            var collectionMatch = CollectionPattern().Match(url);
            if (collectionMatch.Success)
            {
                return ($"/collection/{collectionMatch.Groups[1].Value}", TmdbEndpointType.Collection, ExternalListItemKind.Movie);
            }

            // Trending: https://www.themoviedb.org/trending/movie/week
            var trendingMatch = TrendingPattern().Match(url);
            if (trendingMatch.Success)
            {
                var mediaType = trendingMatch.Groups[1].Value.ToLowerInvariant();
                var window = trendingMatch.Groups[2].Value.ToLowerInvariant();
                return ($"/trending/{mediaType}/{window}", TmdbEndpointType.Paginated, GetItemKind(mediaType));
            }

            // Movie charts: https://www.themoviedb.org/movie/popular, /movie/top-rated, etc.
            var movieChartMatch = MovieChartPattern().Match(url);
            if (movieChartMatch.Success)
            {
                var chartType = movieChartMatch.Groups[1].Value.ToLowerInvariant();
                var apiChart = chartType switch
                {
                    "popular" => "popular",
                    "top-rated" => "top_rated",
                    "now-playing" => "now_playing",
                    "upcoming" => "upcoming",
                    _ => null
                };

                if (apiChart != null)
                {
                    return ($"/movie/{apiChart}", TmdbEndpointType.Paginated, ExternalListItemKind.Movie);
                }
            }

            // TV charts: https://www.themoviedb.org/tv/popular, /tv/top-rated, etc.
            var tvChartMatch = TvChartPattern().Match(url);
            if (tvChartMatch.Success)
            {
                var chartType = tvChartMatch.Groups[1].Value.ToLowerInvariant();
                var apiChart = chartType switch
                {
                    "popular" => "popular",
                    "top-rated" => "top_rated",
                    "airing-today" => "airing_today",
                    "on-the-air" => "on_the_air",
                    _ => null
                };

                if (apiChart != null)
                {
                    return ($"/tv/{apiChart}", TmdbEndpointType.Paginated, ExternalListItemKind.Show);
                }
            }

            // Bare /movie or /tv (no suffix) = popular
            // e.g. https://www.themoviedb.org/movie or https://www.themoviedb.org/tv
            var bareMatch = BareMediaPattern().Match(url);
            if (bareMatch.Success)
            {
                var mediaType = bareMatch.Groups[1].Value.ToLowerInvariant();
                return ($"/{mediaType}/popular", TmdbEndpointType.Paginated, GetItemKind(mediaType));
            }

            return (null, TmdbEndpointType.Paginated, ExternalListItemKind.Unknown);
        }

        /// <summary>
        /// Reads the display title and year: movies carry title/release_date, TV shows name/first_air_date.
        /// </summary>
        internal static (string? Title, int? Year) GetTitleAndYear(TmdbItem item)
        {
            var title = !string.IsNullOrEmpty(item.Title) ? item.Title : item.Name;
            var date = !string.IsNullOrEmpty(item.ReleaseDate) ? item.ReleaseDate : item.FirstAirDate;
            int? year = date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), CultureInfo.InvariantCulture, out var y) ? y : null;
            return (title, year);
        }

        internal static ExternalListItemKind GetItemKind(string? mediaType, TmdbItem? item = null, ExternalListItemKind fallbackKind = ExternalListItemKind.Unknown)
        {
            var normalizedMediaType = mediaType?.Trim().ToLowerInvariant();
            var kind = normalizedMediaType switch
            {
                "movie" => ExternalListItemKind.Movie,
                "tv" => ExternalListItemKind.Show,
                _ => ExternalListItemKind.Unknown
            };

            if (kind != ExternalListItemKind.Unknown)
            {
                return kind;
            }

            if (!string.IsNullOrEmpty(normalizedMediaType))
            {
                return fallbackKind;
            }

            if (!string.IsNullOrEmpty(item?.Title))
            {
                return ExternalListItemKind.Movie;
            }

            if (!string.IsNullOrEmpty(item?.Name))
            {
                return ExternalListItemKind.Show;
            }

            return fallbackKind;
        }

        [GeneratedRegex(@"themoviedb\.org/list/(\d+)", RegexOptions.IgnoreCase)]
        private static partial Regex UserListPattern();

        [GeneratedRegex(@"themoviedb\.org/collection/(\d+)(?:-[^/?#]*)?(?:[/?#].*)?$", RegexOptions.IgnoreCase)]
        private static partial Regex CollectionPattern();

        [GeneratedRegex(@"themoviedb\.org/trending/(movie|tv|all)/(day|week)", RegexOptions.IgnoreCase)]
        private static partial Regex TrendingPattern();

        [GeneratedRegex(@"themoviedb\.org/movie/(popular|top-rated|now-playing|upcoming)", RegexOptions.IgnoreCase)]
        private static partial Regex MovieChartPattern();

        [GeneratedRegex(@"themoviedb\.org/tv/(popular|top-rated|airing-today|on-the-air)", RegexOptions.IgnoreCase)]
        private static partial Regex TvChartPattern();

        [GeneratedRegex(@"themoviedb\.org/(movie|tv)/?(?:[?#].*)?$", RegexOptions.IgnoreCase)]
        private static partial Regex BareMediaPattern();

        internal enum TmdbEndpointType
        {
            UserList,
            Collection,
            Paginated
        }
    }
}
