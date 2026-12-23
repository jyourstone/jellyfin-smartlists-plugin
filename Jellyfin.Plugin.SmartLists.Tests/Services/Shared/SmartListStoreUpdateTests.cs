using System.Reflection;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Services.Collections;
using Jellyfin.Plugin.SmartLists.Services.Playlists;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Jellyfin.Plugin.SmartLists.Utilities;
using MediaBrowser.Controller;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.Shared;

/// <summary>
/// The stores against real files in a temp folder: <c>UpdateAsync</c> works on the latest stored copy,
/// saves of one list do not collide on its shared config.json.tmp, and every playlist save keeps the
/// sharing rules whoever the writer is.
/// </summary>
public sealed class SmartListStoreUpdateTests : IDisposable
{
    private const string UserA = "11111111111111111111111111111111";

    private readonly string _dataPath = Directory.CreateTempSubdirectory("smartlists-tests-").FullName;
    private readonly SmartListFileSystem _fileSystem;

    public SmartListStoreUpdateTests()
    {
        var paths = DispatchProxy.Create<IServerApplicationPaths, ControllerHarness.TempDataPath>();
        ((ControllerHarness.TempDataPath)(object)paths).DataPath = _dataPath;
        _fileSystem = new SmartListFileSystem(paths);
    }

    public void Dispose() => Directory.Delete(_dataPath, recursive: true);

    private static SmartPlaylistDto NewPlaylist(Guid id) => new()
    {
        Id = id.ToString(),
        Name = "List",
        UserPlaylists = [new SmartPlaylistDto.UserPlaylistMapping { UserId = UserA }],
        RandomGroupSelection = new RandomGroupSelectionDto { Enabled = true, GroupBy = "SeriesName", MinimumItems = 1 },
    };

    [Fact]
    public async Task EditSavedDuringARefresh_SurvivesTheRefreshWriteBack()
    {
        var store = new PlaylistStore(_fileSystem);
        var id = Guid.NewGuid();
        await store.SaveAsync(NewPlaylist(id));

        // The refresh loads its copy...
        var refreshing = (await store.GetByIdAsync(id))!;

        // ...the user unticks Random Group Selection and saves while it runs...
        var edited = (await store.GetByIdAsync(id))!;
        edited.RandomGroupSelection = null;
        await store.SaveAsync(edited);

        // ...and the refresh finishes and writes its state back.
        refreshing.ItemCount = 12;
        refreshing.UserPlaylists![0].JellyfinPlaylistId = "created-by-refresh";
        var saved = await store.UpdateAsync(id, latest => RefreshWriteBack.CopyTo(refreshing, latest));

        Assert.NotNull(saved);
        var stored = (await store.GetByIdAsync(id))!;
        Assert.Null(stored.RandomGroupSelection);
        Assert.Equal(12, stored.ItemCount);
        Assert.Equal("created-by-refresh", stored.UserPlaylists![0].JellyfinPlaylistId);
    }

    [Fact]
    public async Task EditSavedJustAfterARefreshFinished_KeepsWhatTheRefreshRecorded()
    {
        var store = new PlaylistStore(_fileSystem);
        var id = Guid.NewGuid();
        await store.SaveAsync(NewPlaylist(id));

        // The edit loads the list...
        var edited = (await store.GetByIdAsync(id))!;
        edited.RandomGroupSelection = null;

        // ...a refresh of it finishes and records its results...
        var refreshed = (await store.GetByIdAsync(id))!;
        refreshed.ItemCount = 12;
        refreshed.UserPlaylists![0].JellyfinPlaylistId = "created-by-refresh";
        await store.UpdateAsync(id, latest => RefreshWriteBack.CopyTo(refreshed, latest));

        // ...and the edit, which did not wait for the queue, is saved.
        Assert.NotNull(await store.SaveExistingAsync(edited, stored => RefreshWriteBack.CopyToEdit(stored, edited, editRemovedJellyfinItems: false)));

        var result = (await store.GetByIdAsync(id))!;
        Assert.Null(result.RandomGroupSelection);
        Assert.Equal(12, result.ItemCount);
        Assert.Equal("created-by-refresh", result.UserPlaylists![0].JellyfinPlaylistId);
    }

