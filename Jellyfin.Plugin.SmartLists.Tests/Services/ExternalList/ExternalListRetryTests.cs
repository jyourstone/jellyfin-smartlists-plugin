using System.Globalization;
using Jellyfin.Plugin.SmartLists.Services.ExternalList;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.ExternalList;

/// <summary>
/// The wait before TMDB and Trakt ask once more for a page answered with a transient status: the
/// Retry-After header (seconds or an HTTP date) capped at 10 seconds, 2 seconds without a readable one,
/// never negative. The provider tests answer with Retry-After: 0, so the 2-second default is covered only here.
/// </summary>
public class ExternalListRetryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(null, 2)]        // no header
    [InlineData("0", 0)]
    [InlineData("3", 3)]
    [InlineData("120", 10)]      // capped
    [InlineData("soon", 2)]      // unreadable
    [InlineData("", 2)]
    public void GetRetryDelay_Seconds(string? retryAfter, int expectedSeconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), ExternalListRetry.GetRetryDelay(retryAfter, Now));
    }

    [Theory]
    [InlineData(4, 4)]           // a few seconds ahead
    [InlineData(600, 10)]        // capped
    [InlineData(-60, 0)]         // already past: no wait, never negative
    public void GetRetryDelay_HttpDate(int secondsFromNow, int expectedSeconds)
    {
        var retryAfter = Now.AddSeconds(secondsFromNow).ToString("r", CultureInfo.InvariantCulture);

        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), ExternalListRetry.GetRetryDelay(retryAfter, Now));
    }
}
