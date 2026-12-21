using System.Reflection;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Services.Collections;
using Jellyfin.Plugin.SmartLists.Services.Playlists;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.Shared;

/// <summary>
/// The weekly cleanup deletes Jellyfin playlists and collections, with their files, when they carry the plugin's
/// tether (the SmartLists provider id) but no enabled smart list claims them. These tests pin which items it keeps
/// and which it deletes: first the two predicates on their own, then the whole task over a temp data folder with a
/// fake library manager that records deletions.
/// </summary>
public sealed class CleanupTaskTests : IDisposable
{
    private static readonly Guid UserA = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid UserB = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    private static readonly Guid UserC = Guid.Parse("cccccccc-0000-0000-0000-000000000003");

    /// <summary>Old enough to be past the task's 40-hour "may still be mid-creation" guard.</summary>
    private static readonly DateTime LongAgo = DateTime.UtcNow.AddDays(-5);

    private readonly TempDataFolder _data = new();
    private readonly SmartListFileSystem _fileSystem;
    private readonly PlaylistStore _playlists;
    private readonly CollectionStore _collections;
    private readonly SweepLibraryManager _library;
    private readonly CleanupTask _task;

    public CleanupTaskTests()
    {
        _fileSystem = new SmartListFileSystem(_data.Paths);
        _playlists = new PlaylistStore(_fileSystem);
        _collections = new CollectionStore(_fileSystem);
        var libraryManager = DispatchProxy.Create<ILibraryManager, SweepLibraryManager>();
        _library = (SweepLibraryManager)(object)libraryManager;
        _task = new CleanupTask(
            new SmartListImageService(_data.Paths, NullLogger<SmartListImageService>.Instance),
            _fileSystem,
            libraryManager,
            _playlists,
            _collections,
            NullLogger<CleanupTask>.Instance);
    }

    public void Dispose() => _data.Dispose();

    // ---- The predicates ----------------------------------------------------------------------------------

    [Fact]
    public void Exemptions_OnlyEnabledListsWithAnId_AreExempt()
    {
        var enabledCollection = Collection("Enabled");
        var disabledCollection = Collection("Disabled", enabled: false);
        var collectionWithoutId = Collection("No id");
        collectionWithoutId.Id = null;
        var disabledPlaylist = Playlist(enabled: false, users: [UserA]);
        var playlistWithoutId = Playlist(users: [UserA]);
        playlistWithoutId.Id = "";

        var (collectionIds, playlistUsers) = CleanupTask.BuildTetherExemptions(
            [disabledPlaylist, playlistWithoutId],
            [enabledCollection, disabledCollection, collectionWithoutId]);

        Assert.Equal(new[] { enabledCollection.Id! }, collectionIds);
        Assert.Empty(playlistUsers);
    }

    /// <summary>
    /// The users of an enabled playlist come from its mappings, in either id format; a mapping whose user id does
    /// not parse adds nobody, and an enabled playlist with no usable user still gets an (empty) entry, so its
    /// tethered playlists are reaped for every owner rather than treated as unknown.
    /// </summary>
    [Fact]
    public void Exemptions_EnabledPlaylist_CollectsItsUsersInAnyIdFormat()
    {
        var shared = Playlist(users: []);
        shared.UserPlaylists =
        [
            new SmartPlaylistDto.UserPlaylistMapping { UserId = UserA.ToString("N") },
            new SmartPlaylistDto.UserPlaylistMapping { UserId = UserB.ToString("D").ToUpperInvariant() },
            new SmartPlaylistDto.UserPlaylistMapping { UserId = "not-a-user" },
        ];
        var nobody = Playlist(users: []);
        nobody.UserPlaylists = [new SmartPlaylistDto.UserPlaylistMapping { UserId = "" }];

        var (_, playlistUsers) = CleanupTask.BuildTetherExemptions([shared, nobody], []);

        Assert.Equal(new HashSet<Guid> { UserA, UserB }, playlistUsers[shared.Id!]);
        Assert.Empty(playlistUsers[nobody.Id!]);
    }

