using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartLists.Services.ExternalList
{
    /// <summary>
    /// Fetches list items from the MDBList API (api.mdblist.com).
    /// Supports URLs like https://mdblist.com/lists/{username}/{listname},
    /// official lists like https://mdblist.com/lists/official/{movies|shows}/{listname}
    /// and franchise pages like https://mdblist.com/franchises/{name}
    /// </summary>
    public partial class MdbListProvider : IExternalListProvider
    {
        private const string ApiBaseUrl = "https://api.mdblist.com";
        private const string SystemUsername = "system";
        private const int PageSize = 1000;

        private const string JustWatchChartSlug = "justwatch-streaming-charts";

        // Website chart filters share their names with the chart API's query parameters.
        private static readonly string[] JustWatchChartParams = ["locale", "country", "rank", "period", "provider", "genre", "subgenre"];

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<MdbListProvider> _logger;

        public MdbListProvider(IHttpClientFactory httpClientFactory, ILogger<MdbListProvider> logger)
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
                && (uri.Host.Equals("mdblist.com", StringComparison.OrdinalIgnoreCase)
                    || uri.Host.EndsWith(".mdblist.com", StringComparison.OrdinalIgnoreCase));
        }

        /// <inheritdoc />
        public Task<ExternalListResult> FetchListAsync(string url, CancellationToken cancellationToken, int maxItems = 0)
        {
            var apiKey = Plugin.Instance?.Configuration?.MdbListApiKey ?? string.Empty;
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException("MDBList API key is not configured. Set the API key in Settings > External Lists.");
            }

            return FetchListAsync(url, apiKey, maxItems, cancellationToken);
        }

        /// <summary>
        /// Fetches the list with the given API key. A request that fails is thrown, never returned as an
        /// empty or shortened list: ExternalListService then leaves the smart lists unchanged and reports
        /// the URL, where an empty result would empty them (or match the whole library for "not equals").
        /// </summary>
        internal async Task<ExternalListResult> FetchListAsync(string url, string apiKey, int maxItems, CancellationToken cancellationToken)
        {
            var result = new ExternalListResult();

            var (username, listname, mediaType) = ParseMdbListUrl(url);
            if (username == null || listname == null)
            {
                throw new InvalidOperationException(
                    "Invalid MDBList URL. Supported formats: https://mdblist.com/lists/{username}/{listname}, " +
                    "https://mdblist.com/lists/official/{movies|shows}/{listname} or https://mdblist.com/franchises/{name}");
            }

            _logger.LogInformation("Fetching external list from MDBList: {Username}/{ListName} (mediatype: {MediaType})", username, listname, mediaType ?? "all");

            if (username == "official" && mediaType != null && string.Equals(listname, JustWatchChartSlug, StringComparison.OrdinalIgnoreCase))
            {
                return await FetchJustWatchChartAsync(url, mediaType, apiKey, cancellationToken).ConfigureAwait(false);
            }

            var mediaTypeFilter = mediaType == null ? string.Empty : "&mediatype=" + mediaType;
            var listPath = $"{Uri.EscapeDataString(username)}/{Uri.EscapeDataString(listname)}";

            var httpClient = _httpClientFactory.CreateClient("MdbList");

            // Franchise pages are lists of MDBList's own "system" user. The API answers their by-name
            // items request with empty arrays, so they are fetched by list id instead
            if (string.Equals(username, SystemUsername, StringComparison.OrdinalIgnoreCase))
            {
                using var listResponse = await httpClient.GetAsync($"{ApiBaseUrl}/lists/{listPath}?apikey={Uri.EscapeDataString(apiKey)}", cancellationToken).ConfigureAwait(false);
                listResponse.EnsureSuccessStatusCode();
                var listId = ParseListId(await listResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false))
                    ?? throw new HttpRequestException("MDBList returned no list for this URL");
                listPath = listId.ToString(CultureInfo.InvariantCulture);
            }

            var firstPageUrl = $"{ApiBaseUrl}/lists/{listPath}/items?apikey={Uri.EscapeDataString(apiKey)}&limit={PageSize}{mediaTypeFilter}";
            string? cursor = null;
            int position = 0;

            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var apiUrl = cursor == null ? firstPageUrl : firstPageUrl + "&cursor=" + Uri.EscapeDataString(cursor);

                    using var response = await httpClient.GetAsync(apiUrl, cancellationToken).ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();

                    var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

                    // The API can return either an array directly or a wrapper object with movies/shows/episodes arrays
                    MdbListResponse? wrapper = null;

                    try
                    {
                        // Try parsing as wrapper object first (newer API format)
                        wrapper = JsonSerializer.Deserialize<MdbListResponse>(json);
                        ThrowIfError(wrapper?.Error);
                        AddWrapperItems(wrapper, result, ref position);
                    }
                    catch (JsonException)
                    {
                        // Try parsing as flat array (older API format / some endpoints)
                        try
                        {
                            var items = JsonSerializer.Deserialize<MdbListItem[]>(json);
                            if (items != null)
                            {
                                foreach (var item in items)
                                {
                                    AddItemIds(item, result, ref position, GetItemKind(item.MediaType));
                                }
                            }
                        }
                        catch (JsonException ex2)
                        {
                            throw new HttpRequestException("MDBList returned a response that could not be read", ex2);
                        }
                    }

                    // Stop early if we have enough items
                    if (maxItems > 0 && position >= maxItems)
                    {
                        break;
                    }

                    var headerCursor = response.Headers.TryGetValues("X-Next-Cursor", out var cursorValues) ? cursorValues.FirstOrDefault() : null;
                    cursor = GetNextCursor(wrapper?.Pagination, headerCursor, cursor);
                    if (cursor == null)
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                _logger.LogDebug("MDBList fetch cancelled for {Username}/{ListName}", username, listname);
                throw;
            }
            catch (HttpRequestException)
            {
                // Also on a later page: half a list returned as complete would drop the rest from the smart list
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Unexpected error fetching MDBList {Username}/{ListName}", username, listname);
            }

            result.TotalItems = position;
            result.IsComplete = maxItems <= 0 || position < maxItems;
            _logger.LogInformation("Fetched {Count} items from MDBList {Username}/{ListName} (IMDb: {ImdbCount}, TMDB: {TmdbCount}, TVDB: {TvdbCount})",
                position, username, listname, result.ImdbIds.Count, result.TmdbIds.Count, result.TvdbIds.Count);

            return result;
        }

        /// <summary>
        /// The official JustWatch page on mdblist.com is a live chart (top 20 for a country/period/provider/genre)
        /// served by a dedicated endpoint. /lists/official/justwatch-streaming-charts/items is an aggregate across
        /// every chart and does not match what the page shows, so the web URL's filters are forwarded instead.
        /// </summary>
        private async Task<ExternalListResult> FetchJustWatchChartAsync(string url, string mediaType, string apiKey, CancellationToken cancellationToken)
        {
            var result = new ExternalListResult();
            var apiUrl = $"{ApiBaseUrl}/justwatch/streaming-charts/{mediaType}?apikey={Uri.EscapeDataString(apiKey)}{BuildJustWatchChartQuery(url)}";
            var httpClient = _httpClientFactory.CreateClient("MdbList");
            int position = 0;

            using var response = await httpClient.GetAsync(apiUrl, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var chart = JsonSerializer.Deserialize<MdbListJustWatchChartResponse>(json);
                ThrowIfError(chart?.Error);
                foreach (var item in chart?.Results ?? [])
                {
                    AddItemIds(item, result, ref position, GetItemKind(item.MediaType ?? mediaType));
                }
            }
            catch (JsonException ex)
            {
                throw new HttpRequestException("MDBList returned a response that could not be read", ex);
            }

            result.TotalItems = position;
            result.IsComplete = true;
            _logger.LogInformation("Fetched {Count} items from MDBList JustWatch {MediaType} chart (IMDb: {ImdbCount}, TMDB: {TmdbCount}, TVDB: {TvdbCount})",
                position, mediaType, result.ImdbIds.Count, result.TmdbIds.Count, result.TvdbIds.Count);

            return result;
        }

        /// <summary>
        /// An error envelope ({"error": "..."}) can come with status 200. It is a failed request, not an empty list.
        /// </summary>
        private static void ThrowIfError(string? error)
        {
            if (error != null)
            {
                throw new HttpRequestException("MDBList returned an error: " + error);
            }
        }

        /// <summary>
        /// Forwards the chart filters from the web URL query string (locale, rank, provider, genre, ...)
        /// as "&amp;key=value" pairs. Unknown and empty parameters are dropped.
        /// </summary>
        internal static string BuildJustWatchChartQuery(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Query))
            {
                return string.Empty;
            }

            var query = new StringBuilder();
            foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var separatorIndex = pair.IndexOf('=', StringComparison.Ordinal);
                if (separatorIndex <= 0)
                {
                    continue;
                }

                var key = Uri.UnescapeDataString(pair[..separatorIndex]).ToLowerInvariant();
                var value = Uri.UnescapeDataString(pair[(separatorIndex + 1)..]);
                if (string.IsNullOrWhiteSpace(value) || Array.IndexOf(JustWatchChartParams, key) < 0)
                {
                    continue;
                }

                query.Append('&').Append(key).Append('=').Append(Uri.EscapeDataString(value));
            }

            return query.ToString();
        }

        /// <summary>
        /// Picks the cursor for the next page: the body's pagination.next_cursor, else the X-Next-Cursor header
        /// (a flat-array page has no pagination object). Null ends paging: the cursor is absent on the last page,
        /// and getting back the cursor just used would loop forever.
        /// </summary>
        internal static string? GetNextCursor(MdbListPagination? pagination, string? headerCursor, string? currentCursor)
        {
            var next = pagination?.NextCursor ?? headerCursor;
            return string.IsNullOrEmpty(next) || next == currentCursor ? null : next;
        }

        /// <summary>
        /// Adds the movies, shows and episodes of one wrapper-format page. Seasons are skipped,
        /// because there is no Season kind to match them against.
        /// </summary>
        internal static void AddWrapperItems(MdbListResponse? wrapper, ExternalListResult result, ref int position)
        {
            if (wrapper == null)
            {
                return;
            }

            foreach (var item in wrapper.Movies ?? [])
            {
                AddItemIds(item, result, ref position, ExternalListItemKind.Movie);
            }

            foreach (var item in wrapper.Shows ?? [])
            {
                AddItemIds(item, result, ref position, ExternalListItemKind.Show);
            }

            foreach (var item in wrapper.Episodes ?? [])
            {
                AddItemIds(item, result, ref position, ExternalListItemKind.Episode);
            }
        }

        internal static void AddItemIds(MdbListItem item, ExternalListResult result, ref int position, ExternalListItemKind kind)
        {
            // Add IMDb ID from top-level or nested ids (TryAdd keeps first/lowest position for duplicates)
            var imdbId = item.ImdbId ?? item.Ids?.Imdb;
            var tvdbId = item.TvdbId ?? item.Ids?.Tvdb;
            // MDBList episodes carry no ids object; their top-level id is the TMDB episode id
            var tmdbId = item.Ids?.Tmdb ?? (kind == ExternalListItemKind.Episode ? item.Id : null);
            result.AddProviderIds(kind, imdbId, tmdbId, tvdbId, position, item.Title, item.ReleaseYear);
            position++;
        }

        private static ExternalListItemKind GetItemKind(string? mediaType)
        {
            return mediaType?.Trim().ToLowerInvariant() switch
            {
                "movie" or "movies" => ExternalListItemKind.Movie,
                "show" or "shows" or "series" or "tv" => ExternalListItemKind.Show,
                "episode" or "episodes" => ExternalListItemKind.Episode,
                _ => ExternalListItemKind.Unknown
            };
        }

        /// <summary>
        /// Reads the list id from a list details response, an array holding the one list.
        /// </summary>
        internal static long? ParseListId(string json)
        {
            try
            {
                return JsonSerializer.Deserialize<MdbListDetails[]>(json)?.FirstOrDefault()?.Id;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>
        /// Parses a MDBList URL into username, list name and optional media type filter.
        /// Supports: https://mdblist.com/lists/{username}/{listname}
        ///           https://mdblist.com/lists/official/{movies|shows}/{listname}
        ///           https://mdblist.com/franchises/{name}
        /// Official lists live under the reserved "official" username and combine movies and shows;
        /// the web URL's media segment maps to the API's mediatype query filter. A franchise page is
        /// the list of that name under the "system" username.
        /// </summary>
        internal static (string? Username, string? ListName, string? MediaType) ParseMdbListUrl(string url)
        {
            var official = MdbListOfficialUrlPattern().Match(url);
            if (official.Success)
            {
                var mediaType = official.Groups[1].Value.Equals("movies", StringComparison.OrdinalIgnoreCase) ? "movie" : "show";
                return ("official", official.Groups[2].Value, mediaType);
            }

            var match = MdbListUrlPattern().Match(url);
            if (match.Success)
            {
                return (match.Groups[1].Value, match.Groups[2].Value, null);
            }

            var franchise = MdbListFranchiseUrlPattern().Match(url);
            if (franchise.Success)
            {
                return (SystemUsername, franchise.Groups[1].Value, null);
            }

            return (null, null, null);
        }

        [GeneratedRegex(@"mdblist\.com/lists/official/(movies|shows)/([^/?#]+)", RegexOptions.IgnoreCase)]
        private static partial Regex MdbListOfficialUrlPattern();

        [GeneratedRegex(@"mdblist\.com/lists/([^/]+)/([^/?#]+)", RegexOptions.IgnoreCase)]
        private static partial Regex MdbListUrlPattern();

        [GeneratedRegex(@"mdblist\.com/franchises/([^/?#]+)", RegexOptions.IgnoreCase)]
        private static partial Regex MdbListFranchiseUrlPattern();
    }
}
