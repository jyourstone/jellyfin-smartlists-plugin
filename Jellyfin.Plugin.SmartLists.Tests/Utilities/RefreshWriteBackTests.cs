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
