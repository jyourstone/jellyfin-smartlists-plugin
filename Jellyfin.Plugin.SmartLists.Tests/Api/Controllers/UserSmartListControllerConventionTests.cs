using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.SmartLists.Tests.Api.Controllers;

/// <summary>
/// Endpoints that must follow a rule the rest of the user API already keeps: a user's list never becomes an
/// all-users list, writing to a collection needs the "manage collections" permission (reading it does not), and
/// refreshing every list queues only what a refresh of each one would accept.
/// </summary>
public sealed class UserSmartListControllerConventionTests : IDisposable
{
    private readonly ControllerHarness _h = new();

    public void Dispose() => _h.Dispose();

    // ----- A user's list is never an all-users list -----

    [Fact]
    public async Task UpdatingAPlaylist_IgnoresAllUsersInTheBody()
    {
        var caller = _h.AddUser("caller");
        var playlist = await _h.SeedPlaylistAsync(caller);
        var body = Playlist(playlist.Id!, playlist.Name);
        body.AllUsers = true;

        Assert.IsType<OkObjectResult>((await _h.UserController(caller).UpdateSmartList(playlist.Id!, body)).Result);

        Assert.False((await _h.Playlists.GetByIdAsync(Guid.Parse(playlist.Id!)))!.AllUsers);
    }

    [Fact]
    public async Task ConvertingACollectionToAPlaylist_KeepsItTheCallersAlone_WhenTheBodySaysAllUsers()
    {
        var other = _h.AddUser("other");
        var caller = _h.AddUser("caller", canManageCollections: true);
        var collection = await _h.SeedCollectionAsync(caller);
        var body = Playlist(collection.Id!, collection.Name);
        body.AllUsers = true;
        body.UserId = other.Id.ToString("N");
        body.UserPlaylists = [new SmartPlaylistDto.UserPlaylistMapping { UserId = other.Id.ToString("N") }];
        var controller = _h.UserController(caller);

        Assert.IsType<OkObjectResult>((await controller.UpdateSmartList(collection.Id!, body)).Result);

        var stored = (await _h.Playlists.GetByIdAsync(Guid.Parse(collection.Id!)))!;
        Assert.False(stored.AllUsers, "The converted playlist was stored as an all-users playlist");
        Assert.Equal(caller.Id.ToString("N"), Assert.Single(stored.UserPlaylists!).UserId);
        // The refresh it queued builds it for the caller only, and the caller can still open it
        Assert.False(((SmartPlaylistDto)Assert.Single(_h.QueuedRefreshes()).ListData!).AllUsers);
        Assert.IsType<OkObjectResult>((await controller.GetSmartList(collection.Id!)).Result);
    }

    // ----- Collections: reads need ownership, writes also need the permission -----

    [Fact]
    public async Task ReadingAnOwnCollection_WithoutThePermission_IsAllowed()
    {
        var caller = _h.AddUser("caller");
        var collection = await _h.SeedCollectionAsync(caller);
        await _h.SeedImageAsync(collection.Id!, "Primary");
        var controller = _h.UserController(caller);

        Assert.IsType<OkObjectResult>((await controller.GetSmartList(collection.Id!)).Result);
        var images = Assert.IsType<OkObjectResult>((await controller.GetImages(collection.Id!)).Result);
        Assert.Equal("Primary", Assert.Single(Assert.IsType<List<SmartListImageDto>>(images.Value)).ImageType);
    }

    [Fact]
    public async Task UploadingAnImageToAnOwnCollection_WithoutThePermission_IsRefusedLikeOtherWrites()
    {
        var caller = _h.AddUser("caller");
        var collection = await _h.SeedCollectionAsync(caller);
        var before = _h.FolderSnapshot(collection.Id!);
        var controller = _h.UserController(caller);
        var expected = UserSmartListControllerAuthorizationTests.Describe(await controller.DeleteSmartList(collection.Id!));

        var result = (await controller.UploadImage(collection.Id!, ControllerHarness.ImageFile("backdrop.png"), "Backdrop")).Result!;

        Assert.StartsWith("403 ", expected);
        Assert.Equal(expected, UserSmartListControllerAuthorizationTests.Describe(result));
        Assert.Equal(before, _h.FolderSnapshot(collection.Id!));
        Assert.Empty(_h.QueuedRefreshes());
    }

