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
        => Filter(movies, "Movie", new Expression(field, op, string.Empty));

    private static HashSet<Guid> Filter(BaseItem[] items, string mediaType, Expression rule)
    {
        var list = new SmartList(new SmartCollectionDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Missing metadata",
            MediaTypes = [mediaType],
            ExpressionSets = [new() { Expressions = [rule] }],
        });

        return [.. list.FilterPlaylistItems(items, BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache())];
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

    /// <summary>
    /// The parent options decide whose genres count. The parent values come from the ancestor
    /// walk here, not from a hand-built operand.
    /// </summary>
    [Fact]
    public void Genres_WithParentOptions_LooksAtTheItemItsParentsOrBoth()
    {
        var top = TestItems.PhysicalFolder("music");
        var rockAlbum = TestItems.Under(TestItems.Album("Rock Album"), top);
        rockAlbum.Genres = ["Rock"];
        var bareAlbum = TestItems.Under(TestItems.Album("Bare Album"), top);

        var onRockAlbum = TestItems.Under(TestItems.Track("Rock Album", 1, 1, name: "On rock album"), rockAlbum);
        var nothingAnywhere = TestItems.Under(TestItems.Track("Bare Album", 1, 1, name: "Nothing anywhere"), bareAlbum);
        var ownGenreOnly = TestItems.Under(TestItems.Track("Bare Album", 1, 2, name: "Own genre only"), bareAlbum);
        ownGenreOnly.Genres = ["Pop"];
        BaseItem[] tracks = [onRockAlbum, nothingAnywhere, ownGenreOnly];

        static Expression Rule(string op, bool includeParent = false, bool onlyParent = false) => new("Genres", op, string.Empty)
        {
            IncludeParentGenres = includeParent ? true : null,
            OnlyParentGenres = onlyParent ? true : null,
        };

        Assert.Equal<HashSet<Guid>>([onRockAlbum.Id, nothingAnywhere.Id], Filter(tracks, "Audio", Rule("IsEmpty")));
        Assert.Equal<HashSet<Guid>>([nothingAnywhere.Id], Filter(tracks, "Audio", Rule("IsEmpty", includeParent: true)));
        Assert.Equal<HashSet<Guid>>([nothingAnywhere.Id, ownGenreOnly.Id], Filter(tracks, "Audio", Rule("IsEmpty", includeParent: true, onlyParent: true)));
        Assert.Equal<HashSet<Guid>>([onRockAlbum.Id, ownGenreOnly.Id], Filter(tracks, "Audio", Rule("IsNotEmpty", includeParent: true)));
    }
}
