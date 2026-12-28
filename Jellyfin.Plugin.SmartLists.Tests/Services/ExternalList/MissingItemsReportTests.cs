using Jellyfin.Data.Enums;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Services.ExternalList;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using Expression = Jellyfin.Plugin.SmartLists.Core.QueryEngine.Expression;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.ExternalList;

/// <summary>
/// Issue #544: the Missing items report of a smart list, built from the last successful fetch of each
/// external list it includes and one server-wide library query for the IDs those lists hold.
/// </summary>
public class MissingItemsReportTests
{
    private const string UrlA = "https://example.test/list/a";
    private const string UrlB = "https://example.test/list/b";
    private const string UrlC = "https://example.test/list/c";

    private sealed class FakeProvider(Dictionary<string, ExternalListResult> results) : IExternalListProvider
    {
        public bool CanHandle(string url) => url.StartsWith("https://example.test/", StringComparison.OrdinalIgnoreCase);

        public Task<ExternalListResult> FetchListAsync(string url, CancellationToken cancellationToken, int maxItems = 0)
            => Task.FromResult(results[url]);
    }

    private static async Task<ExternalListService> FetchedService(Dictionary<string, ExternalListResult> results)
    {
        var service = new ExternalListService([new FakeProvider(results)], NullLogger<ExternalListService>.Instance);
        await service.PreFetchListsAsync(results.Keys, new RefreshQueueService.RefreshCache(), CancellationToken.None);
        return service;
    }

    private static SmartPlaylistDto ListWith(params ExpressionSet[] sets)
        => new() { Id = Guid.NewGuid().ToString(), Name = "Report list", ExpressionSets = [.. sets] };

    /// <summary>A library with no libraries that answers every item query with <paramref name="items"/>.</summary>
    private static (ILibraryManager Library, ScriptedLibraryManager Recorder) Library(params BaseItem[] items)
    {
        var library = ScriptedLibraryManager.Create(out var recorder);
        recorder.On("GetVirtualFolders", _ => new List<VirtualFolderInfo>())
            .OnQuery("GetItemList", _ => new List<BaseItem>(items));
        return (library, recorder);
    }

    // Discussion #590: a failed fetch is reported with its reason, next to what an earlier fetch gave if any
    [Fact]
    public async Task Build_ReportsWhyTheLastFetchFailed()
    {
        var a = new ExternalListResult();
        a.AddProviderIds(ExternalListItemKind.Movie, "tt0111161", (string?)null, null, 0, "The Shawshank Redemption", 1994);
        var results = new Dictionary<string, ExternalListResult> { [UrlA] = a };
        var service = await FetchedService(results);
        results.Remove(UrlA);
        await service.PreFetchListsAsync([UrlA, UrlC], new RefreshQueueService.RefreshCache(), CancellationToken.None);
        var (library, _) = Library();

        var report = MissingItemsReport.Build(
            ListWith(new ExpressionSet { Expressions = [new Expression("ExternalList", "Equal", UrlA), new Expression("ExternalList", "Equal", UrlC)] }),
            service,
            library);

        // Fetched before, failed since: both are there
        Assert.NotNull(report[0].FetchedAt);
        Assert.Single(report[0].Missing);
        Assert.Contains(UrlA, report[0].Failure?.Reason, StringComparison.Ordinal);

        // Never fetched successfully
        Assert.Null(report[1].FetchedAt);
        Assert.Contains(UrlC, report[1].Failure?.Reason, StringComparison.Ordinal);
    }

