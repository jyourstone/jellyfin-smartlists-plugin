using Jellyfin.Data.Enums;
using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;

namespace Jellyfin.Plugin.SmartLists.Tests.Core.QueryEngine;

/// <summary>
/// Where the membership fields get their values: the libraries an item lives in, the collections and
/// playlists it is a member of (resolved once per refresh into membership sets), and whether any
/// ancestor is a favorite.
/// </summary>
public class MembershipExtractionTests
{
    // ---------------------------------------------------------------------------------------
    // Library names
    // ---------------------------------------------------------------------------------------

    private static Folder Library(string name) => new() { Id = Guid.NewGuid(), Name = name };

    [Fact]
    public void LibraryNames_AreTheItemsLibraries_DeduplicatedIgnoringCase_BlankNamesDropped()
    {
        var movie = TestItems.Mov("Dune");
        TestLibraryManager.CollectionFolders[movie.Id] = [Library("Movies"), Library("movies"), Library("  "), Library("4K Movies")];

        var operand = Extraction.Extract(movie, ExtractionGroup.LibraryInfo);

        Assert.Equal(["Movies", "4K Movies"], operand.LibraryNames);
        Assert.Equal("Movies; 4K Movies", operand.LibraryName);
    }

    [Fact]
    public void LibraryNames_ItemInNoLibrary_IsEmpty()
    {
        var operand = Extraction.Extract(TestItems.Mov("Orphan"), ExtractionGroup.LibraryInfo);

        Assert.Empty(operand.LibraryNames);
        Assert.Equal(string.Empty, operand.LibraryName);
    }

    [Fact]
    public void LibraryNames_AreResolvedOncePerItemPerRefresh()
    {
        var movie = TestItems.Mov("Arrival");
        TestLibraryManager.CollectionFolders[movie.Id] = [Library("Movies")];
        var cache = new RefreshQueueService.RefreshCache();

        var first = Extraction.Extract(movie, ExtractionGroup.LibraryInfo, cache);
        TestLibraryManager.CollectionFolders[movie.Id] = [Library("Moved")];
        var second = Extraction.Extract(movie, ExtractionGroup.LibraryInfo, cache);

        Assert.Equal(["Movies"], first.LibraryNames);
        Assert.Equal(["Movies"], second.LibraryNames);
        Assert.Equal(["Moved"], Extraction.Extract(movie, ExtractionGroup.LibraryInfo).LibraryNames);
    }

    [Fact]
    public void WithoutTheLibraryGroup_LibraryNamesStayEmpty()
    {
        var movie = TestItems.Mov("Sicario");
        TestLibraryManager.CollectionFolders[movie.Id] = [Library("Movies")];

        var operand = Extraction.Extract(movie, ExtractionGroup.ItemLists);

        Assert.Empty(operand.LibraryNames);
        Assert.Equal(string.Empty, operand.LibraryName);
    }

    // ---------------------------------------------------------------------------------------
    // Collections
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// A collection whose members are its children by parent id - the fallback extraction takes when
    /// the linked-children read yields nothing. (Resolving a BoxSet's linked children goes through a
    /// GetItemList-by-ids query the shared library stub deliberately does not answer, so that read
    /// fails here and the fallback is the path under test; playlists below cover linked children.)
    /// </summary>
    private static BoxSet Collection(string name, params BaseItem[] members)
    {
        var collection = new BoxSet { Id = Guid.NewGuid(), Name = name };
        collection.SortName = name;
        TestLibraryManager.ItemListByParentId[collection.Id] = [.. members];
        return collection;
    }

    /// <summary>A library whose only scripted answer is the all-collections / all-playlists query.</summary>
    private static ILibraryManager Containers(out ScriptedLibraryManager script, BaseItemKind kind, params BaseItem[] containers)
    {
        var library = ScriptedLibraryManager.Create(out script);
        script.OnQuery("GetItemsResult", q => q.IncludeItemTypes is [var k] && k == kind
            ? new QueryResult<BaseItem>([.. containers])
            : ScriptedLibraryManager.Pass);
        return library;
    }

