using System.Reflection;
using System.Text.RegularExpressions;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.SmartLists.Api.Controllers;
using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.Enums;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

namespace Jellyfin.Plugin.SmartLists.Tests.Api.Controllers;

/// <summary>
/// Who may do what to a list through the user page API, pinned per action and caller. The conventions come
/// from the controller itself:
/// <list type="bullet">
/// <item>A playlist is the caller's when <c>IsUserInPlaylist</c> says so: they are in its <c>UserPlaylists</c>
/// (or its legacy <c>UserId</c>) and it is not an all-users playlist, which only the admin page manages. A
/// playlist for several users is theirs only when the admin set its <c>ListedUsersCanManage</c> to true; one
/// saved before that option existed has no value and counts as off.</item>
/// <item>A collection is the caller's when they are its <c>UserId</c>. Changing it also needs the "manage
/// collections" permission (<c>CanUserManageCollections</c>, as <c>RefuseUnlessOwnedAsync</c> and
/// <c>ExecuteListAction</c> check); reading it does not (<c>GetSmartList</c>).</item>
/// <item>Someone else's list answers <see cref="ForbidResult"/>, a missing one 404.</item>
/// </list>
/// A refused request leaves the list's folder (config.json and images) exactly as it was and queues nothing.
/// </summary>
public sealed class UserSmartListControllerAuthorizationTests : IDisposable
{
    private readonly ControllerHarness _h = new();

    public void Dispose() => _h.Dispose();

    public enum Scenario
    {
        /// <summary>The caller's own playlist; the caller may manage collections.</summary>
        OwnPlaylist,

        /// <summary>The caller's own playlist; the caller may not manage collections.</summary>
        OwnPlaylistNoPermission,

        /// <summary>
        /// Another user's playlist that is shared with the caller through UserPlaylists (not all-users), saved
        /// before ListedUsersCanManage existed (no value, which counts as off, as false does).
        /// </summary>
        SharedPlaylistMember,

        /// <summary>As <see cref="SharedPlaylistMember"/>, with ListedUsersCanManage true.</summary>
        SharedPlaylistMemberManageOn,

        /// <summary>An all-users playlist whose UserPlaylists include the caller, as a refresh leaves it.</summary>
        AllUsersPlaylistMember,

        /// <summary>Another user's playlist.</summary>
        OthersPlaylist,

        /// <summary>The caller's own collection; the caller may manage collections.</summary>
        OwnCollection,

        /// <summary>The caller's own collection; the caller may not manage collections.</summary>
        OwnCollectionNoPermission,

        /// <summary>Another user's collection; the caller may manage collections.</summary>
        OthersCollection,

        /// <summary>No list has the id.</summary>
        Missing,
    }

    public enum Outcome
    {
        /// <summary>A 2xx result.</summary>
        Allowed,

        /// <summary><see cref="ForbidResult"/>: not the caller's list.</summary>
        Forbid,

        /// <summary>403 with the "manage collections" permission message.</summary>
        NoPermission,

        /// <summary>404.</summary>
        NotFound,
    }

    private const Outcome A = Outcome.Allowed;
    private const Outcome F = Outcome.Forbid;
    private const Outcome P = Outcome.NoPermission;
    private const Outcome N = Outcome.NotFound;