    [Fact]
    public async Task DeletingAnImageOfAnOwnCollection_WithoutThePermission_IsRefusedLikeOtherWrites()
    {
        var caller = _h.AddUser("caller");
        var collection = await _h.SeedCollectionAsync(caller);
        await _h.SeedImageAsync(collection.Id!, "Primary");
        var before = _h.FolderSnapshot(collection.Id!);
        var controller = _h.UserController(caller);
        var expected = UserSmartListControllerAuthorizationTests.Describe(await controller.DeleteSmartList(collection.Id!));

        var result = await controller.DeleteImage(collection.Id!, "Primary");

        Assert.StartsWith("403 ", expected);
        Assert.Equal(expected, UserSmartListControllerAuthorizationTests.Describe(result));
        Assert.Equal(before, _h.FolderSnapshot(collection.Id!));
    }

    // ----- Refresh all queues only what a single refresh accepts -----

    [Fact]
    public async Task RefreshingADisabledList_IsRefused()
    {
        var caller = _h.AddUser("caller", canManageCollections: true);
        var playlist = await _h.SeedPlaylistAsync(caller, p => p.Enabled = false);
        var collection = await _h.SeedCollectionAsync(caller, c => c.Enabled = false);
        var controller = _h.UserController(caller);

        Assert.IsType<BadRequestObjectResult>(await controller.RefreshSmartList(playlist.Id!));
        Assert.IsType<BadRequestObjectResult>(await controller.RefreshSmartList(collection.Id!));
        Assert.Empty(_h.QueuedRefreshes());
    }

    [Fact]
    public async Task RefreshingAnOwnCollection_WithoutThePermission_IsRefused()
    {
        var caller = _h.AddUser("caller");
        var collection = await _h.SeedCollectionAsync(caller);

        var result = Assert.IsType<ObjectResult>(await _h.UserController(caller).RefreshSmartList(collection.Id!));

        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Empty(_h.QueuedRefreshes());
    }

    [Fact]
    public async Task RefreshingAllLists_SkipsDisabledLists()
    {
        var caller = _h.AddUser("caller", canManageCollections: true);
        var enabledPlaylist = await _h.SeedPlaylistAsync(caller);
        await _h.SeedPlaylistAsync(caller, p => p.Enabled = false);
        var enabledCollection = await _h.SeedCollectionAsync(caller);
        await _h.SeedCollectionAsync(caller, c => c.Enabled = false);
        await _h.SeedPlaylistAsync(_h.AddUser("other"), p => p.Enabled = false);

        var result = Assert.IsType<OkObjectResult>(await _h.UserController(caller).RefreshUserLists());

        Assert.Equal(
            new[] { enabledPlaylist.Id, enabledCollection.Id }.Order(),
            _h.QueuedRefreshes().Select(q => q.ListId).Order());
        Assert.Equal(2, QueuedCount(result));
        Assert.Equal(2, SkippedCount(result));
    }

    [Fact]
    public async Task RefreshingAllLists_SkipsCollections_WhenTheCallerMayNotManageThem()
    {
        var caller = _h.AddUser("caller");
        var playlist = await _h.SeedPlaylistAsync(caller);
        await _h.SeedCollectionAsync(caller);

        var result = Assert.IsType<OkObjectResult>(await _h.UserController(caller).RefreshUserLists());

        Assert.Equal(playlist.Id, Assert.Single(_h.QueuedRefreshes()).ListId);
        Assert.Equal(1, QueuedCount(result));
        Assert.Equal(1, SkippedCount(result));
    }

    [Fact]
    public async Task RefreshingAllLists_AnswersZeroQueued_WhenNoListQualifies()
    {
        // The page shows the answer, so it has to say that nothing was queued and how much was left out
        var caller = _h.AddUser("caller");
        await _h.SeedPlaylistAsync(caller, p => p.Enabled = false);
        await _h.SeedCollectionAsync(caller);

        var result = Assert.IsType<OkObjectResult>(await _h.UserController(caller).RefreshUserLists());

        Assert.Empty(_h.QueuedRefreshes());
        Assert.Equal(0, QueuedCount(result));
        Assert.Equal(2, SkippedCount(result));
    }

    private static SmartPlaylistDto Playlist(string id, string name)
        => new() { Id = id, Name = name, MediaTypes = [MediaTypes.Movie] };

    private static object? QueuedCount(OkObjectResult result) => Answer(result, "queuedCount");

    private static object? SkippedCount(OkObjectResult result) => Answer(result, "skippedCount");

    private static object? Answer(OkObjectResult result, string name)
        => result.Value?.GetType().GetProperty(name)?.GetValue(result.Value);
}
