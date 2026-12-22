using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Claims;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.SmartLists.Api.Controllers;
using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Services.Collections;
using Jellyfin.Plugin.SmartLists.Services.ExternalList;
using Jellyfin.Plugin.SmartLists.Services.Playlists;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Controller.Session;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.SmartLists.Tests.Support;

/// <summary>
/// Builds the plugin's API controllers over the real stores, file system, image service and refresh queue,
/// all rooted in a temp folder that <see cref="Dispose"/> deletes. Every Jellyfin manager is a
/// <see cref="Unstubbed"/> proxy that throws on any call, so a test that reaches Jellyfin fails loudly instead
/// of asserting against a default value; lists are seeded without Jellyfin ids, so the delete and image paths
/// have nothing to look up.
///
/// Nothing here is process-wide: users, stores and the queue belong to one harness, so tests stay safe under
/// xUnit's parallel collections. <c>Plugin.Instance</c> and <c>AutoRefreshService.Instance</c> stay null; the
/// controllers only reach the latter through <c>?.</c>.
///
/// The refresh queue starts its processor in its constructor; see <see cref="StopQueueProcessor"/>.
/// </summary>
public sealed class ControllerHarness : IDisposable
{
    private readonly TestUserManager _users;

    public ControllerHarness()
    {
        DataPath = Directory.CreateTempSubdirectory("smartlists-controller-tests-").FullName;

        var paths = DispatchProxy.Create<IServerApplicationPaths, TempDataPath>();
        ((TempDataPath)(object)paths).DataPath = DataPath;
        Paths = paths;

        UserManager = TestItems.UserManagerWithUsers();
        _users = (TestUserManager)(object)UserManager;

        FileSystem = new SmartListFileSystem(Paths);
        Playlists = new PlaylistStore(FileSystem);
        Collections = new CollectionStore(FileSystem);
        Images = new SmartListImageService(Paths, NullLogger<SmartListImageService>.Instance);
        PlaylistService = new PlaylistService(
            UserManager, LibraryManager, PlaylistManager, UserDataManager, NullLogger<PlaylistService>.Instance, Images);
        CollectionService = new CollectionService(
            LibraryManager, CollectionManager, UserManager, UserDataManager, NullLogger<CollectionService>.Instance, ProviderManager, Images);
        RefreshStatus = new RefreshStatusService(NullLogger<RefreshStatusService>.Instance);
        Queue = new RefreshQueueService(
            NullLogger<RefreshQueueService>.Instance,
            UserManager,
            LibraryManager,
            PlaylistManager,
            CollectionManager,
            UserDataManager,
            ProviderManager,
            Paths,
            RefreshStatus,
            NullLoggerFactory.Instance,
            Images);
        StopQueueProcessor(Queue);
    }

    public string DataPath { get; }

    public IServerApplicationPaths Paths { get; }

    public IUserManager UserManager { get; }

    public ILibraryManager LibraryManager { get; } = Unstubbed.Create<ILibraryManager>();

    public IPlaylistManager PlaylistManager { get; } = Unstubbed.Create<IPlaylistManager>();

    public ICollectionManager CollectionManager { get; } = Unstubbed.Create<ICollectionManager>();

    public IUserDataManager UserDataManager { get; } = Unstubbed.Create<IUserDataManager>();

    public IProviderManager ProviderManager { get; } = Unstubbed.Create<IProviderManager>();

    public ISessionManager SessionManager { get; } = Unstubbed.Create<ISessionManager>();

    public SmartListFileSystem FileSystem { get; }

    public PlaylistStore Playlists { get; }

    public CollectionStore Collections { get; }

    public SmartListImageService Images { get; }

    public PlaylistService PlaylistService { get; }

    public CollectionService CollectionService { get; }

    public RefreshStatusService RefreshStatus { get; }

    public RefreshQueueService Queue { get; }

    /// <summary>A new server user, known to <see cref="UserManager"/>.</summary>
    public User AddUser(string name, bool canManageCollections = false, bool isAdmin = false)
    {
        var user = new User(name, "authProviderId", "pwResetProviderId");
        user.SetPermission(PermissionKind.EnableCollectionManagement, canManageCollections);
        user.SetPermission(PermissionKind.IsAdministrator, isAdmin);
        _users.Users.Add(user);
        return user;
    }