    /// <summary>
    /// One row per action, named after the controller method it calls, one column per <see cref="Scenario"/>, in
    /// declaration order. "UpdateSmartList (convert)" is the PUT that changes the list's type. GetImageFile is
    /// [AllowAnonymous] and serves any list's image by design. A shared playlist's member counts as its owner for
    /// every action, deleting and converting included, only when the admin switched ListedUsersCanManage on.
    /// Switched off, or saved before the switch existed (no value), every action answers as for an all-users
    /// playlist. UploadImage and DeleteImage on an own collection without the permission answered 200 until they
    /// were given the check the other writes make. <see cref="EveryUserPageActionOnAListId_HasAMatrixRow"/> keeps
    /// a new action on a list id from going without a row.
    /// </summary>
    private static readonly (string Action, Outcome[] Cells)[] Table =
    [
        //                            OwnPL  OwnPL   Shared  Shared  AllUsers Others  OwnCol OwnCol  Others  Missing
        //                                   NoPerm  no val  on      member   PL             NoPerm  Col
        ("GetSmartList",              [A,    A,      F,      A,      F,       F,      A,     A,      F,      N]),
        ("EnableSmartList",           [A,    A,      F,      A,      F,       F,      A,     P,      F,      N]),
        ("DisableSmartList",          [A,    A,      F,      A,      F,       F,      A,     P,      F,      N]),
        ("UpdateSmartList",           [A,    A,      F,      A,      F,       F,      A,     P,      F,      N]),
        ("UpdateSmartList (convert)", [A,    P,      F,      A,      F,       F,      A,     P,      F,      N]),
        ("DeleteSmartList",           [A,    A,      F,      A,      F,       F,      A,     P,      F,      N]),
        ("RefreshSmartList",          [A,    A,      F,      A,      F,       F,      A,     P,      F,      N]),
        ("UploadImage",               [A,    A,      F,      A,      F,       F,      A,     P,      F,      N]),
        ("DeleteImage",               [A,    A,      F,      A,      F,       F,      A,     P,      F,      N]),
        ("GetImages",                 [A,    A,      F,      A,      F,       F,      A,     A,      F,      N]),
        ("GetImageFile",              [A,    A,      A,      A,      A,       A,      A,     A,      A,      N]),
    ];

    public static TheoryData<string, Scenario, Outcome> Matrix
    {
        get
        {
            var data = new TheoryData<string, Scenario, Outcome>();
            var scenarios = Enum.GetValues<Scenario>();
            foreach (var (action, cells) in Table)
            {
                Assert.Equal(scenarios.Length, cells.Length);
                for (var i = 0; i < scenarios.Length; i++)
                {
                    data.Add(action, scenarios[i], cells[i]);
                }
            }

            return data;
        }
    }