    /// <summary>A file written before UserPlaylists existed names its one user in UserId only.</summary>
    [Fact]
    public void Exemptions_LegacySingleUserPlaylist_ExemptsThatUser()
    {
        var legacy = Playlist(users: []);
        legacy.UserPlaylists = null;
        legacy.UserId = UserC.ToString("D");

        var (_, playlistUsers) = CleanupTask.BuildTetherExemptions([legacy], []);

        Assert.Equal(new HashSet<Guid> { UserC }, playlistUsers[legacy.Id!]);
    }

    [Fact]
    public void Exemptions_ListIdsMatchTethersWhateverTheirCase()
    {
        var collection = Collection("Upper");
        var playlist = Playlist(users: [UserA]);
        var (collectionIds, playlistUsers) = CleanupTask.BuildTetherExemptions([playlist], [collection]);

        Assert.Contains(collection.Id!.ToUpperInvariant(), collectionIds);
        Assert.True(playlistUsers.ContainsKey(playlist.Id!.ToUpperInvariant()));
    }

    [Fact]
    public void Orphan_PlaylistIsKeptOnlyForAUserStillOnItsEnabledList()
    {
        var list = Playlist(users: [UserA, UserB]);
        var (collectionIds, playlistUsers) = CleanupTask.BuildTetherExemptions([list], []);

        Assert.False(CleanupTask.IsOrphanedTetheredItem(JellyfinPlaylist(list.Id, UserA), collectionIds, playlistUsers));
        Assert.False(CleanupTask.IsOrphanedTetheredItem(JellyfinPlaylist(list.Id, UserB), collectionIds, playlistUsers));

        // A user taken off a still-enabled list leaves a playlist behind that nothing refreshes any more.
        Assert.True(CleanupTask.IsOrphanedTetheredItem(JellyfinPlaylist(list.Id, UserC), collectionIds, playlistUsers));
    }

    [Fact]
    public void Orphan_TetherToAListThatIsGoneOrDisabled_IsOrphaned()
    {
        var disabledPlaylist = Playlist(enabled: false, users: [UserA]);
        var disabledCollection = Collection("Off", enabled: false);
        var (collectionIds, playlistUsers) = CleanupTask.BuildTetherExemptions([disabledPlaylist], [disabledCollection]);

        Assert.True(CleanupTask.IsOrphanedTetheredItem(JellyfinPlaylist(disabledPlaylist.Id, UserA), collectionIds, playlistUsers));
        Assert.True(CleanupTask.IsOrphanedTetheredItem(JellyfinCollection(disabledCollection.Id), collectionIds, playlistUsers));
        Assert.True(CleanupTask.IsOrphanedTetheredItem(JellyfinPlaylist(Guid.NewGuid().ToString(), UserA), collectionIds, playlistUsers));
        Assert.True(CleanupTask.IsOrphanedTetheredItem(JellyfinCollection(Guid.NewGuid().ToString()), collectionIds, playlistUsers));
    }

    /// <summary>
    /// The exemption is kind-aware: a playlist tethered to an enabled COLLECTION's id is not that collection's,
    /// and the other way round.
    /// </summary>
    [Fact]
    public void Orphan_TetherToAListOfTheOtherKind_IsOrphaned()
    {
        var playlist = Playlist(users: [UserA]);
        var collection = Collection("Both");
        var (collectionIds, playlistUsers) = CleanupTask.BuildTetherExemptions([playlist], [collection]);

        Assert.True(CleanupTask.IsOrphanedTetheredItem(JellyfinPlaylist(collection.Id, UserA), collectionIds, playlistUsers));
        Assert.True(CleanupTask.IsOrphanedTetheredItem(JellyfinCollection(playlist.Id), collectionIds, playlistUsers));
        Assert.False(CleanupTask.IsOrphanedTetheredItem(JellyfinCollection(collection.Id), collectionIds, playlistUsers));
    }

