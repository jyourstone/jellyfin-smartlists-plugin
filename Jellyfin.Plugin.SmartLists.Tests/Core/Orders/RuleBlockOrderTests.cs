using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Orders;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;

namespace Jellyfin.Plugin.SmartLists.Tests.Core.Orders;

/// <summary>
/// Covers <see cref="RuleBlockOrder"/> and <see cref="RuleBlockOrderDesc"/>: items sort by the rule
/// block (OR group) that matched them, the lowest block when several did, unmatched items last in both
/// directions. Both paths - OrderBy (single sort) and GetSortKey through ApplySortingCore (multi sort) -
/// must give the same order.
/// </summary>
public class RuleBlockOrderTests
{
    private static string[] SortBothWays(Order order, params BaseItem[] items)
    {
        var cache = new RefreshQueueService.RefreshCache();
        var single = TestItems.Names(order.OrderBy(items, TestItems.User, null, null, cache));
        var multi = TestItems.Names(SmartList.ApplySortingCore([.. items], [order], TestItems.User, null, null, cache));

        Assert.Equal(single, multi);
        return single;
    }

    private static (BaseItem Block2, BaseItem Unmatched, BaseItem Blocks1And0, BaseItem Block0, Dictionary<Guid, List<int>> Groups) Fixture()
    {
        var block2 = TestItems.Mov("block 2");
        var unmatched = TestItems.Mov("unmatched");
        var blocks1And0 = TestItems.Mov("blocks 1 and 0");
        var block0 = TestItems.Mov("block 0");
        var groups = new Dictionary<Guid, List<int>>
        {
            [block2.Id] = [2],
            [blocks1And0.Id] = [1, 0],
            [block0.Id] = [0],
            [unmatched.Id] = [], // tracked but matched no block
        };
        return (block2, unmatched, blocks1And0, block0, groups);
    }

    [Fact]
    public void Ascending_FirstBlockFirst_LowestBlockForMultiMatches_UnmatchedLast()
    {
        var (block2, unmatched, both, block0, groups) = Fixture();
        var order = new RuleBlockOrder { GroupMappings = new(groups) };

        Assert.Equal(["blocks 1 and 0", "block 0", "block 2", "unmatched"], SortBothWays(order, block2, unmatched, both, block0));
    }

    [Fact]
    public void Descending_LastBlockFirst_UnmatchedStillLast()
    {
        var (block2, unmatched, both, block0, groups) = Fixture();
        var order = new RuleBlockOrderDesc { GroupMappings = new(groups) };

        Assert.Equal(["block 2", "blocks 1 and 0", "block 0", "unmatched"], SortBothWays(order, unmatched, block2, both, block0));
    }

    /// <summary>Before SmartList has recorded any mapping, both directions leave the input order alone.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoMappings_KeepTheInputOrder(bool descending)
    {
        Order order = descending ? new RuleBlockOrderDesc() : new RuleBlockOrder();

        Assert.Equal(["c", "a", "b"], SortBothWays(order, TestItems.Mov("c"), TestItems.Mov("a"), TestItems.Mov("b")));
    }
}
