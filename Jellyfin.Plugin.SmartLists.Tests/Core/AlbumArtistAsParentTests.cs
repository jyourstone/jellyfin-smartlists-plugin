using System.Collections.Concurrent;
using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using Expression = Jellyfin.Plugin.SmartLists.Core.QueryEngine.Expression;
using MediaTypeConstants = Jellyfin.Plugin.SmartLists.Core.Constants.MediaTypes;

namespace Jellyfin.Plugin.SmartLists.Tests.Core;

/// <summary>
/// Issue #586: a tag on an artist was only seen by "include parent tags" when the album sat inside
/// the artist's folder, because only then is the artist the album's parent. With albums kept side
/// by side in one folder ("Artist - Album") the artist is an item of its own that nothing points up
/// to. The ancestor walk now counts a track's or an album's album artists, found by name, as its
/// parents in either layout - for every parent option, since they all share that one walk.
/// </summary>
public class AlbumArtistAsParentTests
{
    /// <summary>An artist item under a name unique to the test. It is nobody's folder until linked.</summary>
    private static MusicArtist Artist(string[]? tags = null, string[]? genres = null, string? name = null)
    {
        var artist = new MusicArtist { Id = Guid.NewGuid(), Name = name ?? "Artist " + Guid.NewGuid().ToString("N") };
        artist.SortName = artist.Name;
        artist.Tags = tags ?? [];
        artist.Genres = genres ?? [];
        TestLibraryManager.Artists[artist.Id] = artist;
        return artist;
    }

    /// <summary>An album with one track directly in <paramref name="folder"/>, both by <paramref name="albumArtist"/>.</summary>
    private static (MusicAlbum Album, Audio Track) AlbumIn(Folder folder, string albumName, string albumArtist)
    {
        var album = TestItems.Under(TestItems.Album(albumName), folder);
        album.AlbumArtists = [albumArtist];
        var track = TestItems.Under(TestItems.Track(albumName, 1, 1), album);
        track.AlbumArtists = [albumArtist];
        return (album, track);
    }

    private static AncestorValues Resolve(BaseItem item, ConcurrentDictionary<Guid, AncestorValues>? memo = null)
        => AncestorValueResolver.Resolve(item, BaseItem.LibraryManager, memo ?? new(), new(), null);

    private static IReadOnlyList<BaseItem> Ancestors(BaseItem item)
        => AncestorValueResolver.ResolveAncestors(item, BaseItem.LibraryManager, new(), new(), null);

    [Fact]
    public void Resolve_FlatLayout_TrackAndAlbumInheritFromTheirAlbumArtist()
    {
        var artist = Artist(tags: ["artisttag"], genres: ["Rap"]);
        var (album, track) = AlbumIn(TestItems.PhysicalFolder("music"), "Recovery", artist.Name);

        Assert.Equal(["artisttag"], Resolve(track).Tags);
        Assert.Equal(["Rap"], Resolve(track).Genres);
        Assert.Equal(["artisttag"], Resolve(album).Tags);
    }

    // The memo is keyed by parent, and flat albums all share one folder: an album's artist must not
    // reach its neighbours, whichever of them warms the memo first.
    [Fact]
    public void Resolve_FlatAlbumsInOneFolder_DoNotShareTheirArtists()
    {
        var folder = TestItems.PhysicalFolder("music");
        var (firstAlbum, firstTrack) = AlbumIn(folder, "First Album", Artist(tags: ["first"]).Name);
        var (secondAlbum, secondTrack) = AlbumIn(folder, "Second Album", Artist(tags: ["second"]).Name);

        var memo = new ConcurrentDictionary<Guid, AncestorValues>();

        Assert.Equal(["first"], Resolve(firstTrack, memo).Tags);
        Assert.Equal(["second"], Resolve(secondTrack, memo).Tags);
        Assert.Equal(["first"], Resolve(firstAlbum, memo).Tags);
        Assert.Equal(["second"], Resolve(secondAlbum, memo).Tags);
    }

    // It is the track's own album artist that counts. On a compilation without an album artist tag
    // the album lists every contributor, but a track does not inherit from the others.
    [Fact]
    public void Resolve_Compilation_EachTrackInheritsFromItsOwnAlbumArtistOnly()
    {
        var first = Artist(tags: ["first"]);
        var second = Artist(tags: ["second"]);
        var album = TestItems.Under(TestItems.Album("Hits"), TestItems.PhysicalFolder("music"));
        album.AlbumArtists = [first.Name, second.Name];
        var firstTrack = TestItems.Under(TestItems.Track("Hits", 1, 1), album);
        firstTrack.AlbumArtists = [first.Name];
        var secondTrack = TestItems.Under(TestItems.Track("Hits", 1, 2), album);
        secondTrack.AlbumArtists = [second.Name];

        Assert.Equal(["first"], Resolve(firstTrack).Tags);
        Assert.Equal(["second"], Resolve(secondTrack).Tags);
        Assert.Equal(["first", "second"], Resolve(album).Tags.Order());
    }

    // A track that sits in no album still has its album artist.
    [Fact]
    public void Resolve_TrackWithoutAnAlbum_InheritsFromItsAlbumArtist()
    {
        var artist = Artist(tags: ["artisttag"]);
        var track = TestItems.Under(TestItems.Track("None", 1, 1), TestItems.PhysicalFolder("music"));
        track.AlbumArtists = [artist.Name];

        Assert.Equal(["artisttag"], Resolve(track).Tags);
    }

