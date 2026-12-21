using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using Expression = Jellyfin.Plugin.SmartLists.Core.QueryEngine.Expression;
using MediaTypeConstants = Jellyfin.Plugin.SmartLists.Core.Constants.MediaTypes;

namespace Jellyfin.Plugin.SmartLists.Tests.Core;

/// <summary>
/// Round Robin grouped by Collections, end to end through <c>FilterPlaylistItems</c>: SmartList inverts
/// the collection caches into item → collection name before filtering and hands the map to the order.
/// The order's own handling of a given map is covered elsewhere; this pins how the map is BUILT:
///
/// - Movies resolve by their own membership; episodes through their series, since a TV collection
///   holds the series and never the episodes.
/// - An item in several collections groups under the alphabetically-first collection name, however
///   the collections happen to be listed.
/// - A collection whose children are not cached yet is resolved through the library and then cached,
///   so later readers of the refresh cache see it.
///
/// Round Robin plays one item per group per cycle, groups in name order and items by name within a
/// group, so the grouping is visible in the result order. Collections are seeded in reverse name order
/// on purpose: the alphabetical winner must come from the comparison, not from listing order.
/// </summary>
public class CollectionRoundRobinGroupingTests
{
    private static BoxSet Box(string name)
    {
        var box = new BoxSet { Id = Guid.NewGuid(), Name = name };
        box.SortName = name;
        return box;
    }

    private static SmartList RoundRobinByCollections(string mediaType)
        => new(new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Collection Round Robin Test List",
            MediaTypes = [mediaType],
            ExpressionSets = [new ExpressionSet { Expressions = [new Expression("Name", "NotContains", "Bootleg")] }],
            Order = new OrderDto
            {
                SortOptions = [new SortOption { SortBy = "Round Robin", SortOrder = SortOrder.Ascending, GroupByField = "Collections" }],
            },
        });

    private static Guid[] Filter(SmartList list, RefreshQueueService.RefreshCache cache, params BaseItem[] pool)
        => [.. list.FilterPlaylistItems(pool, BaseItem.LibraryManager, TestItems.User, cache)];

    [Fact]
    public void MoviesGroupUnderTheirCollection_AndTheFirstCollectionByNameWins()
    {
        // Zucchini is in both boxes and must group under Alpha. Under Beta it would play last
        // instead of third: Apple, Banana, Blueberry, Zucchini.
        var apple = TestItems.Mov("Apple");
        var zucchini = TestItems.Mov("Zucchini");
        var banana = TestItems.Mov("Banana");
        var blueberry = TestItems.Mov("Blueberry");
        var alpha = Box("Alpha Box");
        var beta = Box("Beta Box");

        var cache = new RefreshQueueService.RefreshCache { AllCollections = [beta, alpha] };
        cache.CollectionDirectChildren[beta.Id] = [banana, blueberry, zucchini];
        cache.CollectionDirectChildren[alpha.Id] = [apple, zucchini];

        var result = Filter(RoundRobinByCollections(MediaTypeConstants.Movie), cache, zucchini, blueberry, banana, apple);

        Assert.Equal([apple.Id, banana.Id, zucchini.Id, blueberry.Id], result);
    }

    [Fact]
    public void EpisodesGroupUnderTheCollectionHoldingTheirSeries()
    {
        // Show One sits in "Z Box" and Show Two in "A Box", so Show Two's episodes lead each cycle.
        // Without the series lookup both would fall back to their series names and Show One would lead.
        var showOne = TestItems.Show("Show One");
        var showTwo = TestItems.Show("Show Two");
        var oneE1 = TestItems.Ep(showOne.Name, 1, 1, show: showOne);
        var oneE2 = TestItems.Ep(showOne.Name, 1, 2, show: showOne);
        var twoE1 = TestItems.Ep(showTwo.Name, 1, 1, show: showTwo);
        var twoE2 = TestItems.Ep(showTwo.Name, 1, 2, show: showTwo);
        var zBox = Box("Z Box");
        var aBox = Box("A Box");

        var cache = new RefreshQueueService.RefreshCache { AllCollections = [zBox, aBox] };
        cache.CollectionDirectChildren[zBox.Id] = [showOne];
        cache.CollectionDirectChildren[aBox.Id] = [showTwo];

        var result = Filter(RoundRobinByCollections(MediaTypeConstants.Episode), cache, oneE1, oneE2, twoE1, twoE2);

        Assert.Equal([twoE1.Id, oneE1.Id, twoE2.Id, oneE2.Id], result);
    }

    [Fact]
    public void UncachedCollectionChildren_AreResolvedThenCachedForLaterReaders()
    {
        // Beta's children are cached, Alpha's are not: they resolve through the library (the linked
        // children query) and the run seeds them into the cache once the index is complete.
        var apple = TestItems.Mov("Apple");
        var avocado = TestItems.Mov("Avocado");
        var banana = TestItems.Mov("Banana");
        var alpha = Box("Alpha Box");
        var beta = Box("Beta Box");
        TestLibraryManager.LinkedItems[apple.Id] = apple;
        TestLibraryManager.LinkedItems[avocado.Id] = avocado;
        alpha.LinkedChildren = [new LinkedChild { ItemId = apple.Id }, new LinkedChild { ItemId = avocado.Id }];

        var cache = new RefreshQueueService.RefreshCache { AllCollections = [beta, alpha] };
        cache.CollectionDirectChildren[beta.Id] = [banana];

        var result = Filter(RoundRobinByCollections(MediaTypeConstants.Movie), cache, banana, avocado, apple);

        Assert.Equal([apple.Id, banana.Id, avocado.Id], result);
        Assert.Equal([apple.Id, avocado.Id], cache.CollectionDirectChildren[alpha.Id].Select(i => i.Id));
    }
}
