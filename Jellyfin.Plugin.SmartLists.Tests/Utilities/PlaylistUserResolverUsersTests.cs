using System.Reflection;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Jellyfin.Plugin.SmartLists.Utilities;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.SmartLists.Tests.Utilities;

/// <summary>
/// Which users a smart playlist is for: "all users" expands to one mapping per server user, keeping the Jellyfin
/// playlist each existing user already has; otherwise the mappings (or, in files from before mappings existed, the
/// single UserId) decide.
/// </summary>
public class PlaylistUserResolverUsersTests
{
    private static readonly User Zed = new("zed", "authProviderId", "pwResetProviderId");
    private static readonly User Anna = new("Anna", "authProviderId", "pwResetProviderId");
    private static readonly User Bob = new("bob", "authProviderId", "pwResetProviderId");

    [Fact]
    public void AllUsers_AreEveryServerUser_ByNameIgnoringCase()
    {
        var users = PlaylistUserResolver.GetAllUsers(TestItems.UserManagerWithUsers(Zed, Anna, Bob));

        Assert.Equal(["Anna", "bob", "zed"], users.Select(u => u.Username));
    }

    /// <summary>A user manager that does not answer GetUsers() is read through its Users property instead.</summary>
    [Fact]
    public void AllUsers_FallBackToTheUsersProperty()
    {
        var manager = DispatchProxy.Create<IUserManager, UsersPropertyOnlyUserManager>();
        ((UsersPropertyOnlyUserManager)(object)manager).Users = [Bob, Anna];

        Assert.Equal(["Anna", "bob"], PlaylistUserResolver.GetAllUsers(manager).Select(u => u.Username));
    }

    [Fact]
    public void AllUsers_UnreadableUserManager_Throws()
    {
        var manager = DispatchProxy.Create<IUserManager, NoUsersUserManager>();

        Assert.Throws<MissingMethodException>(() => PlaylistUserResolver.GetAllUsers(manager));
        Assert.Throws<ArgumentNullException>(() => PlaylistUserResolver.GetAllUsers(null!));
    }

    /// <summary>
    /// Every server user gets a mapping, in name order; a user who already had a Jellyfin playlist keeps it
    /// (whatever format their id was stored in), users no longer on the server drop out, and the playlist becomes
    /// private, since each user now has their own copy.
    /// </summary>
    [Fact]
    public void ExpandAllUsers_MapsEveryUser_KeepingExistingPlaylists()
    {
        var gone = Guid.NewGuid();
        var playlist = new SmartPlaylistDto
        {
            Name = "For everyone",
            AllUsers = true,
            Public = true,
            UserPlaylists =
            [
                new SmartPlaylistDto.UserPlaylistMapping { UserId = Bob.Id.ToString("D").ToUpperInvariant(), JellyfinPlaylistId = "bobs" },
                new SmartPlaylistDto.UserPlaylistMapping { UserId = Bob.Id.ToString("N"), JellyfinPlaylistId = "duplicate" },
                new SmartPlaylistDto.UserPlaylistMapping { UserId = gone.ToString("N"), JellyfinPlaylistId = "gone" },
                new SmartPlaylistDto.UserPlaylistMapping { UserId = "not-a-user", JellyfinPlaylistId = "junk" },
            ],
        };

        PlaylistUserResolver.ExpandAllUsers(playlist, TestItems.UserManagerWithUsers(Zed, Bob, Anna));

        Assert.Equal(
            [(Anna.Id.ToString("N"), (string?)null), (Bob.Id.ToString("N"), "bobs"), (Zed.Id.ToString("N"), null)],
            playlist.UserPlaylists!.Select(m => (m.UserId, m.JellyfinPlaylistId)));
        Assert.False(playlist.Public);
    }

    [Fact]
    public void ExpandAllUsers_NotAllUsers_ChangesNothing()
    {
        var mapping = new SmartPlaylistDto.UserPlaylistMapping { UserId = Bob.Id.ToString("N"), JellyfinPlaylistId = "bobs" };
        var playlist = new SmartPlaylistDto { Name = "Bob's", Public = true, UserPlaylists = [mapping] };

        PlaylistUserResolver.ExpandAllUsers(playlist, DispatchProxy.Create<IUserManager, NoUsersUserManager>());

        Assert.Same(mapping, Assert.Single(playlist.UserPlaylists!));
        Assert.True(playlist.Public);
    }