    // With "Artist/Album" folders the artist already is above the track. Nothing changes there: its
    // values come in once, it appears once among the ancestors, and every track of the album still
    // shares the one memoized instance instead of getting a copy of its own.
    [Fact]
    public void Resolve_ArtistFolderLayout_IsUnchangedAndAllocatesNothingPerTrack()
    {
        var artist = Artist(tags: ["artisttag"], genres: ["Rap"]);
        TestItems.Under(artist, TestItems.PhysicalFolder("music"));
        var (album, track) = AlbumIn(artist, "Recovery", artist.Name);
        var second = TestItems.Under(TestItems.Track("Recovery", 1, 2), album);
        second.AlbumArtists = [artist.Name];

        var memo = new ConcurrentDictionary<Guid, AncestorValues>();
        var values = Resolve(track, memo);

        Assert.Equal(["artisttag"], values.Tags);
        Assert.Same(values, Resolve(second, memo));
        Assert.Single(Ancestors(track), a => a.Id == artist.Id);
    }

    // Two artist items can share a name: a folder in each of two libraries, or a folder and an
    // artist that is nobody's folder. They are one artist, so a tag on either one counts.
    [Fact]
    public void Resolve_ArtistsSharingAName_AllCount()
    {
        var byName = Artist(tags: ["byname"]);
        var asFolder = Artist(tags: ["folder"], name: byName.Name.ToUpperInvariant());
        TestItems.Under(asFolder, TestItems.PhysicalFolder("elsewhere"));

        var (_, track) = AlbumIn(TestItems.PhysicalFolder("music"), "Recovery", byName.Name);

        Assert.Equal(["byname", "folder"], Resolve(track).Tags.Order());
    }

    // The server links a track to its artist by a cleaned name: accents, case and punctuation do not
    // count. The walk has to find the artist the same way, or tracks the server shows under an
    // artist would not inherit from it.
    [Theory]
    [InlineData("Sigur Rós {0}", "sigur ros {0}")]
    [InlineData("AC/DC {0}", "AC-DC {0}")]
    public void Resolve_AlbumArtistSpelledDifferently_StillFindsTheArtist(string artistName, string albumArtistTag)
    {
        var unique = Guid.NewGuid().ToString("N");
        Artist(tags: ["artisttag"], name: string.Format(artistName, unique));
        var (_, track) = AlbumIn(TestItems.PhysicalFolder("music"), "Album", string.Format(albumArtistTag, unique));

        Assert.Equal(["artisttag"], Resolve(track).Tags);
    }

    /// <summary>A library whose every query fails.</summary>
    public class FailingLibrary : System.Reflection.DispatchProxy
    {
        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
            => throw new InvalidOperationException("database is busy");
    }

    // When the artists cannot be read, the walk carries on without them, but the index says so: the
    // services check it before writing and leave the list unchanged instead of dropping every match
    // that comes from an album artist.
    [Fact]
    public void AlbumArtistIndex_WhenTheArtistsCannotBeRead_ReportsItUntilCleared()
    {
        var library = System.Reflection.DispatchProxy.Create<MediaBrowser.Controller.Library.ILibraryManager, FailingLibrary>();
        var index = new AlbumArtistIndex();
        Assert.False(index.LoadFailed);

        Assert.Empty(index.Find("Anyone", library, null));
        Assert.True(index.LoadFailed);

        index.Clear();
        Assert.False(index.LoadFailed);
        Assert.Empty(index.Find(Guid.NewGuid().ToString("N"), BaseItem.LibraryManager, null));
        Assert.False(index.LoadFailed);
    }

    // Parent favorites read the ancestor items: the artist is among them.
    [Fact]
    public void ResolveAncestors_FlatLayout_IncludesTheAlbumArtist()
    {
        var artist = Artist();
        var folder = TestItems.PhysicalFolder("music");
        var (album, track) = AlbumIn(folder, "Recovery", artist.Name);

        Assert.Equal([folder.Id, album.Id, artist.Id], Ancestors(track).Select(a => a.Id));
    }

    // An album artist name without an artist item is not an error, and "only album genres" stays
    // what it says: the artist's genres are not the album's.
    [Fact]
    public void Resolve_UnknownArtistAndAlbumGenres_AreLeftAlone()
    {
        var folder = TestItems.PhysicalFolder("music");
        var (_, orphanTrack) = AlbumIn(folder, "Orphan", "Nobody " + Guid.NewGuid().ToString("N"));
        Assert.Empty(Resolve(orphanTrack).Tags);

        var (album, track) = AlbumIn(folder, "Pop Album", Artist(genres: ["Electronic"]).Name);
        album.Genres = ["Pop"];

        var values = Resolve(track);
        Assert.Equal(["Pop"], values.AlbumGenres);
        Assert.Contains("Electronic", values.Genres);
    }

    // Through the whole filter: the list from the issue, "Tags contains X" with parent tags included.
    [Theory]
    [InlineData(true, new[] { "Tagged Album D1T01" })]
    [InlineData(false, new string[0])]
    public void FilterPlaylistItems_TagOnTheArtist_MatchesItsTracksOnlyWithParentTagsIncluded(bool includeParentTags, string[] expected)
    {
        var folder = TestItems.PhysicalFolder("music");
        var (_, tagged) = AlbumIn(folder, "Tagged Album", Artist(tags: ["keep"]).Name);
        var (_, other) = AlbumIn(folder, "Other Album", Artist().Name);
        BaseItem[] pool = [tagged, other];

        var dto = new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Album artist as parent test",
            MediaTypes = [MediaTypeConstants.Audio],
            ExpressionSets = [new ExpressionSet { Expressions = [new Expression("Tags", "Contains", "keep") { IncludeParentTags = includeParentTags ? true : null }] }],
        };

        var ids = new SmartList(dto).FilterPlaylistItems(pool, BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache());

        Assert.Equal(expected, ids.Select(id => pool.First(i => i.Id == id).Name));
    }
}