    [Fact]
    public async Task EditOfAListDeletedMeanwhile_IsNotSaved()
    {
        // An edit never creates a list: saving one that was deleted while the edit was in flight would bring it back
        var store = new PlaylistStore(_fileSystem);
        var id = Guid.NewGuid();
        await store.SaveAsync(NewPlaylist(id));
        var edited = (await store.GetByIdAsync(id))!;
        await store.DeleteAsync(id);
        var called = false;

        Assert.Null(await store.SaveExistingAsync(edited, _ => called = true));

        Assert.False(called);
        Assert.Null(await store.GetByIdAsync(id));
        Assert.False(Directory.Exists(_fileSystem.GetSmartListFolderPath(id.ToString())));
    }

    [Fact]
    public async Task Delete_WaitsForAConfigWriteInProgress()
    {
        // An edit checks that the list is still there and then writes it, as one step under the config write
        // lock. A delete that did not wait for that step could land in the middle of it, and the write would
        // bring the list back.
        var store = new PlaylistStore(_fileSystem);
        var id = Guid.NewGuid();
        await store.SaveAsync(NewPlaylist(id));
        Task? delete = null;

        await SmartListFileSystem.WithConfigWriteLockAsync(async () =>
        {
            // Called directly, so the delete has started by the time it returns: with the lock held it
            // comes back unfinished, and a delete that did not wait would have removed the list already
            delete = store.DeleteAsync(id);

            Assert.False(delete.IsCompleted);
            Assert.NotNull(await store.GetByIdAsync(id));
            return true;
        });

        await delete!;
        Assert.Null(await store.GetByIdAsync(id));
    }

    [Fact]
    public async Task EditOfAListConvertedMeanwhile_DoesNotOverwriteTheNewType()
    {
        var id = Guid.NewGuid();
        var playlists = new PlaylistStore(_fileSystem);
        await playlists.SaveAsync(NewPlaylist(id));
        var edited = (await playlists.GetByIdAsync(id))!;
        var collections = new CollectionStore(_fileSystem);
        await collections.SaveAsync(new SmartCollectionDto { Id = id.ToString(), Name = "Converted" });

        Assert.Null(await playlists.SaveExistingAsync(edited, _ => { }));

        Assert.Equal("Converted", (await collections.GetByIdAsync(id))!.Name);
    }

    [Fact]
    public async Task LegacySingleUserList_FoundByScanning_KeepsTheRefreshedId()
    {
        // The direct lookup expects the dashed GUID as the name, so this file is only found by the scan,
        // which used to hand back the old shape: user and playlist ID on the list, no UserPlaylists.
        var id = Guid.NewGuid();
        await File.WriteAllTextAsync(
            Path.Combine(_fileSystem.BasePath, id.ToString("N") + ".json"),
            $$"""{"Id":"{{id}}","Name":"Legacy","UserId":"{{UserA}}","JellyfinPlaylistId":"old-id"}""");
        var store = new PlaylistStore(_fileSystem);

        var refreshing = (await store.GetByIdAsync(id))!;
        Assert.Equal("old-id", Assert.Single(refreshing.UserPlaylists!).JellyfinPlaylistId);

        refreshing.UserPlaylists![0].JellyfinPlaylistId = "new-id";
        await store.UpdateAsync(id, latest => RefreshWriteBack.CopyTo(refreshing, latest));

        Assert.Equal("new-id", (await store.GetByIdAsync(id))!.UserPlaylists![0].JellyfinPlaylistId);
    }

