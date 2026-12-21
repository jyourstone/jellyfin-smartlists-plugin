using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Orders;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;

namespace Jellyfin.Plugin.SmartLists.Tests.Core.Orders;

/// <summary>
/// Covers <see cref="AlbumNameOrder"/> and <see cref="AlbumNameOrderDesc"/>: tracks sort by album name
/// with the natural comparer ("Vol. 2" before "Vol. 10"), and the multi-sort key must keep that
/// comparer - a plain string key would put "Vol. 10" first.
/// </summary>
public class AlbumNameOrderTests
{
    private static string[] SortBothWays(Order order, params BaseItem[] items)
    {
        var cache = new RefreshQueueService.RefreshCache();
        var single = TestItems.Names(order.OrderBy(items, TestItems.User, null, null, cache));
        var multi = TestItems.Names(SmartList.ApplySortingCore([.. items], [order], TestItems.User, null, null, cache));

        Assert.Equal(single, multi);
        return single;
    }

    /// <summary>Track names run in a different order than their albums, so sorting by name cannot pass.</summary>
    private static BaseItem[] Tracks()
    {
        var noAlbum = TestItems.Track("x", 1, 1, "track B (no album)");
        noAlbum.Album = null;
        return
        [
            TestItems.Track("Greatest Hits Vol. 10", 1, 1, "track A (vol 10)"),
            noAlbum,
            TestItems.Track("Greatest Hits Vol. 2", 1, 1, "track C (vol 2)"),
            TestItems.Track("Greatest Hits Vol. 1", 1, 1, "track D (vol 1)"),
        ];
    }

    [Fact]
    public void Ascending_IsNatural_AndAMissingAlbumSortsFirst()
    {
        Assert.Equal(
            ["track B (no album)", "track D (vol 1)", "track C (vol 2)", "track A (vol 10)"],
            SortBothWays(new AlbumNameOrder(), Tracks()));
    }

    [Fact]
    public void Descending_IsNatural_AndAMissingAlbumSortsLast()
    {
        Assert.Equal(
            ["track A (vol 10)", "track C (vol 2)", "track D (vol 1)", "track B (no album)"],
            SortBothWays(new AlbumNameOrderDesc(), Tracks()));
    }

    /// <summary>As the secondary sort, album name still compares naturally within the primary groups.</summary>
    [Fact]
    public void AsASecondarySort_KeepsTheNaturalComparer()
    {
        var items = Tracks();
        foreach (var item in items)
        {
            item.ProductionYear = 2020;
        }

        var sorted = SmartList.ApplySortingCore([.. items], [new ProductionYearOrder(), new AlbumNameOrder()], TestItems.User, null, null, new RefreshQueueService.RefreshCache());

        Assert.Equal(["track B (no album)", "track D (vol 1)", "track C (vol 2)", "track A (vol 10)"], TestItems.Names(sorted));
    }
}