    /// <summary>
    /// Only the plugin writes this provider id, so a value no list holds (here one that is not even a GUID) can
    /// only be a leftover. An item without the tether, or with an empty one, is never the plugin's to delete, and
    /// neither is any item that is not a playlist or collection.
    /// </summary>
    [Fact]
    public void Orphan_UntetheredOrForeignItems_AreNeverOrphans_GarbageTethersAre()
    {
        var (collectionIds, playlistUsers) = CleanupTask.BuildTetherExemptions([], []);

        Assert.False(CleanupTask.IsOrphanedTetheredItem(JellyfinPlaylist(null, UserA), collectionIds, playlistUsers));
        Assert.False(CleanupTask.IsOrphanedTetheredItem(JellyfinCollection(null), collectionIds, playlistUsers));

        var emptyTether = JellyfinPlaylist(null, UserA);
        emptyTether.ProviderIds[ProviderKeys.SmartLists] = string.Empty;
        Assert.False(CleanupTask.IsOrphanedTetheredItem(emptyTether, collectionIds, playlistUsers));

        var movie = new Movie { Id = Guid.NewGuid(), Name = "Tethered movie" };
        movie.SetProviderId(ProviderKeys.SmartLists, Guid.NewGuid().ToString());
        Assert.False(CleanupTask.IsOrphanedTetheredItem(movie, collectionIds, playlistUsers));

        Assert.True(CleanupTask.IsOrphanedTetheredItem(JellyfinPlaylist("not-a-guid", UserA), collectionIds, playlistUsers));
        Assert.True(CleanupTask.IsOrphanedTetheredItem(JellyfinCollection("not-a-guid"), collectionIds, playlistUsers));
    }

    // ---- The whole task ----------------------------------------------------------------------------------

    [Fact]
    public async Task Sweep_DeletesOnlyOrphans_WithTheirFiles_AndForgetsTheirStoredIds()
    {
        var live = await _playlists.SaveAsync(Playlist(users: [UserA, UserB]));
        var disabled = await _playlists.SaveAsync(Playlist(enabled: false, users: [UserA]));
        var liveCollection = await _collections.SaveAsync(Collection("Live"));
        var disabledCollection = await _collections.SaveAsync(Collection("Disabled", enabled: false));

        var keptA = JellyfinPlaylist(live.Id, UserA);
        var keptB = JellyfinPlaylist(live.Id, UserB);
        var removedUser = JellyfinPlaylist(live.Id, UserC);
        var ofDisabled = JellyfinPlaylist(disabled.Id, UserA);
        var ofDeleted = JellyfinPlaylist(Guid.NewGuid().ToString(), UserA);
        var keptCollection = JellyfinCollection(liveCollection.Id);
        var ofDisabledCollection = JellyfinCollection(disabledCollection.Id);
        var untethered = JellyfinPlaylist(null, UserA);
        _library.Items.AddRange([keptA, keptB, removedUser, ofDisabled, ofDeleted, keptCollection, ofDisabledCollection, untethered]);

        // The disabled lists still record the Jellyfin items the sweep is about to delete.
        await _playlists.UpdateAsync(Guid.Parse(disabled.Id!), p => p.UserPlaylists![0].JellyfinPlaylistId = ofDisabled.Id.ToString("N"));
        await _playlists.UpdateAsync(Guid.Parse(live.Id!), p => p.UserPlaylists![1].JellyfinPlaylistId = keptB.Id.ToString("N"));
        await _collections.UpdateAsync(Guid.Parse(disabledCollection.Id!), c => c.JellyfinCollectionId = ofDisabledCollection.Id.ToString());

        await _task.ExecuteAsync(new Progress<double>(), CancellationToken.None);

        Assert.Equal(
            new BaseItem[] { removedUser, ofDisabled, ofDeleted, ofDisabledCollection }.Select(i => i.Id).Order(),
            _library.Deleted.Select(d => d.Item.Id).Order());
        Assert.All(_library.Deleted, d => Assert.True(d.Options.DeleteFileLocation));

        // Ids of deleted items are forgotten; the id of a kept item stays.
        Assert.Null((await _playlists.GetByIdAsync(Guid.Parse(disabled.Id!)))!.UserPlaylists![0].JellyfinPlaylistId);
        Assert.Null((await _collections.GetByIdAsync(Guid.Parse(disabledCollection.Id!)))!.JellyfinCollectionId);
        Assert.Equal(keptB.Id.ToString("N"), (await _playlists.GetByIdAsync(Guid.Parse(live.Id!)))!.UserPlaylists![1].JellyfinPlaylistId);

        // The query asks the database for tethered playlists and collections only.
        Assert.Equal([BaseItemKind.Playlist, BaseItemKind.BoxSet], _library.Query!.IncludeItemTypes);
        Assert.True(_library.Query.HasAnyProviderId!.ContainsKey(ProviderKeys.SmartLists));
    }

