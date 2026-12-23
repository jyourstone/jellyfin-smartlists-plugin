using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Utilities;

namespace Jellyfin.Plugin.SmartLists.Tests.Utilities;

/// <summary>
/// What <see cref="RefreshWriteBack"/> copies from a refresh's copy of a list onto the latest stored one,
/// and what it leaves to the editor (#593).
/// </summary>
public class RefreshWriteBackTests
{
    private const string UserA = "11111111111111111111111111111111";
    private const string UserB = "22222222222222222222222222222222";

    private static SmartPlaylistDto Playlist(params (string UserId, string? PlaylistId)[] users) => new()
    {
        Name = "List",
        UserPlaylists = [.. users.Select(u => new SmartPlaylistDto.UserPlaylistMapping { UserId = u.UserId, JellyfinPlaylistId = u.PlaylistId })],
    };

    [Fact]
    public void Playlist_EditSurvives_AndRefreshStateIsCopied()
    {
        var refreshed = Playlist((UserA, "new-id"));
        refreshed.RandomGroupSelection = new RandomGroupSelectionDto { Enabled = true, GroupBy = "SeriesName", MinimumItems = 1 };
        refreshed.LastRefreshed = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        refreshed.ItemCount = 42;
        refreshed.TotalRuntimeMinutes = 90.5;

        // Saved while the refresh ran: Random Group Selection unticked, list renamed
        var latest = Playlist((UserA, "old-id"));
        latest.Name = "Renamed";

        RefreshWriteBack.CopyTo(refreshed, latest);

        Assert.Null(latest.RandomGroupSelection);
        Assert.Equal("Renamed", latest.Name);
        Assert.Equal(refreshed.LastRefreshed, latest.LastRefreshed);
        Assert.Equal(42, latest.ItemCount);
        Assert.Equal(90.5, latest.TotalRuntimeMinutes);
        Assert.Equal("new-id", Assert.Single(latest.UserPlaylists!).JellyfinPlaylistId);
    }

    [Fact]
    public void Playlist_UserRemovedByTheEdit_IsNotAddedBack()
    {
        var refreshed = Playlist((UserA, "a-id"), (UserB, "b-id"));
        var latest = Playlist((UserA, null));

        RefreshWriteBack.CopyTo(refreshed, latest);

        var mapping = Assert.Single(latest.UserPlaylists!);
        Assert.Equal(UserA, mapping.UserId);
        Assert.Equal("a-id", mapping.JellyfinPlaylistId);
    }

    [Fact]
    public void Playlist_UserAddedByTheEdit_KeepsItsOwnState()
    {
        var refreshed = Playlist((UserA, "a-id"));
        var latest = Playlist((UserA, null), (UserB, null));

        RefreshWriteBack.CopyTo(refreshed, latest);

        Assert.Equal("a-id", latest.UserPlaylists![0].JellyfinPlaylistId);
        Assert.Null(latest.UserPlaylists[1].JellyfinPlaylistId);
    }

    [Fact]
    public void Playlist_ClearedId_IsCopied()
    {
        // Below the list's minimum item count the refresh deletes the Jellyfin playlist and clears its ID
        var refreshed = Playlist((UserA, null));
        var latest = Playlist((UserA, "old-id"));

        RefreshWriteBack.CopyTo(refreshed, latest);

        Assert.Null(latest.UserPlaylists![0].JellyfinPlaylistId);
    }

    [Fact]
    public void Playlist_UserIdsMatchAcrossGuidFormats()
    {
        var refreshed = Playlist((UserA, "a-id"));
        var latest = Playlist((Guid.Parse(UserA).ToString("D").ToUpperInvariant(), null));

        RefreshWriteBack.CopyTo(refreshed, latest);

        Assert.Equal("a-id", latest.UserPlaylists![0].JellyfinPlaylistId);
    }

