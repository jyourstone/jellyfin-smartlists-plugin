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
/// <c>FilterPlaylistItems</c> reaches its result along several paths - the item pass alone (cheap
/// rules, expensive rules, both, or no rules at all), container matching by members, series
/// expansion, per-group limits - and the project notes record that paths which return early have
/// skipped the sort before. Each test here takes one path with a pool given in ascending name order
/// and a Name Descending sort, so a path that skipped the sort would hand back the pool order.
///
/// The paths that return before matching on missing input or an empty pool return an empty list, so
/// there is nothing for a sort to order; they are pinned to stay empty. Random Group Selection and
/// nested collections pin their sort in their own test classes.
/// </summary>
public class PipelineSortingPathsTests
{
    private static SmartList MakeList(string mediaType, List<ExpressionSet> sets, bool matchByMembers = false, string orderName = "Name Descending")
        => new(new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Sorting Paths Test List",
            MediaTypes = [mediaType],
            MatchByMembers = matchByMembers,
            ExpressionSets = sets,
            Order = new OrderDto { Name = orderName },
        });

    private static Guid[] Filter(SmartList list, RefreshQueueService.RefreshCache cache, params BaseItem[] pool)
        => [.. list.FilterPlaylistItems(pool, BaseItem.LibraryManager, TestItems.User, cache)];

    private static ExpressionSet Block(params Expression[] expressions) => new() { Expressions = [.. expressions] };

    private static void SeedActors(RefreshQueueService.RefreshCache cache, BaseItem item, params string[] actors)
        => cache.ItemPeople[item.Id] = new RefreshQueueService.CategorizedPeople { AllPeople = [.. actors], Actors = [.. actors] };

    private static BoxSet Box(string name)
    {
        var box = new BoxSet { Id = Guid.NewGuid(), Name = name };
        box.SortName = name;
        return box;
    }

    // ---------------------------------------------------------------------------------------
    // Paths that return before matching
    // ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("no items")]
    [InlineData("empty pool")]
    [InlineData("no library manager")]
    [InlineData("no user")]
    public void MissingInput_ReturnsAnEmptyList(string missing)
    {
        var list = MakeList(MediaTypeConstants.Movie, [Block(new Expression("Genres", "Contains", "Action"))]);
        BaseItem[] pool = [TestItems.Mov("Alpha", genres: ["Action"])];

        var result = missing switch
        {
            "no items" => list.FilterPlaylistItems(null!, BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache()),
            "empty pool" => list.FilterPlaylistItems([], BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache()),
            "no library manager" => list.FilterPlaylistItems(pool, null!, TestItems.User, new RefreshQueueService.RefreshCache()),
            _ => list.FilterPlaylistItems(pool, BaseItem.LibraryManager, null!, new RefreshQueueService.RefreshCache()),
        };

        Assert.Empty(result);
    }

    // ---------------------------------------------------------------------------------------
    // The item pass
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// Cheap rules only (single pass), an expensive rule only (People, extracted for every item), and
    /// both (cheap rules gate, then the expensive extraction) are three separate code paths.
    /// </summary>
    [Theory]
    [InlineData("cheap")]
    [InlineData("expensive")]
    [InlineData("both")]
    [InlineData("none")]
    public void EveryItemPassPath_IsSorted(string rules)
    {
        var alpha = TestItems.Mov("Alpha", genres: ["Action"]);
        var bravo = TestItems.Mov("Bravo", genres: ["Action"]);
        var charlie = TestItems.Mov("Charlie", genres: ["Action"]);
        var cache = new RefreshQueueService.RefreshCache();
        foreach (var movie in new[] { alpha, bravo, charlie })
        {
            SeedActors(cache, movie, "Arnold");
        }

        var cheap = new Expression("Genres", "Contains", "Action");
        var expensive = new Expression("Actors", "Contains", "Arnold");
        List<ExpressionSet> sets = rules switch
        {
            "cheap" => [Block(cheap)],
            "expensive" => [Block(expensive)],
            "both" => [Block(cheap, expensive)],
            _ => [],
        };

        var result = Filter(MakeList(MediaTypeConstants.Movie, sets), cache, alpha, bravo, charlie);

        Assert.Equal([charlie.Id, bravo.Id, alpha.Id], result);
    }

    // ---------------------------------------------------------------------------------------
    // Paths that rebuild the result after the item pass
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void ContainersMatchedByTheirMembers_AreSorted()
    {
        var alphaBox = Box("Alpha Box");
        var bravoBox = Box("Bravo Box");
        var cache = new RefreshQueueService.RefreshCache();
        cache.CollectionDirectChildren[alphaBox.Id] = [TestItems.Mov("In Alpha", genres: ["Action"])];
        cache.CollectionDirectChildren[bravoBox.Id] = [TestItems.Mov("In Bravo", genres: ["Action"])];

        var list = MakeList(MediaTypeConstants.Collection, [Block(new Expression("Genres", "Contains", "Action"))], matchByMembers: true);

        Assert.Equal([bravoBox.Id, alphaBox.Id], Filter(list, cache, alphaBox, bravoBox));
    }

    [Fact]
    public void ContainersMatchedByTheirMembers_SortBySimilarityOfTheirBestMember()
    {
        // The default sort of a Similar To list is Similarity. Zulu Box holds the closer match, so it
        // leads although name order says otherwise - its best member's score was carried over.
        var reference = TestItems.Mov("Reference", genres: ["Action", "Sci-Fi", "Thriller"]);
        var close = TestItems.Mov("Close", genres: ["Action", "Sci-Fi", "Thriller"]);
        var near = TestItems.Mov("Near", genres: ["Action", "Sci-Fi"]);
        var alphaBox = Box("Alpha Box");
        var zuluBox = Box("Zulu Box");
        var referenceBox = Box("Reference Box");
        var cache = new RefreshQueueService.RefreshCache();
        cache.CollectionDirectChildren[alphaBox.Id] = [near];
        cache.CollectionDirectChildren[zuluBox.Id] = [close];
        cache.CollectionDirectChildren[referenceBox.Id] = [reference];

        var list = new SmartList(new SmartCollectionDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Sorting Paths Similarity List",
            MediaTypes = [MediaTypeConstants.Collection],
            MatchByMembers = true,
            ExpressionSets = [Block(new Expression("SimilarTo", "Equal", "Reference"))],
        });

        var result = Filter(list, cache, alphaBox, zuluBox, referenceBox);

        Assert.Equal([zuluBox.Id, alphaBox.Id], result.Where(id => id != referenceBox.Id));
    }

    [Fact]
    public void EpisodesExpandedFromASeries_AreSorted()
    {
        // The series stands in for its episodes and is replaced by them after the item pass.
        var show = TestItems.Show("Expanded Show");
        var e1 = TestItems.Ep(show.Name, 1, 1, show: show);
        var e2 = TestItems.Ep(show.Name, 1, 2, show: show);
        var e3 = TestItems.Ep(show.Name, 1, 3, show: show);
        TestLibraryManager.ItemListByParentId[show.Id] = [e1, e2, e3];
        var box = Box("Sorting Paths Box");
        var cache = new RefreshQueueService.RefreshCache { AllCollections = [box] };
        cache.CollectionDirectChildren[box.Id] = [show];

        var list = MakeList(
            MediaTypeConstants.Episode,
            [Block(new Expression("Collections", "Equal", box.Name) { IncludeEpisodesWithinSeries = true })]);

        Assert.Equal([e3.Id, e2.Id, e1.Id], Filter(list, cache, show));
    }

    [Fact]
    public void PerGroupLimits_AreFollowedByTheListSort()
    {
        // Each group is sorted and cut on its own, then the combined result is sorted again. Without
        // the second sort the blocks would stay concatenated: Charlie, Delta, Bravo.
        var alpha = TestItems.Mov("Alpha", genres: ["Action"]);
        var bravo = TestItems.Mov("Bravo", genres: ["Drama"]);
        var charlie = TestItems.Mov("Charlie", genres: ["Action"]);
        var delta = TestItems.Mov("Delta", genres: ["Drama"]);

        var list = MakeList(
            MediaTypeConstants.Movie,
            [
                new ExpressionSet { Expressions = [new Expression("Genres", "Contains", "Action")], MaxItems = 1 },
                Block(new Expression("Genres", "Contains", "Drama")),
            ]);

        Assert.Equal([delta.Id, charlie.Id, bravo.Id], Filter(list, new RefreshQueueService.RefreshCache(), alpha, bravo, charlie, delta));
    }
}
