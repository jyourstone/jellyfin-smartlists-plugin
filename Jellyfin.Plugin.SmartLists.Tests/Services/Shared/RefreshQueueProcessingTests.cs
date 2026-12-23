using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.Enums;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Services.ExternalList;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Jellyfin.Plugin.SmartLists.Utilities;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.Shared;

/// <summary>
/// What the refresh queue does with a list that changed between queueing and processing: deleted, converted to
/// the other type, or left with a config file that cannot be read. A queued refresh never brings a deleted list
/// back, refreshes a converted list as what it is now, and refreshes an unreadable list from the copy it queued
/// without touching the file. The same holds when the change lands while the refresh runs, where it is the
/// write-back of the refresh state that must not rewrite the list.
///
/// The harness stops the queue's processor, so each test hands one item to <c>ProcessQueueItemAsync</c>, the
/// method the processor runs per item, and reads the outcome from the refresh status history. A refresh that
/// goes on to build a list stops at its first Jellyfin call, since the harness's managers throw. The tests tell
/// which copy of a list was refreshed from where it stopped: the queue's own user checks name the list and the
/// user they reject.
/// </summary>
public sealed class RefreshQueueProcessingTests : IDisposable
{
    private readonly ControllerHarness _h = new();

    public void Dispose() => _h.Dispose();

    // ----- Deleted after it was queued -----

    [Theory]
    [InlineData(SmartListType.Playlist, RefreshOperationType.Refresh)]
    [InlineData(SmartListType.Playlist, RefreshOperationType.Create)]
    [InlineData(SmartListType.Playlist, RefreshOperationType.Edit)]
    [InlineData(SmartListType.Collection, RefreshOperationType.Refresh)]
    [InlineData(SmartListType.Collection, RefreshOperationType.Create)]
    [InlineData(SmartListType.Collection, RefreshOperationType.Edit)]
    public async Task ListDeletedAfterItWasQueued_IsSkipped_AndNotBroughtBack(SmartListType type, RefreshOperationType operation)
    {
        // Its owner is on the server, so refreshing the queued copy would go on to build it
        var owner = _h.AddUser("owner", canManageCollections: true);
        SmartListDto list = type == SmartListType.Playlist
            ? await _h.SeedPlaylistAsync(owner)
            : await _h.SeedCollectionAsync(owner);
        var item = Queued(list, operation);
        await DeleteAsync(list);

        var outcome = await ProcessAsync(item);

        Assert.True(outcome.Success, outcome.ErrorMessage);
        Assert.Equal("(no folder)", _h.FolderSnapshot(list.Id!));
    }

    [Fact]
    public async Task ListCreatedThenDeletedOnTheAdminPage_ItsQueuedCreate_DoesNotBringItBack()
    {
        var admin = _h.AddUser("admin", canManageCollections: true, isAdmin: true);
        var controller = _h.AdminController(admin);
        var body = new SmartPlaylistDto
        {
            Name = "Short-lived",
            MediaTypes = [MediaTypes.Movie],
            UserPlaylists = [new SmartPlaylistDto.UserPlaylistMapping { UserId = admin.Id.ToString("N") }],
        };
        await controller.CreateSmartList(body);
        var queued = Assert.Single(_h.QueuedRefreshes());
        await controller.DeleteSmartList(queued.ListId);

        var outcome = await ProcessAsync(queued);

        Assert.True(outcome.Success, outcome.ErrorMessage);
        Assert.Equal("(no folder)", _h.FolderSnapshot(queued.ListId));
        Assert.Empty(await _h.Playlists.GetAllAsync());
    }

    // ----- Converted after it was queued -----

