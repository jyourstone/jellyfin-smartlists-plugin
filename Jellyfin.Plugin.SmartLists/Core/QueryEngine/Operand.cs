using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.SmartLists.Core.QueryEngine
{
    public class Operand(string name)
    {

        public float CommunityRating { get; set; } = 0;
        public float CriticRating { get; set; } = 0;
        public List<string> Genres { get; set; } = [];
        public string Name { get; set; } = name;
        public string FolderPath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public int ProductionYear { get; set; } = 0;
        // Null when the item has no such number (only episodes, seasons and audio tracks carry them);
        // season 0 is Specials, so 0 cannot stand in for "none".
        public int? SeasonNumber { get; set; }
        public int? EpisodeNumber { get; set; }
        public int? TrackNumber { get; set; }
        public int? DiscNumber { get; set; }
        public List<string> Studios { get; set; } = [];
        public string MediaType { get; set; } = string.Empty;
        public string ItemType { get; set; } = string.Empty;
        public string ExtraType { get; set; } = string.Empty;
        public string Album { get; set; } = string.Empty;
        public string Overview { get; set; } = string.Empty;
        public double DateCreated { get; set; } = 0;
        public double DateLastRefreshed { get; set; } = 0;
        public double DateLastSaved { get; set; } = 0;
        public double DateModified { get; set; } = 0;
        public double ReleaseDate { get; set; } = 0;
        public List<string> Tags { get; set; } = [];
        // Ancestor-inherited values (season/series/album/artist/folder/library), resolved by
        // AncestorValueResolver. IReadOnlyList so the shared AncestorValues.Empty singleton cannot
        // be mutated through an operand; the "= []" initializers are load-bearing, because
        // AnyRegexMatch treats an empty list (pattern tested against string.Empty) differently
        // from a null one.
        public IReadOnlyList<string> ParentTags { get; set; } = [];
        public IReadOnlyList<string> ParentStudios { get; set; } = [];
        public IReadOnlyList<string> ParentGenres { get; set; } = [];
        // The MusicAlbum ancestors' share of ParentGenres, for the "only album genres" option
        public IReadOnlyList<string> ParentAlbumGenres { get; set; } = [];
        public double RuntimeMinutes { get; set; } = 0;
        public string OfficialRating { get; set; } = string.Empty;
        public List<string> AudioLanguages { get; set; } = [];
        public List<string> DefaultAudioLanguages { get; set; } = [];
        public List<string> People { get; set; } = [];
        public List<string> Actors { get; set; } = [];
        public List<string> ActorRoles { get; set; } = []; // Character/role names (e.g., "Jake Sully")
        public List<string> Directors { get; set; } = [];
        public List<string> Composers { get; set; } = [];
        public List<string> Writers { get; set; } = [];
        public List<string> GuestStars { get; set; } = [];
        public List<string> Producers { get; set; } = [];
        public List<string> Conductors { get; set; } = [];
        public List<string> Lyricists { get; set; } = [];
        public List<string> Arrangers { get; set; } = [];
        public List<string> SoundEngineers { get; set; } = [];
        public List<string> Mixers { get; set; } = [];
        public List<string> Remixers { get; set; } = [];
        public List<string> Creators { get; set; } = [];
        public List<string> PersonArtists { get; set; } = []; // Person role "Artist" (different from music Artists field)
        public List<string> PersonAlbumArtists { get; set; } = []; // Person role "Album Artist" (different from music AlbumArtists field)
        public List<string> Authors { get; set; } = [];
        public List<string> Illustrators { get; set; } = [];
        public List<string> Pencilers { get; set; } = [];
        public List<string> Inkers { get; set; } = [];
        public List<string> Colorists { get; set; } = [];
        public List<string> Letterers { get; set; } = [];
        public List<string> CoverArtists { get; set; } = [];
        public List<string> Editors { get; set; } = [];
        public List<string> Translators { get; set; } = [];

        // Provider ID fields (external metadata identifiers)
        public string ImdbId { get; set; } = string.Empty;
        public string TmdbId { get; set; } = string.Empty;
        public string TvdbId { get; set; } = string.Empty;

        // Music-specific fields
        public List<string> Artists { get; set; } = [];
        public List<string> AlbumArtists { get; set; } = [];

        // Audio quality fields (from media streams)
        public int AudioBitrate { get; set; } = 0;  // In kbps
        public int AudioSampleRate { get; set; } = 0;  // In Hz (e.g., 44100, 48000, 96000, 192000)
        public int AudioBitDepth { get; set; } = 0;  // In bits (e.g., 16, 24)
        public string AudioCodec { get; set; } = string.Empty;  // e.g., FLAC, MP3, AAC, ALAC
        public string AudioProfile { get; set; } = string.Empty;  // e.g., Dolby TrueHD, Dolby Atmos
        public List<string> AvailableAudioCodecs { get; set; } = [];
        public List<string> AvailableAudioProfiles { get; set; } = [];
        public int AudioChannels { get; set; } = 0;  // e.g., 2 for stereo, 6 for 5.1

        // Video quality fields (from media streams)
        public string Resolution { get; set; } = string.Empty;  // e.g., 480p, 720p, 1080p, 4K, 8K
        public string AspectRatio { get; set; } = string.Empty;  // Jellyfin display ratio, e.g., 16:9, 2.35:1, 80:29
        public float? Framerate { get; set; } = null;  // e.g., 23.976, 29.97, 59.94
        public string VideoCodec { get; set; } = string.Empty;  // e.g., HEVC, H264, AV1, VP9
        public string VideoProfile { get; set; } = string.Empty;  // e.g., Main 10, High
        public string VideoRange { get; set; } = string.Empty;  // e.g., SDR, HDR
        public string VideoRangeType { get; set; } = string.Empty;  // e.g., HDR10, DOVIWithHDR10, HDR10Plus, HLG
        public bool Is3D { get; set; } = false;  // Jellyfin stores a 3D format (SBS, TAB, MVC) for the video

        // Collections field - indicates which collections this item belongs to
        public List<string> Collections { get; set; } = [];

        // Playlists field - indicates which playlists this item belongs to
        public List<string> Playlists { get; set; } = [];

        // External list field - URLs of external lists this item appears in
        public List<string> ExternalList { get; set; } = [];

        // Series name field - for episodes, contains the name of the parent series
        public string SeriesName { get; set; } = string.Empty;

        // Series status field - for Series items (Continuing, Ended, Unreleased)
        public string SeriesStatus { get; set; } = string.Empty;

        // Production locations - countries/regions where the content was produced
        public List<string> ProductionLocations { get; set; } = [];

        // Library name - the Jellyfin library this item belongs to (e.g., "Movies", "TV Shows", "Music")
        public string LibraryName { get; set; } = string.Empty;
        public IReadOnlyList<string> LibraryNames { get; set; } = [];

        // Custom rating - user-defined rating field (can be text or numeric)
        public string CustomRating { get; set; } = string.Empty;

        // Subtitle languages - available subtitle languages from media streams
        public List<string> SubtitleLanguages { get; set; } = [];

        // Last episode air date - for Series, the air date of the most recent episode (Unix timestamp)
        public double LastEpisodeAirDate { get; set; } = 0;

        // User-specific data - Store user ID -> data mappings
        // These will be populated based on which users are referenced in rules
        public Dictionary<string, string> PlaybackStatusByUser { get; set; } = [];
        public Dictionary<string, int> PlayCountByUser { get; set; } = [];
        public Dictionary<string, double> RatingByUser { get; set; } = [];
        public Dictionary<string, bool> IsFavoriteByUser { get; set; } = [];
        public Dictionary<string, bool> ParentIsFavoriteByUser { get; set; } = [];
        public Dictionary<string, bool> NextUnwatchedByUser { get; set; } = [];
        public Dictionary<string, double> LastPlayedDateByUser { get; set; } = [];


        // Similarity score - calculated when SimilarTo rules are present
        public float? SimilarityScore { get; set; } = null;

        // Helper methods to check user-specific data
        public string GetPlaybackStatusByUser(string userId)
        {
            return PlaybackStatusByUser.TryGetValue(userId, out var value) ? value : "Unplayed";
        }

        public int GetPlayCountByUser(string userId)
        {
            return PlayCountByUser.TryGetValue(userId, out var value) ? value : 0;
        }

        public double GetRatingByUser(string userId)
        {
            return RatingByUser.TryGetValue(userId, out var value) ? value : -1;
        }

        public bool GetIsFavoriteByUser(string userId)
        {
            var hasKey = IsFavoriteByUser.TryGetValue(userId, out var value);
            // Note: We can't log here as this method is called from compiled expressions
            // If lookup fails, it means the UserId format doesn't match what was used during population
            return hasKey && value;
        }

        // True when ANY ancestor (season, series, album, folder, library) is a favorite for the user.
        // A missing key means false - the entry is only written when parent favorites are extracted.
        public bool GetParentIsFavoriteByUser(string userId)
        {
            return ParentIsFavoriteByUser.TryGetValue(userId, out var value) && value;
        }

        public bool GetNextUnwatchedByUser(string userId)
        {
            return NextUnwatchedByUser.TryGetValue(userId, out var value) && value;
        }

        public double GetLastPlayedDateByUser(string userId)
        {
            return LastPlayedDateByUser.TryGetValue(userId, out var value) ? value : -1;
        }

        /// <summary>
        /// A copy of this operand (a video's primary version) carrying <paramref name="version"/>'s own
        /// file and stream fields, for checking an alternate version against the rules. Everything else
        /// (metadata, user data, memberships) stays the primary's: alternates carry their own metadata,
        /// which can differ from the movie's. The version operand needs only
        /// <see cref="FieldRegistry.VersionExtractionGroups"/> extracted.
        /// </summary>
        public Operand WithVersionFields(Operand version)
        {
            var merged = (Operand)MemberwiseClone();
            merged.FileName = version.FileName;
            merged.FolderPath = version.FolderPath;
            merged.DateModified = version.DateModified;
            merged.RuntimeMinutes = version.RuntimeMinutes;
            merged.Resolution = version.Resolution;
            merged.AspectRatio = version.AspectRatio;
            merged.Framerate = version.Framerate;
            merged.VideoCodec = version.VideoCodec;
            merged.VideoProfile = version.VideoProfile;
            merged.VideoRange = version.VideoRange;
            merged.VideoRangeType = version.VideoRangeType;
            merged.Is3D = version.Is3D;
            merged.AudioLanguages = version.AudioLanguages;
            merged.DefaultAudioLanguages = version.DefaultAudioLanguages;
            merged.SubtitleLanguages = version.SubtitleLanguages;
            merged.AudioBitrate = version.AudioBitrate;
            merged.AudioSampleRate = version.AudioSampleRate;
            merged.AudioBitDepth = version.AudioBitDepth;
            merged.AudioCodec = version.AudioCodec;
            merged.AudioProfile = version.AudioProfile;
            merged.AvailableAudioCodecs = version.AvailableAudioCodecs;
            merged.AvailableAudioProfiles = version.AvailableAudioProfiles;
            merged.AudioChannels = version.AudioChannels;
            return merged;
        }
    }
}
