using Jellyfin.Plugin.SmartLists.Core.Constants;
using System.IO.Compression;
using System.Text;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.SmartLists.Api.Controllers;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.SmartLists.Tests.Api.Controllers;

/// <summary>
/// Restoring lists from an uploaded backup on the admin page. The conventions pinned, from the controller:
/// <list type="bullet">
/// <item>A backup holds a folder per list (<c>{id}/config.json</c> next to its images) or, from older versions,
/// a flat <c>{id}.json</c> per list. Its config's <c>Type</c> says playlist or collection, as a name or a number;
/// a config without one is a playlist.</item>
/// <item>A list whose id is already stored is skipped unless the restore overwrites, and a skipped list is left
/// exactly as it was.</item>
/// <item>A user the backup names who is no longer on the server is replaced by the caller.</item>
/// <item>Nothing in the archive is written outside the restored list's own folder.</item>
/// </list>
/// The backups are built in memory; restoring reaches none of the harness's Jellyfin managers.
/// </summary>
public sealed class SmartListControllerRestoreTests : IDisposable
{
    private readonly ControllerHarness _h = new();
    private readonly User _admin;
    private readonly SmartListController _controller;

    public SmartListControllerRestoreTests()
    {
        _admin = _h.AddUser("admin", canManageCollections: true, isAdmin: true);
        _controller = _h.AdminController(_admin);
    }

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task AFolderPerListBackup_RestoresEachListWithItsImages()
    {
        var playlistId = NewId();
        var collectionId = NewId();
        byte[] cover = [1, 2, 3];
        byte[] backdrop = [4, 5];

        var summary = await RestoreAsync(
            Entry(playlistId + "/config.json", PlaylistJson(playlistId, "Restored playlist", _admin)),
            Entry(playlistId + "/primary.png", cover),
            Entry(collectionId + "/config.json", CollectionJson(collectionId, "Restored collection", _admin)),
            Entry(collectionId + "/backdrop.jpg", backdrop));

        Assert.Equal((1, 1, 2, 0), (Count(summary, "restoredPlaylists"), Count(summary, "restoredCollections"), Count(summary, "restoredImages"), Count(summary, "errors")));
        Assert.Equal("Restored playlist", (await _h.Playlists.GetByIdAsync(Guid.Parse(playlistId)))!.Name);
        Assert.Equal("Restored collection", (await _h.Collections.GetByIdAsync(Guid.Parse(collectionId)))!.Name);
        Assert.Equal(cover, File.ReadAllBytes(Path.Combine(_h.FileSystem.GetSmartListFolderPath(playlistId), "primary.png")));
        Assert.Equal(backdrop, File.ReadAllBytes(Path.Combine(_h.FileSystem.GetSmartListFolderPath(collectionId), "backdrop.jpg")));
    }

    [Fact]
    public async Task AnOldFlatBackup_RestoresEachList()
    {
        var playlistId = NewId();
        var collectionId = NewId();

        var summary = await RestoreAsync(
            Entry(playlistId + ".json", PlaylistJson(playlistId, "Old playlist", _admin)),
            Entry(collectionId + ".json", CollectionJson(collectionId, "Old collection", _admin)));

        Assert.Equal((1, 1), (Count(summary, "restoredPlaylists"), Count(summary, "restoredCollections")));
        Assert.Equal("Old playlist", (await _h.Playlists.GetByIdAsync(Guid.Parse(playlistId)))!.Name);
        Assert.Equal("Old collection", (await _h.Collections.GetByIdAsync(Guid.Parse(collectionId)))!.Name);
    }

