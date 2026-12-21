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
/// Collections of collections: a list of the Collection media type whose rules match collections pulls
/// in the collections nested inside each match, down to the list's Collection search depth - whether or
/// not the nested ones match the rules themselves. Pinned here:
///
/// - Depth 0 adds nothing; depth N walks N levels below each matched collection and stops there.
/// - Only collections are appended: a movie inside a matched collection is not, and neither is a
///   nested collection outside the user's collection universe (<c>RefreshCache.AllCollections</c>).
/// - Cycles (a collection containing itself, directly or through another) terminate, and every
///   collection appears once even when several matched roots reach it.
/// - The list's own collection is never appended.
/// - Appended collections inherit their root's rule group, so Rule Block Order places them in it.
/// - The list's sort runs over the matched AND the appended collections.
///
/// HARNESS NOTE: the walk resolves a collection's children through reflection, which in Jellyfin 12
/// lands on <c>Folder.GetLinkedChildren()</c>; that issues a bulk <c>GetItemList(ItemIds)</c> answered
/// from <see cref="TestLibraryManager.LinkedItems"/>. <c>AllCollections</c> must be seeded too: left
/// null, the walk queries the library manager, which throws, and the append silently does nothing.
/// </summary>
public class NestedCollectionsTests
{
    /// <summary>A BoxSet registered so other collections can link it as a child.</summary>
    private static BoxSet Box(string name)
    {
        var box = new BoxSet { Id = Guid.NewGuid(), Name = name };
        box.SortName = name;
        TestLibraryManager.LinkedItems[box.Id] = box;
        return box;
    }

    /// <summary>Makes <paramref name="children"/> the linked children of <paramref name="parent"/>.</summary>
    private static void Link(BoxSet parent, params BaseItem[] children)
    {
        foreach (var child in children)
        {
            TestLibraryManager.LinkedItems[child.Id] = child;
        }

        parent.LinkedChildren = [.. children.Select(child => new LinkedChild { ItemId = child.Id })];
    }

    /// <summary>A refresh cache whose collection universe is exactly <paramref name="universe"/>.</summary>
    private static RefreshQueueService.RefreshCache CacheWith(params BoxSet[] universe)
        => new() { AllCollections = universe };

    private static Expression NameRule(string op, string value, int? depth)
        => new("Name", op, value) { CollectionSearchDepth = depth };

