using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.SmartLists.Api.Controllers;
using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.Enums;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.SmartLists.Tests.Api.Controllers;

/// <summary>
/// What a user's body may set through the user page API when it creates, edits or converts a list. The
/// conventions pinned, from the controller:
/// <list type="bullet">
/// <item>The users a playlist is for are never the body's: a created or converted playlist is the caller's
/// alone, and an edit keeps the stored users and their Jellyfin playlist ids, every member's included. Nor is
/// <c>ListedUsersCanManage</c>: a created or converted playlist is not stored with it on, and an edit keeps the
/// stored value. Nor is <c>Public</c> on a playlist for several users: it stays private.</item>
/// <item>A collection the caller creates or converts is the caller's.</item>
/// <item>The body sets the name and the rules. The custom images and the creation date stay the stored list's.</item>
/// <item>A conversion keeps the list's id, its uploaded images and their record.</item>
/// <item>An enabled list is queued for one refresh after each of these writes.</item>
/// </list>
/// Who may write to which list is pinned in <see cref="UserSmartListControllerAuthorizationTests"/>.
/// </summary>
public sealed class UserSmartListControllerWriteTests : IDisposable
{
    private readonly ControllerHarness _h = new();

    public void Dispose() => _h.Dispose();

    // ----- Create -----

    [Fact]
    public async Task CreatingAPlaylist_ThatNamesSeveralUsers_StoresItForTheCallerAlone()
    {
        var friend = _h.AddUser("friend");
        var caller = _h.AddUser("caller");
        var body = new SmartPlaylistDto
        {
            Name = "For both of us",
            MediaTypes = [MediaTypes.Movie],
            UserPlaylists = [ControllerHarness.Mapping(caller), ControllerHarness.Mapping(friend)],
            ListedUsersCanManage = true,
        };

        var created = Assert.IsType<CreatedAtActionResult>((await _h.UserController(caller).CreateUserSmartList(body)).Result);

        var id = Assert.IsAssignableFrom<SmartListDto>(created.Value).Id!;
        var stored = await _h.StoredPlaylistAsync(id);
        Assert.Equal(new[] { Extraction.Key(caller) }, ControllerHarness.UserIds(stored));
        Assert.False(stored.AllUsers);
        Assert.NotEqual(true, stored.ListedUsersCanManage);
        Assert.Equal(id, Assert.Single(_h.QueuedRefreshes()).ListId);
    }

    [Fact]
    public async Task CreatingAPlaylistFromSimpleRules_StoresOneRuleSetPerGroup()
    {
        var caller = _h.AddUser("caller");
        var request = new UserSmartListController.CreatePlaylistRequest
        {
            Name = "Simple",
            MediaTypes = [MediaTypes.Movie],
            Rules =
            [
                new() { Rules = [Rule("Genres", "Contains", "Drama"), Rule("ProductionYear", "GreaterThan", "2000")] },
                new() { Rules = [] },
                new() { Rules = [Rule("Genres", "Contains", null)] },
            ],
        };

        var created = Assert.IsType<CreatedAtActionResult>((await _h.UserController(caller).CreateUserPlaylist(request)).Result);

        var stored = await _h.StoredPlaylistAsync(Assert.IsType<SmartPlaylistDto>(created.Value).Id!);
        Assert.Equal(
            new[] { "Genres Contains Drama | ProductionYear GreaterThan 2000", "Genres Contains " },
            stored.ExpressionSets.Select(set => string.Join(" | ", set.Expressions!.Select(e => $"{e.MemberName} {e.Operator} {e.TargetValue}"))));
        Assert.NotEqual(true, stored.ListedUsersCanManage);
    }

    // ----- Edit -----

