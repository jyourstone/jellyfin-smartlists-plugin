using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.SmartLists.Api.Controllers;
using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.Enums;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.SmartLists.Tests.Api.Controllers;

/// <summary>
/// What the admin page API stores and queues when it creates, edits, deletes, turns on or off, or converts a
/// list. The conventions pinned, from the controller:
/// <list type="bullet">
/// <item>A playlist is for the users the admin lists: stored in "N" format, each once, at least one. An
/// all-users playlist is stored with every server user. An edit that lists no users keeps the stored ones.</item>
/// <item>Whether the listed users may manage a playlist from the user page is what the body says, and never on for
/// one user or all users; a body that says nothing leaves a new playlist off and an edit as stored. Off and no
/// value mean the same.</item>
/// <item>A user who stays on a playlist keeps their Jellyfin playlist id; a user taken off loses the mapping.</item>
/// <item>A collection's owner is the one the body names, else the caller; an edit that names none keeps it.</item>
/// <item>An edit owns the name, rules and users. The custom images, creation date and statistics are the
/// stored list's, whatever the body says.</item>
/// <item>A conversion keeps the list's id, its uploaded images and their record, and its creation date.</item>
/// <item>An enabled list is queued for one refresh when it is created, edited, turned on or converted; a disabled
/// one is not. A refused request leaves the list's folder exactly as it was and queues nothing.</item>
/// </list>
/// Lists are seeded without Jellyfin ids (or, for users who stay, with ids nothing looks up), so no path reaches
/// the harness's managers. The "keep the Jellyfin collection" delete is left out: it always sweeps the library.
/// </summary>
public sealed class SmartListControllerWriteTests : IDisposable
{
    private readonly ControllerHarness _h = new();
    private readonly User _admin;
    private readonly SmartListController _controller;

    public SmartListControllerWriteTests()
    {
        _admin = _h.AddUser("admin", canManageCollections: true, isAdmin: true);
        _controller = _h.AdminController(_admin);
    }

    public void Dispose() => _h.Dispose();

    // ----- Create -----

    [Fact]
    public async Task CreatingAPlaylist_StoresItsUsersNormalizedAndOnce_AndQueuesOneRefresh()
    {
        var a = _h.AddUser("a");
        var b = _h.AddUser("b");
        var body = Playlist("Shared");
        body.Public = true;
        body.UserPlaylists =
        [
            new() { UserId = a.Id.ToString("D").ToUpperInvariant() },
            ControllerHarness.Mapping(b),
            ControllerHarness.Mapping(a),
        ];

        var created = Assert.IsType<CreatedAtActionResult>((await _controller.CreateSmartList(body)).Result);

        var id = Assert.IsAssignableFrom<SmartListDto>(created.Value).Id!;
        var stored = await _h.StoredPlaylistAsync(id);
        Assert.Equal(new string?[] { Extraction.Key(a), Extraction.Key(b) }, ControllerHarness.UserIds(stored));
        Assert.False(stored.Public, "A playlist for several users must be private");
        var queued = Assert.Single(_h.QueuedRefreshes());
        Assert.Equal((id, SmartListType.Playlist, RefreshOperationType.Create), (queued.ListId, queued.ListType, queued.OperationType));
    }

