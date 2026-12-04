using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;

namespace Jellyfin.Plugin.SmartLists.Tests.Core;

/// <summary>
/// "is empty" / "is not empty" through the whole filter pipeline: extraction from real
/// Jellyfin items, both filter phases and the prefilter gate (#585).
/// </summary>
public class IsEmptyOperatorTests
{
    private static HashSet<Guid> Filter(BaseItem[] movies, string field, string op)
    {
        var list = new SmartList(new SmartCollectionDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Missing metadata",
            MediaTypes = ["Movie"],
            ExpressionSets = [new() { Expressions = [new Expression(field, op, string.Empty)] }],
        });

        return [.. list.FilterPlaylistItems(movies, BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache())];
    }

    [Fact]
    public void Studios_FindsMoviesWithoutAStudio_IgnoringJellyfinsBlankEntry()
    {
        var withStudio = TestItems.Mov("With studio", studios: ["Pixar"]);
        var trailingBlank = TestItems.Mov("Trailing blank", studios: ["Pixar", string.Empty]);
        var onlyBlank = TestItems.Mov("Only blank", studios: [string.Empty]);
        var none = TestItems.Mov("No studio");
        BaseItem[] movies = [withStudio, trailingBlank, onlyBlank, none];

        Assert.Equal<HashSet<Guid>>([onlyBlank.Id, none.Id], Filter(movies, "Studios", "IsEmpty"));
        Assert.Equal<HashSet<Guid>>([withStudio.Id, trailingBlank.Id], Filter(movies, "Studios", "IsNotEmpty"));
    }

    [Fact]
    public void Overview_AnExpensiveTextField_IsCheckedOnItsRealValue()
    {
        var described = TestItems.Mov("Described");
        described.Overview = "A plot.";
        var bare = TestItems.Mov("Bare");
        BaseItem[] movies = [described, bare];

        Assert.Equal<HashSet<Guid>>([bare.Id], Filter(movies, "Overview", "IsEmpty"));
        Assert.Equal<HashSet<Guid>>([described.Id], Filter(movies, "Overview", "IsNotEmpty"));
    }
}