    /// <summary>
    /// A list file that fails to load is indistinguishable from a deleted list, so one unreadable config.json
    /// stops the sweep before it deletes anything.
    /// </summary>
    [Fact]
    public async Task Sweep_AnyListFileThatFailsToLoad_DeletesNothing()
    {
        _data.Write("smartlists/" + Guid.NewGuid() + "/config.json", "{ \"Type\": \"Playlist\", \"Name\": ");
        _library.Items.Add(JellyfinPlaylist(Guid.NewGuid().ToString(), UserA));

        await _task.ExecuteAsync(new Progress<double>(), CancellationToken.None);

        Assert.Empty(_library.Deleted);
        Assert.Null(_library.Query);
    }

    /// <summary>
    /// Jellyfin sometimes stores DateCreated as local wall-clock time, so anything created within 40 hours may be a
    /// list being built by a concurrent refresh; it is left for a later run.
    /// </summary>
    [Fact]
    public async Task Sweep_RecentlyCreatedOrphan_IsLeftForALaterRun()
    {
        var recent = JellyfinPlaylist(Guid.NewGuid().ToString(), UserA, created: DateTime.UtcNow.AddHours(-39));
        var old = JellyfinPlaylist(Guid.NewGuid().ToString(), UserA, created: DateTime.UtcNow.AddHours(-41));
        _library.Items.AddRange([recent, old]);

        await _task.ExecuteAsync(new Progress<double>(), CancellationToken.None);

        Assert.Equal([old.Id], _library.Deleted.Select(d => d.Item.Id));
    }

    /// <summary>The store is read again just before deleting, so a list enabled meanwhile keeps its items.</summary>
    [Fact]
    public async Task Sweep_ListEnabledWhileTheSweepRuns_KeepsItsItems()
    {
        var list = await _playlists.SaveAsync(Playlist(enabled: false, users: [UserA]));
        var item = JellyfinPlaylist(list.Id, UserA);
        var other = JellyfinPlaylist(Guid.NewGuid().ToString(), UserA);
        _library.Items.AddRange([item, other]);
        _library.OnQuery = () => _playlists.UpdateAsync(Guid.Parse(list.Id!), p => p.Enabled = true).GetAwaiter().GetResult();

        await _task.ExecuteAsync(new Progress<double>(), CancellationToken.None);

        Assert.Equal([other.Id], _library.Deleted.Select(d => d.Item.Id));
    }

    [Fact]
    public async Task Sweep_AFailedDeletion_DoesNotStopTheRest_AndKeepsThatStoredId()
    {
        var first = await _playlists.SaveAsync(Playlist(enabled: false, users: [UserA]));
        var second = await _playlists.SaveAsync(Playlist(enabled: false, users: [UserA]));
        var locked = JellyfinPlaylist(first.Id, UserA);
        var deletable = JellyfinPlaylist(second.Id, UserA);
        await _playlists.UpdateAsync(Guid.Parse(first.Id!), p => p.UserPlaylists![0].JellyfinPlaylistId = locked.Id.ToString());
        await _playlists.UpdateAsync(Guid.Parse(second.Id!), p => p.UserPlaylists![0].JellyfinPlaylistId = deletable.Id.ToString());
        _library.Items.AddRange([locked, deletable]);
        _library.FailingDeletes.Add(locked.Id);

        await _task.ExecuteAsync(new Progress<double>(), CancellationToken.None);

        Assert.Equal([deletable.Id], _library.Deleted.Select(d => d.Item.Id));
        Assert.Equal(locked.Id.ToString(), (await _playlists.GetByIdAsync(Guid.Parse(first.Id!)))!.UserPlaylists![0].JellyfinPlaylistId);
        Assert.Null((await _playlists.GetByIdAsync(Guid.Parse(second.Id!)))!.UserPlaylists![0].JellyfinPlaylistId);
    }

