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
            CopyJellyfinIds(refreshed, latest);
        }

        public static void CopyTo(SmartPlaylistDto refreshed, SmartPlaylistDto latest)
        {
            ArgumentNullException.ThrowIfNull(refreshed);
            ArgumentNullException.ThrowIfNull(latest);

            CopyStatistics(refreshed, latest);
            CopyJellyfinIds(refreshed, latest);
        }

        /// <summary>
        /// Copies only the Jellyfin item IDs, for a caller that removed or wrote Jellyfin items without
        /// refreshing the list (disabling it, for example).
        /// </summary>
        public static void CopyJellyfinIds(SmartCollectionDto source, SmartCollectionDto latest)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(latest);

            latest.JellyfinCollectionId = source.JellyfinCollectionId;
        }

        /// <inheritdoc cref="CopyJellyfinIds(SmartCollectionDto, SmartCollectionDto)"/>
        public static void CopyJellyfinIds(SmartPlaylistDto source, SmartPlaylistDto latest)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(latest);

            if (source.AllUsers && latest.AllUsers)
            {
                // An all-users list takes its users from Jellyfin at refresh time
                latest.UserPlaylists = source.UserPlaylists;
                return;
            }

            CopyPlaylistIdsByUser(source, latest);
        }

        /// <summary>
        /// For an edit that is about to be saved: takes over what others saved since the edit loaded the list
        /// and an edit never changes itself. That is always the custom images, which only the image endpoints
        /// change (whatever the request body said). Unless the edit removed Jellyfin items, it is also the
        /// statistics and Jellyfin IDs a refresh recorded; an edit that removed items waited for the queue
        /// and cleared IDs on purpose. The users stay the ones the edit settled on; an all-users list keeps
        /// those of both copies, since the edit and the last refresh may each know a Jellyfin user the other
        /// does not.
        /// </summary>
        public static void CopyToEdit(SmartPlaylistDto stored, SmartPlaylistDto edited, bool editRemovedJellyfinItems)
        {
            ArgumentNullException.ThrowIfNull(stored);
            ArgumentNullException.ThrowIfNull(edited);

            edited.CustomImages = stored.CustomImages;
            if (editRemovedJellyfinItems)
            {
                return;
            }

            CopyStatistics(stored, edited);
            CopyPlaylistIdsByUser(stored, edited);

            if (stored.AllUsers && edited.AllUsers)
            {
                // An all-users list is for every Jellyfin user: keep the ones a refresh added since the edit
                // loaded the list as well as the ones only the edit knows
                edited.UserPlaylists ??= [];
                foreach (var mapping in stored.UserPlaylists ?? [])
                {
                    if (PlaylistUserResolver.FindMapping(edited, mapping.UserId) == null)
                    {
                        edited.UserPlaylists.Add(mapping);
                    }
                }
            }
        }

        /// <summary>
        /// For a save of a copy that was read a while ago: whether the listed users may manage the playlist is
        /// decided on the admin page only, so the copy takes it from the latest stored one. A switch-off saved
        /// since the copy was read is then not undone.
        /// </summary>
        public static void KeepListedUsersCanManage(SmartPlaylistDto stored, SmartPlaylistDto copy)
        {
            ArgumentNullException.ThrowIfNull(stored);
            ArgumentNullException.ThrowIfNull(copy);

            copy.ListedUsersCanManage = stored.ListedUsersCanManage;
        }

        /// <inheritdoc cref="CopyToEdit(SmartPlaylistDto, SmartPlaylistDto, bool)"/>
        public static void CopyToEdit(SmartCollectionDto stored, SmartCollectionDto edited, bool editRemovedJellyfinItems)
        {
            ArgumentNullException.ThrowIfNull(stored);
            ArgumentNullException.ThrowIfNull(edited);

            edited.CustomImages = stored.CustomImages;
            if (!editRemovedJellyfinItems)
            {
                CopyTo(stored, edited);
            }
        }

        // Which users the list is for belongs to the editor: only users still on the list get an ID.
        // Both copies come from the store, which folds the legacy single-user fields into UserPlaylists.
        private static void CopyPlaylistIdsByUser(SmartPlaylistDto source, SmartPlaylistDto latest)
        {
            foreach (var mapping in latest.UserPlaylists ?? [])
            {
                if (PlaylistUserResolver.FindMapping(source, mapping.UserId) is { } sourceMapping)
                {
                    mapping.JellyfinPlaylistId = sourceMapping.JellyfinPlaylistId;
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
