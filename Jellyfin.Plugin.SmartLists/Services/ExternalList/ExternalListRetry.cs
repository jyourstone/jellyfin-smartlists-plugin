using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace Jellyfin.Plugin.SmartLists.Services.ExternalList
{
    /// <summary>
    /// One retry for a page answered with a transient status, so that a single "busy" answer does not fail
    /// a crawl of many pages. Used by TMDB and Trakt.
    /// </summary>
    internal static class ExternalListRetry
    {
        private static readonly TimeSpan DefaultDelay = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Sends a request; when it is answered 429, 502, 503 or 504, waits (see <see cref="GetRetryDelay"/>) and
        /// sends it once more. Returns the last answer whatever its status, for the caller to check as before.
        /// </summary>
        /// <param name="send">Sends the request. Called twice at most, so it must build a new request each time.</param>
        /// <param name="cancellationToken">Cancels the wait.</param>
        /// <returns>The response, owned by the caller.</returns>
        internal static async Task<HttpResponseMessage> SendAsync(Func<Task<HttpResponseMessage>> send, CancellationToken cancellationToken)
        {
            var response = await send().ConfigureAwait(false);
            if (response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway
                or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout))
            {
                return response;
            }

            var retryAfter = response.Headers.TryGetValues("Retry-After", out var values) ? values.FirstOrDefault() : null;
            response.Dispose();
            await Task.Delay(GetRetryDelay(retryAfter, DateTimeOffset.UtcNow), cancellationToken).ConfigureAwait(false);

            return await send().ConfigureAwait(false);
        }

        /// <summary>
        /// The wait before the retry: the Retry-After header (seconds, or an HTTP date) capped at 10 seconds,
        /// or 2 seconds when it is missing or unreadable. Never negative.
        /// </summary>
        /// <param name="retryAfter">The Retry-After header value, or null when it was not sent.</param>
        /// <param name="now">The current time, for a header that gives a date.</param>
        /// <returns>How long to wait.</returns>
        internal static TimeSpan GetRetryDelay(string? retryAfter, DateTimeOffset now)
        {
            if (!RetryConditionHeaderValue.TryParse(retryAfter, out var value))
            {
                return DefaultDelay;
            }

            var delay = value.Delta ?? (value.Date - now) ?? DefaultDelay;
            return delay < TimeSpan.Zero ? TimeSpan.Zero : delay > MaxDelay ? MaxDelay : delay;
        }
    }
}
