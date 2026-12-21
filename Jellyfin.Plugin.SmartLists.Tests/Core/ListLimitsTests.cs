using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using Expression = Jellyfin.Plugin.SmartLists.Core.QueryEngine.Expression;
using MediaTypeConstants = Jellyfin.Plugin.SmartLists.Core.Constants.MediaTypes;
using Movie = MediaBrowser.Controller.Entities.Movies.Movie;

namespace Jellyfin.Plugin.SmartLists.Tests.Core;

/// <summary>
/// The list-wide limits, Max Items and Max Playtime, and the edges of the per-rule-group Max Items.
/// Pinned here, as the user guide describes them:
///
/// - Both limits cut the SORTED result: they keep a prefix of the sort, never a selection from it.
/// - Max Playtime stops at the first item that would cross the limit - that item is excluded, and a
///   shorter item after it does not backfill the gap. An item landing exactly on the limit is kept.
/// - An item without a runtime counts as zero minutes.
/// - With both limits set, whichever is reached first ends the list; 0 or unset means unlimited.
/// - Per-group limits: a group without a limit keeps all its matches; an item a group's limit cut is
///   still free for the next group; the global limit then cuts the combined result.
/// </summary>
public class ListLimitsTests
{
    /// <summary>A movie with an exact runtime, or none at all when <paramref name="minutes"/> is null.</summary>
    private static Movie Film(string name, double? minutes, params string[] genres)
    {
        var movie = TestItems.Mov(name, genres: genres);
        movie.RunTimeTicks = minutes.HasValue ? TimeSpan.FromMinutes(minutes.Value).Ticks : null;
        return movie;
    }