    [Fact]
    public async Task PlaylistConvertedToACollection_IsRefreshedAsTheStoredCollection()
    {
        var member = _h.AddUser("member");
        var playlist = await _h.SeedPlaylistAsync(member);
        var item = Queued(playlist, RefreshOperationType.Refresh);
        var goneOwner = Guid.NewGuid();
        await _h.Collections.SaveAsync(new SmartCollectionDto
        {
            Id = playlist.Id,
            Name = "Now a collection",
            UserId = goneOwner.ToString("N"),
            MediaTypes = [MediaTypes.Movie],
        });
        var before = _h.FolderSnapshot(playlist.Id!);

        var outcome = await ProcessAsync(item);

        // Stopped at the collection's owner check: the stored collection was refreshed, not the queued playlist
        Assert.False(outcome.Success);
        Assert.Equal($"Owner user {goneOwner} not found for collection Now a collection", outcome.ErrorMessage);
        Assert.Equal(before, _h.FolderSnapshot(playlist.Id!));
    }

    [Fact]
    public async Task CollectionConvertedToAPlaylist_IsRefreshedAsTheStoredPlaylist()
    {
        // The queued collection's owner is gone, so refreshing the queued copy would stop at its owner check
        var collection = await _h.SeedCollectionAsync(_h.AddUser("owner"), c => c.UserId = Guid.NewGuid().ToString("N"));
        var item = Queued(collection, RefreshOperationType.Refresh);
        // A playlist without users stops at the queue's own user check, which names it
        await _h.Playlists.SaveAsync(new SmartPlaylistDto { Id = collection.Id, Name = "Now a playlist", MediaTypes = [MediaTypes.Movie] });
        var before = _h.FolderSnapshot(collection.Id!);

        var outcome = await ProcessAsync(item);

        Assert.False(outcome.Success);
        Assert.Equal("Invalid user ID for playlist Now a playlist", outcome.ErrorMessage);
        Assert.Equal(before, _h.FolderSnapshot(collection.Id!));
    }

    // ----- Warnings belong to the operation that raised them -----

    [Fact]
    public async Task FailedOperation_ReportsItsWarnings_AndLeavesNoneForTheNextList()
    {
        // A playlist without users fails at the queue's own user check
        var failing = await _h.Playlists.SaveAsync(new SmartPlaylistDto { Id = Guid.NewGuid().ToString("D"), Name = "No users", MediaTypes = [MediaTypes.Movie] });
        // Deleted after it was queued: skipped, which counts as done
        var deleted = await _h.SeedPlaylistAsync(_h.AddUser("owner"));
        var next = Queued(deleted, RefreshOperationType.Refresh);
        await DeleteAsync(deleted);
        // What an external list that could not be fetched leaves in a refresh cache while its list is processed
        _h.Queue.GetOrCreateRefreshCacheForUser(Guid.NewGuid()).Warnings.Add("Failed to fetch external list https://example.com/list");

        var failed = await ProcessAsync(Queued(failing, RefreshOperationType.Refresh));
        var after = await ProcessAsync(next);

        Assert.False(failed.Success);
        Assert.Equal("Invalid user ID for playlist No users; Failed to fetch external list https://example.com/list", failed.ErrorMessage);
        Assert.True(after.Success, after.ErrorMessage);
        Assert.Null(after.ErrorMessage);
    }

    [Fact]
    public async Task SucceededOperation_ReportsItsWarnings_AndLeavesNoneForTheNextList()
    {
        // Deleted after they were queued: skipped, which counts as done
        var owner = _h.AddUser("owner");
        var warned = await _h.SeedPlaylistAsync(owner);
        var other = await _h.SeedPlaylistAsync(owner);
        var first = Queued(warned, RefreshOperationType.Refresh);
        var next = Queued(other, RefreshOperationType.Refresh);
        await DeleteAsync(warned);
        await DeleteAsync(other);
        // What an external list read only in part leaves in a refresh cache while its list is processed
        const string warning = "Letterboxd list https://letterboxd.com/dave/list/long/ has more than 50 pages; only the first 50 pages were read";
        _h.Queue.GetOrCreateRefreshCacheForUser(Guid.NewGuid()).Warnings.Add(warning);

        var succeeded = await ProcessAsync(first);
        var after = await ProcessAsync(next);

        Assert.True(succeeded.Success);
        Assert.Equal(warning, succeeded.ErrorMessage);
        Assert.True(after.Success, after.ErrorMessage);
        Assert.Null(after.ErrorMessage);
    }

