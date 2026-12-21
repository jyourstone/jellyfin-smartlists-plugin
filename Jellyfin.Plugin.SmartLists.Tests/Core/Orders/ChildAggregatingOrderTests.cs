using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Orders;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Playlists;

namespace Jellyfin.Plugin.SmartLists.Tests.Core.Orders;

/// <summary>
/// Covers <see cref="ChildAggregatingOrder"/>: when a smart collection lists collections or playlists,
/// each container sorts by a value aggregated from its members (the earliest for ascending, the latest
/// for descending) instead of its own metadata, up to the configured nesting depth. Every ordering is
/// checked through both paths - <c>OrderBy</c> (single sort) and <c>GetSortKey</c> via
/// <see cref="SmartList.ApplySortingCore"/> (multi sort) - which must agree.
/// </summary>
public class ChildAggregatingOrderTests
{
    private static BoxSet Box(string name, int? year = null)
    {
        var box = new BoxSet { Id = Guid.NewGuid(), Name = name, ProductionYear = year };
        box.SortName = name;
        return box;
    }

    private static Movie Film(string name, int? year = null, float? rating = null, DateTime? created = null, DateTime? premiere = null)
    {
        var movie = TestItems.Mov(name, premiere);
        movie.ProductionYear = year;
        movie.CommunityRating = rating;
        if (created.HasValue)
        {
            movie.DateCreated = created.Value;
        }

        return movie;
    }

    private static RefreshQueueService.RefreshCache Members(params (BaseItem Container, BaseItem[] Children)[] containers)
    {
        var cache = new RefreshQueueService.RefreshCache();
        foreach (var (container, children) in containers)
        {
            if (container is Playlist)
            {
                cache.PlaylistChildItems[container.Id] = children;
            }
            else
            {
                cache.CollectionChildItems[container.Id] = children;
            }
        }

        return cache;
    }

    /// <summary>Sorts through both paths, asserts they agree, and returns the names.</summary>
    private static string[] SortBothWays(Order order, RefreshQueueService.RefreshCache cache, params BaseItem[] items)
    {
        var single = TestItems.Names(order.OrderBy(items, TestItems.User, null, null, cache));
        var multi = TestItems.Names(SmartList.ApplySortingCore([.. items], [order], TestItems.User, null, null, cache));

        Assert.Equal(single, multi);
        return single;
    }

    // ---------------------------------------------------------------------------------------
    // Aggregation per field and direction
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// Ascending puts each collection at its EARLIEST member, descending at its LATEST - so two
    /// collections with overlapping ranges still sort consistently. A plain movie keeps its own year.
    /// </summary>
    [Theory]
    [InlineData(false, new[] { "Older", "Standalone", "Newer" })]
    [InlineData(true, new[] { "Older", "Newer", "Standalone" })]
    public void ProductionYear_AscendingUsesTheEarliestMember_DescendingTheLatest(bool descending, string[] expected)
    {
        var newer = Box("Newer", 1900);
        var older = Box("Older", 2099);
        var standalone = Film("Standalone", 1995);
        var cache = Members(
            (newer, [Film("n1", 1999), Film("n2", 2003)]),
            (older, [Film("o1", 1985), Film("o2", 2010)]));
        var inner = descending ? (Order)new ProductionYearOrderDesc() : new ProductionYearOrder();

        var order = new ChildAggregatingOrder(inner, descending, "ProductionYear", recursionDepth: 1);

        Assert.Equal(expected, SortBothWays(order, cache, newer, standalone, older));
    }

    [Theory]
    [InlineData(false, 6.5f)]
    [InlineData(true, 8.1f)]
    public void CommunityRating_IgnoresUnratedMembers(bool descending, float expected)
    {
        var box = Box("Rated");
        var cache = Members((box, [Film("a", rating: 8.1f), Film("b", rating: 6.5f), Film("unrated", rating: null)]));
        var inner = descending ? (Order)new CommunityRatingOrderDesc() : new CommunityRatingOrder();

        var key = new ChildAggregatingOrder(inner, descending, "CommunityRating", 1).GetSortKey(box, TestItems.User, null, null, null, cache);

        Assert.Equal(expected, key);
    }

    [Theory]
    [InlineData(false, 2020)]
    [InlineData(true, 2024)]
    public void DateCreated_UsesTheEarliestOrLatestMember(bool descending, int expectedYear)
    {
        var box = Box("Added");
        var cache = Members((box, [
            Film("a", created: new DateTime(2024, 3, 1, 0, 0, 0, DateTimeKind.Utc)),
            Film("b", created: new DateTime(2020, 3, 1, 0, 0, 0, DateTimeKind.Utc))]));
        var inner = descending ? (Order)new DateCreatedOrderDesc() : new DateCreatedOrder();

        var key = new ChildAggregatingOrder(inner, descending, "DateCreated", 1).GetSortKey(box, TestItems.User, null, null, null, cache);

        Assert.Equal(new DateTime(expectedYear, 3, 1, 0, 0, 0, DateTimeKind.Utc), key);
    }

