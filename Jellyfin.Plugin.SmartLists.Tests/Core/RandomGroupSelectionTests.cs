using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using Expression = Jellyfin.Plugin.SmartLists.Core.QueryEngine.Expression;
using MediaTypeConstants = Jellyfin.Plugin.SmartLists.Core.Constants.MediaTypes;

namespace Jellyfin.Plugin.SmartLists.Tests.Core;

/// <summary>
/// Random Group Selection: after the rules have matched, the pool is narrowed to ONE randomly chosen
/// group (one artist, one genre, one series...) and only then sorted and limited. Pinned here:
///
/// - The result is exactly the matched items of one group - nothing from a second group, and an item
///   with no value for the group-by field belongs to no group, so it is dropped.
/// - A multi-valued field (two genres) puts the item in each of its groups; keys are trimmed and
///   compared case-insensitively, and a key repeated on one item counts that item once.
/// - Minimum Items keeps small groups out; when no group is eligible the list is EMPTY, not unfiltered.
/// - Grouping sees only items the rules matched, and the sort and Max Items run on the chosen group.
/// - A disabled or unsupported group-by leaves the list alone.
///
/// The pick is seeded from the clock, so every test either leaves exactly one eligible group (making
/// the outcome deterministic) or asserts a property every pick must have. The default sort here
/// resolves to Name ascending.
/// </summary>
public class RandomGroupSelectionTests
{
    /// <summary>A movie list whose only rule drops anything named "Bootleg", so the rule pass is real.</summary>
    private static SmartList MakeList(
        string groupBy,
        int? minimumItems = null,
        bool enabled = true,
        string mediaType = MediaTypeConstants.Movie,
        int? maxItems = null,
        string? orderName = null)
        => new(new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Random Group Test List",
            MediaTypes = [mediaType],
            ExpressionSets = [new ExpressionSet { Expressions = [new Expression("Name", "NotContains", "Bootleg")] }],
            RandomGroupSelection = new RandomGroupSelectionDto { Enabled = enabled, GroupBy = groupBy, MinimumItems = minimumItems },
            MaxItems = maxItems,
            Order = orderName == null ? null : new OrderDto { Name = orderName },
        });

    private static Guid[] Filter(SmartList list, params BaseItem[] pool)
        => [.. list.FilterPlaylistItems(pool, BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache())];

    private static Guid[] IdsByName(params BaseItem[] items)
        => [.. items.OrderBy(i => i.Name, StringComparer.Ordinal).Select(i => i.Id)];

    private static BaseItem Tagged(string name, params string[] tags)
    {
        var movie = TestItems.Mov(name);
        movie.Tags = tags;
        return movie;
    }

    // ---------------------------------------------------------------------------------------
    // The pick
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void TheResultIsTheSortedItemsOfExactlyOneGroup()
    {
        // The crossover belongs to Action AND Comedy, so whichever of those is picked must carry it.
        // The bootleg is a Drama but fails the rule, so a Drama pick is the lone drama and nothing else.
        var actionOne = TestItems.Mov("Commando", genres: ["Action"]);
        var actionTwo = TestItems.Mov("Predator", genres: ["Action"]);
        var crossover = TestItems.Mov("Last Action Hero", genres: ["Action", "Comedy"]);
        var comedy = TestItems.Mov("Twins", genres: ["Comedy"]);
        var drama = TestItems.Mov("Rain Man", genres: ["Drama"]);
        var bootleg = TestItems.Mov("Bootleg Drama", genres: ["Drama"]);

        var result = Filter(MakeList("Genres"), actionOne, actionTwo, crossover, comedy, drama, bootleg);

        Guid[][] possiblePicks =
        [
            IdsByName(actionOne, actionTwo, crossover),
            IdsByName(crossover, comedy),
            IdsByName(drama),
        ];
        Assert.Contains(possiblePicks, pick => pick.SequenceEqual(result));
    }

    [Fact]
    public void OverManyRuns_EveryEligibleGroupIsPickedAndNoIneligibleOneEver()
    {
        // Three groups clear Minimum Items 2; "Short" has one item and must never come back. The loop
        // stops as soon as all three were seen (about six runs on average); the cap only turns a
        // never-picked group into a failure instead of an endless loop.
        var alpha = new[] { Tagged("A1", "Alpha"), Tagged("A2", "Alpha"), Tagged("A3", "Alpha") };
        var beta = new[] { Tagged("B1", "Beta"), Tagged("B2", "Beta") };
        var gamma = new[] { Tagged("G1", "Gamma"), Tagged("G2", "Gamma") };
        var lone = Tagged("S1", "Short");
        BaseItem[] pool = [.. alpha, .. beta, .. gamma, lone];

        var picks = new Dictionary<string, Guid[]>
        {
            ["Alpha"] = IdsByName(alpha),
            ["Beta"] = IdsByName(beta),
            ["Gamma"] = IdsByName(gamma),
        };

        var seen = new HashSet<string>();
        for (var run = 0; run < 300 && seen.Count < picks.Count; run++)
        {
            var result = Filter(MakeList("Tags", minimumItems: 2), pool);

            var pick = picks.SingleOrDefault(p => p.Value.SequenceEqual(result));
            Assert.True(pick.Key != null, "every run must return exactly one eligible group");
            seen.Add(pick.Key);
        }

        Assert.Equal(picks.Keys.Order(), seen.Order());
    }

    // ---------------------------------------------------------------------------------------
    // Group membership - Minimum Items leaves one eligible group, so each outcome is fixed
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// Every supported group-by field, each with one group of two (eligible at Minimum Items 2) and
    /// one group of one. The single-valued fields (Album, SeriesName) and the multi-valued ones read
    /// different operand members, so each needs its own case.
    /// </summary>
    [Theory]
    [InlineData("Artists")]
    [InlineData("AlbumArtists")]
    [InlineData("Album")]
    [InlineData("SeriesName")]
    [InlineData("Genres")]
    [InlineData("Studios")]
    [InlineData("Tags")]
    public void EverySupportedGroupBy_PicksTheOneGroupThatClearsMinimumItems(string groupBy)
    {
        BaseItem[] keep;
        BaseItem[] pool;
        string mediaType;

        switch (groupBy)
        {
            case "Artists":
            {
                mediaType = MediaTypeConstants.Audio;
                var one = TestItems.Track("Album A", 1, 1, artist: "Big Artist");
                var two = TestItems.Track("Album B", 1, 2, artist: "Big Artist");
                var other = TestItems.Track("Album A", 1, 3, artist: "Small Artist");
                keep = [one, two];
                pool = [one, other, two];
                break;
            }

            case "AlbumArtists":
            {
                mediaType = MediaTypeConstants.Audio;
                var one = TestItems.Track("Album A", 1, 1, artist: "Guest");
                var two = TestItems.Track("Album B", 1, 2, artist: "Guest");
                var other = TestItems.Track("Album C", 1, 3, artist: "Guest");
                one.AlbumArtists = ["Big Band"];
                two.AlbumArtists = ["Big Band"];
                other.AlbumArtists = ["Small Band"];
                keep = [one, two];
                pool = [one, other, two];
                break;
            }

            case "Album":
            {
                mediaType = MediaTypeConstants.Audio;
                var one = TestItems.Track("Big Album", 1, 1, artist: "Same Artist");
                var two = TestItems.Track("Big Album", 1, 2, artist: "Same Artist");
                var other = TestItems.Track("Small Album", 1, 1, artist: "Same Artist");
                keep = [one, two];
                pool = [one, other, two];
                break;
            }

            case "SeriesName":
            {
                mediaType = MediaTypeConstants.Episode;
                var bigShow = TestItems.Show("Big Show");
                var smallShow = TestItems.Show("Small Show");
                var one = TestItems.Ep(bigShow.Name, 1, 1, show: bigShow);
                var two = TestItems.Ep(bigShow.Name, 1, 2, show: bigShow);
                var other = TestItems.Ep(smallShow.Name, 1, 1, show: smallShow);
                keep = [one, two];
                pool = [one, other, two];
                break;
            }

            case "Genres":
            {
                mediaType = MediaTypeConstants.Movie;
                var one = TestItems.Mov("One", genres: ["Big Genre"]);
                var two = TestItems.Mov("Two", genres: ["Big Genre"]);
                var other = TestItems.Mov("Other", genres: ["Small Genre"]);
                keep = [one, two];
                pool = [one, other, two];
                break;
            }

            case "Studios":
            {
                mediaType = MediaTypeConstants.Movie;
                var one = TestItems.Mov("One", studios: ["Big Studio"]);
                var two = TestItems.Mov("Two", studios: ["Big Studio"]);
                var other = TestItems.Mov("Other", studios: ["Small Studio"]);
                keep = [one, two];
                pool = [one, other, two];
                break;
            }

            default:
            {
                mediaType = MediaTypeConstants.Movie;
                var one = Tagged("One", "Big Tag");
                var two = Tagged("Two", "Big Tag");
                var other = Tagged("Other", "Small Tag");
                keep = [one, two];
                pool = [one, other, two];
                break;
            }
        }

        var result = Filter(MakeList(groupBy, minimumItems: 2, mediaType: mediaType), pool);

        Assert.Equal(keep.Select(i => i.Id).Order(), result.Order());
    }

    [Theory]
    [InlineData("Action", "Comedy")]
    [InlineData("Comedy", "Action")]
    public void AnItemWithTwoGenres_CountsTowardsBothGroups(string bigGenre, string smallGenre)
    {
        // The crossover lists Action first. The big genre has two movies of its own, so only with the
        // crossover does it reach Minimum Items 3; the small genre stays at two. Filing the crossover
        // under its first genre alone would empty the list in the Comedy case.
        var crossover = TestItems.Mov("Last Action Hero", genres: ["Action", "Comedy"]);
        var bigOne = TestItems.Mov(bigGenre + " One", genres: [bigGenre]);
        var bigTwo = TestItems.Mov(bigGenre + " Two", genres: [bigGenre]);
        var smallOne = TestItems.Mov(smallGenre + " One", genres: [smallGenre]);

        var result = Filter(MakeList("Genres", minimumItems: 3), smallOne, bigOne, crossover, bigTwo);

        Assert.Equal(IdsByName(bigOne, bigTwo, crossover), result);
    }

    [Fact]
    public void GroupKeys_AreTrimmedAndCaseInsensitive()
    {
        // "Live" and " live " are one group of two. Compared case- or whitespace-sensitively they would
        // be two groups of one, neither clearing Minimum Items 2 - and the list would come back empty.
        var studioCut = Tagged("Studio Cut", "Live");
        var concert = Tagged("Concert", " live ");

        var result = Filter(MakeList("Tags", minimumItems: 2), studioCut, concert);

        Assert.Equal(IdsByName(concert, studioCut), result);
    }

    [Fact]
    public void AKeyRepeatedOnOneItem_CountsThatItemOnce()
    {
        // One item tagged "Live" twice (in two spellings) is still a group of ONE: counting it twice
        // would let it clear Minimum Items 2 on its own.
        var doubled = Tagged("Doubled", "Live", "LIVE");

        Assert.Empty(Filter(MakeList("Tags", minimumItems: 2), doubled));
    }

    [Fact]
    public void ItemsWithoutAValueForTheGroupBy_AreDropped()
    {
        // The only group is "Big Studio"; the studio-less movie is in no group, so it is not part of
        // the pick even though it matched the rules.
        var one = TestItems.Mov("One", studios: ["Big Studio"]);
        var two = TestItems.Mov("Two", studios: ["Big Studio"]);
        var noStudio = TestItems.Mov("Indie");

        var result = Filter(MakeList("Studios"), one, noStudio, two);

        Assert.Equal(IdsByName(one, two), result);
    }

    [Fact]
    public void NoEligibleGroup_ReturnsAnEmptyList()
    {
        // Every group is below Minimum Items: the list is empty rather than falling back to the
        // ungrouped matches.
        var result = Filter(
            MakeList("Genres", minimumItems: 5),
            TestItems.Mov("Commando", genres: ["Action"]),
            TestItems.Mov("Twins", genres: ["Comedy"]));

        Assert.Empty(result);
    }

    [Fact]
    public void ItemsTheRulesRejected_DoNotCountTowardsMinimumItems()
    {
        // Drama holds two items, but one of them fails the rule. Grouping runs on the matches only, so
        // Drama has one item and nothing clears Minimum Items 2.
        var result = Filter(
            MakeList("Genres", minimumItems: 2),
            TestItems.Mov("Rain Man", genres: ["Drama"]),
            TestItems.Mov("Bootleg Drama", genres: ["Drama"]),
            TestItems.Mov("Twins", genres: ["Comedy"]));

        Assert.Empty(result);
    }

    // ---------------------------------------------------------------------------------------
    // Sorting and limits run on the chosen group
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void SortAndMaxItems_ApplyToTheChosenGroup()
    {
        // Minimum Items 3 makes Action the only eligible group. Max Items 2 then cuts the SORTED group:
        // Name descending keeps the two last names. Limiting before the pick would leave Action with
        // two items, below Minimum Items, and return nothing.
        var commando = TestItems.Mov("Commando", genres: ["Action"]);
        var predator = TestItems.Mov("Predator", genres: ["Action"]);
        var rambo = TestItems.Mov("Rambo", genres: ["Action"]);
        var twins = TestItems.Mov("Twins", genres: ["Comedy"]);

        var result = Filter(
            MakeList("Genres", minimumItems: 3, maxItems: 2, orderName: "Name Descending"),
            commando, twins, predator, rambo);

        Assert.Equal([rambo.Id, predator.Id], result);
    }

    // ---------------------------------------------------------------------------------------
    // Selection off
    // ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false, "Genres")]
    [InlineData(true, "Directors")]
    [InlineData(true, "")]
    public void DisabledOrUnsupportedGroupBy_LeavesTheListAlone(bool enabled, string groupBy)
    {
        // Minimum Items 5 would empty the list if selection ran at all, and the genre-less movie would
        // be dropped as groupless.
        var commando = TestItems.Mov("Commando", genres: ["Action"]);
        var twins = TestItems.Mov("Twins", genres: ["Comedy"]);
        var noGenre = TestItems.Mov("Untitled");

        var result = Filter(MakeList(groupBy, minimumItems: 5, enabled: enabled), twins, noGenre, commando);

        Assert.Equal(IdsByName(commando, twins, noGenre), result);
    }
}