    /// <summary>
    /// Saves an enabled playlist owned by <paramref name="owner"/> the way the user page creates one: the owner
    /// as <c>UserId</c> and as the only <c>UserPlaylists</c> mapping, without Jellyfin ids.
    /// </summary>
    public Task<SmartPlaylistDto> SeedPlaylistAsync(User owner, Action<SmartPlaylistDto>? configure = null)
    {
        var ownerId = owner.Id.ToString("N");
        var playlist = new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString("D"),
            Name = "Playlist " + Guid.NewGuid().ToString("N")[..8],
            UserId = ownerId,
            MediaTypes = [MediaTypes.Movie],
            UserPlaylists = [new SmartPlaylistDto.UserPlaylistMapping { UserId = ownerId }],
        };
        configure?.Invoke(playlist);
        return Playlists.SaveAsync(playlist);
    }

    /// <summary>
    /// Saves an enabled playlist for <paramref name="owner"/> and <paramref name="member"/>, as the admin page creates
    /// one for several users, with <c>ListedUsersCanManage</c> as given: null is a playlist saved before the option
    /// existed.
    /// </summary>
    public Task<SmartPlaylistDto> SeedSharedPlaylistAsync(User owner, User member, bool? listedUsersCanManage)
        => SeedPlaylistAsync(owner, p =>
        {
            p.UserPlaylists = [Mapping(owner), Mapping(member)];
            p.ListedUsersCanManage = listedUsersCanManage;
        });

    /// <summary>Saves an enabled collection owned by <paramref name="owner"/>, without a Jellyfin id.</summary>
    public Task<SmartCollectionDto> SeedCollectionAsync(User owner, Action<SmartCollectionDto>? configure = null)
    {
        var collection = new SmartCollectionDto
        {
            Id = Guid.NewGuid().ToString("D"),
            Name = "Collection " + Guid.NewGuid().ToString("N")[..8],
            UserId = owner.Id.ToString("N"),
            MediaTypes = [MediaTypes.Movie],
        };
        configure?.Invoke(collection);
        return Collections.SaveAsync(collection);
    }

    /// <summary>
    /// Gives a stored list a custom image the way the upload endpoint does: the file in the list's folder, and the
    /// file name recorded on the list.
    /// </summary>
    public async Task SeedImageAsync(string listId, string imageType)
    {
        using var content = new MemoryStream([1, 2, 3]);
        var fileName = await Images.SaveImageAsync(listId, imageType, content, imageType + ".png");
        var id = Guid.Parse(listId);
        if (await Playlists.UpdateAsync(id, latest => latest.SetCustomImage(imageType, fileName)) == null
            && await Collections.UpdateAsync(id, latest => latest.SetCustomImage(imageType, fileName)) == null)
        {
            throw new InvalidOperationException($"List {listId} is not stored");
        }
    }

    /// <summary>An uploaded PNG for the image endpoints. Only its name, length and content type are checked.</summary>
    public static FormFile ImageFile(string fileName)
    {
        byte[] content = [4, 5, 6];
        return new FormFile(new MemoryStream(content), 0, content.Length, "file", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = "image/png",
        };
    }

    /// <summary>
    /// Every file in a list's folder (config.json and images) with its exact content, to show that a refused
    /// request left the list alone. "(no folder)" when the list has none.
    /// </summary>
    public string FolderSnapshot(string listId)
    {
        var folder = FileSystem.GetSmartListFolderPath(listId);
        return Directory.Exists(folder)
            ? string.Join('\n', Directory.GetFiles(folder)
                .Order(StringComparer.Ordinal)
                .Select(file => Path.GetFileName(file) + "=" + Convert.ToBase64String(File.ReadAllBytes(file))))
            : "(no folder)";
    }

    /// <summary>The list folder's files other than its config, with their content.</summary>
    public string[] ImageFiles(string listId)
        => [.. FolderSnapshot(listId).Split('\n').Where(line => !line.StartsWith("config.json=", StringComparison.Ordinal))];

    /// <summary>The stored playlist with this id; throws when there is none.</summary>
    public async Task<SmartPlaylistDto> StoredPlaylistAsync(string id)
        => await Playlists.GetByIdAsync(Guid.Parse(id)) ?? throw new InvalidOperationException($"No playlist {id} is stored");

    /// <summary>A playlist mapping for <paramref name="user"/>, its user id in "N" format.</summary>
    public static SmartPlaylistDto.UserPlaylistMapping Mapping(User user, string? jellyfinPlaylistId = null)
        => new() { UserId = user.Id.ToString("N"), JellyfinPlaylistId = jellyfinPlaylistId };

    /// <summary>The user id of each of the playlist's mappings, in stored order.</summary>
    public static string?[] UserIds(SmartPlaylistDto playlist) => [.. playlist.UserPlaylists!.Select(m => m.UserId)];

    /// <summary>Each of the playlist's mappings as (user id, Jellyfin playlist id), in stored order.</summary>
    public static (string?, string?)[] Mappings(SmartPlaylistDto playlist)
        => [.. playlist.UserPlaylists!.Select(m => (m.UserId, m.JellyfinPlaylistId))];

    /// <summary>The refreshes waiting in the queue, oldest first. The processor is stopped, so none are taken.</summary>
    public IReadOnlyList<RefreshQueueItem> QueuedRefreshes()
        => [.. (ConcurrentQueue<RefreshQueueItem>)PrivateField(Queue, "_queue")];

    /// <summary>The user API controller, called as <paramref name="caller"/>.</summary>
    public UserSmartListController UserController(User caller)
        => WithCaller(
            new UserSmartListController(
                NullLogger<UserSmartListController>.Instance,
                Paths,
                UserManager,
                LibraryManager,
                PlaylistManager,
                CollectionManager,
                UserDataManager,
                ProviderManager,
                SessionManager,
                Queue,
                NullLoggerFactory.Instance,
                Playlists,
                Collections,
                PlaylistService,
                CollectionService,
                Images),
            caller);

    /// <summary>
    /// The admin API controller, called as <paramref name="caller"/>. It builds its own stores and services over
    /// the same temp folder and managers. Manual refresh and the backup files service are <see cref="Unstubbed"/>,
    /// and the external list service has no providers: the endpoints under test do not reach them.
    /// </summary>
    public SmartListController AdminController(User caller)
        => WithCaller(
            new SmartListController(
                NullLogger<SmartListController>.Instance,
                NullLoggerFactory.Instance,
                Paths,
                UserManager,
                LibraryManager,
                PlaylistManager,
                CollectionManager,
                UserDataManager,
                ProviderManager,
                Unstubbed.Create<IManualRefreshService>(),
                RefreshStatus,
                Queue,
                Images,
                Unstubbed.Create<IBackupService>(),
                new ExternalListService([], NullLogger<ExternalListService>.Instance)),
            caller);

    /// <summary>Signs <paramref name="caller"/> in on the controller, with the claim Jellyfin's auth handler sets.</summary>
    public static T WithCaller<T>(T controller, User caller)
        where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("Jellyfin-UserId", caller.Id.ToString())], "test")),
            },
        };
        return controller;
    }

    public void Dispose()
    {
        Queue.Dispose();
        Directory.Delete(DataPath, recursive: true);
    }

    /// <summary>
    /// The queue's constructor starts a processor that polls for queued refreshes. Left running, it would run the
    /// refreshes a test queues against the fakes, race the test's look at the queue, and outlive the test. Its
    /// token is cancelled here, before anything can be queued: the loop checks the token after it sees an item
    /// and before it dequeues one, so it never takes an item queued after this. The wait is for the loop to
    /// notice, which is at its next check or the end of its current 100 ms poll, cut short by the token.
    /// The queue has no public way to stop it without also refusing new items and its lock, hence reflection.
    /// </summary>
    private static void StopQueueProcessor(RefreshQueueService queue)
    {
        ((CancellationTokenSource)PrivateField(queue, "_cancellationTokenSource")).Cancel();
        var processor = (Task)PrivateField(queue, "_processingTask");
        if (Task.WaitAny([processor], TimeSpan.FromSeconds(10)) < 0)
        {
            throw new InvalidOperationException("The refresh queue's processor did not stop after its token was cancelled.");
        }
    }

    private static object PrivateField(object target, string name)
        => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(target)
            ?? throw new InvalidOperationException(
                $"{target.GetType().Name}.{name} is missing or null; if it was renamed, update ControllerHarness to match.");

    /// <summary>The real <see cref="SmartListFileSystem"/> and image service read only DataPath; anything else fails loudly.</summary>
    public class TempDataPath : DispatchProxy
    {
        public string DataPath { get; set; } = string.Empty;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name == "get_DataPath"
                ? DataPath
                : throw new NotSupportedException($"IServerApplicationPaths.{targetMethod?.Name} is not stubbed.");
    }
}

/// <summary>
/// A Jellyfin service the code under test is not expected to call: every member throws, naming itself, so a
/// test that starts reaching it fails loudly. Stub a member deliberately in a dedicated fake when one is needed.
/// </summary>
public class Unstubbed : DispatchProxy
{
    public static T Create<T>()
        where T : class
        => DispatchProxy.Create<T, Unstubbed>();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        => throw new NotSupportedException(
            $"{targetMethod?.DeclaringType?.Name}.{targetMethod?.Name} is not stubbed. Add it deliberately - see Support/ControllerHarness.cs.");
}