    [Fact]
    public async Task CreatingAnAllUsersPlaylist_StoresEveryServerUser()
    {
        var a = _h.AddUser("a");
        var b = _h.AddUser("b");
        var body = Playlist("Everyone");
        body.AllUsers = true;
        body.UserPlaylists = [ControllerHarness.Mapping(a)];

        var created = Assert.IsType<CreatedAtActionResult>((await _controller.CreateSmartList(body)).Result);

        var stored = await _h.StoredPlaylistAsync(Assert.IsAssignableFrom<SmartListDto>(created.Value).Id!);
        Assert.True(stored.AllUsers);
        Assert.Equal(new string?[] { Extraction.Key(_admin), Extraction.Key(a), Extraction.Key(b) }.Order(), ControllerHarness.UserIds(stored).Order());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task CreatingAPlaylist_WithoutAValidUser_IsRefused_AndStoresNothing(string? userId)
    {
        var body = Playlist("Nobody's");
        body.UserPlaylists = userId == null ? [] : [new() { UserId = userId }];

        var result = Assert.IsType<BadRequestObjectResult>((await _controller.CreateSmartList(body)).Result);

        Assert.Contains("user", Detail(result), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await _h.Playlists.GetAllAsync());
        Assert.Empty(_h.QueuedRefreshes());
    }

    [Fact]
    public async Task CreatingADisabledList_OrDeferringItsRefresh_QueuesNothing()
    {
        var disabled = Playlist("Off");
        disabled.Enabled = false;
        disabled.UserPlaylists = [ControllerHarness.Mapping(_admin)];
        var deferred = Collection("Images first");

        Assert.IsType<CreatedAtActionResult>((await _controller.CreateSmartList(disabled)).Result);
        Assert.IsType<CreatedAtActionResult>((await _controller.CreateSmartList(deferred, skipRefresh: true)).Result);

        Assert.Single(await _h.Playlists.GetAllAsync());
        Assert.Single(await _h.Collections.GetAllAsync());
        Assert.Empty(_h.QueuedRefreshes());
    }

    [Fact]
    public async Task CreatingACollection_IsOwnedByTheUserTheBodyNames_ElseByTheCaller()
    {
        var other = _h.AddUser("other");
        var named = Collection("Named owner");
        named.UserId = other.Id.ToString("D");
        var unnamed = Collection("No owner");

        var namedId = CreatedId(await _controller.CreateSmartList(named));
        var unnamedId = CreatedId(await _controller.CreateSmartList(unnamed));

        Assert.Equal(Extraction.Key(other), (await StoredCollectionAsync(namedId)).UserId);
        Assert.Equal(Extraction.Key(_admin), (await StoredCollectionAsync(unnamedId)).UserId);
        Assert.Equal(
            new[] { (namedId, SmartListType.Collection), (unnamedId, SmartListType.Collection) }.Order(),
            _h.QueuedRefreshes().Select(q => (q.ListId, q.ListType)).Order());
    }

    [Fact]
    public async Task CreatingACollection_WithAnotherCollectionsName_IsRefused()
    {
        await _h.SeedCollectionAsync(_admin, c => c.Name = "Taken");

        Assert.IsType<BadRequestObjectResult>((await _controller.CreateSmartList(Collection("taken"))).Result);

        Assert.Single(await _h.Collections.GetAllAsync());
        Assert.Empty(_h.QueuedRefreshes());
    }

    // ----- Edit -----

    [Fact]
    public async Task EditingAPlaylist_StoresItsNameAndRules_AndKeepsWhatTheEditDoesNotOwn()
    {
        var a = _h.AddUser("a");
        var created = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var jellyfinId = Guid.NewGuid().ToString("N");
        var playlist = await _h.SeedPlaylistAsync(a, p =>
        {
            p.UserPlaylists = [ControllerHarness.Mapping(a, jellyfinId)];
            p.DateCreated = created;
            p.ItemCount = 12;
        });
        await _h.SeedImageAsync(playlist.Id!, "Primary");
        var imagesBefore = await StoredImagesAsync(playlist.Id!);
        var body = Playlist("Renamed", playlist.Id);
        body.UserPlaylists = [ControllerHarness.Mapping(a)];
        body.ExpressionSets = [new ExpressionSet { Expressions = [new Expression("Genres", "Contains", "Drama")] }];
        body.DateCreated = DateTime.UtcNow;
        body.CustomImages = new Dictionary<string, string> { ["Backdrop"] = "backdrop.png" };

        Assert.IsType<OkObjectResult>((await _controller.UpdateSmartList(playlist.Id!, body)).Result);

        var stored = await _h.StoredPlaylistAsync(playlist.Id!);
        Assert.Equal("Renamed", stored.Name);
        Assert.Equal("Drama", Assert.Single(Assert.Single(stored.ExpressionSets).Expressions!).TargetValue);
        Assert.Equal(jellyfinId, Assert.Single(stored.UserPlaylists!).JellyfinPlaylistId);
        Assert.Equal(created, stored.DateCreated);
        Assert.Equal(12, stored.ItemCount);
        Assert.Equal(imagesBefore, await StoredImagesAsync(playlist.Id!));
        var queued = Assert.Single(_h.QueuedRefreshes());
        Assert.Equal((playlist.Id, RefreshOperationType.Edit), (queued.ListId, queued.OperationType));
    }

    [Fact]
    public async Task EditingAPlaylistsUsers_KeepsTheJellyfinIdsOfUsersWhoStay_AndDropsTheOthers()
    {
        var leaving = _h.AddUser("leaving");
        var staying = _h.AddUser("staying");
        var joining = _h.AddUser("joining");
        var stayingId = Guid.NewGuid().ToString("N");
        var playlist = await _h.SeedPlaylistAsync(leaving, p => p.UserPlaylists = [ControllerHarness.Mapping(leaving), ControllerHarness.Mapping(staying, stayingId)]);
        var body = Playlist(playlist.Name, playlist.Id);
        body.UserPlaylists = [ControllerHarness.Mapping(staying), ControllerHarness.Mapping(joining), new() { UserId = joining.Id.ToString("D") }];

        Assert.IsType<OkObjectResult>((await _controller.UpdateSmartList(playlist.Id!, body)).Result);

        var stored = await _h.StoredPlaylistAsync(playlist.Id!);
        Assert.Equal(new (string?, string?)[] { (Extraction.Key(staying), stayingId), (Extraction.Key(joining), null) }, ControllerHarness.Mappings(stored));
        Assert.Equal(playlist.Id, Assert.Single(_h.QueuedRefreshes()).ListId);
    }

    [Fact]
    public async Task EditingAPlaylist_WithoutUsers_KeepsTheStoredUsers()
    {
        var a = _h.AddUser("a");
        var b = _h.AddUser("b");
        var bId = Guid.NewGuid().ToString("N");
        var playlist = await _h.SeedPlaylistAsync(a, p => p.UserPlaylists = [ControllerHarness.Mapping(a), ControllerHarness.Mapping(b, bId)]);

        Assert.IsType<OkObjectResult>((await _controller.UpdateSmartList(playlist.Id!, Playlist("Renamed", playlist.Id))).Result);

        Assert.Equal(new (string?, string?)[] { (Extraction.Key(a), null), (Extraction.Key(b), bId) }, ControllerHarness.Mappings(await _h.StoredPlaylistAsync(playlist.Id!)));
    }

    [Fact]
    public async Task SwitchingAPlaylistToAllUsers_StoresEveryServerUser_AndKeepsTheirJellyfinIds()
    {
        var a = _h.AddUser("a");
        var b = _h.AddUser("b");
        var aId = Guid.NewGuid().ToString("N");
        var playlist = await _h.SeedPlaylistAsync(a, p => p.UserPlaylists = [ControllerHarness.Mapping(a, aId)]);
        var body = Playlist(playlist.Name, playlist.Id);
        body.AllUsers = true;

        Assert.IsType<OkObjectResult>((await _controller.UpdateSmartList(playlist.Id!, body)).Result);

        var stored = await _h.StoredPlaylistAsync(playlist.Id!);
        Assert.True(stored.AllUsers);
        Assert.Equal(new (string?, string?)[] { (Extraction.Key(_admin), null), (Extraction.Key(a), aId), (Extraction.Key(b), null) }.Order(), ControllerHarness.Mappings(stored).Order());
    }

    [Fact]
    public async Task SwitchingAnAllUsersPlaylistToSomeUsers_KeepsOnlyThem()
    {
        var a = _h.AddUser("a");
        var b = _h.AddUser("b");
        var playlist = await _h.SeedPlaylistAsync(a, p =>
        {
            p.AllUsers = true;
            p.UserPlaylists = [ControllerHarness.Mapping(_admin), ControllerHarness.Mapping(a), ControllerHarness.Mapping(b)];
        });
        var body = Playlist(playlist.Name, playlist.Id);
        body.UserPlaylists = [ControllerHarness.Mapping(b)];

        Assert.IsType<OkObjectResult>((await _controller.UpdateSmartList(playlist.Id!, body)).Result);

        var stored = await _h.StoredPlaylistAsync(playlist.Id!);
        Assert.False(stored.AllUsers);
        Assert.Equal(new string?[] { Extraction.Key(b) }, ControllerHarness.UserIds(stored));
    }

    [Fact]
    public async Task EditingAPlaylist_WithAnInvalidUser_IsRefused_AndLeavesItAlone()
    {
        var playlist = await _h.SeedPlaylistAsync(_admin);
        var before = _h.FolderSnapshot(playlist.Id!);
        var body = Playlist("Renamed", playlist.Id);
        body.UserPlaylists = [ControllerHarness.Mapping(_admin), new() { UserId = "not-a-guid" }];

        Assert.IsType<BadRequestObjectResult>((await _controller.UpdateSmartList(playlist.Id!, body)).Result);

        Assert.Equal(before, _h.FolderSnapshot(playlist.Id!));
        Assert.Empty(_h.QueuedRefreshes());
    }

    [Fact]
    public async Task TurningAListOffByEditingIt_StoresItOff_AndQueuesNothing()
    {
        var playlist = await _h.SeedPlaylistAsync(_admin);
        var collection = await _h.SeedCollectionAsync(_admin);
        var playlistBody = Playlist(playlist.Name, playlist.Id);
        playlistBody.Enabled = false;
        var collectionBody = Collection(collection.Name, collection.Id);
        collectionBody.Enabled = false;

        Assert.IsType<OkObjectResult>((await _controller.UpdateSmartList(playlist.Id!, playlistBody)).Result);
        Assert.IsType<OkObjectResult>((await _controller.UpdateSmartList(collection.Id!, collectionBody)).Result);

        Assert.False((await _h.StoredPlaylistAsync(playlist.Id!)).Enabled);
        Assert.False((await StoredCollectionAsync(collection.Id!)).Enabled);
        Assert.Empty(_h.QueuedRefreshes());
    }

    [Fact]
    public async Task EditingSomeoneElsesCollection_WithoutNamingAnOwner_KeepsItsOwner()
    {
        var owner = _h.AddUser("owner", canManageCollections: true);
        var collection = await _h.SeedCollectionAsync(owner);

        Assert.IsType<OkObjectResult>((await _controller.UpdateSmartList(collection.Id!, Collection("Renamed", collection.Id))).Result);

        var stored = await StoredCollectionAsync(collection.Id!);
        Assert.Equal("Renamed", stored.Name);
        Assert.Equal(Extraction.Key(owner), stored.UserId);
        Assert.Equal(collection.Id, Assert.Single(_h.QueuedRefreshes()).ListId);
    }

    [Fact]
    public async Task RenamingACollection_ToAnotherCollectionsName_IsRefused_AndLeavesItAlone()
    {
        await _h.SeedCollectionAsync(_admin, c => c.Name = "Taken");
        var collection = await _h.SeedCollectionAsync(_admin);
        var before = _h.FolderSnapshot(collection.Id!);

        Assert.IsType<BadRequestObjectResult>((await _controller.UpdateSmartList(collection.Id!, Collection("TAKEN", collection.Id))).Result);

        Assert.Equal(before, _h.FolderSnapshot(collection.Id!));
        Assert.Empty(_h.QueuedRefreshes());
    }

    [Fact]
    public async Task EditingAMissingList_Is404_AndStoresNothing()
    {
        var id = Guid.NewGuid().ToString("D");

        Assert.IsType<NotFoundObjectResult>((await _controller.UpdateSmartList(id, Playlist("Ghost", id))).Result);

        Assert.Equal("(no folder)", _h.FolderSnapshot(id));
        Assert.Empty(_h.QueuedRefreshes());
    }

    // ----- Delete, turn on, turn off -----

    [Theory]
    [InlineData(SmartListType.Playlist, true)]
    [InlineData(SmartListType.Playlist, false)]
    [InlineData(SmartListType.Collection, true)]
    public async Task DeletingAList_RemovesItsConfigAndImages_WhetherOrNotItsJellyfinListIsKept(SmartListType type, bool deleteJellyfinList)
    {
        var other = await _h.SeedPlaylistAsync(_admin);
        var otherBefore = _h.FolderSnapshot(other.Id!);
        SmartListDto list = type == SmartListType.Playlist
            ? await _h.SeedPlaylistAsync(_admin)
            : await _h.SeedCollectionAsync(_admin);
        await _h.SeedImageAsync(list.Id!, "Primary");

        Assert.IsType<NoContentResult>(await _controller.DeleteSmartList(list.Id!, deleteJellyfinList));

        Assert.Equal("(no folder)", _h.FolderSnapshot(list.Id!));
        Assert.Equal(otherBefore, _h.FolderSnapshot(other.Id!));
    }

    [Fact]
    public async Task DeletingAMissingList_Is404()
    {
        Assert.IsType<NotFoundObjectResult>(await _controller.DeleteSmartList(Guid.NewGuid().ToString("D")));
    }

    [Theory]
    [InlineData(SmartListType.Playlist)]
    [InlineData(SmartListType.Collection)]
    public async Task TurningAListOff_StoresItOff_AndTurningItOn_StoresItOnAndQueuesARefresh(SmartListType type)
    {
        SmartListDto list = type == SmartListType.Playlist
            ? await _h.SeedPlaylistAsync(_admin)
            : await _h.SeedCollectionAsync(_admin);

        Assert.IsType<OkObjectResult>(await _controller.DisableSmartList(list.Id!));
        Assert.False((await StoredAsync(list.Id!)).Enabled);
        Assert.Empty(_h.QueuedRefreshes());

        Assert.IsType<OkObjectResult>(await _controller.EnableSmartList(list.Id!));
        Assert.True((await StoredAsync(list.Id!)).Enabled);
        var queued = Assert.Single(_h.QueuedRefreshes());
        Assert.Equal((list.Id, type, RefreshOperationType.Refresh), (queued.ListId, queued.ListType, queued.OperationType));
    }

    // ----- Playlist to collection -----

    [Fact]
    public async Task ConvertingAPlaylistToACollection_KeepsItsIdImagesAndCreationDate_AndQueuesTheCollection()
    {
        var created = new DateTime(2025, 6, 7, 8, 9, 10, DateTimeKind.Utc);
        var playlist = await _h.SeedPlaylistAsync(_admin, p => p.DateCreated = created);
        await _h.SeedImageAsync(playlist.Id!, "Primary");
        await _h.SeedImageAsync(playlist.Id!, "Backdrop");
        var imagesBefore = await StoredImagesAsync(playlist.Id!);
        var imageFilesBefore = _h.ImageFiles(playlist.Id!);

        var result = Assert.IsType<OkObjectResult>((await _controller.UpdateSmartList(playlist.Id!, Collection("Converted", playlist.Id))).Result);

        Assert.Null(await _h.Playlists.GetByIdAsync(Guid.Parse(playlist.Id!)));
        var stored = await StoredCollectionAsync(playlist.Id!);
        Assert.Equal("Converted", stored.Name);
        Assert.Equal(created, stored.DateCreated);
        Assert.Equal(imagesBefore, stored.CustomImages!.OrderBy(i => i.Key).ToList());
        Assert.Equal(imageFilesBefore, _h.ImageFiles(playlist.Id!));
        Assert.Equal(playlist.Id, Assert.IsType<SmartCollectionDto>(result.Value).Id);
        var queued = Assert.Single(_h.QueuedRefreshes());
        Assert.Equal((playlist.Id, SmartListType.Collection), (queued.ListId, queued.ListType));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConvertingAPlaylistToACollection_WithoutAnOwner_GivesItToTheCallerIfAMember_ElseToTheFirstMember(bool callerIsMember)
    {
        var first = _h.AddUser("first");
        var second = _h.AddUser("second");
        var playlist = await _h.SeedPlaylistAsync(first, p =>
            p.UserPlaylists = [ControllerHarness.Mapping(first), ControllerHarness.Mapping(callerIsMember ? _admin : second)]);

        Assert.IsType<OkObjectResult>((await _controller.UpdateSmartList(playlist.Id!, Collection(playlist.Name, playlist.Id))).Result);

        Assert.Equal(Extraction.Key(callerIsMember ? _admin : first), (await StoredCollectionAsync(playlist.Id!)).UserId);
    }

    [Fact]
    public async Task ConvertingAPlaylistToACollection_WhoseOwnerWouldBeAGoneUser_IsRefused_AndLeavesThePlaylistAlone()
    {
        var playlist = await _h.SeedPlaylistAsync(_admin, p => p.UserPlaylists = [new() { UserId = Guid.NewGuid().ToString("N") }]);
        await _h.SeedImageAsync(playlist.Id!, "Primary");
        var before = _h.FolderSnapshot(playlist.Id!);

        var result = Assert.IsType<BadRequestObjectResult>((await _controller.UpdateSmartList(playlist.Id!, Collection(playlist.Name, playlist.Id))).Result);

        Assert.Contains("owner", Detail(result), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, _h.FolderSnapshot(playlist.Id!));
        Assert.Empty(_h.QueuedRefreshes());
    }

    [Fact]
    public async Task ConvertingAPlaylistToACollection_WithAnotherCollectionsName_IsRefused_AndLeavesThePlaylistAlone()
    {
        await _h.SeedCollectionAsync(_admin, c => c.Name = "Taken");
        var playlist = await _h.SeedPlaylistAsync(_admin);
        var before = _h.FolderSnapshot(playlist.Id!);

        Assert.IsType<BadRequestObjectResult>((await _controller.UpdateSmartList(playlist.Id!, Collection("Taken", playlist.Id))).Result);

        Assert.Equal(before, _h.FolderSnapshot(playlist.Id!));
        Assert.Empty(_h.QueuedRefreshes());
    }

    // ----- Collection to playlist -----

    [Fact]
    public async Task ConvertingACollectionToAPlaylist_KeepsItsIdImagesAndCreationDate_AndMakesItsOwnerTheUser()
    {
        var owner = _h.AddUser("owner", canManageCollections: true);
        var created = new DateTime(2024, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        var collection = await _h.SeedCollectionAsync(owner, c => c.DateCreated = created);
        await _h.SeedImageAsync(collection.Id!, "Primary");
        var imagesBefore = await StoredImagesAsync(collection.Id!);
        var imageFilesBefore = _h.ImageFiles(collection.Id!);

        Assert.IsType<OkObjectResult>((await _controller.UpdateSmartList(collection.Id!, Playlist("Converted", collection.Id))).Result);

        Assert.Null(await _h.Collections.GetByIdAsync(Guid.Parse(collection.Id!)));
        var stored = await _h.StoredPlaylistAsync(collection.Id!);
        Assert.Equal(new string?[] { Extraction.Key(owner) }, ControllerHarness.UserIds(stored));
        Assert.False(stored.AllUsers);
        Assert.Equal(created, stored.DateCreated);
        Assert.Equal(imagesBefore, stored.CustomImages!.OrderBy(i => i.Key).ToList());
        Assert.Equal(imageFilesBefore, _h.ImageFiles(collection.Id!));
        var queued = Assert.Single(_h.QueuedRefreshes());
        Assert.Equal((collection.Id, SmartListType.Playlist), (queued.ListId, queued.ListType));
    }

    [Fact]
    public async Task ConvertingACollectionToAPlaylist_ForTheUsersTheAdminLists_StoresThem()
    {
        var a = _h.AddUser("a");
        var b = _h.AddUser("b");
        var collection = await _h.SeedCollectionAsync(_admin);
        var body = Playlist(collection.Name, collection.Id);
        body.UserPlaylists = [ControllerHarness.Mapping(a), ControllerHarness.Mapping(b), ControllerHarness.Mapping(a)];

        Assert.IsType<OkObjectResult>((await _controller.UpdateSmartList(collection.Id!, body)).Result);

        Assert.Equal(new string?[] { Extraction.Key(a), Extraction.Key(b) }, ControllerHarness.UserIds(await _h.StoredPlaylistAsync(collection.Id!)));
    }

    // ----- Listed users can manage -----

    /// <summary>A new playlist is on only when the body says so, and only for several users.</summary>
    [Theory]
    [InlineData(2, null, false)]
    [InlineData(2, true, true)]
    [InlineData(2, false, false)]
    [InlineData(1, null, false)]
    [InlineData(1, true, false)]
    public async Task CreatingAPlaylist_StoresListedUsersCanManage_OffUnlessTheBodySaysOtherwise(int userCount, bool? sent, bool expectedOn)
    {
        var body = Playlist("Shared");
        body.UserPlaylists = [.. Enumerable.Range(0, userCount).Select(i => ControllerHarness.Mapping(_h.AddUser("u" + i)))];
        body.ListedUsersCanManage = sent;

        var id = CreatedId(await _controller.CreateSmartList(body));

        Assert.Equal(expectedOn, (await _h.StoredPlaylistAsync(id)).ListedUsersCanManage == true);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(true, null)]
    [InlineData(false, null)]
    [InlineData(null, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task EditingAPlaylist_StoresTheListedUsersCanManageItSends_AndKeepsTheStoredOneWhenItSendsNone(bool? stored, bool? sent)
    {
        var a = _h.AddUser("a");
        var b = _h.AddUser("b");
        var playlist = await _h.SeedSharedPlaylistAsync(a, b, stored);
        var body = Playlist("Renamed", playlist.Id);
        body.UserPlaylists = [ControllerHarness.Mapping(a), ControllerHarness.Mapping(b)];
        body.ListedUsersCanManage = sent;

        Assert.IsType<OkObjectResult>((await _controller.UpdateSmartList(playlist.Id!, body)).Result);

        var after = await _h.StoredPlaylistAsync(playlist.Id!);
        Assert.Equal("Renamed", after.Name);
        Assert.Equal(sent ?? stored, after.ListedUsersCanManage);
    }

    /// <summary>
    /// The form leaves the option out for one user or all users, as it hides the checkbox. A stored on must not
    /// survive that edit: adding users later would show the checkbox already ticked and grant them management unasked.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EditingASharedPlaylistSwitchedOn_IntoOneForOneUserOrAllUsers_StoresItNotOn(bool allUsers)
    {
        var a = _h.AddUser("a");
        var b = _h.AddUser("b");
        var playlist = await _h.SeedSharedPlaylistAsync(a, b, listedUsersCanManage: true);
        var body = Playlist("Renamed", playlist.Id);
        body.AllUsers = allUsers;
        body.UserPlaylists = allUsers ? [] : [ControllerHarness.Mapping(a)];

        Assert.IsType<OkObjectResult>((await _controller.UpdateSmartList(playlist.Id!, body)).Result);

        var after = await _h.StoredPlaylistAsync(playlist.Id!);
        Assert.Equal("Renamed", after.Name);
        Assert.NotEqual(true, after.ListedUsersCanManage);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(true, true)]
    public async Task ConvertingACollectionToAPlaylist_StoresListedUsersCanManage_OffUnlessTheBodySaysOtherwise(bool? sent, bool expectedOn)
    {
        var collection = await _h.SeedCollectionAsync(_admin);
        var body = Playlist(collection.Name, collection.Id);
        body.UserPlaylists = [ControllerHarness.Mapping(_h.AddUser("a")), ControllerHarness.Mapping(_h.AddUser("b"))];
        body.ListedUsersCanManage = sent;

        Assert.IsType<OkObjectResult>((await _controller.UpdateSmartList(collection.Id!, body)).Result);

        Assert.Equal(expectedOn, (await _h.StoredPlaylistAsync(collection.Id!)).ListedUsersCanManage == true);
    }

    // ----- Helpers -----

    private static SmartPlaylistDto Playlist(string name, string? id = null)
        => new() { Id = id, Name = name, MediaTypes = [MediaTypes.Movie] };

    private static SmartCollectionDto Collection(string name, string? id = null)
        => new() { Id = id, Name = name, MediaTypes = [MediaTypes.Movie] };

    private static string CreatedId(ActionResult<SmartListDto> result)
        => Assert.IsAssignableFrom<SmartListDto>(Assert.IsType<CreatedAtActionResult>(result.Result).Value).Id!;

    private static string? Detail(ObjectResult result) => (result.Value as ProblemDetails)?.Detail ?? result.Value as string;

    private async Task<SmartCollectionDto> StoredCollectionAsync(string id)
        => await _h.Collections.GetByIdAsync(Guid.Parse(id)) ?? throw new InvalidOperationException($"No collection {id} is stored");

    private async Task<SmartListDto> StoredAsync(string id)
        => (SmartListDto?)await _h.Playlists.GetByIdAsync(Guid.Parse(id))
            ?? await StoredCollectionAsync(id);

    /// <summary>The custom images the stored list records, in a stable order.</summary>
    private async Task<List<KeyValuePair<string, string>>> StoredImagesAsync(string id)
        => [.. (await StoredAsync(id)).CustomImages!.OrderBy(i => i.Key)];
}