    [Fact]
    public async Task UpdateAsync_ListNotInTheStore_WritesNothing()
    {
        var store = new PlaylistStore(_fileSystem);
        var id = Guid.NewGuid();
        var called = false;

        Assert.Null(await store.UpdateAsync(id, _ => called = true));

        Assert.False(called);
        Assert.False(Directory.Exists(_fileSystem.GetSmartListFolderPath(id.ToString())));
    }

    [Fact]
    public async Task UpdateAsync_ListConvertedToACollection_IsNotOverwrittenByThePlaylistStore()
    {
        // Both types share /smartlists/{guid}/config.json
        var id = Guid.NewGuid();
        await new PlaylistStore(_fileSystem).SaveAsync(NewPlaylist(id));
        var collections = new CollectionStore(_fileSystem);
        await collections.SaveAsync(new SmartCollectionDto { Id = id.ToString(), Name = "Converted" });

        Assert.Null(await new PlaylistStore(_fileSystem).UpdateAsync(id, latest => latest.Name = "Stale"));

        Assert.Equal("Converted", (await collections.GetByIdAsync(id))!.Name);
    }

    [Fact]
    public async Task ConcurrentSavesOfOneList_DoNotCollide()
    {
        var store = new PlaylistStore(_fileSystem);
        var id = Guid.NewGuid();
        await store.SaveAsync(NewPlaylist(id));

        // Unserialized, these race on config.json.tmp and one fails with FileNotFoundException
        await Task.WhenAll(Enumerable.Range(0, 40).Select(i => Task.Run(() =>
            i % 2 == 0
                ? store.SaveAsync(NewPlaylist(id))
                : store.UpdateAsync(id, latest => latest.ItemCount = i))));

        Assert.NotNull(await store.GetByIdAsync(id));
    }

    /// <summary>
    /// Only a playlist for one named user can be public: one for several users, or for all users, is stored private
    /// whatever the writer sent, or its next refresh would open every member's Jellyfin playlist to everyone.
    /// </summary>
    [Theory]
    [InlineData(1, false, true)]
    [InlineData(2, false, false)]
    [InlineData(1, true, false)]
    [InlineData(2, true, false)]
    public async Task SavingAPlaylist_KeepsItPublic_OnlyForOneNamedUser(int userCount, bool allUsers, bool expected)
    {
        var store = new PlaylistStore(_fileSystem);
        var id = Guid.NewGuid();
        var playlist = NewPlaylist(id, userCount);
        playlist.AllUsers = allUsers;
        playlist.Public = true;

        await store.SaveAsync(playlist);

        Assert.Equal(expected, (await store.GetByIdAsync(id))!.Public);
    }

    /// <summary>
    /// "Listed users can manage" applies only to a playlist for several named users: a stored on does not outlive that
    /// shape, so adding users later does not grant it again unasked. Off and no value (saved before the option existed)
    /// are kept as they are.
    /// </summary>
    [Theory]
    [InlineData(2, false, true, true)]
    [InlineData(1, false, true, false)]
    [InlineData(2, true, true, false)]
    [InlineData(1, true, true, false)]
    [InlineData(2, false, false, false)]
    [InlineData(1, false, null, null)]
    public async Task SavingAPlaylist_KeepsListedUsersCanManageOn_OnlyForSeveralNamedUsers(int userCount, bool allUsers, bool? saved, bool? expected)
    {
        var store = new PlaylistStore(_fileSystem);
        var id = Guid.NewGuid();
        var playlist = NewPlaylist(id, userCount);
        playlist.AllUsers = allUsers;
        playlist.ListedUsersCanManage = saved;

        await store.SaveAsync(playlist);

        Assert.Equal(expected, (await store.GetByIdAsync(id))!.ListedUsersCanManage);
    }

    private static SmartPlaylistDto NewPlaylist(Guid id, int userCount)
    {
        var playlist = NewPlaylist(id);
        playlist.UserPlaylists = [.. Enumerable.Range(0, userCount).Select(_ => new SmartPlaylistDto.UserPlaylistMapping { UserId = Guid.NewGuid().ToString("N") })];
        return playlist;
    }
}