    [Fact]
    public void AllUsersPlaylist_TakesTheUsersTheRefreshResolved()
    {
        // The refresh expands an all-users list to Jellyfin's current users, so a new user appears here
        var refreshed = Playlist((UserA, "a-id"), (UserB, "b-id"));
        refreshed.AllUsers = true;
        var latest = Playlist((UserA, "a-id"));
        latest.AllUsers = true;

        RefreshWriteBack.CopyTo(refreshed, latest);

        Assert.Equal([UserA, UserB], latest.UserPlaylists!.Select(m => m.UserId));
        Assert.Equal("b-id", latest.UserPlaylists![1].JellyfinPlaylistId);
    }

    [Fact]
    public void Playlist_ChangedFromAllUsersByTheEdit_KeepsTheEditedUsers()
    {
        var refreshed = Playlist((UserA, "a-id"), (UserB, "b-id"));
        refreshed.AllUsers = true;
        var latest = Playlist((UserB, null));

        RefreshWriteBack.CopyTo(refreshed, latest);

        var mapping = Assert.Single(latest.UserPlaylists!);
        Assert.Equal(UserB, mapping.UserId);
        Assert.Equal("b-id", mapping.JellyfinPlaylistId);
    }

    [Fact]
    public void CopyJellyfinIds_LeavesTheStatisticsAlone()
    {
        // Disabling removes the Jellyfin playlists without refreshing the list
        var disabled = Playlist((UserA, null));
        disabled.ItemCount = 1;
        var latest = Playlist((UserA, "a-id"));
        latest.ItemCount = 42;

        RefreshWriteBack.CopyJellyfinIds(disabled, latest);

        Assert.Null(latest.UserPlaylists![0].JellyfinPlaylistId);
        Assert.Equal(42, latest.ItemCount);
    }

    [Fact]
    public void CopyToEdit_AllUsersPlaylist_KeepsTheUsersTheEditSettledOn()
    {
        // The edit knows a Jellyfin user (B) who joined after the last refresh; the stored copy does not yet
        var stored = Playlist((UserA, "a-id"));
        stored.AllUsers = true;
        stored.ItemCount = 12;
        var edited = Playlist((UserA, null), (UserB, null));
        edited.AllUsers = true;

        RefreshWriteBack.CopyToEdit(stored, edited, editRemovedJellyfinItems: false);

        Assert.Equal([UserA, UserB], edited.UserPlaylists!.Select(m => m.UserId));
        Assert.Equal("a-id", edited.UserPlaylists![0].JellyfinPlaylistId);
        Assert.Null(edited.UserPlaylists[1].JellyfinPlaylistId);
        Assert.Equal(12, edited.ItemCount);
    }

    [Fact]
    public void CopyToEdit_AllUsersPlaylist_AlsoKeepsAUserTheRefreshAddedMeanwhile()
    {
        // The refresh added a Jellyfin user (B) and their playlist after the edit loaded the list
        var stored = Playlist((UserA, "a-id"), (UserB, "b-id"));
        stored.AllUsers = true;
        var edited = Playlist((UserA, null));
        edited.AllUsers = true;

        RefreshWriteBack.CopyToEdit(stored, edited, editRemovedJellyfinItems: false);

        Assert.Equal([UserA, UserB], edited.UserPlaylists!.Select(m => m.UserId));
        Assert.Equal(["a-id", "b-id"], edited.UserPlaylists!.Select(m => m.JellyfinPlaylistId));
    }

    [Fact]
    public void CopyToEdit_ExplicitUsers_DoesNotAddStoredUsers()
    {
        // The edit took user B off the list; the stored copy still has them
        var stored = Playlist((UserA, "a-id"), (UserB, "b-id"));
        var edited = Playlist((UserA, null));

        RefreshWriteBack.CopyToEdit(stored, edited, editRemovedJellyfinItems: false);

        Assert.Equal("a-id", Assert.Single(edited.UserPlaylists!).JellyfinPlaylistId);
    }

