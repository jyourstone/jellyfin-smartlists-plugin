using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using Expression = Jellyfin.Plugin.SmartLists.Core.QueryEngine.Expression;
using MediaTypeConstants = Jellyfin.Plugin.SmartLists.Core.Constants.MediaTypes;

namespace Jellyfin.Plugin.SmartLists.Tests.Core;

/// <summary>
/// <see cref="SmartList.TrackRuleGroups"/> lets a caller run ONE merged filter pass and still learn
/// which rule group(s) each returned item matched - bumper pools that take turns between rule groups
/// split the merged result on <see cref="SmartList.ItemGroupMappings"/>. Running one SmartList per
/// group instead is what this replaced: a group whose rules all fail to compile is skipped in the
/// merged pass, but alone in a SmartList it has no rules at all and matches everything.
///
/// With "include episodes within series" a series stands in for its episodes: it expands for the
/// rule groups whose Collections and Similar To rules it passes, and its episodes match - and map -
/// only through those groups, on their other rules. The expansion tests seed collection membership
/// in the refresh cache and the series' episodes in <see cref="TestLibraryManager.ItemListByParentId"/>.
/// </summary>
public class RuleGroupTrackingTests
{
    private static Guid[] Filter(SmartList list, params BaseItem[] pool)
        => Filter(list, new RefreshQueueService.RefreshCache(), pool);

    private static Guid[] Filter(SmartList list, RefreshQueueService.RefreshCache cache, params BaseItem[] pool)
        => [.. list.FilterPlaylistItems(pool, BaseItem.LibraryManager, TestItems.User, cache)];