    /// <summary>
    /// A playlist file in the shape older versions wrote - one user in UserId and the Jellyfin id in the top-level
    /// JellyfinPlaylistId - is still exempt for that user, and still has a deleted item's id cleared.
    /// </summary>
    [Fact]
    public async Task Sweep_LegacySingleUserFile_IsReadTheOldWay()
    {
        var enabledId = Guid.NewGuid().ToString();
        var disabledId = Guid.NewGuid().ToString();
        var kept = JellyfinPlaylist(enabledId, UserA);
        var swept = JellyfinPlaylist(disabledId, UserA);
        _data.Write("smartlists/" + enabledId + "/config.json", LegacyPlaylistJson(enabledId, enabled: true, UserA, kept.Id));
        _data.Write("smartlists/" + disabledId + "/config.json", LegacyPlaylistJson(disabledId, enabled: false, UserA, swept.Id));
        _library.Items.AddRange([kept, swept]);

        await _task.ExecuteAsync(new Progress<double>(), CancellationToken.None);

        Assert.Equal([swept.Id], _library.Deleted.Select(d => d.Item.Id));
        var reloaded = (await _playlists.GetByIdAsync(Guid.Parse(disabledId)))!;
        Assert.Null(reloaded.JellyfinPlaylistId);
        Assert.All(reloaded.UserPlaylists ?? [], mapping => Assert.Null(mapping.JellyfinPlaylistId));
    }

    /// <summary>
    /// A list folder without config.json is an orphan and goes, images and all. A folder with config.json stays even
    /// if no list in the snapshot has its id (it may be a list created after the snapshot), and so does anything that
    /// is not a list folder.
    /// </summary>
    [Fact]
    public async Task FolderSweep_RemovesListFoldersWithoutConfig_Only()
    {
        var orphan = Guid.NewGuid().ToString();
        var listed = Guid.NewGuid().ToString();
        _data.Write("smartlists/" + orphan + "/primary.png", "image");
        _data.Write("smartlists/" + listed + "/config.json", PlaylistJson(listed));
        _data.Write("smartlists/backups/smartlists_backup_20240101_000000.zip", "zip");
        _data.Write("smartlists/not-a-list/keep.txt", "keep");
        _data.Write("smartlists/" + Guid.NewGuid() + ".json", PlaylistJson(Guid.NewGuid().ToString()));

        await _task.ExecuteAsync(new Progress<double>(), CancellationToken.None);

        Assert.False(Directory.Exists(Path.Combine(_data.SmartListsPath, orphan)));
        Assert.True(File.Exists(Path.Combine(_data.SmartListsPath, listed, "config.json")));
        Assert.True(Directory.Exists(Path.Combine(_data.SmartListsPath, "backups")));
        Assert.True(Directory.Exists(Path.Combine(_data.SmartListsPath, "not-a-list")));
        Assert.Single(Directory.GetFiles(_data.SmartListsPath, "*.json"));
    }

    /// <summary>
    /// The pre-migration images folder goes only once nothing but system clutter (.DS_Store, Thumbs.db) is left:
    /// an image that was never migrated keeps its folder and the images folder.
    /// </summary>
    [Fact]
    public async Task LegacyImagesFolder_IsRemovedOnlyWhenNothingButClutterIsLeft()
    {
        var emptied = Guid.NewGuid().ToString();
        var unmigrated = Guid.NewGuid().ToString();
        _data.Write("smartlists/images/" + emptied + "/.DS_Store", "");
        _data.Write("smartlists/images/" + unmigrated + "/primary.jpg", "image");

        await _task.ExecuteAsync(new Progress<double>(), CancellationToken.None);

        Assert.False(Directory.Exists(Path.Combine(_data.SmartListsPath, "images", emptied)));
        Assert.True(File.Exists(Path.Combine(_data.SmartListsPath, "images", unmigrated, "primary.jpg")));

        File.Delete(Path.Combine(_data.SmartListsPath, "images", unmigrated, "primary.jpg"));
        _data.Write("smartlists/images/Thumbs.db", "");

        await _task.ExecuteAsync(new Progress<double>(), CancellationToken.None);

        Assert.False(Directory.Exists(Path.Combine(_data.SmartListsPath, "images")));
    }