    private static List<string> CollectionsOf(BaseItem item, ILibraryManager library, int depth = 1, RefreshQueueService.RefreshCache? cache = null, ListOrigin? origin = null)
        => Extraction.Extract(item, ExtractionGroup.Collections, cache, library: library, collectionDepth: depth, origin: origin).Collections;

    [Fact]
    public void Collections_ListEveryCollectionTheItemIsIn()
    {
        var movie = TestItems.Mov("Iron Man");
        var other = TestItems.Mov("Heat");
        var library = Containers(out _, BaseItemKind.BoxSet,
            Collection("Marvel", movie), Collection("2008", movie, other), Collection("Crime", other));

        Assert.Equal(["Marvel", "2008"], CollectionsOf(movie, library));
    }

    /// <summary>
    /// A collection inside a collection: at depth 0 only direct membership counts; at depth 1 the
    /// member of the inner collection also belongs to the outer one.
    /// </summary>
    [Theory]
    [InlineData(0, new[] { "Phase One" })]
    [InlineData(1, new[] { "MCU", "Phase One" })]
    public void Collections_NestedCollectionsCountUpToTheSearchDepth(int depth, string[] expected)
    {
        var movie = TestItems.Mov("The Avengers");
        var inner = Collection("Phase One", movie);
        var outer = Collection("MCU", inner);
        var library = Containers(out _, BaseItemKind.BoxSet, outer, inner);

        Assert.Equal(expected, CollectionsOf(movie, library, depth));
        Assert.Equal(["MCU"], CollectionsOf(inner, library, depth));
    }

    [Fact]
    public void Collections_ACycleOfCollections_StillTerminates()
    {
        var movie = TestItems.Mov("Loop");
        var a = Collection("A");
        var b = Collection("B", a, movie);
        TestLibraryManager.ItemListByParentId[a.Id] = [b];
        var library = Containers(out _, BaseItemKind.BoxSet, a, b);

        Assert.Equal(["A", "B"], CollectionsOf(movie, library, depth: 10));
    }

    /// <summary>
    /// The collection being built never appears in its own items' Collections - by its tethered list id
    /// or its stored Jellyfin id - so "Collections not contains X" cannot flip on every refresh.
    /// </summary>
    [Fact]
    public void Collections_TheListBeingBuilt_IsLeftOut()
    {
        var movie = TestItems.Mov("Alien");
        var byId = Collection("Smart by id", movie);
        var byTether = Collection("Smart by tether", movie);
        byTether.SetProviderId(ProviderKeys.SmartLists, "list-key");
        var library = Containers(out _, BaseItemKind.BoxSet, byId, byTether, Collection("Scott", movie));

        Assert.Equal(["Smart by tether", "Scott"], CollectionsOf(movie, library, origin: new ListOrigin("other-key", [byId.Id])));
        Assert.Equal(["Smart by id", "Scott"], CollectionsOf(movie, library, origin: new ListOrigin("list-key", [])));
    }

    [Fact]
    public void Collections_AreLoadedOncePerRefresh()
    {
        var first = TestItems.Mov("First");
        var second = TestItems.Mov("Second");
        var library = Containers(out var script, BaseItemKind.BoxSet, Collection("Both", first, second));
        var cache = new RefreshQueueService.RefreshCache();

        Assert.Equal(["Both"], CollectionsOf(first, library, cache: cache));
        Assert.Equal(["Both"], CollectionsOf(second, library, cache: cache));
        Assert.Single(script.Queries("GetItemsResult"), q => q.IncludeItemTypes is [BaseItemKind.BoxSet]);
    }

    [Fact]
    public void Collections_NotAMemberAnywhere_IsEmpty()
    {
        var library = Containers(out _, BaseItemKind.BoxSet, Collection("Unrelated", TestItems.Mov("Someone else")));

        Assert.Empty(CollectionsOf(TestItems.Mov("Lonely"), library));
    }