    private static SmartList MakeList(
        int? maxItems = null,
        int? maxPlayTimeMinutes = null,
        string orderName = "Name Ascending",
        List<ExpressionSet>? expressionSets = null)
        => new(new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Limits Test List",
            MediaTypes = [MediaTypeConstants.Movie],
            ExpressionSets = expressionSets ?? [new ExpressionSet { Expressions = [new Expression("Name", "NotContains", "Bootleg")] }],
            MaxItems = maxItems,
            MaxPlayTimeMinutes = maxPlayTimeMinutes,
            Order = new OrderDto { Name = orderName },
        });

    private static Guid[] Filter(SmartList list, params BaseItem[] pool)
        => [.. list.FilterPlaylistItems(pool, BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache())];

    private static ExpressionSet GenreBlock(string genre, int? maxItems)
        => new() { Expressions = [new Expression("Genres", "Contains", genre)], MaxItems = maxItems };

    // ---------------------------------------------------------------------------------------
    // Max Playtime
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void MaxPlaytime_ExcludesTheItemThatWouldCrossTheLimit()
    {
        var a = Film("A", 40);
        var b = Film("B", 50);
        var c = Film("C", 30);

        Assert.Equal([a.Id, b.Id], Filter(MakeList(maxPlayTimeMinutes: 100), c, b, a));
    }

    [Fact]
    public void MaxPlaytime_KeepsAnItemThatLandsExactlyOnTheLimit()
    {
        var a = Film("A", 40);
        var b = Film("B", 60);
        var c = Film("C", 1);

        Assert.Equal([a.Id, b.Id], Filter(MakeList(maxPlayTimeMinutes: 100), a, b, c));
    }

    [Fact]
    public void MaxPlaytime_AShorterLaterItemDoesNotBackfillTheGap()
    {
        // B would cross 100 minutes. C (10 minutes) would still fit after A, but the list stops at B:
        // the limit keeps a prefix of the sort rather than packing the time budget.
        var a = Film("A", 40);
        var b = Film("B", 70);
        var c = Film("C", 10);

        Assert.Equal([a.Id], Filter(MakeList(maxPlayTimeMinutes: 100), a, b, c));
    }

    [Fact]
    public void MaxPlaytime_CountsAnItemWithoutRuntimeAsZeroMinutes()
    {
        // Counted at any real length, the runtime-less B would push C past the limit.
        var a = Film("A", 60);
        var b = Film("B", null);
        var c = Film("C", 40);

        Assert.Equal([a.Id, b.Id, c.Id], Filter(MakeList(maxPlayTimeMinutes: 100), a, b, c));
    }

    [Fact]
    public void MaxPlaytime_UsesFractionalMinutes()
    {
        // Three 20.5-minute items are 61.5 minutes: rounded down to whole minutes they would fit an
        // hour, but the third one crosses it.
        var a = Film("A", 20.5);
        var b = Film("B", 20.5);
        var c = Film("C", 20.5);

        Assert.Equal([a.Id, b.Id], Filter(MakeList(maxPlayTimeMinutes: 61), a, b, c));
    }

    [Theory]
    [InlineData("Name Ascending", new[] { "A", "B" })]
    [InlineData("Name Descending", new[] { "C" })]
    public void MaxPlaytime_CutsTheSortedOrder(string orderName, string[] expected)
    {
        var a = Film("A", 30);
        var b = Film("B", 30);
        var c = Film("C", 50);
        var byId = new[] { a, b, c }.ToDictionary(m => m.Id, m => m.Name);

        var result = Filter(MakeList(maxPlayTimeMinutes: 60, orderName: orderName), b, c, a);

        Assert.Equal(expected, result.Select(id => byId[id]));
    }

    // ---------------------------------------------------------------------------------------
    // Both limits, and "unlimited"
    // ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(2, 1000, 2)]   // item count first
    [InlineData(10, 65, 2)]    // time first: 60 minutes after two items, the third crosses 65
    [InlineData(3, 90, 3)]     // both reached on the same item
    [InlineData(4, 90, 3)]     // time first by one item
    public void BothLimits_WhicheverIsReachedFirstEndsTheList(int maxItems, int maxMinutes, int expectedCount)
    {
        Movie[] films = [Film("A", 30), Film("B", 30), Film("C", 30), Film("D", 30), Film("E", 30)];

        var result = Filter(MakeList(maxItems: maxItems, maxPlayTimeMinutes: maxMinutes), films);

        Assert.Equal(films.Take(expectedCount).Select(f => f.Id), result);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(0, 0)]
    [InlineData(0, null)]
    [InlineData(null, 0)]
    public void ZeroOrUnsetLimits_MeanUnlimited(int? maxItems, int? maxMinutes)
    {
        Movie[] films = [Film("A", 600), Film("B", 600), Film("C", null)];

        var result = Filter(MakeList(maxItems: maxItems, maxPlayTimeMinutes: maxMinutes), films);

        Assert.Equal(films.Select(f => f.Id), result);
    }

    // ---------------------------------------------------------------------------------------
    // Per-group Max Items
    // ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public void PerGroupLimits_AGroupWithoutALimitKeepsAllItsMatches(int? unlimited)
    {
        // Drama's limit is unset or 0 while Action is capped at one: all three dramas stay.
        var commando = Film("Commando", 90, "Action");
        var predator = Film("Predator", 100, "Action");
        var rainMan = Film("Rain Man", 130, "Drama");
        var titanic = Film("Titanic", 190, "Drama");
        var amadeus = Film("Amadeus", 160, "Drama");

        var list = MakeList(expressionSets: [GenreBlock("Action", 1), GenreBlock("Drama", unlimited)]);

        var result = Filter(list, predator, titanic, commando, amadeus, rainMan);

        Assert.Equal([amadeus.Id, commando.Id, rainMan.Id, titanic.Id], result);
    }

    [Fact]
    public void PerGroupLimits_AnItemCutFromOneGroupIsStillFreeForTheNext()
    {
        // Bravo is both Action and Drama. Action keeps only Alpha (first by name), so Bravo was never
        // taken - Drama's single slot goes to Bravo, not to Charlie.
        var alpha = Film("Alpha", 90, "Action");
        var bravo = Film("Bravo", 90, "Action", "Drama");
        var charlie = Film("Charlie", 90, "Drama");

        var list = MakeList(expressionSets: [GenreBlock("Action", 1), GenreBlock("Drama", 1)]);

        Assert.Equal([alpha.Id, bravo.Id], Filter(list, charlie, bravo, alpha));
    }

    [Fact]
    public void PerGroupLimits_ThenTheGlobalLimitsCutTheCombinedResult()
    {
        // Two per group gives four; global Max Items 3 then keeps the first three by name, and Max
        // Playtime 250 the first two of those (the third would reach 270).
        var a = Film("A", 90, "Action");
        var b = Film("B", 90, "Action");
        var c = Film("C", 90, "Action");
        var d = Film("D", 90, "Drama");
        var e = Film("E", 90, "Drama");
        var f = Film("F", 90, "Drama");

        var itemCapped = MakeList(maxItems: 3, expressionSets: [GenreBlock("Action", 2), GenreBlock("Drama", 2)]);
        var timeCapped = MakeList(maxItems: 3, maxPlayTimeMinutes: 250, expressionSets: [GenreBlock("Action", 2), GenreBlock("Drama", 2)]);

        Assert.Equal([a.Id, b.Id, d.Id], Filter(itemCapped, f, e, d, c, b, a));
        Assert.Equal([a.Id, b.Id], Filter(timeCapped, f, e, d, c, b, a));
    }
}