    // ----- External lists are fetched once per run, for every user -----

    private const string Up = "https://example.test/list/up";
    private const string Down = "https://example.test/list/down";

    /// <summary>Counts its fetches; the <see cref="Down"/> URL fails with a DNS error.</summary>
    private sealed class CountingProvider : IExternalListProvider
    {
        public int Calls { get; private set; }

        public bool CanHandle(string url) => true;

        public Task<ExternalListResult> FetchListAsync(string url, CancellationToken cancellationToken, int maxItems = 0)
        {
            Calls++;
            return url == Down
                ? throw new HttpRequestException("Name or service not known")
                : Task.FromResult(new ExternalListResult());
        }
    }

    // A playlist shared by several users is filtered with one refresh cache per user. Its external list is
    // fetched for the first user only, so every user's copy is built from the same fetch.
    [Fact]
    public async Task ExternalList_IsFetchedOncePerRun_ForEveryUser()
    {
        var provider = new CountingProvider();
        var service = new ExternalListService([provider], NullLogger<ExternalListService>.Instance);
        var forA = _h.Queue.GetOrCreateRefreshCacheForUser(Guid.NewGuid());
        var forB = _h.Queue.GetOrCreateRefreshCacheForUser(Guid.NewGuid());

        Assert.Empty(await service.PreFetchListsAsync([Up], forA, CancellationToken.None));
        Assert.Empty(await service.PreFetchListsAsync([Up], forB, CancellationToken.None));

        Assert.Equal(1, provider.Calls);
        Assert.Same(forA.ExternalListData[Up], forB.ExternalListData[Up]);
    }

    // A list whose fetch failed for the first user is failed for the next user too, with why, and is not
    // asked for again: it cannot work for one user's copy and fail for another's.
    [Fact]
    public async Task ExternalListThatFailed_IsFailedForEveryUser_WithoutFetchingAgain()
    {
        var provider = new CountingProvider();
        var service = new ExternalListService([provider], NullLogger<ExternalListService>.Instance);
        var forA = _h.Queue.GetOrCreateRefreshCacheForUser(Guid.NewGuid());
        var forB = _h.Queue.GetOrCreateRefreshCacheForUser(Guid.NewGuid());

        Assert.Equal([Down], await service.PreFetchListsAsync([Down], forA, CancellationToken.None));
        Assert.Equal([Down], await service.PreFetchListsAsync([Down], forB, CancellationToken.None));

        Assert.Equal(1, provider.Calls);
        Assert.Contains("Name or service not known", Assert.Single(forB.Warnings), StringComparison.Ordinal);
    }

    // When the queue runs empty it drops its caches, the fetched lists with them: the next run fetches every
    // list again, the ones that failed included. Kept, they would never be fetched again until a restart.
    [Fact]
    public async Task ExternalLists_AreFetchedAgainInTheNextRun()
    {
        var provider = new CountingProvider();
        var service = new ExternalListService([provider], NullLogger<ExternalListService>.Instance);
        var user = Guid.NewGuid();
        await service.PreFetchListsAsync([Up, Down], _h.Queue.GetOrCreateRefreshCacheForUser(user), CancellationToken.None);

        _h.Queue.ClearCache();
        var nextRun = _h.Queue.GetOrCreateRefreshCacheForUser(user);

        Assert.Equal([Down], await service.PreFetchListsAsync([Up, Down], nextRun, CancellationToken.None));
        Assert.Equal(4, provider.Calls);
    }