    [Fact]
    public async Task Run_ReportsCompletion()
    {
        // The folder phase reports through a Progress<T>, which posts from the thread pool, so only the final,
        // synchronous 100 is certain to have arrived when the task returns.
        var reported = new System.Collections.Concurrent.ConcurrentQueue<double>();
        await _task.ExecuteAsync(new SyncProgress(reported.Enqueue), CancellationToken.None);

        Assert.Contains(100d, reported);
        Assert.Equal("SmartListsCleanup", _task.Key);
        var trigger = Assert.Single(_task.GetDefaultTriggers());
        Assert.Equal(DayOfWeek.Sunday, trigger.DayOfWeek);
        Assert.Equal(TimeSpan.FromHours(4).Ticks, trigger.TimeOfDayTicks);
    }

    // ---- Builders ----------------------------------------------------------------------------------------

    private static SmartPlaylistDto Playlist(bool enabled = true, Guid[]? users = null) => new()
    {
        Id = Guid.NewGuid().ToString(),
        Name = "Playlist",
        Enabled = enabled,
        MediaTypes = [MediaTypes.Movie],
        UserPlaylists = [.. (users ?? []).Select(u => new SmartPlaylistDto.UserPlaylistMapping { UserId = u.ToString("N") })],
    };

    private static SmartCollectionDto Collection(string name, bool enabled = true) => new()
    {
        Id = Guid.NewGuid().ToString(),
        Name = name,
        Enabled = enabled,
        MediaTypes = [MediaTypes.Movie],
        UserId = UserA.ToString("N"),
    };

    private static Playlist JellyfinPlaylist(string? tether, Guid owner, DateTime? created = null)
    {
        var playlist = new Playlist { Id = Guid.NewGuid(), Name = "Jellyfin playlist", OwnerUserId = owner, DateCreated = created ?? LongAgo };
        if (tether != null)
        {
            playlist.SetProviderId(ProviderKeys.SmartLists, tether);
        }

        return playlist;
    }

    private static BoxSet JellyfinCollection(string? tether)
    {
        var boxSet = new BoxSet { Id = Guid.NewGuid(), Name = "Jellyfin collection", DateCreated = LongAgo };
        if (tether != null)
        {
            boxSet.SetProviderId(ProviderKeys.SmartLists, tether);
        }

        return boxSet;
    }

    private static string PlaylistJson(string id)
        => "{ \"Type\": \"Playlist\", \"Id\": \"" + id + "\", \"Name\": \"On disk\", \"MediaTypes\": [\"Movie\"] }";

    private static string LegacyPlaylistJson(string id, bool enabled, Guid user, Guid jellyfinId)
        => "{ \"Id\": \"" + id + "\", \"Name\": \"Old\", \"Enabled\": " + (enabled ? "true" : "false")
            + ", \"UserId\": \"" + user.ToString("D") + "\", \"JellyfinPlaylistId\": \"" + jellyfinId.ToString("N")
            + "\", \"MediaTypes\": [\"Movie\"] }";

    /// <summary>Reports synchronously, unlike <see cref="Progress{T}"/>, which posts to the thread pool.</summary>
    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    /// <summary>
    /// The library manager as the sweep sees it: <c>GetItemsResult</c> returns <see cref="Items"/> regardless of the
    /// query (the sweep's own tether filter must do the narrowing), <c>DeleteItem</c> records the call. Anything else
    /// throws.
    /// </summary>
    public class SweepLibraryManager : DispatchProxy
    {
        public List<BaseItem> Items { get; } = [];

        public List<(BaseItem Item, DeleteOptions Options)> Deleted { get; } = [];

        public HashSet<Guid> FailingDeletes { get; } = [];

        public InternalItemsQuery? Query { get; private set; }

        public Action? OnQuery { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "GetItemsResult" && args is [InternalItemsQuery query])
            {
                Query = query;
                OnQuery?.Invoke();
                return new QueryResult<BaseItem>([.. Items]);
            }

            if (targetMethod?.Name == "DeleteItem" && args is [BaseItem item, DeleteOptions options, ..])
            {
                if (FailingDeletes.Contains(item.Id))
                {
                    throw new IOException("The item's folder is locked.");
                }

                Deleted.Add((item, options));
                return null;
            }

            throw new NotSupportedException($"ILibraryManager.{targetMethod?.Name} is not stubbed.");
        }
    }
}
