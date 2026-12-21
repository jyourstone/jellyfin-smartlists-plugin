using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Orders;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;

namespace Jellyfin.Plugin.SmartLists.Tests.Core.Orders;

/// <summary>
/// Covers <see cref="ExternalListOrder"/> and <see cref="ExternalListOrderDesc"/>: items sort by their
/// position in the fetched external list (the refresh cache's ExternalListPositions), items the list does
/// not contain last in BOTH directions. OrderBy and GetSortKey via ApplySortingCore must agree.
/// </summary>
public class ExternalListOrderTests
{
    private static string[] SortBothWays(Order order, RefreshQueueService.RefreshCache? cache, params BaseItem[] items)
    {
        var single = TestItems.Names(order.OrderBy(items, TestItems.User, null, null, cache));
        var multi = TestItems.Names(SmartList.ApplySortingCore([.. items], [order], TestItems.User, null, null, cache ?? new RefreshQueueService.RefreshCache()));

        Assert.Equal(single, multi);
        return single;
    }

    private static (BaseItem[] Items, RefreshQueueService.RefreshCache Cache) Fixture()
    {
        var third = TestItems.Mov("third");
        var notListed = TestItems.Mov("not listed");
        var first = TestItems.Mov("first");
        var second = TestItems.Mov("second");
        var cache = new RefreshQueueService.RefreshCache();
        cache.ExternalListPositions[first.Id] = 0;
        cache.ExternalListPositions[second.Id] = 1;
        cache.ExternalListPositions[third.Id] = 2;
        return ([third, notListed, first, second], cache);
    }

    [Fact]
    public void Ascending_FollowsTheListPosition_UnlistedLast()
    {
        var (items, cache) = Fixture();

        Assert.Equal(["first", "second", "third", "not listed"], SortBothWays(new ExternalListOrder(), cache, items));
    }

    [Fact]
    public void Descending_ReversesTheList_UnlistedStillLast()
    {
        var (items, cache) = Fixture();

        Assert.Equal(["third", "second", "first", "not listed"], SortBothWays(new ExternalListOrderDesc(), cache, items));
    }

    /// <summary>Without fetched positions nothing is listed, so both directions keep the input order.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoPositions_KeepTheInputOrder(bool descending)
    {
        Order order = descending ? new ExternalListOrderDesc() : new ExternalListOrder();

        Assert.Equal(["b", "a"], SortBothWays(order, null, TestItems.Mov("b"), TestItems.Mov("a")));
        Assert.Equal(["b", "a"], TestItems.Names(order.OrderBy([TestItems.Mov("b"), TestItems.Mov("a")])));
    }
}