    // The caches are also dropped when the plugin shuts down, possibly with a refresh still running. That
    // refresh keeps what it fetched: emptied under it, a list it filters later would match nothing.
    [Fact]
    public async Task DroppingTheCaches_LeavesARefreshInProgress_WhatItFetched()
    {
        var service = new ExternalListService([new CountingProvider()], NullLogger<ExternalListService>.Instance);
        var inProgress = _h.Queue.GetOrCreateRefreshCacheForUser(Guid.NewGuid());
        await service.PreFetchListsAsync([Up, Down], inProgress, CancellationToken.None);

        _h.Queue.ClearCache();

        Assert.True(inProgress.ExternalListData.ContainsKey(Up));
        Assert.True(inProgress.FailedExternalLists.ContainsKey(Down));
    }

    // ----- Config unreadable when it is processed -----

    [Fact]
    public async Task UnreadablePlaylist_IsRefreshedFromTheQueuedCopy_AndItsFileIsLeftAlone()
    {
        var owner = _h.AddUser("owner");
        var playlist = await _h.SeedPlaylistAsync(owner);
        var item = Queued(playlist, RefreshOperationType.Refresh);
        Corrupt(playlist.Id!);
        var before = _h.FolderSnapshot(playlist.Id!);

        var outcome = await ProcessAsync(item);

        // Not skipped as if deleted: the queued copy's user is on the server, so it went on to query the library
        Assert.False(outcome.Success);
        Assert.Contains(nameof(MediaBrowser.Controller.Library.ILibraryManager), outcome.ErrorMessage);
        Assert.Equal(before, _h.FolderSnapshot(playlist.Id!));
    }

    [Fact]
    public async Task UnreadableCollection_IsRefreshedFromTheQueuedCopy_AndItsFileIsLeftAlone()
    {
        var goneOwner = Guid.NewGuid();
        var collection = await _h.SeedCollectionAsync(_h.AddUser("owner"), c =>
        {
            c.Name = "Queued copy";
            c.UserId = goneOwner.ToString("N");
        });
        var item = Queued(collection, RefreshOperationType.Refresh);
        Corrupt(collection.Id!);
        var before = _h.FolderSnapshot(collection.Id!);

        var outcome = await ProcessAsync(item);

        Assert.False(outcome.Success);
        Assert.Equal($"Owner user {goneOwner} not found for collection Queued copy", outcome.ErrorMessage);
        Assert.Equal(before, _h.FolderSnapshot(collection.Id!));
    }

    // ----- Writing back what a refresh produced -----

    [Fact]
    public async Task RefreshState_IsWrittenOntoTheStoredList()
    {
        var playlist = await _h.SeedPlaylistAsync(_h.AddUser("owner"));
        var refreshed = (await _h.Playlists.GetByIdAsync(Guid.Parse(playlist.Id!)))!;
        refreshed.ItemCount = 7;
        refreshed.LastRefreshed = new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc);

        await _h.Queue.SaveRefreshStateAsync(_h.Playlists, refreshed, RefreshWriteBack.CopyTo);

