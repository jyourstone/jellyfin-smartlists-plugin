using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.SmartLists.Core.Enums;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;

namespace Jellyfin.Plugin.SmartLists.Core.Models
{
    /// <summary>
    /// Base class for all smart lists (Playlists and Collections)
    /// Contains all shared properties and logic
    /// </summary>
    [Serializable]
    [JsonConverter(typeof(SmartListDtoJsonConverter))]
    public abstract class SmartListDto
    {
        /// <summary>
        /// Type discriminator - determines if this is a Playlist or Collection
        /// </summary>
        public SmartListType Type { get; set; }

        // Core identification
        // Id is optional for creation (generated if not provided)
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Id { get; set; }
        public required string Name { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? FileName { get; set; }
        
        /// <summary>
        /// Owner user ID - the user this list belongs to or whose context is used for rule evaluation
        /// For playlists using UserPlaylists array, this will be null. For collections, this contains the owner user ID.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? UserId { get; set; }

        /// <summary>
        /// User ID of the user who created this list
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? CreatedByUserId { get; set; }

        // Query and filtering
        public List<ExpressionSet> ExpressionSets { get; set; } = [];
        // Order is optional for creation (initialized if not provided)
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public OrderDto? Order { get; set; }

        private List<string> _mediaTypes = [];

        /// <summary>
        /// Pre-filter media types with validation to prevent corruption
        /// </summary>
        public List<string> MediaTypes
        {
            get => _mediaTypes;
            set
            {
                var source = value ?? [];
                // Keep only known types and remove duplicates (ordinal)
                // Filter out nulls before ContainsKey check to prevent ArgumentNullException
                _mediaTypes = source
                    .Where(mt => mt != null && Core.Constants.MediaTypes.MediaTypeToBaseItemKind.ContainsKey(mt))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
            }
        }

        /// <summary>
        /// Whether to include extras (behind the scenes, deleted scenes, featurettes, trailers, etc.)
        /// in the item pool. When false (default), only regular library items are included.
        /// When true, extras attached to parent items are also queried and available for rule evaluation.
        /// </summary>
        public bool IncludeExtras { get; set; } = false;

        /// <summary>
        /// When true, container candidates (Collection/Playlist media types) are matched by their
        /// member items: a container is included when at least one member passes the full rule
        /// pipeline. When false (default), containers are matched against their own metadata
        /// (Name, Genres, Studios, etc.) like any other item.
        /// Only meaningful when a container media type is selected.
        /// </summary>
        public bool MatchByMembers { get; set; } = false;

        /// <summary>
        /// When true, a video whose primary version fails the rules is still included when one of
        /// its alternate versions matches. Each alternate is checked with its own file and stream
        /// fields (file name, resolution, codecs, 3D, audio and subtitle languages, runtime) and the
        /// primary's metadata for everything else. The primary item is what gets added.
        /// </summary>
        public bool MatchAlternateVersions { get; set; } = false;

        /// <summary>
        /// Collections only. When true, every matched item that is a direct member of one or more
        /// Jellyfin collections is replaced by those collections. Items in no collection - and results
        /// that are themselves collections/playlists - pass through unchanged. Grouping runs before
        /// sorting and before both limit kinds, so grouped entries are what MaxItems counts.
        /// Direct membership only: the Collection search depth setting is not used.
        /// </summary>
        public bool GroupIntoCollections { get; set; } = false;

        /// <summary>
        /// Minimum number of matched items required for the Jellyfin playlist/collection to
        /// exist. While the count is below this, the Jellyfin playlist/collection is not
        /// created (and an existing one is removed) -- it is recreated automatically once the
        /// count reaches the threshold again. The smart list configuration itself is never
        /// deleted. Null or 0 means no minimum (always shown, even with zero items) --
        /// this is the legacy behaviour and the current default. 1 reproduces the old
        /// "hide when empty" checkbox exactly; see MigrateLegacyFields.
        /// </summary>
        public int? MinItems { get; set; }

        /// <summary>
        /// Legacy input-only field, replaced by <see cref="MinItems"/>. Kept so existing saved
        /// lists (which serialized this as a bool) still deserialize; migrated to MinItems and
        /// cleared by MigrateLegacyFields, so it is never written back out.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? HideWhenEmpty { get; set; }

        // State and limits
        public bool Enabled { get; set; } = true; // Default to enabled
        public int? MaxItems { get; set; } // Nullable to support backwards compatibility
        public int? MaxPlayTimeMinutes { get; set; } // Nullable to support backwards compatibility

        /// <summary>
        /// Optional post-filter grouping step that randomly selects one group before sorting and limits.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public RandomGroupSelectionDto? RandomGroupSelection { get; set; }

        // Auto-refresh
        public AutoRefreshMode AutoRefresh { get; set; } = AutoRefreshMode.Never; // Default to never for backward compatibility

        // Scheduling
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<Schedule> Schedules { get; set; } = [];

        // Visibility Scheduling
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<Schedule> VisibilitySchedules { get; set; } = [];

        // Timestamps
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DateTime? LastRefreshed { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DateTime? DateCreated { get; set; }

        // Statistics (calculated during refresh)
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? ItemCount { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? TotalRuntimeMinutes { get; set; }

        // Similarity comparison fields
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<string> SimilarityComparisonFields { get; set; } = [];

        /// <summary>
        /// Custom images uploaded by the user.
        /// Key = ImageType name (Primary, Backdrop, Banner, etc.)
        /// Value = Filename stored in the images folder
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, string>? CustomImages { get; set; }

        /// <summary>
        /// Response-only: the sort name Jellyfin generated for this list's playlist or collection
        /// (lowercased, articles and diacritics dropped, numbers padded). The list endpoints fill it so
        /// the Manage Lists page can sort the way Jellyfin does. The non-public setter keeps it from
        /// being read back from a request body or from disk, so it is never stored.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? JellyfinSortName { get; internal set; }

        /// <summary>
        /// Response-only, like <see cref="JellyfinSortName"/>: the name of this list's playlist or
        /// collection in Jellyfin, with the configured prefix and suffix. Jellyfin orders items with
        /// equal sort names by it, and "Rock [Smart]" sorts after "Rock Classics [Smart]" although
        /// "Rock" sorts before "Rock Classics".
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? JellyfinName { get; internal set; }

        /// <summary>
        /// Custom sort title applied to the Jellyfin playlist/collection.
        /// Overrides the auto-generated sort name when set.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? SortTitle { get; set; }

        /// <summary>
        /// Custom overview/description applied to the Jellyfin playlist/collection.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Overview { get; set; }

        /// <summary>
        /// Tags applied to the Jellyfin playlist/collection.
        /// Null means tags are not managed by SmartLists; an empty list clears managed tags.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? Tags { get; set; }

        /// <summary>
        /// Favorite state applied to the Jellyfin playlist/collection for the relevant user.
        /// Null means favorite state is not managed by SmartLists.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? Favorite { get; set; }

        /// <summary>Records the file of a custom image of the given type.</summary>
        public void SetCustomImage(string imageType, string fileName)
        {
            CustomImages ??= new Dictionary<string, string>();
            CustomImages[imageType] = fileName;
        }

        /// <summary>Forgets the custom image of the given type; no custom images at all is stored as null.</summary>
        public void RemoveCustomImage(string imageType)
        {
            if (CustomImages != null && CustomImages.Remove(imageType) && CustomImages.Count == 0)
            {
                CustomImages = null;
            }
        }

        /// <summary>
        /// Migrates legacy IsPlayed rules to PlaybackStatus, and the legacy HideWhenEmpty bool
        /// to MinItems. Called after deserialization.
        /// </summary>
        public void MigrateLegacyFields()
        {
            if (HideWhenEmpty.HasValue)
            {
                if (MinItems is null)
                {
                    MinItems = HideWhenEmpty.Value ? 1 : null;
                }

                HideWhenEmpty = null;
            }

            if (ExpressionSets != null)
            {
                foreach (var expressionSet in ExpressionSets)
                {
                    if (expressionSet.Expressions != null)
                    {
                        foreach (var expression in expressionSet.Expressions)
                        {
                            if (expression.MemberName == "IsPlayed")
                            {
                                expression.MemberName = "PlaybackStatus";
                                expression.TargetValue = expression.TargetValue == "true" ? "Played" : "Unplayed";
                            }
                        }
                    }
                }
            }
        }
    }
}
