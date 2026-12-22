using Jellyfin.Data.Enums;
using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Utilities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;

namespace Jellyfin.Plugin.SmartLists.Tests.Utilities;

/// <summary>
/// <see cref="MediaTypeConverter"/> turns a list's media types into the item kinds its library query asks for;
/// <see cref="RuntimeCalculator"/> adds up the runtime shown for a list.
/// </summary>
public class MediaTypeAndRuntimeTests
{
    [Fact]
    public void Kinds_FollowTheMediaTypes_InOrder_SkippingUnknownOnes()
    {
        var kinds = MediaTypeConverter.GetBaseItemKindsFromMediaTypes(
            [MediaTypes.Episode, "Hologram", MediaTypes.Collection, MediaTypes.AudioBook, MediaTypes.LiveTvChannel]);

        Assert.Equal([BaseItemKind.Episode, BaseItemKind.BoxSet, BaseItemKind.AudioBook, BaseItemKind.LiveTvChannel], kinds);
    }

    [Fact]
    public void Kinds_EveryKnownMediaTypeMapsToItsKind()
    {
        foreach (var (mediaType, kind) in MediaTypes.MediaTypeToBaseItemKind)
        {
            Assert.Equal([kind], MediaTypeConverter.GetBaseItemKindsFromMediaTypes([mediaType]));
        }
    }

    /// <summary>Validation should have refused these lists already; reaching the query with them is a bug, not "no items".</summary>
    [Fact]
    public void Kinds_NoneOrOnlyUnknownMediaTypes_Throw()
    {
        Assert.Throws<InvalidOperationException>(() => MediaTypeConverter.GetBaseItemKindsFromMediaTypes(null));
        Assert.Throws<InvalidOperationException>(() => MediaTypeConverter.GetBaseItemKindsFromMediaTypes([]));
        Assert.Throws<InvalidOperationException>(() => MediaTypeConverter.GetBaseItemKindsFromMediaTypes(["Hologram", "movie"]));
    }

    /// <summary>
    /// A Collections rule that expands series into their episodes needs the series themselves in the query, so an
    /// Episode list with such a rule (in any group) also asks for Series.
    /// </summary>
    [Fact]
    public void Kinds_EpisodeListExpandingSeriesFromCollections_AlsoQueriesSeries()
    {
        var expanding = List(new Expression("Name", "Contains", "x"), Collections(includeEpisodes: true));

        Assert.Equal([BaseItemKind.Episode, BaseItemKind.Series], MediaTypeConverter.GetBaseItemKindsFromMediaTypes([MediaTypes.Episode], expanding));
        Assert.Equal([BaseItemKind.Series, BaseItemKind.Episode], MediaTypeConverter.GetBaseItemKindsFromMediaTypes([MediaTypes.Series, MediaTypes.Episode], expanding));
    }

    [Fact]
    public void Kinds_NoExpansionWithoutAllOfItsConditions()
    {
        Assert.Equal([BaseItemKind.Episode], MediaTypeConverter.GetBaseItemKindsFromMediaTypes([MediaTypes.Episode]));
        Assert.Equal([BaseItemKind.Episode], MediaTypeConverter.GetBaseItemKindsFromMediaTypes([MediaTypes.Episode], List(Collections(includeEpisodes: false))));
        Assert.Equal([BaseItemKind.Episode], MediaTypeConverter.GetBaseItemKindsFromMediaTypes([MediaTypes.Episode], List(Collections(includeEpisodes: null))));
        Assert.Equal([BaseItemKind.Episode], MediaTypeConverter.GetBaseItemKindsFromMediaTypes(
            [MediaTypes.Episode], List(new Expression("Tags", "Equal", "x") { IncludeEpisodesWithinSeries = true })));
        Assert.Equal([BaseItemKind.Movie], MediaTypeConverter.GetBaseItemKindsFromMediaTypes([MediaTypes.Movie], List(Collections(includeEpisodes: true))));
    }

    [Fact]
    public void Runtime_AddsUpTheItemsInTheList()
    {
        var movie = Item(new Movie(), minutes: 90);
        var episode = Item(new Episode(), minutes: 22.5);
        var lookup = Lookup(movie, episode);

        Assert.Equal(112.5, RuntimeCalculator.CalculateTotalRuntimeMinutes([movie.Id, episode.Id], lookup));
    }

    /// <summary>A playlist that holds an item twice plays it twice.</summary>
    [Fact]
    public void Runtime_CountsAnItemListedTwiceTwice()
    {
        var movie = Item(new Movie(), minutes: 90);

        Assert.Equal(180, RuntimeCalculator.CalculateTotalRuntimeMinutes([movie.Id, movie.Id], Lookup(movie)));
    }

    /// <summary>Items that are not in the lookup or have no runtime are left out; a known runtime of zero still counts as known.</summary>
    [Fact]
    public void Runtime_SkipsItemsWithoutARuntime_AndIsUnknownWhenNoneHasOne()
    {
        var timed = Item(new Movie(), minutes: 10);
        var untimed = Item(new Movie(), minutes: null);
        var zero = Item(new Movie(), minutes: 0);

        Assert.Equal(10, RuntimeCalculator.CalculateTotalRuntimeMinutes([timed.Id, untimed.Id, Guid.NewGuid()], Lookup(timed, untimed)));
        Assert.Null(RuntimeCalculator.CalculateTotalRuntimeMinutes([untimed.Id, Guid.NewGuid()], Lookup(untimed)));
        Assert.Null(RuntimeCalculator.CalculateTotalRuntimeMinutes([], Lookup(timed)));
        Assert.Equal(0, RuntimeCalculator.CalculateTotalRuntimeMinutes([zero.Id], Lookup(zero)));
    }

    [Fact]
    public void Runtime_RequiresItsArguments()
    {
        Assert.Throws<ArgumentNullException>(() => RuntimeCalculator.CalculateTotalRuntimeMinutes(null!, []));
        Assert.Throws<ArgumentNullException>(() => RuntimeCalculator.CalculateTotalRuntimeMinutes([], null!));
    }

    private static Expression Collections(bool? includeEpisodes)
        => new("Collections", "Contains", "Box") { IncludeEpisodesWithinSeries = includeEpisodes };

    private static SmartCollectionDto List(params Expression[] rules) => new()
    {
        Name = "x",
        ExpressionSets = [new ExpressionSet { Expressions = [new Expression("Name", "Contains", "y")] }, new ExpressionSet { Expressions = [.. rules] }],
    };

    private static BaseItem Item(BaseItem item, double? minutes)
    {
        item.Id = Guid.NewGuid();
        item.RunTimeTicks = minutes is { } m ? TimeSpan.FromMinutes(m).Ticks : null;
        return item;
    }

    private static Dictionary<Guid, BaseItem> Lookup(params BaseItem[] items) => items.ToDictionary(i => i.Id);
}