    [Theory]
    [InlineData("\"Type\": \"Collection\",", true)]
    [InlineData("\"Type\": \"collection\",", true)]
    [InlineData("\"Type\": 1,", true)]
    [InlineData("\"Type\": \"Playlist\",", false)]
    [InlineData("\"Type\": 0,", false)]
    [InlineData("", false)]
    public async Task TheConfigsType_DecidesWhetherAPlaylistOrACollectionIsRestored(string typeProperty, bool isCollection)
    {
        var id = NewId();
        var json = "{ " + typeProperty + " \"Id\": \"" + id + "\", \"Name\": \"Sniffed\", \"MediaTypes\": [\"Movie\"], "
            + "\"UserId\": \"" + _admin.Id.ToString("N") + "\" }";

        await RestoreAsync(Entry(id + "/config.json", json));

        var guid = Guid.Parse(id);
        Assert.Equal(isCollection, await _h.Collections.GetByIdAsync(guid) != null);
        Assert.Equal(!isCollection, await _h.Playlists.GetByIdAsync(guid) != null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AListThatIsAlreadyStored_IsSkipped_UnlessTheRestoreOverwrites(bool overwrite)
    {
        var playlist = await _h.SeedPlaylistAsync(_admin, p => p.Name = "Current playlist");
        var collection = await _h.SeedCollectionAsync(_admin, c => c.Name = "Current collection");
        await _h.SeedImageAsync(playlist.Id!, "Primary");
        var playlistBefore = _h.FolderSnapshot(playlist.Id!);
        var collectionBefore = _h.FolderSnapshot(collection.Id!);

        var summary = await RestoreAsync(
            overwrite,
            Entry(playlist.Id + "/config.json", PlaylistJson(playlist.Id!, "From backup", _admin)),
            Entry(collection.Id + "/config.json", CollectionJson(collection.Id!, "From backup too", _admin)),
            Entry(playlist.Id + "/primary.png", [9, 9, 9]));

        if (overwrite)
        {
            Assert.Equal((2, 0), (Count(summary, "overwritten"), Count(summary, "skipped")));
            Assert.Equal("From backup", (await _h.Playlists.GetByIdAsync(Guid.Parse(playlist.Id!)))!.Name);
            Assert.Equal("From backup too", (await _h.Collections.GetByIdAsync(Guid.Parse(collection.Id!)))!.Name);
        }
        else
        {
            Assert.Equal((0, 2), (Count(summary, "overwritten"), Count(summary, "skipped")));
            Assert.Equal(playlistBefore, _h.FolderSnapshot(playlist.Id!));
            Assert.Equal(collectionBefore, _h.FolderSnapshot(collection.Id!));
        }
    }

    [Fact]
    public async Task UsersWhoAreNoLongerOnTheServer_AreReplacedByTheCaller()
    {
        var member = _h.AddUser("member");
        var gone = Guid.NewGuid().ToString("N");
        var sharedId = NewId();
        var orphanId = NewId();
        var collectionId = NewId();
        var shared = new SmartPlaylistDto
        {
            Id = sharedId,
            Name = "Shared",
            MediaTypes = [MediaTypes.Movie],
            UserPlaylists = [new() { UserId = gone, JellyfinPlaylistId = NewId() }, new() { UserId = member.Id.ToString("N") }],
        };
        var orphan = new SmartPlaylistDto { Id = orphanId, Name = "Orphan", MediaTypes = [MediaTypes.Movie], UserId = gone };
        var collection = new SmartCollectionDto { Id = collectionId, Name = "Orphan collection", MediaTypes = [MediaTypes.Movie], UserId = gone };

        var summary = await RestoreAsync(
            Entry(sharedId + "/config.json", Json(shared)),
            Entry(orphanId + "/config.json", Json(orphan)),
            Entry(collectionId + "/config.json", Json(collection)));

        Assert.Equal(0, Count(summary, "errors"));
        var restoredShared = (await _h.Playlists.GetByIdAsync(Guid.Parse(sharedId)))!;
        Assert.Equal(
            new (Guid, string?)[] { (_admin.Id, null), (member.Id, null) },
            restoredShared.UserPlaylists!.Select(m => (Guid.Parse(m.UserId!), m.JellyfinPlaylistId)).ToArray());
        Assert.Equal(_admin.Id, Guid.Parse(Assert.Single((await _h.Playlists.GetByIdAsync(Guid.Parse(orphanId)))!.UserPlaylists!).UserId!));
        Assert.Equal(_admin.Id, Guid.Parse((await _h.Collections.GetByIdAsync(Guid.Parse(collectionId)))!.UserId!));
    }

    /// <summary>Whether listed users may manage a shared playlist is restored as backed up, no value included.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASharedPlaylist_IsRestoredWithItsListedUsersCanManage(bool? value)
    {
        var member = _h.AddUser("member");
        var id = NewId();
        var shared = new SmartPlaylistDto
        {
            Id = id,
            Name = "Shared",
            MediaTypes = [MediaTypes.Movie],
            UserPlaylists = [new() { UserId = _admin.Id.ToString("N") }, new() { UserId = member.Id.ToString("N") }],
            ListedUsersCanManage = value,
        };

        await RestoreAsync(Entry(id + "/config.json", Json(shared)));

        Assert.Equal(value, (await _h.Playlists.GetByIdAsync(Guid.Parse(id)))!.ListedUsersCanManage);
    }

    /// <summary>
    /// A shared playlist switched on whose other user is gone is restored for the caller alone, and the option, which
    /// only applies to several users, does not come back with it.
    /// </summary>
    [Fact]
    public async Task ASharedPlaylistSwitchedOn_RestoredForOneUser_IsNotOn()
    {
        var id = NewId();
        var shared = new SmartPlaylistDto
        {
            Id = id,
            Name = "Shared",
            MediaTypes = [MediaTypes.Movie],
            UserPlaylists = [new() { UserId = Guid.NewGuid().ToString("N") }, new() { UserId = _admin.Id.ToString("N") }],
            ListedUsersCanManage = true,
        };

        await RestoreAsync(Entry(id + "/config.json", Json(shared)));

        var restored = (await _h.Playlists.GetByIdAsync(Guid.Parse(id)))!;
        Assert.Equal(_admin.Id, Guid.Parse(Assert.Single(restored.UserPlaylists!).UserId!));
        Assert.NotEqual(true, restored.ListedUsersCanManage);
    }

    [Fact]
    public async Task EntriesThatTryToLeaveTheListsFolder_AreWrittenInsideIt_OrNotAtAll()
    {
        var id = NewId();
        var tag = Guid.NewGuid().ToString("N")[..8];
        var badId = NewId();
        var folder = _h.FileSystem.GetSmartListFolderPath(id);

        var summary = await RestoreAsync(
            Entry(id + "/config.json", PlaylistJson(id, "Target", _admin)),
            Entry(id + "/../../up-" + tag + ".png", [1]),
            Entry(id + "/sub/../../../deeper-" + tag + ".png", [2]),
            Entry("../outside-" + tag + ".png", [3]),
            Entry("/rooted-" + tag + ".png", [4]),
            Entry(badId + "/config.json", "{ \"Id\": \"../../escaped-" + tag + "\", \"Name\": \"Bad id\", \"UserId\": \"" + _admin.Id.ToString("N") + "\" }"));

        // The two entries under the list's folder land in it, by file name only; the others are ignored
        Assert.Equal(2, Count(summary, "restoredImages"));
        Assert.Equal(1, Count(summary, "errors"));
        Assert.True(File.Exists(Path.Combine(folder, "up-" + tag + ".png")));
        Assert.True(File.Exists(Path.Combine(folder, "deeper-" + tag + ".png")));
        var everyFileWritten = Directory.GetFiles(_h.DataPath, "*", SearchOption.AllDirectories);
        Assert.All(everyFileWritten, file => Assert.StartsWith(folder + Path.DirectorySeparatorChar, file));
        var tempRoot = Path.GetDirectoryName(_h.DataPath)!;
        foreach (var name in new[] { "up-", "deeper-", "outside-", "rooted-" })
        {
            Assert.False(File.Exists(Path.Combine(tempRoot, name + tag + ".png")), name + " escaped to the temp folder");
        }

        Assert.False(Directory.Exists(Path.Combine(tempRoot, "escaped-" + tag)));
    }

    // ----- Helpers -----

    private Task<object> RestoreAsync(params (string Path, byte[] Content)[] entries) => RestoreAsync(false, entries);

    private async Task<object> RestoreAsync(bool overwrite, params (string Path, byte[] Content)[] entries)
    {
        var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in entries)
            {
                using var stream = archive.CreateEntry(path).Open();
                stream.Write(content);
            }
        }

        zip.Position = 0;
        var file = new FormFile(zip, 0, zip.Length, "file", "backup.zip") { Headers = new HeaderDictionary(), ContentType = "application/zip" };
        return Assert.IsType<OkObjectResult>(await _controller.RestoreFromUpload(file, overwrite)).Value!;
    }

    private static (string, byte[]) Entry(string path, string content) => (path, Encoding.UTF8.GetBytes(content));

    private static (string, byte[]) Entry(string path, byte[] content) => (path, content);

    private static string NewId() => Guid.NewGuid().ToString("D");

    private static string Json(SmartListDto list)
        => System.Text.Json.JsonSerializer.Serialize(list, list.GetType(), Jellyfin.Plugin.SmartLists.Services.Shared.SmartListFileSystem.SharedJsonOptions);

    private static string PlaylistJson(string id, string name, User user)
        => Json(new SmartPlaylistDto { Id = id, Name = name, MediaTypes = [MediaTypes.Movie], UserPlaylists = [new() { UserId = user.Id.ToString("N") }] });

    private static string CollectionJson(string id, string name, User owner)
        => Json(new SmartCollectionDto { Id = id, Name = name, MediaTypes = [MediaTypes.Movie], UserId = owner.Id.ToString("N") });

    private static int Count(object summary, string property)
        => (int)(summary.GetType().GetProperty(property) ?? throw new InvalidOperationException("No " + property + " in the summary")).GetValue(summary)!;
}