    [Fact]
    public void EffectiveUsers_AllUsers_AreTheServerUsers()
    {
        var playlist = new SmartPlaylistDto { Name = "x", AllUsers = true, UserPlaylists = [Mapping(Guid.NewGuid())] };

        Assert.Equal(
            new[] { Anna.Id.ToString("N"), Bob.Id.ToString("N") }.Order(),
            PlaylistUserResolver.GetEffectiveUserIds(playlist, TestItems.UserManagerWithUsers(Anna, Bob)).Order());
    }

    /// <summary>Without a user manager to expand "all users", the stored mappings are used instead.</summary>
    [Fact]
    public void EffectiveUsers_AreTheMappedUsers_Normalized()
    {
        var a = Guid.NewGuid();
        var playlist = new SmartPlaylistDto
        {
            Name = "x",
            AllUsers = true,
            UserId = Guid.NewGuid().ToString(),
            UserPlaylists = [Mapping(a, "D"), Mapping(a, "N"), Mapping(Guid.Empty), new SmartPlaylistDto.UserPlaylistMapping { UserId = "junk" }],
        };

        Assert.Equal([a.ToString("N")], PlaylistUserResolver.GetEffectiveUserIds(playlist));
    }

    /// <summary>A file from before mappings existed names its only user in UserId.</summary>
    [Fact]
    public void EffectiveUsers_LegacyFile_IsTheSingleUser()
    {
        var legacy = Guid.NewGuid();

        Assert.Equal([legacy.ToString("N")], PlaylistUserResolver.GetEffectiveUserIds(new SmartPlaylistDto { Name = "x", UserId = legacy.ToString("D") }));
        Assert.Equal([legacy.ToString("N")], PlaylistUserResolver.GetEffectiveUserIds(new SmartPlaylistDto { Name = "x", UserId = legacy.ToString("D"), UserPlaylists = [] }));
        Assert.Empty(PlaylistUserResolver.GetEffectiveUserIds(new SmartPlaylistDto { Name = "x", UserId = Guid.Empty.ToString() }));
        Assert.Empty(PlaylistUserResolver.GetEffectiveUserIds(new SmartPlaylistDto { Name = "x", UserId = "junk" }));
        Assert.Empty(PlaylistUserResolver.GetEffectiveUserIds(new SmartPlaylistDto { Name = "x" }));
    }

    [Fact]
    public void FindMapping_MatchesTheUserInAnyIdFormat()
    {
        var a = Guid.NewGuid();
        var mapping = Mapping(a, "D");
        var playlist = new SmartPlaylistDto { Name = "x", UserPlaylists = [new SmartPlaylistDto.UserPlaylistMapping { UserId = "" }, mapping] };

        Assert.Same(mapping, PlaylistUserResolver.FindMapping(playlist, a.ToString("N").ToUpperInvariant()));
        Assert.Null(PlaylistUserResolver.FindMapping(playlist, Guid.NewGuid().ToString()));
        Assert.Null(PlaylistUserResolver.FindMapping(new SmartPlaylistDto { Name = "x" }, a.ToString()));
    }

    [Fact]
    public void NormalizeUserId_IsTheNFormat_OrTheInputWhenNotAGuid()
    {
        var id = Guid.NewGuid();

        Assert.Equal(id.ToString("N"), PlaylistUserResolver.NormalizeUserId(id.ToString("B")));
        Assert.Equal(id.ToString("N"), PlaylistUserResolver.NormalizeUserId(id));
        Assert.Equal("someone", PlaylistUserResolver.NormalizeUserId("someone"));
    }

    private static SmartPlaylistDto.UserPlaylistMapping Mapping(Guid user, string format = "N")
        => new() { UserId = user.ToString(format) };

    /// <summary>GetUsers() answers nothing usable; the users are on a public Users property.</summary>
    public class UsersPropertyOnlyUserManager : DispatchProxy
    {
        public List<User> Users { get; set; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name == "GetUsers" ? null : throw new NotSupportedException(targetMethod?.Name);
    }

    /// <summary>Neither GetUsers() nor a Users property answers.</summary>
    public class NoUsersUserManager : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name is "GetUsers" or "get_Users" ? null : throw new NotSupportedException(targetMethod?.Name);
    }
}