    // One entry per URL of an ExternalList "Equal" rule, in rule order and once whatever its case. A NotEqual
    // list is not reported, and a URL never fetched since startup is reported without a fetch time.
    [Fact]
    public async Task Build_ReportsEachIncludedListOnceAgainstTheLibrary()
    {
        var a = new ExternalListResult();
        a.AddProviderIds(ExternalListItemKind.Movie, "tt0111161", (string?)null, null, 0, "The Shawshank Redemption", 1994);
        a.AddProviderIds(ExternalListItemKind.Movie, null, "603", null, 1, "The Matrix", 1999);
        a.AddProviderIds(ExternalListItemKind.Show, null, null, "81189", 2, "Breaking Bad", 2008);
        var b = new ExternalListResult();
        b.AddProviderIds(ExternalListItemKind.Movie, "tt9999999", (string?)null, null, 0);
        var service = await FetchedService(new() { [UrlA] = a, [UrlB] = b });

        var shawshank = new Movie { Name = "The Shawshank Redemption" };
        shawshank.SetProviderId(MetadataProvider.Imdb, "tt0111161");
        var breakingBad = new Series { Name = "Breaking Bad" };
        breakingBad.SetProviderId(MetadataProvider.Tvdb, "81189");
        var (library, recorder) = Library(shawshank, breakingBad);

        var list = ListWith(
            new ExpressionSet { Expressions = [new Expression("ExternalList", "Equal", UrlA), new Expression("Genres", "Contains", "Drama")] },
            new ExpressionSet { Expressions = [new Expression("ExternalList", "NotEqual", UrlB), new Expression("ExternalList", "Equal", UrlA.ToUpperInvariant()), new Expression("ExternalList", "Equal", UrlC)] });

        var report = MissingItemsReport.Build(list, service, library);

        Assert.Equal([UrlA, UrlC], report.Select(r => r.Url));
        Assert.NotNull(report[0].FetchedAt);
        Assert.Equal(3, report[0].TotalEntries);
        Assert.Equal(new ExternalListEntry(1, ExternalListItemKind.Movie, null, "603", null, "The Matrix", 1999), Assert.Single(report[0].Missing));
        Assert.False(report[0].IsMusic);
        Assert.Null(report[1].FetchedAt);
        Assert.Empty(report[1].Missing);

        // One server-wide query for the IDs of the reported lists only (B's id is not asked for)
        var query = Assert.Single(recorder.Queries("GetItemList"));
        Assert.Equal(
            [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Episode, BaseItemKind.MusicVideo, BaseItemKind.Video],
            query.IncludeItemTypes);
        Assert.True(query.Recursive);
        Assert.False(query.IsVirtualItem);
        Assert.Equal(["tt0111161"], query.HasAnyProviderIds["Imdb"]);
        Assert.Equal(["603"], query.HasAnyProviderIds["Tmdb"]);
        Assert.Equal(["81189"], query.HasAnyProviderIds["Tvdb"]);
    }

    // An empty ID array would match every item that has the provider at all, so a provider without IDs is
    // left out of the query, and repeated IDs are asked for once.
    [Fact]
    public async Task Build_AsksOnlyForProvidersThatHaveIds()
    {
        var a = new ExternalListResult();
        a.AddProviderIds(ExternalListItemKind.Unknown, "tt0111161", (string?)null, null, 0);
        a.AddProviderIds(ExternalListItemKind.Unknown, "tt0111161", (string?)null, null, 1);
        a.AddProviderIds(ExternalListItemKind.Unknown, "tt0068646", (string?)null, null, 2);
        var service = await FetchedService(new() { [UrlA] = a });
        var (library, recorder) = Library();

        var report = MissingItemsReport.Build(ListWith(new ExpressionSet { Expressions = [new Expression("ExternalList", "Equal", UrlA)] }), service, library);

        var query = Assert.Single(recorder.Queries("GetItemList"));
        Assert.Equal(["Imdb"], query.HasAnyProviderIds.Keys);
        Assert.Equal(["tt0111161", "tt0068646"], query.HasAnyProviderIds["Imdb"]);
        Assert.Equal(2, Assert.Single(report).Missing.Count);
    }

    // A music list holds no provider IDs: the library is not queried at all, and the report says it is music.
    [Fact]
    public async Task Build_MusicListQueriesNothing()
    {
        var music = new ExternalListResult { IsComplete = false };
        music.AddMusicTrack("11111111-2222-3333-4444-555555555555", "Song", ["Artist"], 0);
        var service = await FetchedService(new() { [UrlA] = music });
        var (library, recorder) = Library();

        var report = Assert.Single(MissingItemsReport.Build(ListWith(new ExpressionSet { Expressions = [new Expression("ExternalList", "Equal", UrlA)] }), service, library));

        Assert.Empty(recorder.Calls);
        Assert.True(report.IsMusic);
        Assert.False(report.IsComplete);
        Assert.Empty(report.Missing);
    }
}
