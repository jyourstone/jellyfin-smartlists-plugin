using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartLists.Services.ExternalList
{
    /// <summary>
    /// The last successfully fetched result for an external list URL.
    /// </summary>
    /// <param name="Result">The fetched result. Never modified after the provider returns it.</param>
    /// <param name="FetchedAtUtc">When the fetch completed, in UTC.</param>
    public sealed record ExternalListSnapshot(ExternalListResult Result, DateTime FetchedAtUtc);

    /// <summary>
    /// Why the last fetch of an external list URL failed.
    /// </summary>
    /// <param name="Reason">The reason, without the URL.</param>
    /// <param name="FailedAtUtc">When the fetch failed, in UTC.</param>
    public sealed record ExternalListFailure(string Reason, DateTime FailedAtUtc);

    /// <summary>
    /// Orchestrates fetching external lists from various providers and caching results.
    /// Resolves URLs to the appropriate <see cref="IExternalListProvider"/> and handles errors gracefully.
    /// </summary>
    public class ExternalListService
    {
        private readonly IEnumerable<IExternalListProvider> _providers;
        private readonly ILogger<ExternalListService> _logger;
        private readonly ConcurrentDictionary<string, ExternalListSnapshot> _snapshots = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, ExternalListFailure> _failures = new(StringComparer.OrdinalIgnoreCase);

        public ExternalListService(
            IEnumerable<IExternalListProvider> providers,
            ILogger<ExternalListService> logger)
        {
            _providers = providers;
            _logger = logger;
        }

        /// <summary>
        /// Gets the last successful fetch of an external list URL, held in memory only (empty after a restart).
        /// </summary>
        /// <param name="url">The external list URL (case-insensitive).</param>
        /// <returns>The snapshot, or null when the URL has not been fetched successfully since startup.</returns>
        public ExternalListSnapshot? GetSnapshot(string url) => _snapshots.TryGetValue(url, out var snapshot) ? snapshot : null;

        /// <summary>
        /// Gets why the last fetch of an external list URL failed, held in memory only (empty after a restart).
        /// </summary>
        /// <param name="url">The external list URL (case-insensitive).</param>
        /// <returns>The failure, or null when the last fetch succeeded or the URL has not been fetched since startup.</returns>
        public ExternalListFailure? GetFailure(string url) => _failures.TryGetValue(url, out var failure) ? failure : null;

        /// <summary>
        /// Pre-fetches all external lists referenced by the given URLs and caches the results.
        /// Call this before filtering so that Factory.cs can do synchronous lookups from the cache.
        /// </summary>
        /// <param name="urls">The external list URLs to fetch.</param>
        /// <param name="cache">The refresh cache to populate with results.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <param name="maxItems">Maximum number of items to fetch per list (0 = unlimited).</param>
        /// <returns>
        /// The URLs that could not be fetched, in this call or earlier in the same refresh drain. A list using one
        /// would match nothing from it, so callers leave that list unchanged.
        /// </returns>
        public async Task<IReadOnlyList<string>> PreFetchListsAsync(
            IEnumerable<string> urls,
            RefreshQueueService.RefreshCache cache,
            CancellationToken cancellationToken,
            int maxItems = 0)
        {
            var urlList = urls.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (urlList.Count == 0)
            {
                return [];
            }

            _logger.LogInformation("Pre-fetching {Count} external list(s) (maxItems: {MaxItems})", urlList.Count, maxItems);

            foreach (var url in urlList)
            {
                // Throw rather than stop: the lists not fetched yet are not marked failed, so the caller must not filter with them
                cancellationToken.ThrowIfCancellationRequested();

                // Skip if already cached with a sufficient result.
                // A complete result is always sufficient. A partial result is sufficient only
                // if we also want a limited fetch and the cached result has enough items.
                if (cache.ExternalListData.TryGetValue(url, out var existing))
                {
                    if (existing.IsComplete || (maxItems > 0 && existing.TotalItems >= maxItems))
                    {
                        _logger.LogDebug("External list already cached: {Url} (complete: {IsComplete}, items: {Count})", url, existing.IsComplete, existing.TotalItems);

                        // Failed for an earlier list in this drain: the list refreshed now is told why as well
                        if (cache.FailedExternalLists.TryGetValue(url, out var failure))
                        {
                            cache.Warnings.Add(failure);
                        }
                        else if (existing.Warning != null)
                        {
                            // Fetched with a warning (only the first pages read, say): every list using it is told
                            cache.Warnings.Add(existing.Warning);
                        }

                        continue;
                    }

                    // Partial cache insufficient for this request — re-fetch
                    _logger.LogDebug("Re-fetching external list {Url}: cached result is partial ({Count} items) but unlimited fetch needed", url, existing.TotalItems);
                }

                var provider = _providers.FirstOrDefault(p => p.CanHandle(url));
                if (provider == null)
                {
                    // A failed list too: a Scrob URL stops matching when the server URL setting is cleared or changed
                    var msg = "No external list provider found for URL: " + url;
                    _logger.LogWarning("{Warning}", msg);
                    cache.Warnings.Add(msg);
                    cache.ExternalListData[url] = new ExternalListResult();
                    cache.FailedExternalLists[url] = msg;
                    _failures[url] = new ExternalListFailure("No external list provider found for this URL", DateTime.UtcNow);
                    continue;
                }

                try
                {
                    var result = await provider.FetchListAsync(url, cancellationToken, maxItems).ConfigureAwait(false);
                    cache.ExternalListData[url] = result;
                    cache.FailedExternalLists.TryRemove(url, out _);
                    // Failure first: the Missing items report reads the snapshot before the failure, so it never
                    // shows this fetch's data with the previous fetch's error
                    _failures.TryRemove(url, out _);
                    _snapshots[url] = new ExternalListSnapshot(result, DateTime.UtcNow);
                    _logger.LogDebug("Cached external list {Url}: {Count} items (complete: {IsComplete})", url, result.TotalItems, result.IsComplete);

                    // Used as fetched, but the refresh says what the provider reported (only the first pages read, say)
                    if (result.Warning != null)
                    {
                        _logger.LogWarning("{Warning}", result.Warning);
                        cache.Warnings.Add(result.Warning);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // Only a cancelled refresh: an HttpClient timeout is also a TaskCanceledException, and is a failed fetch
                    _logger.LogDebug("External list fetch cancelled for {Url}", url);
                    throw;
                }
                catch (Exception ex)
                {
                    var msg = "Failed to fetch external list: " + url + " (" + ex.Message + ")";
                    _logger.LogWarning(ex, "Failed to fetch external list: {Url}. Lists using it are left unchanged this refresh.", url);
                    cache.Warnings.Add(msg);
                    cache.ExternalListData[url] = new ExternalListResult();
                    cache.FailedExternalLists[url] = msg;
                    _failures[url] = new ExternalListFailure(ex.Message, DateTime.UtcNow);
                }
            }

            return [.. urlList.Where(cache.FailedExternalLists.ContainsKey)];
        }

        /// <summary>
        /// Computes the fetch limit for external list providers.
        /// </summary>
        /// <returns>The max items to fetch (0 = unlimited).</returns>
        public static int ComputeFetchLimit()
        {
            // The smart list MaxItems limit is applied after Jellyfin library filtering and sorting.
            // Applying it while fetching the external list truncates membership itself: for example,
            // fetching only the first 100 Criterion spine entries can yield far fewer than 100 owned
            // movies if many early spine numbers are not in the user's library.
            return 0;
        }
    }
}