    // ---------------------------------------------------------------------------------------
    // Playlists
    // ---------------------------------------------------------------------------------------

    private static Playlist PlaylistOf(string name, Guid owner, bool openAccess, params BaseItem[] members)
    {
        var playlist = new Playlist
        {
            Id = Guid.NewGuid(),
            Name = name,
            OwnerUserId = owner,
            OpenAccess = openAccess,
            LinkedChildren = [.. members.Select(m => new LinkedChild { ItemId = m.Id, Type = LinkedChildType.Manual })],
        };
        playlist.SortName = name;
        foreach (var member in members)
        {
            TestLibraryManager.Items[member.Id] = member;
        }

        return playlist;
    }

    /// <summary>
    /// Only playlists the list's user owns or that are public count: somebody else's private playlist
    /// is not visible to them, so it must not be visible to their rules either.
    /// </summary>
    [Fact]
    public void Playlists_OwnedOrPublicPlaylistsCount_OthersPrivateOnesDoNot()
    {
        var track = TestItems.Track("Album", 1, 1);
        var library = Containers(out _, BaseItemKind.Playlist,
            PlaylistOf("Mine", TestItems.User.Id, false, track),
            PlaylistOf("Public", TestItems.OtherUser.Id, true, track),
            PlaylistOf("Their private", TestItems.OtherUser.Id, false, track));

        var operand = Extraction.Extract(track, ExtractionGroup.Playlists, library: library);

        Assert.Equal(["Mine", "Public"], operand.Playlists);
    }

    [Fact]
    public void Playlists_TheListBeingBuilt_IsLeftOut_AndMembershipIsLoadedOnce()
    {
        var first = TestItems.Track("Album", 1, 1);
        var second = TestItems.Track("Album", 1, 2);
        var self = PlaylistOf("Smart mix", TestItems.User.Id, false, first, second);
        var library = Containers(out var script, BaseItemKind.Playlist, self, PlaylistOf("Road trip", TestItems.User.Id, false, first));
        var cache = new RefreshQueueService.RefreshCache();
        var origin = new ListOrigin("mix-key", [self.Id]);

        var firstOperand = Extraction.Extract(first, ExtractionGroup.Playlists, cache, library: library, origin: origin);
        var secondOperand = Extraction.Extract(second, ExtractionGroup.Playlists, cache, library: library, origin: origin);

        Assert.Equal(["Road trip"], firstOperand.Playlists);
        Assert.Empty(secondOperand.Playlists);
        Assert.Equal(1, script.CallCount("GetItemsResult"));
    }

    // ---------------------------------------------------------------------------------------
    // Parent favorites
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// A library marked favorite makes every item in it a parent favorite. Rule users that cannot be
    /// resolved (malformed id, deleted user) are skipped rather than reported as "not favorite".
    /// </summary>
    [Fact]
    public void ParentFavorite_ALibraryFavoriteCounts_AndUnresolvableUsersAreSkipped()
    {
        var top = TestItems.PhysicalFolder("movies");
        var movie = TestItems.Under(TestItems.Mov("Favorite library"), top);
        var library = Library("Movies");
        TestLibraryManager.CollectionFolders[top.Id] = [library];
        var cache = new RefreshQueueService.RefreshCache();
        TestUserData.Seed(cache, library, TestItems.User, favorite: true);
        TestItems.SeedNoUserData(cache, top, TestItems.User);
        TestItems.SeedNoUserData(cache, movie, TestItems.User);

        var operand = Extraction.Extract(movie, ExtractionGroup.ParentFavorite, cache, TestItems.ThrowingUserData(),
            additionalUserIds: ["not-a-guid", Guid.NewGuid().ToString()]);

        Assert.True(operand.ParentIsFavoriteByUser[Extraction.Key(TestItems.User)]);
        Assert.Single(operand.ParentIsFavoriteByUser);
    }
}
