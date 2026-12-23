using Jellyfin.Plugin.SmartLists.Services.ExternalList;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.ExternalList;

/// <summary>
/// Issue #555: a list that cannot be fetched used to count as empty, so every playlist using it was written
/// with nothing from it. PreFetchListsAsync now reports failed URLs - for the whole refresh drain, since the
/// failure is cached - and the playlist and collection services leave those lists unchanged.
/// </summary>
public class ExternalListFetchFailureTests
{
    private const string Failing = "https://example.test/list/down";
    private const string Working = "https://example.test/list/up";
    private const string Long = "https://example.test/list/long";
    private const string LongWarning = "Example list https://example.test/list/long has more than 50 pages; only the first 50 pages were read";

    /// <summary>
    /// Fails the <see cref="Failing"/> URL with what <paramref name="fail"/> returns, by default a DNS error, and
    /// fetches the <see cref="Long"/> URL with <see cref="LongWarning"/>.
    /// </summary>
    private sealed class FakeProvider(Func<Exception>? fail = null) : IExternalListProvider
    {
        public int Calls { get; private set; }

        public bool CanHandle(string url) => url.StartsWith("https://example.test/", StringComparison.OrdinalIgnoreCase);

        public Task<ExternalListResult> FetchListAsync(string url, CancellationToken cancellationToken, int maxItems = 0)
        {
            Calls++;
            return url == Failing
                ? throw (fail?.Invoke() ?? new HttpRequestException("Name or service not known"))
                : Task.FromResult(new ExternalListResult { Warning = url == Long ? LongWarning : null });
        }
    }

    [Fact]
    public async Task FailedFetch_IsReportedForEveryListInTheDrain()
    {
        var provider = new FakeProvider();
        var service = new ExternalListService([provider], NullLogger<ExternalListService>.Instance);
        var cache = new RefreshQueueService.RefreshCache();

        Assert.Equal([Failing], await service.PreFetchListsAsync([Failing, Working], cache, CancellationToken.None));
        var reason = Assert.Single(cache.Warnings);
        Assert.Contains("Name or service not known", reason);
        cache.Warnings.Clear(); // as the queue does when the first list's refresh ends

        // A second list using the same URL (any case) in the same drain: still failed, without fetching again,
        // and told why as well
        var sameUrl = Failing.ToUpperInvariant();
        Assert.Equal([sameUrl], await service.PreFetchListsAsync([sameUrl], cache, CancellationToken.None));
        Assert.Equal(2, provider.Calls);
        Assert.Equal([reason], cache.Warnings);

        Assert.Empty(await service.PreFetchListsAsync([Working], cache, CancellationToken.None));
    }

    // A list read only in part (its provider stopped at a page limit) is used, not failed, and every list in
    // the drain that uses it is told so, without fetching it again.
    [Fact]
    public async Task FetchWithAWarning_IsUsed_AndItsWarningReportedForEveryListInTheDrain()
    {
        var provider = new FakeProvider();
        var service = new ExternalListService([provider], NullLogger<ExternalListService>.Instance);
        var cache = new RefreshQueueService.RefreshCache();

        Assert.Empty(await service.PreFetchListsAsync([Long], cache, CancellationToken.None));
        Assert.Equal([LongWarning], cache.Warnings);
        Assert.False(cache.FailedExternalLists.ContainsKey(Long));
        cache.Warnings.Clear(); // as the queue does when the first list's refresh ends

        Assert.Empty(await service.PreFetchListsAsync([Long], cache, CancellationToken.None));
        Assert.Equal([LongWarning], cache.Warnings);
        Assert.Equal(1, provider.Calls);
    }

    // Whatever a provider throws, the list is failed. TaskCanceledException is how HttpClient reports a
    // timeout: the caller's token is not cancelled, so it is a failed fetch, not a cancelled refresh.
    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(System.Text.Json.JsonException))]
    [InlineData(typeof(TaskCanceledException))]
    public async Task ProviderFailure_IsReportedAsFailed(Type failureType)
    {
        var failure = (Exception)Activator.CreateInstance(failureType, "boom")!;
        var service = new ExternalListService([new FakeProvider(() => failure)], NullLogger<ExternalListService>.Instance);
        var cache = new RefreshQueueService.RefreshCache();

        Assert.Equal([Failing], await service.PreFetchListsAsync([Failing], cache, CancellationToken.None));
        Assert.True(cache.FailedExternalLists.ContainsKey(Failing));
    }

    // A real cancellation of the refresh is not a failed list: it propagates.
    [Fact]
    public async Task CancelledDuringFetch_Propagates()
    {
        using var cts = new CancellationTokenSource();
        var service = new ExternalListService(
            [new FakeProvider(() =>
            {
                cts.Cancel();
                return new OperationCanceledException(cts.Token);
            })],
            NullLogger<ExternalListService>.Instance);
        var cache = new RefreshQueueService.RefreshCache();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.PreFetchListsAsync([Failing], cache, cts.Token));

        Assert.False(cache.FailedExternalLists.ContainsKey(Failing));
    }

    // A refresh cancelled before the fetch stops with the cancellation instead of going on to filter
    // with lists that were neither fetched nor marked failed.
    [Fact]
    public async Task AlreadyCancelled_ThrowsWithoutAskingTheProvider()
    {
        var provider = new FakeProvider();
        var service = new ExternalListService([provider], NullLogger<ExternalListService>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.PreFetchListsAsync([Working], new RefreshQueueService.RefreshCache(), new CancellationToken(canceled: true)));

        Assert.Equal(0, provider.Calls);
    }

    // A URL no provider recognises is a failed list too, reported with its reason to every list in the drain.
    [Fact]
    public async Task UnsupportedUrl_IsReportedAsFailed()
    {
        const string unsupported = "https://unsupported.test/list/1";
        var provider = new FakeProvider();
        var service = new ExternalListService([provider], NullLogger<ExternalListService>.Instance);
        var cache = new RefreshQueueService.RefreshCache();

        Assert.Equal([unsupported], await service.PreFetchListsAsync([unsupported], cache, CancellationToken.None));
        Assert.Contains("No external list provider found", Assert.Single(cache.Warnings), StringComparison.Ordinal);
        cache.Warnings.Clear(); // as the queue does when a list's refresh ends

        Assert.Equal([unsupported], await service.PreFetchListsAsync([unsupported], cache, CancellationToken.None));
        Assert.Contains("No external list provider found", Assert.Single(cache.Warnings), StringComparison.Ordinal);
        Assert.Equal(0, provider.Calls);
    }

    // A Scrob list URL stops matching when the Scrob server URL setting is cleared or changed (none is
    // configured in tests). Its lists are left unchanged instead of being emptied at the next refresh.
    [Fact]
    public async Task ScrobUrlWithoutItsConfiguredServer_IsReportedAsFailed()
    {
        const string scrobUrl = "https://scrob.example.test/list/12";
        var api = StubHttp.Answering(_ => null);
        var service = new ExternalListService([new ScrobListProvider(api, NullLogger<ScrobListProvider>.Instance)], NullLogger<ExternalListService>.Instance);

        Assert.Equal([scrobUrl], await service.PreFetchListsAsync([scrobUrl], new RefreshQueueService.RefreshCache(), CancellationToken.None));
        Assert.Empty(api.Requests);
    }
}