        var stored = (await _h.Playlists.GetByIdAsync(Guid.Parse(playlist.Id!)))!;
        Assert.Equal(7, stored.ItemCount);
        Assert.Equal(refreshed.LastRefreshed, stored.LastRefreshed);
    }

    [Fact]
    public async Task ListDeletedWhileRefreshing_IsNotWrittenBack()
    {
        var owner = _h.AddUser("owner");
        var playlist = await _h.SeedPlaylistAsync(owner);
        var collection = await _h.SeedCollectionAsync(owner);
        await DeleteAsync(playlist);
        await DeleteAsync(collection);

        await _h.Queue.SaveRefreshStateAsync(_h.Playlists, Refreshed(playlist), RefreshWriteBack.CopyTo);
        await _h.Queue.SaveRefreshStateAsync(_h.Collections, Refreshed(collection), RefreshWriteBack.CopyTo);

        Assert.Equal("(no folder)", _h.FolderSnapshot(playlist.Id!));
        Assert.Equal("(no folder)", _h.FolderSnapshot(collection.Id!));
    }

    [Fact]
    public async Task ListConvertedWhileRefreshing_KeepsItsNewType()
    {
        var owner = _h.AddUser("owner");
        var playlist = await _h.SeedPlaylistAsync(owner);
        var collection = await _h.SeedCollectionAsync(owner);
        await _h.Collections.SaveAsync(new SmartCollectionDto { Id = playlist.Id, Name = playlist.Name, UserId = owner.Id.ToString("N"), MediaTypes = [MediaTypes.Movie] });
        await _h.Playlists.SaveAsync(new SmartPlaylistDto { Id = collection.Id, Name = collection.Name, UserId = owner.Id.ToString("N"), MediaTypes = [MediaTypes.Movie] });
        var playlistBefore = _h.FolderSnapshot(playlist.Id!);
        var collectionBefore = _h.FolderSnapshot(collection.Id!);

        await _h.Queue.SaveRefreshStateAsync(_h.Playlists, Refreshed(playlist), RefreshWriteBack.CopyTo);
        await _h.Queue.SaveRefreshStateAsync(_h.Collections, Refreshed(collection), RefreshWriteBack.CopyTo);

        Assert.Equal(playlistBefore, _h.FolderSnapshot(playlist.Id!));
        Assert.Equal(collectionBefore, _h.FolderSnapshot(collection.Id!));
    }

    [Fact]
    public async Task ListUnreadableWhenItsRefreshFinishes_FailsTheRefresh_AndKeepsTheFile()
    {
        var owner = _h.AddUser("owner");
        var playlist = await _h.SeedPlaylistAsync(owner);
        var collection = await _h.SeedCollectionAsync(owner);
        Corrupt(playlist.Id!);
        Corrupt(collection.Id!);
        var playlistBefore = _h.FolderSnapshot(playlist.Id!);
        var collectionBefore = _h.FolderSnapshot(collection.Id!);

        var playlistError = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _h.Queue.SaveRefreshStateAsync(_h.Playlists, Refreshed(playlist), RefreshWriteBack.CopyTo));
        var collectionError = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _h.Queue.SaveRefreshStateAsync(_h.Collections, Refreshed(collection), RefreshWriteBack.CopyTo));

        Assert.Contains("cannot be read", playlistError.Message);
        Assert.Contains("cannot be read", collectionError.Message);
        Assert.Equal(playlistBefore, _h.FolderSnapshot(playlist.Id!));
        Assert.Equal(collectionBefore, _h.FolderSnapshot(collection.Id!));
    }

    private async Task<RefreshHistoryEntry> ProcessAsync(RefreshQueueItem item)
    {
        await _h.Queue.ProcessQueueItemAsync(item, CancellationToken.None);
        return _h.RefreshStatus.GetListHistory(item.ListId)
            ?? throw new InvalidOperationException("The queue recorded no outcome for the item");
    }

    /// <summary>The item the controllers queue for <paramref name="list"/>, carrying the copy of it they had.</summary>
    private static RefreshQueueItem Queued(SmartListDto list, RefreshOperationType operation) => new()
    {
        ListId = list.Id!,
        ListName = list.Name,
        ListType = list.Type,
        OperationType = operation,
        ListData = list,
        TriggerType = RefreshTriggerType.Manual,
    };

    /// <summary>What a refresh hands back to be recorded: the list with new statistics.</summary>
    private static T Refreshed<T>(T list)
        where T : SmartListDto
    {
        list.ItemCount = 3;
        list.LastRefreshed = DateTime.UtcNow;
        return list;
    }

    private Task DeleteAsync(SmartListDto list)
        => list is SmartPlaylistDto
            ? _h.Playlists.DeleteAsync(Guid.Parse(list.Id!))
            : _h.Collections.DeleteAsync(Guid.Parse(list.Id!));

    private void Corrupt(string listId) => File.WriteAllText(_h.FileSystem.GetSmartListConfigPath(listId), "{ not json");
}
