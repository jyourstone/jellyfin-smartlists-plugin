using System;
using Jellyfin.Plugin.SmartLists.Core.Models;

namespace Jellyfin.Plugin.SmartLists.Utilities
{
    /// <summary>
    /// Copies what a refresh produced onto the latest stored copy of a list. A refresh works on the copy it
    /// loaded when it started, so writing that whole copy back would undo any edit saved while it ran.
    /// Only the state a refresh owns is copied: statistics and the IDs of the Jellyfin items it wrote.
    /// Anything else a refresh sets on its copy is not persisted unless it is added here.
    /// </summary>
    public static class RefreshWriteBack
    {
        public static void CopyTo(SmartCollectionDto refreshed, SmartCollectionDto latest)
        {
            ArgumentNullException.ThrowIfNull(refreshed);
            ArgumentNullException.ThrowIfNull(latest);

            CopyStatistics(refreshed, latest);
            latest.JellyfinCollectionId = refreshed.JellyfinCollectionId;
        }

        public static void CopyTo(SmartPlaylistDto refreshed, SmartPlaylistDto latest)
        {
            ArgumentNullException.ThrowIfNull(refreshed);
            ArgumentNullException.ThrowIfNull(latest);

            CopyStatistics(refreshed, latest);

            if (refreshed.AllUsers && latest.AllUsers)
            {
                // An all-users list takes its users from Jellyfin at refresh time
                latest.UserPlaylists = refreshed.UserPlaylists;
                return;
            }

            // Which users the list is for belongs to the editor: only users still on the list get an ID.
            // Both copies come from the store's loader, which has already folded the legacy single-user
            // fields into UserPlaylists.
            foreach (var mapping in latest.UserPlaylists ?? [])
            {
                if (PlaylistUserResolver.FindMapping(refreshed, mapping.UserId) is { } refreshedMapping)
                {
                    mapping.JellyfinPlaylistId = refreshedMapping.JellyfinPlaylistId;
                }
            }
        }

        private static void CopyStatistics(SmartListDto refreshed, SmartListDto latest)
        {
            latest.LastRefreshed = refreshed.LastRefreshed;
            latest.ItemCount = refreshed.ItemCount;
            latest.TotalRuntimeMinutes = refreshed.TotalRuntimeMinutes;
        }
    }
}