    private static SmartList MakeList(string mediaType, bool trackRuleGroups, params ExpressionSet[] expressionSets)
        => new(new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Rule Group Tracking List",
            MediaTypes = [mediaType],
            ExpressionSets = [.. expressionSets],
        })
        {
            TrackRuleGroups = trackRuleGroups,
        };

    private static SmartList MovieList(bool trackRuleGroups, params ExpressionSet[] expressionSets)
        => MakeList(MediaTypeConstants.Movie, trackRuleGroups, expressionSets);

    private static ExpressionSet GenreBlock(string genre)
        => new() { Expressions = [new Expression("Genres", "Contains", genre)] };

    /// <summary>A "Collections Equal X" group with "include episodes within series" on.</summary>
    private static ExpressionSet SeriesCollectionBlock(string collection, int? maxItems = null)
        => new()
        {
            Expressions = [new Expression("Collections", "Equal", collection) { IncludeEpisodesWithinSeries = true }],
            MaxItems = maxItems,
        };

    /// <summary>
    /// A series in the named collection, with its episodes registered for expansion. Membership is
    /// seeded into BOTH AllCollections and CollectionDirectChildren - with AllCollections left null,
    /// extraction queries the library manager, which does not stub that query.
    /// </summary>
    private static (Series Show, Episode[] Episodes) SeriesInCollection(RefreshQueueService.RefreshCache cache, string collection, int episodeCount)
    {
        var show = TestItems.Show(collection + " Show");
        var episodes = Enumerable.Range(1, episodeCount)
            .Select(n => TestItems.Ep(show.Name, 1, n, show: show))
            .ToArray();
        TestLibraryManager.ItemListByParentId[show.Id] = [.. episodes];

        var boxSet = new BoxSet { Id = Guid.NewGuid(), Name = collection };
        boxSet.SortName = collection;
        cache.AllCollections = [.. cache.AllCollections ?? [], boxSet];
        cache.CollectionDirectChildren[boxSet.Id] = [show];

        return (show, episodes);
    }

    [Fact]
    public void Tracking_MapsEachReturnedItemToEveryGroupItMatched()
    {
        var drama = TestItems.Mov("Drama Only", genres: ["Drama"]);
        var comedy = TestItems.Mov("Comedy Only", genres: ["Comedy"]);
        var dramedy = TestItems.Mov("Dramedy", genres: ["Drama", "Comedy"]);
        var action = TestItems.Mov("Action Only", genres: ["Action"]);

        var list = MovieList(trackRuleGroups: true, GenreBlock("Drama"), GenreBlock("Comedy"));

        var result = Filter(list, drama, comedy, dramedy, action);

        Assert.Equal(3, result.Length);
        Assert.DoesNotContain(action.Id, result);
        Assert.Equal([0], list.ItemGroupMappings[drama.Id]);
        Assert.Equal([1], list.ItemGroupMappings[comedy.Id]);
        Assert.Equal([0, 1], list.ItemGroupMappings[dramedy.Id].Order());
        Assert.False(list.ItemGroupMappings.ContainsKey(action.Id));
    }

    // The broken group comes first, so a regression that drops it from the compiled list and shifts
    // later groups down an index would map drama to [0] and fail.
    [Fact]
    public void Tracking_GroupWhoseOnlyRuleFailsToCompile_MatchesNothingAndKeepsLaterIndices()
    {
        var drama = TestItems.Mov("Drama Only", genres: ["Drama"]);
        var action = TestItems.Mov("Action Only", genres: ["Action"]);

        var brokenBlock = new ExpressionSet { Expressions = [new Expression("NoSuchField", "Contains", "anything")] };

        // Precondition: alone in a SmartList the broken group has no rules and matches the whole pool
        Assert.Equal(2, Filter(MovieList(trackRuleGroups: true, brokenBlock), drama, action).Length);

        var list = MovieList(trackRuleGroups: true, brokenBlock, GenreBlock("Drama"));

        var result = Filter(list, drama, action);

        // In the merged pass the broken group is skipped, so it contributes - and maps - nothing
        Assert.Equal([drama.Id], result);
        Assert.Equal([1], list.ItemGroupMappings[drama.Id]);
        Assert.DoesNotContain(list.ItemGroupMappings.Values, groups => groups.Contains(0));
    }

    [Fact]
    public void NoTracking_WithoutPerGroupLimitsOrRuleBlockOrder_RecordsNoMappings()
    {
        var drama = TestItems.Mov("Drama Only", genres: ["Drama"]);
        var comedy = TestItems.Mov("Comedy Only", genres: ["Comedy"]);

        var list = MovieList(trackRuleGroups: false, GenreBlock("Drama"), GenreBlock("Comedy"));

        var result = Filter(list, drama, comedy);

        Assert.Equal(2, result.Length);
        Assert.Empty(list.ItemGroupMappings);
    }

    // Expanded episodes skip the Collections rule in EVERY group; checked against the series instead,
    // each episode maps only to the group whose collection holds its series. Mapped to both groups,
    // both bumper pools would hold the same mixed set and taking turns would do nothing.
    [Fact]
    public void Tracking_ExpandedEpisodesMapOnlyToTheGroupThatExpandedTheirSeries()
    {
        var cache = new RefreshQueueService.RefreshCache();
        var (identsShow, idents) = SeriesInCollection(cache, "Idents", 2);
        var (promosShow, promos) = SeriesInCollection(cache, "Promos", 1);

        var list = MakeList(MediaTypeConstants.Episode, trackRuleGroups: true, SeriesCollectionBlock("Idents"), SeriesCollectionBlock("Promos"));

        var result = Filter(list, cache, identsShow, promosShow);

        Assert.Equal(idents.Concat(promos).Select(e => e.Id).Order(), result.Order());
        Assert.All(idents, e => Assert.Equal([0], list.ItemGroupMappings[e.Id]));
        Assert.All(promos, e => Assert.Equal([1], list.ItemGroupMappings[e.Id]));
    }

    // The valueless Collections operators judge the series like any other Collections rule: "is not
    // empty" expands a series that is in a collection, "is empty" one that is in none. The cheap Name
    // rule puts the list on the two-phase path; without it every rule is expensive. Both must expand
    // the same series.
    [Theory]
    [InlineData("IsNotEmpty", false)]
    [InlineData("IsNotEmpty", true)]
    [InlineData("IsEmpty", false)]
    [InlineData("IsEmpty", true)]
    public void Expansion_ValuelessCollectionsRule_ExpandsTheSameSeriesOnBothPaths(string op, bool withCheapRule)
    {
        var cache = new RefreshQueueService.RefreshCache();
        var (identsShow, idents) = SeriesInCollection(cache, "Idents", 2);
        var looseShow = TestItems.Show("Loose Show");
        var looseEpisode = TestItems.Ep(looseShow.Name, 1, 1, show: looseShow);
        TestLibraryManager.ItemListByParentId[looseShow.Id] = [looseEpisode];

        var block = new ExpressionSet
        {
            Expressions = [new Expression("Collections", op, string.Empty) { IncludeEpisodesWithinSeries = true }],
        };
        if (withCheapRule)
        {
            block.Expressions.Add(new Expression("Name", "MatchRegex", "."));
        }

        var result = Filter(MakeList(MediaTypeConstants.Episode, trackRuleGroups: false, block), cache, identsShow, looseShow);

        var expected = op == "IsNotEmpty" ? idents.Select(e => e.Id) : [looseEpisode.Id];
        Assert.Equal(expected.Order(), result.Order());
    }

    // A series is expanded on its Collections rules alone and its episodes are then checked against
    // the rest. The series has no tag of its own, so judged by the whole group it would fail. A Tags
    // rule that also checks parents is expensive: without the cheap Name rule every rule is, and the
    // list takes the expensive-only path.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Expansion_SeriesFailingAnotherExpensiveRule_StillExpandsOnEveryPath(bool withCheapRule)
    {
        var cache = new RefreshQueueService.RefreshCache();
        var (identsShow, idents) = SeriesInCollection(cache, "Idents", 2);
        idents[0].Tags = ["keep"];

        var block = SeriesCollectionBlock("Idents");
        block.Expressions.Add(new Expression("Tags", "Contains", "keep") { IncludeParentTags = true });
        if (withCheapRule)
        {
            block.Expressions.Add(new Expression("Name", "MatchRegex", "."));
        }

        var result = Filter(MakeList(MediaTypeConstants.Episode, trackRuleGroups: false, block), cache, identsShow);

        Assert.Equal([idents[0].Id], result);
    }

    // Expanded episodes are never scored for similarity, so a group's Similar To rule is checked on the
    // series: of two series in the collection only the similar one hands over its episodes. Same result
    // with a cheap rule (two-phase path) and without (expensive-only path).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Expansion_GroupWithSimilarTo_ExpandsOnlySimilarSeries(bool withCheapRule)
    {
        var cache = new RefreshQueueService.RefreshCache();
        var (funnyShow, _) = SeriesInCollection(cache, "Idents", 2);
        funnyShow.Genres = ["Comedy", "Family"];
        var (scaryShow, scary) = SeriesInCollection(cache, "Idents", 2);
        scaryShow.Genres = ["Horror", "Thriller"];
        var reference = TestItems.Show("Reference Show");
        reference.Genres = ["Horror", "Thriller"];

        var block = SeriesCollectionBlock("Idents");
        block.Expressions.Add(new Expression("SimilarTo", "Equal", reference.Name));
        if (withCheapRule)
        {
            block.Expressions.Add(new Expression("Name", "MatchRegex", "."));
        }

        var result = Filter(MakeList(MediaTypeConstants.Episode, trackRuleGroups: false, block), cache, funnyShow, scaryShow, reference);

        Assert.Equal(scary.Select(e => e.Id).Order(), result.Order());
    }

    // The series fails both groups in full but passes the Collections rule of the first, so it expands
    // for that group only. E01 passes its tag rule. E02 passes the tag rule of the Similar To group,
    // which the series is not similar enough for: it must not come in through that group.
    [Fact]
    public void Expansion_EpisodeCannotMatchThroughASimilarToGroupItsSeriesFails()
    {
        var cache = new RefreshQueueService.RefreshCache();
        var (identsShow, idents) = SeriesInCollection(cache, "Idents", 2);
        identsShow.Genres = ["Comedy"];
        idents[0].Tags = ["keep"];
        idents[1].Tags = ["other"];
        var reference = TestItems.Show("Reference Show");
        reference.Genres = ["Horror"];

        var collectionBlock = SeriesCollectionBlock("Idents");
        collectionBlock.Expressions.Add(new Expression("Tags", "Contains", "keep") { IncludeParentTags = true });
        var similarBlock = new ExpressionSet
        {
            Expressions =
            [
                new Expression("SimilarTo", "Equal", reference.Name),
                new Expression("Tags", "Contains", "other") { IncludeParentTags = true },
            ],
        };

        var result = Filter(MakeList(MediaTypeConstants.Episode, trackRuleGroups: false, collectionBlock, similarBlock), cache, identsShow, reference);

        Assert.Equal([idents[0].Id], result);
    }

    // Rules in a group are ANDed: a series in only one of the group's two collections does not expand.
    [Fact]
    public void Expansion_GroupWithTwoCollectionsRules_NeedsTheSeriesInBoth()
    {
        var cache = new RefreshQueueService.RefreshCache();
        var (identsOnlyShow, _) = SeriesInCollection(cache, "Idents", 1);
        var (bothShow, both) = SeriesInCollection(cache, "Idents", 1);
        var promos = new BoxSet { Id = Guid.NewGuid(), Name = "Promos" };
        promos.SortName = promos.Name;
        cache.AllCollections = [.. cache.AllCollections!, promos];
        cache.CollectionDirectChildren[promos.Id] = [bothShow];

        var block = SeriesCollectionBlock("Idents");
        block.Expressions.Add(new Expression("Collections", "Equal", "Promos") { IncludeEpisodesWithinSeries = true });

        var result = Filter(MakeList(MediaTypeConstants.Episode, trackRuleGroups: false, block), cache, identsOnlyShow, bothShow);

        Assert.Equal(both.Select(e => e.Id), result);
    }

    // A Collections rule that cannot be evaluated (a broken regex) only takes its own group out: the
    // series still expands for the other group, whichever comes first.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Expansion_GroupThatCannotBeEvaluated_DoesNotBlockTheOtherGroup(bool brokenGroupFirst)
    {
        var cache = new RefreshQueueService.RefreshCache();
        var (identsShow, idents) = SeriesInCollection(cache, "Idents", 2);

        var broken = new ExpressionSet
        {
            Expressions = [new Expression("Collections", "MatchRegex", "(") { IncludeEpisodesWithinSeries = true }],
        };
        ExpressionSet[] blocks = brokenGroupFirst ? [broken, SeriesCollectionBlock("Idents")] : [SeriesCollectionBlock("Idents"), broken];

        var result = Filter(MakeList(MediaTypeConstants.Episode, trackRuleGroups: false, blocks), cache, identsShow);

        Assert.Equal(idents.Select(e => e.Id).Order(), result.Order());
    }

    // The expansion check runs for every series, also in lists that have nothing to expand: a null
    // entry among the rules (a hand-edited list file) must not make it throw and drop the series.
    [Fact]
    public void SeriesList_WithANullRuleEntry_StillReturnsMatchingSeries()
    {
        var drama = TestItems.Show("Drama Show");
        drama.Genres = ["Drama"];
        var comedy = TestItems.Show("Comedy Show");
        comedy.Genres = ["Comedy"];

        var block = new ExpressionSet { Expressions = [null!, new Expression("Genres", "Contains", "Drama")] };

        var result = Filter(MakeList(MediaTypeConstants.Series, trackRuleGroups: false, block), drama, comedy);

        Assert.Equal([drama.Id], result);
    }

    // Same null entry in an Episodes list with expansion on: the series is kept and then has to be
    // replaced by its episodes, not left in the result as a series.
    [Fact]
    public void Expansion_WithANullRuleEntry_StillReplacesTheSeriesWithItsEpisodes()
    {
        var cache = new RefreshQueueService.RefreshCache();
        var (identsShow, idents) = SeriesInCollection(cache, "Idents", 2);

        var block = SeriesCollectionBlock("Idents");
        block.Expressions.Insert(0, null!);

        var result = Filter(MakeList(MediaTypeConstants.Episode, trackRuleGroups: false, block), cache, identsShow);

        Assert.Equal(idents.Select(e => e.Id).Order(), result.Order());
    }

    /// <summary>A smart collection of collections, matched by their members, with episode expansion on.</summary>
    private static SmartList MemberMatchedCollectionList(params ExpressionSet[] expressionSets)
        => new(new SmartCollectionDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Member Matched List",
            MediaTypes = [MediaTypeConstants.Collection, MediaTypeConstants.Episode],
            MatchByMembers = true,
            ExpressionSets = [.. expressionSets],
        });

    private static BoxSet BoxHolding(RefreshQueueService.RefreshCache cache, Series show)
    {
        var box = new BoxSet { Id = Guid.NewGuid(), Name = "Box" };
        box.SortName = box.Name;
        cache.AllCollections = [box];
        cache.CollectionDirectChildren[box.Id] = [show];
        return box;
    }

    // As a container member a series is still checked in full: passing a group without a Collections
    // rule makes its container match, although the series expands for no group.
    [Fact]
    public void MatchByMembers_SeriesMemberPassingAGroupWithoutCollectionsRule_MatchesItsContainer()
    {
        var cache = new RefreshQueueService.RefreshCache();
        var show = TestItems.Show("Tagged Show");
        show.Tags = ["keep"];
        var box = BoxHolding(cache, show);

        var list = MemberMatchedCollectionList(
            SeriesCollectionBlock("Idents"),
            new ExpressionSet { Expressions = [new Expression("Tags", "Contains", "keep") { IncludeParentTags = true }] });

        Assert.Equal([box.Id], Filter(list, cache, box));
    }

    // A member series is checked in full, not as a stand-in for its episodes: in the collection but
    // without the tag, it passes no rule group, so its container does not match. Same with a cheap
    // rule (two-phase path) and without.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MatchByMembers_SeriesMemberPassingOnlyTheCollectionsRule_DoesNotMatchItsContainer(bool withCheapRule)
    {
        var cache = new RefreshQueueService.RefreshCache();
        var box = BoxHolding(cache, TestItems.Show("Untagged Show"));

        var block = SeriesCollectionBlock("Box");
        block.Expressions.Add(new Expression("Tags", "Contains", "keep") { IncludeParentTags = true });
        if (withCheapRule)
        {
            block.Expressions.Add(new Expression("Name", "MatchRegex", "."));
        }

        Assert.Empty(Filter(MemberMatchedCollectionList(block), cache, box));
    }

    // The container takes its rule group from the series member, so the member's group has to be
    // recorded: without it the per-group limit drops the container.
    [Fact]
    public void MatchByMembers_ContainerMatchedThroughASeriesMember_KeepsItsRuleGroup()
    {
        var cache = new RefreshQueueService.RefreshCache();
        var box = BoxHolding(cache, TestItems.Show("Boxed Show"));

        var list = MemberMatchedCollectionList(SeriesCollectionBlock("Box", maxItems: 5));

        Assert.Equal([box.Id], Filter(list, cache, box));
    }

    // E02 of the Idents series passes only the Promos group's name rule. Its series is not in Promos,
    // so it does not match at all - it used to slip in through that group's skipped Collections rule.
    [Fact]
    public void Expansion_EpisodeCannotMatchThroughAGroupWhoseCollectionsRuleItsSeriesFails()
    {
        var cache = new RefreshQueueService.RefreshCache();
        var (identsShow, idents) = SeriesInCollection(cache, "Idents", 2);

        static ExpressionSet CollectionAndName(string collection, string name) => new()
        {
            Expressions =
            [
                new Expression("Collections", "Equal", collection) { IncludeEpisodesWithinSeries = true },
                new Expression("Name", "Contains", name),
            ],
        };

        var list = MakeList(MediaTypeConstants.Episode, trackRuleGroups: true, CollectionAndName("Idents", "E01"), CollectionAndName("Promos", "E02"));

        var result = Filter(list, cache, identsShow);

        Assert.Equal([idents[0].Id], result);
        Assert.Equal([0], list.ItemGroupMappings[idents[0].Id]);
        Assert.False(list.ItemGroupMappings.ContainsKey(idents[1].Id));
    }

    // Tracking must not change which episodes match: the untracked pass returns the same episodes.
    [Fact]
    public void NoTracking_ExpandedEpisodes_SameResultAsTracked()
    {
        var cache = new RefreshQueueService.RefreshCache();
        var (identsShow, idents) = SeriesInCollection(cache, "Idents", 2);
        var (promosShow, promos) = SeriesInCollection(cache, "Promos", 1);

        var list = MakeList(MediaTypeConstants.Episode, trackRuleGroups: false, SeriesCollectionBlock("Idents"), SeriesCollectionBlock("Promos"));

        var result = Filter(list, cache, identsShow, promosShow);

        Assert.Equal(idents.Concat(promos).Select(e => e.Id).Order(), result.Order());
        Assert.Empty(list.ItemGroupMappings);
    }

    // Per-group Max Items turns tracking on by itself. Expanded episodes used to have no mapping, so
    // ApplyPerGroupLimits dropped every one of them.
    [Fact]
    public void PerGroupMaxItems_KeepsExpandedEpisodesWithinEachGroupsLimit()
    {
        var cache = new RefreshQueueService.RefreshCache();
        var (identsShow, idents) = SeriesInCollection(cache, "Idents", 3);
        var (promosShow, promos) = SeriesInCollection(cache, "Promos", 3);

        var list = MakeList(MediaTypeConstants.Episode, trackRuleGroups: false, SeriesCollectionBlock("Idents", maxItems: 1), SeriesCollectionBlock("Promos", maxItems: 2));

        var result = Filter(list, cache, identsShow, promosShow);

        Assert.Equal(1, result.Count(idents.Select(e => e.Id).Contains));
        Assert.Equal(2, result.Count(promos.Select(e => e.Id).Contains));
    }
}