    [Fact]
    public void CopyToEdit_TakesTheStoredCustomImages()
    {
        // An image was deleted through its own endpoint after the edit loaded the list
        var storedPlaylist = Playlist((UserA, "a-id"));
        var editedPlaylist = Playlist((UserA, "a-id"));
        editedPlaylist.SetCustomImage("Primary", "primary.jpg");
        var storedCollection = new SmartCollectionDto { Name = "Collection" };
        storedCollection.SetCustomImage("Backdrop", "backdrop.jpg");
        var editedCollection = new SmartCollectionDto { Name = "Renamed" };

        RefreshWriteBack.CopyToEdit(storedPlaylist, editedPlaylist, editRemovedJellyfinItems: false);
        RefreshWriteBack.CopyToEdit(storedCollection, editedCollection, editRemovedJellyfinItems: true);

        Assert.Null(editedPlaylist.CustomImages);
        Assert.Equal("backdrop.jpg", editedCollection.CustomImages!["Backdrop"]);
        Assert.Equal("Renamed", editedCollection.Name);
    }

    [Fact]
    public void CopyToEdit_EditThatRemovedJellyfinItems_KeepsItsClearedIds()
    {
        // The edit turned the list off and removed its playlists; the stored copy still has the old IDs
        var stored = Playlist((UserA, "a-id"));
        stored.ItemCount = 12;
        stored.SetCustomImage("Primary", "primary.jpg");
        var edited = Playlist((UserA, null));
        edited.Enabled = false;
        edited.ItemCount = 3;

        RefreshWriteBack.CopyToEdit(stored, edited, editRemovedJellyfinItems: true);

        Assert.Null(edited.UserPlaylists![0].JellyfinPlaylistId);
        Assert.Equal(3, edited.ItemCount);
        Assert.Equal("primary.jpg", edited.CustomImages!["Primary"]);
    }

    // Whether the listed users may manage a playlist is decided on the admin page only. A copy read a while
    // ago (an edit that left the option out, a scheduled job) takes it from the latest stored copy, so a
    // switch-off saved in between is not undone, and neither is a switch-on.
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, null)]
    [InlineData(false, true)]
    [InlineData(null, true)]
    public void KeepListedUsersCanManage_TakesTheLatestStoredValue(bool? copyHas, bool? storedHas)
    {
        var stored = Playlist((UserA, null), (UserB, null));
        stored.ListedUsersCanManage = storedHas;
        var copy = Playlist((UserA, null), (UserB, null));
        copy.ListedUsersCanManage = copyHas;

        RefreshWriteBack.KeepListedUsersCanManage(stored, copy);

        Assert.Equal(storedHas, copy.ListedUsersCanManage);
        Assert.Equal(storedHas, stored.ListedUsersCanManage);
    }

    [Fact]
    public void CustomImages_SetAndRemove_KeepNoEmptyMap()
    {
        var list = new SmartCollectionDto { Name = "Collection" };

        list.RemoveCustomImage("Primary");
        Assert.Null(list.CustomImages);

        list.SetCustomImage("Primary", "primary.jpg");
        list.SetCustomImage("Backdrop", "backdrop.jpg");
        list.RemoveCustomImage("Primary");
        Assert.Equal(new Dictionary<string, string> { ["Backdrop"] = "backdrop.jpg" }, list.CustomImages);

        list.RemoveCustomImage("Backdrop");
        Assert.Null(list.CustomImages);
    }

    [Fact]
    public void Collection_EditSurvives_AndRefreshStateIsCopied()
    {
        var refreshed = new SmartCollectionDto
        {
            Name = "Collection",
            MaxItems = 10,
            JellyfinCollectionId = "new-id",
            LastRefreshed = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc),
            ItemCount = 7,
            TotalRuntimeMinutes = 630,
        };
        var latest = new SmartCollectionDto { Name = "Renamed", MaxItems = 25, JellyfinCollectionId = "old-id" };

        RefreshWriteBack.CopyTo(refreshed, latest);

        Assert.Equal("Renamed", latest.Name);
        Assert.Equal(25, latest.MaxItems);
        Assert.Equal("new-id", latest.JellyfinCollectionId);
        Assert.Equal(refreshed.LastRefreshed, latest.LastRefreshed);
        Assert.Equal(7, latest.ItemCount);
        Assert.Equal(630, latest.TotalRuntimeMinutes);
    }
}