    private static readonly Dictionary<string, Func<ControllerHarness, UserSmartListController, string, Task<IActionResult>>> Actions = new()
    {
        ["GetSmartList"] = async (_, c, id) => Unwrap(await c.GetSmartList(id)),
        ["EnableSmartList"] = async (_, c, id) => await c.EnableSmartList(id),
        ["DisableSmartList"] = async (_, c, id) => await c.DisableSmartList(id),
        ["UpdateSmartList"] = async (h, c, id) => Unwrap(await c.UpdateSmartList(id, await RenamedAsync(h, id))),
        ["UpdateSmartList (convert)"] = async (h, c, id) => Unwrap(await c.UpdateSmartList(id, await ConvertedAsync(h, id))),
        ["DeleteSmartList"] = async (_, c, id) => await c.DeleteSmartList(id),
        ["RefreshSmartList"] = async (_, c, id) => await c.RefreshSmartList(id),
        ["UploadImage"] = async (_, c, id) => Unwrap(await c.UploadImage(id, ControllerHarness.ImageFile("backdrop.png"), "Backdrop")),
        ["DeleteImage"] = async (_, c, id) => await c.DeleteImage(id, "Primary"),
        ["GetImages"] = async (_, c, id) => Unwrap(await c.GetImages(id)),
        ["GetImageFile"] = (_, c, id) => Task.FromResult<IActionResult>(c.GetImageFile(id, "Primary")),
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task Action_AnswersTheCallerByTheConvention(string action, Scenario scenario, Outcome expected)
    {
        var (caller, listId) = await ArrangeAsync(scenario);
        var before = _h.FolderSnapshot(listId);

        var result = await Actions[action](_h, _h.UserController(caller), listId);

        AssertOutcome(expected, result);
        if (expected != Outcome.Allowed)
        {
            Assert.Equal(before, _h.FolderSnapshot(listId));
            Assert.Empty(_h.QueuedRefreshes());
        }
    }

    /// <summary>Routed actions on a list id that need no row in <see cref="Table"/>, each with the reason.</summary>
    private static readonly string[] ActionsWithoutARow =
    [
        // [AllowAnonymous] by design: the image preview URL cannot carry the Jellyfin auth header, and the action
        // serves any list's image (pinned in ControllerContractTests). It has a row all the same.
        nameof(UserSmartListController.GetImageFile),
    ];

    /// <summary>
    /// A new action on <c>{id}</c> must answer every caller by the convention too, so it cannot be added without
    /// a row in <see cref="Table"/>.
    /// </summary>
    [Fact]
    public void EveryUserPageActionOnAListId_HasAMatrixRow()
    {
        var actionsOnAListId = typeof(UserSmartListController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttributes(inherit: true).OfType<IRouteTemplateProvider>()
                .Any(r => r.Template != null && Regex.IsMatch(r.Template, @"\{id[:?}]")))
            .Select(m => m.Name)
            .ToList();
        Assert.Contains(nameof(UserSmartListController.UpdateSmartList), actionsOnAListId); // anti-vacuity

        var rows = Table.Select(row => row.Action).ToHashSet(StringComparer.Ordinal);
        Assert.Empty(actionsOnAListId.Except(ActionsWithoutARow).Where(action => !rows.Contains(action)));
    }

    /// <summary>
    /// Of the shared playlists, only the one switched on is listed: not one switched off, nor one saved before the
    /// switch existed (no value). The caller's own playlists are listed whatever their value.
    /// </summary>
    [Fact]
    public async Task GetUserPlaylists_ListsTheCallersOwnAndSharedLists_AndNothingElse()
    {
        var owner = _h.AddUser("owner", canManageCollections: true);
        var caller = _h.AddUser("caller");
        var own = await _h.SeedPlaylistAsync(caller);
        var ownOff = await _h.SeedPlaylistAsync(caller, p => p.ListedUsersCanManage = false);
        var shared = await _h.SeedSharedPlaylistAsync(owner, caller, listedUsersCanManage: true);
        // Read without the permission, as GetSmartList does
        var ownCollection = await _h.SeedCollectionAsync(caller);
        await _h.SeedSharedPlaylistAsync(owner, caller, listedUsersCanManage: null);
        await _h.SeedSharedPlaylistAsync(owner, caller, listedUsersCanManage: false);
        await _h.SeedPlaylistAsync(owner);
        await _h.SeedPlaylistAsync(owner, p => { p.AllUsers = true; p.UserPlaylists = [Mapping(owner), Mapping(caller)]; });
        await _h.SeedCollectionAsync(owner);
        var controller = _h.UserController(caller);

        string?[] expected = [.. new[] { own.Id, ownOff.Id, shared.Id, ownCollection.Id }.Order()];
        Assert.Equal(expected, Ids((await controller.GetUserPlaylists()).Result));
        Assert.Equal(expected, Ids((await controller.GetUserPlaylistsBase()).Result));
    }

    /// <summary>
    /// Queues what <see cref="GetUserPlaylists_ListsTheCallersOwnAndSharedLists_AndNothingElse"/> lists, all enabled
    /// here. The shared playlists not switched on are not the caller's lists at all, so they are not counted as skipped
    /// either.
    /// </summary>
    [Fact]
    public async Task RefreshUserLists_QueuesOnlyTheCallersOwnAndSharedLists()
    {
        var owner = _h.AddUser("owner", canManageCollections: true);
        var caller = _h.AddUser("caller", canManageCollections: true);
        var own = await _h.SeedPlaylistAsync(caller);
        var ownOff = await _h.SeedPlaylistAsync(caller, p => p.ListedUsersCanManage = false);
        var shared = await _h.SeedSharedPlaylistAsync(owner, caller, listedUsersCanManage: true);
        var ownCollection = await _h.SeedCollectionAsync(caller);
        await _h.SeedSharedPlaylistAsync(owner, caller, listedUsersCanManage: null);
        await _h.SeedSharedPlaylistAsync(owner, caller, listedUsersCanManage: false);
        await _h.SeedPlaylistAsync(owner);
        await _h.SeedPlaylistAsync(owner, p => { p.AllUsers = true; p.UserPlaylists = [Mapping(owner), Mapping(caller)]; });
        await _h.SeedCollectionAsync(owner);

        var result = Assert.IsType<OkObjectResult>(await _h.UserController(caller).RefreshUserLists());

        Assert.Equal(
            new[] { own.Id, ownOff.Id, shared.Id, ownCollection.Id }.Order(),
            _h.QueuedRefreshes().Select(q => q.ListId).Order());
        Assert.Equal((4, 0), (Count(result, "queuedCount"), Count(result, "skippedCount")));
    }

    [Fact]
    public async Task CreateUserSmartList_Playlist_IsTheCallersAlone_WhateverTheBodySays()
    {
        var other = _h.AddUser("other");
        var caller = _h.AddUser("caller");
        var others = await _h.SeedPlaylistAsync(other);
        var othersBefore = _h.FolderSnapshot(others.Id!);
        var body = new SmartPlaylistDto
        {
            Id = others.Id,
            Name = "Mine",
            MediaTypes = [MediaTypes.Movie],
            UserId = other.Id.ToString("N"),
            AllUsers = true,
            UserPlaylists = [Mapping(other)],
        };

        var created = Assert.IsType<CreatedAtActionResult>((await _h.UserController(caller).CreateUserSmartList(body)).Result);

        // A new list, not the other user's one the body named
        var id = Assert.IsAssignableFrom<SmartListDto>(created.Value).Id;
        Assert.NotEqual(others.Id, id);
        Assert.Equal(othersBefore, _h.FolderSnapshot(others.Id!));
        var stored = (await _h.Playlists.GetByIdAsync(Guid.Parse(id!)))!;
        Assert.False(stored.AllUsers);
        Assert.Equal(caller.Id.ToString("N"), Assert.Single(stored.UserPlaylists!).UserId);
    }

    [Fact]
    public async Task CreateUserSmartList_Collection_IsTheCallers_WhenTheyMayManageCollections()
    {
        var other = _h.AddUser("other");
        var caller = _h.AddUser("caller", canManageCollections: true);
        var body = new SmartPlaylistDto
        {
            Type = SmartListType.Collection,
            Name = "My collection",
            MediaTypes = [MediaTypes.Movie],
            UserId = other.Id.ToString("N"),
        };

        var created = Assert.IsType<CreatedAtActionResult>((await _h.UserController(caller).CreateUserSmartList(body)).Result);

        var id = Assert.IsAssignableFrom<SmartListDto>(created.Value).Id;
        Assert.Equal(caller.Id.ToString("N"), (await _h.Collections.GetByIdAsync(Guid.Parse(id!)))!.UserId);
    }

    [Fact]
    public async Task CreateUserSmartList_Collection_IsRefused_WithoutThePermission()
    {
        var caller = _h.AddUser("caller");
        var body = new SmartPlaylistDto
        {
            Type = SmartListType.Collection,
            Name = "My collection",
            MediaTypes = [MediaTypes.Movie],
        };

        var result = Assert.IsType<ObjectResult>((await _h.UserController(caller).CreateUserSmartList(body)).Result);

        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Empty(await _h.Collections.GetAllAsync());
        Assert.Empty(_h.QueuedRefreshes());
    }

    [Fact]
    public async Task CreateUserPlaylist_IsTheCallers()
    {
        var caller = _h.AddUser("caller");
        var request = new UserSmartListController.CreatePlaylistRequest { Name = "Mine", MediaTypes = [MediaTypes.Movie] };

        var created = Assert.IsType<CreatedAtActionResult>((await _h.UserController(caller).CreateUserPlaylist(request)).Result);

        var id = Assert.IsType<SmartPlaylistDto>(created.Value).Id;
        var stored = (await _h.Playlists.GetByIdAsync(Guid.Parse(id!)))!;
        Assert.False(stored.AllUsers);
        Assert.Equal(caller.Id.ToString("N"), Assert.Single(stored.UserPlaylists!).UserId);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void GetUserCapabilities_ReportsTheCollectionPermission(bool canManageCollections, bool isAdmin, bool expected)
    {
        var caller = _h.AddUser("caller", canManageCollections, isAdmin);

        var value = Assert.IsType<OkObjectResult>(_h.UserController(caller).GetUserCapabilities().Result).Value!;

        Assert.Equal(true, value.GetType().GetProperty("CanCreatePlaylists")!.GetValue(value));
        Assert.Equal(expected, value.GetType().GetProperty("CanCreateCollections")!.GetValue(value));
    }

    [Fact]
    public void GetFields_AnswersAnyCaller()
    {
        Assert.IsType<OkObjectResult>(_h.UserController(_h.AddUser("caller")).GetFields().Result);
    }

    private async Task<(User Caller, string ListId)> ArrangeAsync(Scenario scenario)
    {
        var owner = _h.AddUser("owner", canManageCollections: true);
        var caller = _h.AddUser(
            "caller",
            canManageCollections: scenario is not (Scenario.OwnPlaylistNoPermission or Scenario.OwnCollectionNoPermission));

        SmartListDto? list = scenario switch
        {
            Scenario.OwnPlaylist or Scenario.OwnPlaylistNoPermission => await _h.SeedPlaylistAsync(caller),
            Scenario.SharedPlaylistMember => await _h.SeedSharedPlaylistAsync(owner, caller, listedUsersCanManage: null),
            Scenario.SharedPlaylistMemberManageOn => await _h.SeedSharedPlaylistAsync(owner, caller, listedUsersCanManage: true),
            Scenario.AllUsersPlaylistMember => await _h.SeedPlaylistAsync(owner, p =>
            {
                p.AllUsers = true;
                p.UserPlaylists = [Mapping(owner), Mapping(caller)];
            }),
            Scenario.OthersPlaylist => await _h.SeedPlaylistAsync(owner),
            Scenario.OwnCollection or Scenario.OwnCollectionNoPermission => await _h.SeedCollectionAsync(caller),
            Scenario.OthersCollection => await _h.SeedCollectionAsync(owner),
            _ => null,
        };

        if (list == null)
        {
            return (caller, Guid.NewGuid().ToString("D"));
        }

        await _h.SeedImageAsync(list.Id!, "Primary");
        return (caller, list.Id!);
    }

    private static async Task<SmartListDto> StoredAsync(ControllerHarness h, string id)
        => (SmartListDto?)await h.Playlists.GetByIdAsync(Guid.Parse(id))
            ?? (SmartListDto?)await h.Collections.GetByIdAsync(Guid.Parse(id))
            ?? new SmartPlaylistDto { Id = id, Name = "Missing", MediaTypes = [MediaTypes.Movie] };

    private static async Task<SmartListDto> RenamedAsync(ControllerHarness h, string id)
    {
        var list = await StoredAsync(h, id);
        list.Name = "Renamed " + Guid.NewGuid().ToString("N")[..8];
        return list;
    }

    private static async Task<SmartListDto> ConvertedAsync(ControllerHarness h, string id)
    {
        var list = await StoredAsync(h, id);
        return list is SmartCollectionDto
            ? new SmartPlaylistDto { Id = id, Name = list.Name, MediaTypes = list.MediaTypes }
            : new SmartCollectionDto { Id = id, Name = list.Name, MediaTypes = list.MediaTypes };
    }

    private static SmartPlaylistDto.UserPlaylistMapping Mapping(User user) => new() { UserId = user.Id.ToString("N") };

    /// <summary>A count the answer carries, as the user page reads it.</summary>
    private static int Count(ObjectResult result, string property)
        => (int)result.Value!.GetType().GetProperty(property)!.GetValue(result.Value)!;

    private static string?[] Ids(ActionResult? result)
        => [.. Assert.IsAssignableFrom<IEnumerable<SmartListDto>>(Assert.IsType<OkObjectResult>(result).Value).Select(l => l.Id).Order()];

    private static IActionResult Unwrap<T>(ActionResult<T> result)
        => result.Result ?? throw new InvalidOperationException("The action returned a bare value");

    private static void AssertOutcome(Outcome expected, IActionResult result)
    {
        var actual = Describe(result);
        switch (expected)
        {
            case Outcome.Allowed:
                Assert.Matches("^2[0-9][0-9]", actual);
                break;
            case Outcome.Forbid:
                Assert.Equal("Forbid", actual);
                break;
            case Outcome.NoPermission:
                Assert.StartsWith("403 ", actual);
                Assert.Contains("manage collections", actual);
                break;
            case Outcome.NotFound:
                Assert.StartsWith("404", actual);
                break;
        }
    }

    /// <summary>"Forbid", or the status code followed by the message, so a failure shows what came back.</summary>
    internal static string Describe(IActionResult result) => result switch
    {
        ForbidResult => "Forbid",
        ObjectResult o => $"{o.StatusCode ?? StatusCodes.Status200OK} {Message(o.Value)}",
        StatusCodeResult s => s.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture),
        FileResult => "200 file",
        _ => result.GetType().Name,
    };

    internal static string? Message(object? value)
        => value?.GetType().GetProperty("message")?.GetValue(value) as string
            ?? value?.GetType().GetProperty("error")?.GetValue(value) as string;
}