    [Fact]
    public async Task EditingAPlaylist_StoresItsNameAndRules_ButNotTheUsersOrImagesTheBodyNames()
    {
        var friend = _h.AddUser("friend");
        var caller = _h.AddUser("caller");
        var created = new DateTime(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        var jellyfinId = Guid.NewGuid().ToString("N");
        var playlist = await _h.SeedPlaylistAsync(caller, p =>
        {
            p.UserPlaylists = [ControllerHarness.Mapping(caller, jellyfinId)];
            p.DateCreated = created;
        });
        await _h.SeedImageAsync(playlist.Id!, "Primary");
        var imagesBefore = _h.ImageFiles(playlist.Id!);
        var body = new SmartPlaylistDto
        {
            Id = playlist.Id,
            Name = "Renamed",
            MediaTypes = [MediaTypes.Movie],
            ExpressionSets = [new ExpressionSet { Expressions = [new Expression("Genres", "Contains", "Comedy")] }],
            UserId = friend.Id.ToString("N"),
            UserPlaylists = [ControllerHarness.Mapping(caller), ControllerHarness.Mapping(friend)],
            DateCreated = DateTime.UtcNow,
            CustomImages = new Dictionary<string, string> { ["Backdrop"] = "backdrop.png" },
        };

        Assert.IsType<OkObjectResult>((await _h.UserController(caller).UpdateSmartList(playlist.Id!, body)).Result);

        var stored = await _h.StoredPlaylistAsync(playlist.Id!);
        Assert.Equal("Renamed", stored.Name);
        Assert.Equal("Comedy", Assert.Single(Assert.Single(stored.ExpressionSets).Expressions!).TargetValue);
        Assert.Equal(new (string?, string?)[] { (Extraction.Key(caller), jellyfinId) }, ControllerHarness.Mappings(stored));
        Assert.Equal(created, stored.DateCreated);
        Assert.Equal(new[] { "Primary" }, stored.CustomImages!.Keys);
        Assert.Equal(imagesBefore, _h.ImageFiles(playlist.Id!));
        Assert.Equal(playlist.Id, Assert.Single(_h.QueuedRefreshes()).ListId);
    }

    [Fact]
    public async Task AnEditByOneMemberOfASharedPlaylist_KeepsEveryMembersMapping()
    {
        var owner = _h.AddUser("owner");
        var member = _h.AddUser("member");
        var ownerId = Guid.NewGuid().ToString("N");
        var memberId = Guid.NewGuid().ToString("N");
        var playlist = await _h.SeedPlaylistAsync(owner, p =>
        {
            p.UserPlaylists = [ControllerHarness.Mapping(owner, ownerId), ControllerHarness.Mapping(member, memberId)];
            p.ListedUsersCanManage = true; // Otherwise the member may not edit it
        });
        var body = new SmartPlaylistDto
        {
            Id = playlist.Id,
            Name = "Renamed by the member",
            MediaTypes = [MediaTypes.Movie],
            UserPlaylists = [ControllerHarness.Mapping(member)],
        };

        Assert.IsType<OkObjectResult>((await _h.UserController(member).UpdateSmartList(playlist.Id!, body)).Result);

        var expected = new (string?, string?)[] { (Extraction.Key(owner), ownerId), (Extraction.Key(member), memberId) };
        var stored = await _h.StoredPlaylistAsync(playlist.Id!);
        Assert.Equal("Renamed by the member", stored.Name);
        Assert.Equal(expected, ControllerHarness.Mappings(stored));
        // The refresh it queued rebuilds the list for both of them
        Assert.Equal(expected, ControllerHarness.Mappings((SmartPlaylistDto)Assert.Single(_h.QueuedRefreshes()).ListData!));
    }

    /// <summary>
    /// A playlist for several users is never public: its next refresh would open every member's Jellyfin playlist to
    /// everyone. The user page sends its "Make playlist public" box as it is, so a member must not be able to tick it.
    /// </summary>
    [Fact]
    public async Task AnEditByAMemberOfASharedPlaylist_ThatAsksForItPublic_StoresItPrivate()
    {
        var owner = _h.AddUser("owner");
        var member = _h.AddUser("member");
        var playlist = await _h.SeedSharedPlaylistAsync(owner, member, listedUsersCanManage: true);
        var body = new SmartPlaylistDto { Id = playlist.Id, Name = "Public now?", MediaTypes = [MediaTypes.Movie], Public = true };

        Assert.IsType<OkObjectResult>((await _h.UserController(member).UpdateSmartList(playlist.Id!, body)).Result);

        var stored = await _h.StoredPlaylistAsync(playlist.Id!);
        Assert.Equal("Public now?", stored.Name);
        Assert.False(stored.Public);
    }

    // ----- Convert -----

    [Fact]
    public async Task ConvertingAPlaylistToACollection_KeepsItsIdImagesAndCreationDate_AndMakesTheCallerItsOwner()
    {
        var other = _h.AddUser("other");
        var caller = _h.AddUser("caller", canManageCollections: true);
        var created = new DateTime(2025, 8, 9, 10, 11, 12, DateTimeKind.Utc);
        var playlist = await _h.SeedPlaylistAsync(caller, p => p.DateCreated = created);
        await _h.SeedImageAsync(playlist.Id!, "Primary");
        await _h.SeedImageAsync(playlist.Id!, "Logo");
        var recordBefore = (await _h.StoredPlaylistAsync(playlist.Id!)).CustomImages!.OrderBy(i => i.Key).ToList();
        var imagesBefore = _h.ImageFiles(playlist.Id!);
        var body = new SmartCollectionDto { Id = playlist.Id, Name = "Converted", MediaTypes = [MediaTypes.Movie], UserId = other.Id.ToString("N") };

        var result = Assert.IsType<OkObjectResult>((await _h.UserController(caller).UpdateSmartList(playlist.Id!, body)).Result);

        Assert.Null(await _h.Playlists.GetByIdAsync(Guid.Parse(playlist.Id!)));
        var stored = (await _h.Collections.GetByIdAsync(Guid.Parse(playlist.Id!)))!;
        Assert.Equal(playlist.Id, Assert.IsType<SmartCollectionDto>(result.Value).Id);
        Assert.Equal(Extraction.Key(caller), stored.UserId);
        Assert.Equal(created, stored.DateCreated);
        Assert.Equal(recordBefore, stored.CustomImages!.OrderBy(i => i.Key).ToList());
        Assert.Equal(imagesBefore, _h.ImageFiles(playlist.Id!));
        var queued = Assert.Single(_h.QueuedRefreshes());
        Assert.Equal((playlist.Id, SmartListType.Collection), (queued.ListId, queued.ListType));
    }

    [Fact]
    public async Task ConvertingACollectionToAPlaylist_ThatNamesSeveralUsers_KeepsItsIdAndImages_AndMakesItTheCallersAlone()
    {
        var friend = _h.AddUser("friend");
        var caller = _h.AddUser("caller", canManageCollections: true);
        var created = new DateTime(2024, 11, 12, 13, 14, 15, DateTimeKind.Utc);
        var collection = await _h.SeedCollectionAsync(caller, c => c.DateCreated = created);
        await _h.SeedImageAsync(collection.Id!, "Primary");
        var recordBefore = (await _h.Collections.GetByIdAsync(Guid.Parse(collection.Id!)))!.CustomImages!.OrderBy(i => i.Key).ToList();
        var imagesBefore = _h.ImageFiles(collection.Id!);
        var body = new SmartPlaylistDto
        {
            Id = collection.Id,
            Name = collection.Name,
            MediaTypes = [MediaTypes.Movie],
            UserPlaylists = [ControllerHarness.Mapping(friend), ControllerHarness.Mapping(caller)],
            ListedUsersCanManage = true,
        };

        Assert.IsType<OkObjectResult>((await _h.UserController(caller).UpdateSmartList(collection.Id!, body)).Result);

        Assert.Null(await _h.Collections.GetByIdAsync(Guid.Parse(collection.Id!)));
        var stored = await _h.StoredPlaylistAsync(collection.Id!);
        Assert.Equal(new[] { Extraction.Key(caller) }, ControllerHarness.UserIds(stored));
        Assert.NotEqual(true, stored.ListedUsersCanManage);
        Assert.Equal(created, stored.DateCreated);
        Assert.Equal(recordBefore, stored.CustomImages!.OrderBy(i => i.Key).ToList());
        Assert.Equal(imagesBefore, _h.ImageFiles(collection.Id!));
        var queued = Assert.Single(_h.QueuedRefreshes());
        Assert.Equal((collection.Id, SmartListType.Playlist), (queued.ListId, queued.ListType));
    }

    [Fact]
    public async Task ConvertingAPlaylistToACollection_WithAnotherCollectionsName_IsRefused_AndLeavesThePlaylistAlone()
    {
        var caller = _h.AddUser("caller", canManageCollections: true);
        await _h.SeedCollectionAsync(_h.AddUser("other"), c => c.Name = "Taken");
        var playlist = await _h.SeedPlaylistAsync(caller);
        var before = _h.FolderSnapshot(playlist.Id!);
        var body = new SmartCollectionDto { Id = playlist.Id, Name = "Taken", MediaTypes = [MediaTypes.Movie] };

        Assert.IsType<BadRequestObjectResult>((await _h.UserController(caller).UpdateSmartList(playlist.Id!, body)).Result);

        Assert.Equal(before, _h.FolderSnapshot(playlist.Id!));
        Assert.Empty(_h.QueuedRefreshes());
    }

    // ----- Listed users can manage -----

    /// <summary>
    /// An edit keeps the stored value, set or not, whatever the body says: on a shared playlist the caller may
    /// manage (switched on; the other states refuse the edit) and on the caller's own one, where it has no effect.
    /// </summary>
    [Theory]
    [InlineData(true, true, false)]
    [InlineData(true, true, null)]
    [InlineData(false, null, true)]
    [InlineData(false, null, false)]
    [InlineData(false, false, true)]
    [InlineData(false, false, null)]
    public async Task AnEdit_KeepsTheStoredListedUsersCanManage(bool shared, bool? stored, bool? sent)
    {
        var owner = _h.AddUser("owner");
        var caller = _h.AddUser("caller");
        var playlist = shared
            ? await _h.SeedSharedPlaylistAsync(owner, caller, stored)
            : await _h.SeedPlaylistAsync(caller, p => p.ListedUsersCanManage = stored);
        var body = new SmartPlaylistDto { Id = playlist.Id, Name = "Renamed", MediaTypes = [MediaTypes.Movie], ListedUsersCanManage = sent };

        Assert.IsType<OkObjectResult>((await _h.UserController(caller).UpdateSmartList(playlist.Id!, body)).Result);

        var after = await _h.StoredPlaylistAsync(playlist.Id!);
        Assert.Equal("Renamed", after.Name);
        Assert.Equal(stored, after.ListedUsersCanManage);
    }

    // ----- Helpers -----

    /// <summary>Who created a list is not the user page's to change: every kind of edit keeps the stored creator.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AnEdit_KeepsWhoCreatedTheList_WhateverTheBodySays(bool storedIsCollection, bool sentIsCollection)
    {
        var creator = _h.AddUser("creator");
        var caller = _h.AddUser("caller", canManageCollections: true);
        var createdBy = creator.Id.ToString("N");
        SmartListDto list = storedIsCollection
            ? await _h.SeedCollectionAsync(caller, c => c.CreatedByUserId = createdBy)
            : await _h.SeedPlaylistAsync(caller, p => p.CreatedByUserId = createdBy);
        SmartListDto body = sentIsCollection
            ? new SmartCollectionDto { Id = list.Id, Name = "Edited", MediaTypes = [MediaTypes.Movie], CreatedByUserId = caller.Id.ToString("N") }
            : new SmartPlaylistDto { Id = list.Id, Name = "Edited", MediaTypes = [MediaTypes.Movie], CreatedByUserId = caller.Id.ToString("N") };

        Assert.IsType<OkObjectResult>((await _h.UserController(caller).UpdateSmartList(list.Id!, body)).Result);

        SmartListDto? stored = sentIsCollection
            ? await _h.Collections.GetByIdAsync(Guid.Parse(list.Id!))
            : await _h.Playlists.GetByIdAsync(Guid.Parse(list.Id!));
        Assert.Equal(createdBy, stored!.CreatedByUserId);
    }

    private static UserSmartListController.SimpleRule Rule(string field, string op, string? value)
        => new() { Field = field, Operator = op, Value = value };
}
