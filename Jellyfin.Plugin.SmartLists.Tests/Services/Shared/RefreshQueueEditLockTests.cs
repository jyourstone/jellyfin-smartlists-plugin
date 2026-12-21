using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.Shared;

/// <summary>
/// Which edits wait for the operation in flight: the ones that delete Jellyfin items. A refresh that is
/// still running would write those items again. Every other edit must stay instant.
/// </summary>
public class RefreshQueueEditLockTests
{
    private const string UserA = "11111111111111111111111111111111";
    private const string UserB = "22222222222222222222222222222222";

    private static SmartPlaylistDto Playlist(params string[] users) => new()
    {
        Name = "List",
        UserPlaylists = [.. users.Select(u => new SmartPlaylistDto.UserPlaylistMapping { UserId = u })],
    };

    private static bool Deletes(SmartListDto stored, SmartListDto edited, bool canChangeUsers = true)
        => RefreshQueueService.EditDeletesJellyfinItems(stored, edited, canChangeUsers, userManager: null);

    [Fact]
    public void PlainEdit_DoesNotWait()
    {
        var edited = Playlist(UserA, UserB);
        edited.Name = "Renamed";
        edited.RandomGroupSelection = null;

        Assert.False(Deletes(Playlist(UserA, UserB), edited));
        Assert.False(Deletes(new SmartCollectionDto { Name = "Collection" }, new SmartCollectionDto { Name = "Renamed", MaxItems = 5 }));
    }

    [Fact]
    public void TurningTheListOff_Waits()
    {
        var edited = Playlist(UserA);
        edited.Enabled = false;

        Assert.True(Deletes(Playlist(UserA), edited));
        Assert.True(Deletes(new SmartCollectionDto { Name = "Collection" }, new SmartCollectionDto { Name = "Collection", Enabled = false }));
    }

    [Fact]
    public void EditingAListThatIsAlreadyOff_OrTurningItOn_DoesNotWait()
    {
        var off = Playlist(UserA);
        off.Enabled = false;
        var stillOff = Playlist(UserA);
        stillOff.Enabled = false;

        Assert.False(Deletes(off, stillOff));
        Assert.False(Deletes(off, Playlist(UserA)));
    }

    [Fact]
    public void ConvertingTheList_Waits()
    {
        Assert.True(Deletes(Playlist(UserA), new SmartCollectionDto { Name = "List" }));
        Assert.True(Deletes(new SmartCollectionDto { Name = "List" }, Playlist(UserA)));
    }

    [Fact]
    public void TakingAUserOffAPlaylist_Waits()
        => Assert.True(Deletes(Playlist(UserA, UserB), Playlist(UserA)));

    [Fact]
    public void AddingAUser_DoesNotWait()
        => Assert.False(Deletes(Playlist(UserA), Playlist(UserA, UserB)));

    [Fact]
    public void SameUsersWrittenDifferently_DoNotWait()
        => Assert.False(Deletes(Playlist(UserA), Playlist(Guid.Parse(UserA).ToString("D").ToUpperInvariant())));

    [Fact]
    public void EditThatNamesNoUsers_KeepsTheStoredOnes_AndDoesNotWait()
        => Assert.False(Deletes(Playlist(UserA, UserB), new SmartPlaylistDto { Name = "List" }));

    [Fact]
    public void EndpointThatIgnoresTheEditedUsers_DoesNotWaitForThem()
        => Assert.False(Deletes(Playlist(UserA, UserB), Playlist(UserA), canChangeUsers: false));

    [Fact]
    public void AllUsersPlaylist_NarrowedToSomeUsers_Waits_ButStayingOrBecomingAllUsersDoesNot()
    {
        // An all-users list is for every Jellyfin user, whatever mappings it happens to store
        var users = TestItems.UserManagerWithUsers(TestItems.User, TestItems.OtherUser);
        var first = TestItems.User.Id.ToString("N");
        var allUsers = new SmartPlaylistDto { Name = "List", AllUsers = true };
        var stillAllUsers = new SmartPlaylistDto { Name = "Renamed", AllUsers = true };

        Assert.True(RefreshQueueService.EditDeletesJellyfinItems(allUsers, Playlist(first), canChangeUsers: true, users));
        Assert.False(RefreshQueueService.EditDeletesJellyfinItems(allUsers, stillAllUsers, canChangeUsers: true, users));
        Assert.False(RefreshQueueService.EditDeletesJellyfinItems(Playlist(first), allUsers, canChangeUsers: true, users));
    }
}