    /// <summary>
    /// Release date keys are tuples (date, is-not-episode, season, episode); the collection's tuple must
    /// compare against a movie's tuple on the date first, so a collection whose first member premiered
    /// before a standalone movie sorts before it.
    /// </summary>
    [Fact]
    public void ReleaseDate_SortsCollectionsAmongMoviesByTheirFirstPremiere()
    {
        var box = Box("Trilogy");
        var standalone = Film("Standalone", premiere: new DateTime(2001, 6, 1, 0, 0, 0, DateTimeKind.Utc));
        var cache = Members((box, [
            Film("part 2", premiere: new DateTime(2003, 5, 1, 0, 0, 0, DateTimeKind.Utc)),
            Film("part 1", premiere: new DateTime(1999, 3, 31, 0, 0, 0, DateTimeKind.Utc))]));

        var order = new ChildAggregatingOrder(new ReleaseDateOrder(), false, "ReleaseDate", 1);

        Assert.Equal(["Trilogy", "Standalone"], SortBothWays(order, cache, standalone, box));
        Assert.Equal(
            new ComparableTuple4<long, int, int, int>(new DateTime(1999, 3, 31).Ticks, 1, 0, 0),
            order.GetSortKey(box, TestItems.User, null, null, null, cache));
    }

    // ---------------------------------------------------------------------------------------
    // When the container's own value is used instead
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void MembersWithoutAValue_FallBackToTheContainersOwnValue()
    {
        var box = Box("Undated members", 1960);
        var cache = Members((box, [Film("a", 0), Film("b", null)]));

        var key = new ChildAggregatingOrder(new ProductionYearOrder(), false, "ProductionYear", 1).GetSortKey(box, TestItems.User, null, null, null, cache);

        Assert.Equal(1960, key);
    }

    [Fact]
    public void DepthZero_NoRefreshCache_OrAnUnsupportedField_UseTheContainersOwnValue()
    {
        var box = Box("Own value", 1960);
        var cache = Members((box, [Film("a", 2001)]));

        Assert.Equal(1960, new ChildAggregatingOrder(new ProductionYearOrder(), false, "ProductionYear", 0).GetSortKey(box, TestItems.User, null, null, null, cache));
        Assert.Equal(1960, new ChildAggregatingOrder(new ProductionYearOrder(), false, "ProductionYear", 1).GetSortKey(box, TestItems.User, null, null, null, null));
        Assert.Equal(1960, new ChildAggregatingOrder(new ProductionYearOrder(), false, "Runtime", 1).GetSortKey(box, TestItems.User, null, null, null, cache));
    }

    /// <summary>
    /// A container whose members cannot be read keeps its own value, and the empty read is remembered
    /// for the rest of the refresh.
    /// </summary>
    [Fact]
    public void UnreadableMembers_FallBackToTheOwnValue_AndTheEmptyReadIsCached()
    {
        var box = Box("Unreadable", 1970);
        var cache = new RefreshQueueService.RefreshCache();

        var key = new ChildAggregatingOrder(new ProductionYearOrder(), false, "ProductionYear", 1).GetSortKey(box, TestItems.User, null, null, null, cache);

        Assert.Equal(1970, key);
        Assert.Empty(cache.CollectionChildItems[box.Id]);
    }

    [Fact]
    public void PlaylistContainers_AggregateTheirMembersToo()
    {
        var playlist = new Playlist { Id = Guid.NewGuid(), Name = "Mixtape", ProductionYear = 2024 };
        playlist.SortName = playlist.Name;
        var cache = Members((playlist, [Film("a", 1979), Film("b", 1983)]));

        var key = new ChildAggregatingOrder(new ProductionYearOrder(), false, "ProductionYear", 1).GetSortKey(playlist, TestItems.User, null, null, null, cache);

        Assert.Equal(1979, key);
    }

    // ---------------------------------------------------------------------------------------
    // Nesting
    // ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(1, 2001)]
    [InlineData(2, 1990)]
    public void NestedCollections_AreSearchedUpToTheDepth(int depth, int expected)
    {
        var deepFilm = Film("deep", 1990);
        var inner = Box("Inner");
        var outer = Box("Outer");
        var cache = Members((outer, [inner, Film("direct", 2001)]), (inner, [deepFilm]));

        var key = new ChildAggregatingOrder(new ProductionYearOrder(), false, "ProductionYear", depth).GetSortKey(outer, TestItems.User, null, null, null, cache);

        Assert.Equal(expected, key);
    }

    [Fact]
    public void ACycleOfCollections_StillTerminates()
    {
        var a = Box("A");
        var b = Box("B");
        var cache = Members((a, [b]), (b, [a, Film("inside", 1977)]));

        var key = new ChildAggregatingOrder(new ProductionYearOrder(), false, "ProductionYear", 10).GetSortKey(a, TestItems.User, null, null, null, cache);

        Assert.Equal(1977, key);
    }
}