    private static SmartList MakeList(
        int? depth,
        string ruleValue = "Saga",
        string? ownCollectionId = null,
        OrderDto? order = null,
        ExpressionSet[]? extraSets = null)
        => new(new SmartCollectionDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Nested Collections Test List",
            MediaTypes = [MediaTypeConstants.Collection],
            JellyfinCollectionId = ownCollectionId,
            ExpressionSets =
            [
                new ExpressionSet { Expressions = [NameRule("Contains", ruleValue, depth)] },
                .. extraSets ?? [],
            ],
            Order = order,
        });

    private static Guid[] Filter(SmartList list, RefreshQueueService.RefreshCache cache, params BaseItem[] pool)
        => [.. list.FilterPlaylistItems(pool, BaseItem.LibraryManager, TestItems.User, cache)];

    // ---------------------------------------------------------------------------------------
    // Depth
    // ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(null, new[] { "Saga" })]
    [InlineData(0, new[] { "Saga" })]
    [InlineData(1, new[] { "Level One", "Saga" })]
    [InlineData(2, new[] { "Level One", "Level Two", "Saga" })]
    [InlineData(10, new[] { "Level One", "Level Three", "Level Two", "Saga" })]
    public void SearchDepth_WalksThatManyLevelsBelowEachMatch(int? depth, string[] expectedNames)
    {
        // None of the nested collections match the Name rule: they come in through the walk alone.
        var saga = Box("Saga");
        var one = Box("Level One");
        var two = Box("Level Two");
        var three = Box("Level Three");
        Link(saga, one);
        Link(one, two);
        Link(two, three);

        var cache = CacheWith(saga, one, two, three);
        var result = Filter(MakeList(depth), cache, saga, one, two, three);

        var names = new Dictionary<Guid, string> { [saga.Id] = saga.Name, [one.Id] = one.Name, [two.Id] = two.Name, [three.Id] = three.Name };
        Assert.Equal(expectedNames, result.Select(id => names[id]));
    }

    // ---------------------------------------------------------------------------------------
    // What gets appended
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void OnlyCollectionsInTheUniverseAreAppended()
    {
        // The matched saga holds a movie, a collection the user can see and one outside AllCollections.
        // Only the visible collection comes in; the movie and the unseen box are not collection results.
        var saga = Box("Saga");
        var visible = Box("Visible Box");
        var unseen = Box("Unseen Box");
        var movie = TestItems.Mov("Loose Movie");
        Link(saga, movie, visible, unseen);

        var result = Filter(MakeList(depth: 1), CacheWith(saga, visible), saga);

        Assert.Equal([saga.Id, visible.Id], result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cycles_TerminateAndListEachCollectionOnce(bool trackRuleGroups)
    {
        // Saga links itself and Inner, and Inner links Saga back. Group tracking walks through
        // already-visited collections on purpose, so the cycle guard is a separate path there.
        var saga = Box("Saga");
        var inner = Box("Inner");
        Link(saga, saga, inner);
        Link(inner, saga);

        var list = MakeList(depth: 10);
        list.TrackRuleGroups = trackRuleGroups;

        var result = Filter(list, CacheWith(saga, inner), saga);

        Assert.Equal([inner.Id, saga.Id], result);
    }

    [Fact]
    public void ACollectionReachedFromSeveralMatches_IsListedOnce()
    {
        // Both sagas contain Shared, and Saga Two is itself nested in Saga One - so Saga Two is both a
        // direct match and a nested child, and Shared is reached three ways.
        var sagaOne = Box("Saga One");
        var sagaTwo = Box("Saga Two");
        var shared = Box("Shared");
        Link(sagaOne, sagaTwo, shared);
        Link(sagaTwo, shared);

        var result = Filter(MakeList(depth: 2), CacheWith(sagaOne, sagaTwo, shared), sagaOne, sagaTwo, shared);

        Assert.Equal([sagaOne.Id, sagaTwo.Id, shared.Id], result);
    }

    [Fact]
    public void TheListsOwnCollection_IsNeverAppended()
    {
        // The smart collection being built sits inside a matched saga (a user nested it there). Pulling
        // it in would make the collection contain itself.
        var saga = Box("Saga");
        var own = Box("Own Smart Collection");
        var other = Box("Other Box");
        Link(saga, own, other);

        var result = Filter(MakeList(depth: 1, ownCollectionId: own.Id.ToString()), CacheWith(saga, own, other), saga);

        Assert.Equal([other.Id, saga.Id], result);
    }

    // ---------------------------------------------------------------------------------------
    // Group mapping and sorting
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void AppendedCollections_InheritTheirRootsRuleBlock()
    {
        // Block 0 matches Zeta Saga, block 1 matches Alpha Saga; each has one nested box. Rule Block
        // Order then Name puts block 0 first. An unmapped nested box would sort after every block.
        var zeta = Box("Zeta Saga");
        var yankee = Box("Yankee Box");
        var alpha = Box("Alpha Saga");
        var bravo = Box("Bravo Box");
        Link(zeta, yankee);
        Link(alpha, bravo);

        var order = new OrderDto
        {
            SortOptions =
            [
                new SortOption { SortBy = "Rule Block Order", SortOrder = SortOrder.Ascending },
                new SortOption { SortBy = "Name", SortOrder = SortOrder.Ascending },
            ],
        };
        var list = MakeList(
            depth: 1,
            ruleValue: "Zeta Saga",
            order: order,
            extraSets: [new ExpressionSet { Expressions = [NameRule("Equal", "Alpha Saga", null)] }]);

        var result = Filter(list, CacheWith(zeta, yankee, alpha, bravo), alpha, zeta);

        Assert.Equal([yankee.Id, zeta.Id, alpha.Id, bravo.Id], result);
    }

    [Fact]
    public void TheListSort_OrdersMatchedAndAppendedCollectionsTogether()
    {
        // Name descending: the appended boxes are interleaved with the matches by name, not tacked on
        // after them in walk order.
        var sagaA = Box("Saga A");
        var sagaB = Box("Saga B");
        var zulu = Box("Zulu Box");
        var mike = Box("Mike Box");
        Link(sagaA, zulu);
        Link(sagaB, mike);

        var list = MakeList(depth: 1, order: new OrderDto { Name = "Name Descending" });

        var result = Filter(list, CacheWith(sagaA, sagaB, zulu, mike), sagaA, sagaB);

        Assert.Equal([zulu.Id, sagaB.Id, sagaA.Id, mike.Id], result);
    }
}
