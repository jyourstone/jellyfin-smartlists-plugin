using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.SmartLists.Services.ExternalList
{
    /// <summary>
    /// Response wrapper for MDBList API list items endpoint.
    /// The API returns items in separate "movies", "shows", "seasons" and "episodes" arrays;
    /// seasons are not read, because there is no Season kind to match them against.
    /// </summary>
    public class MdbListResponse
    {
        [JsonPropertyName("movies")]
        public MdbListItem[]? Movies { get; set; }

        [JsonPropertyName("shows")]
        public MdbListItem[]? Shows { get; set; }

        [JsonPropertyName("episodes")]
        public MdbListItem[]? Episodes { get; set; }

        [JsonPropertyName("pagination")]
        public MdbListPagination? Pagination { get; set; }

        /// <summary>
        /// Gets or sets the message of an error envelope, which can come with status 200.
        /// </summary>
        [JsonPropertyName("error")]
        public string? Error { get; set; }
    }

    /// <summary>
    /// The part of a list details response that is read: the id a "system" list is fetched by.
    /// </summary>
    public class MdbListDetails
    {
        [JsonPropertyName("id")]
        public long? Id { get; set; }
    }

    /// <summary>
    /// Paging state of a list items response. Pages are followed with next_cursor, which is absent on the last page.
    /// </summary>
    public class MdbListPagination
    {
        [JsonPropertyName("next_cursor")]
        public string? NextCursor { get; set; }
    }

    /// <summary>
    /// A single item from an MDBList list.
    /// </summary>
    public class MdbListItem
    {
        [JsonPropertyName("id")]
        public int? Id { get; set; }

        [JsonPropertyName("rank")]
        public int? Rank { get; set; }

        [JsonPropertyName("title")]
        public string? Title { get; set; }

        [JsonPropertyName("imdb_id")]
        public string? ImdbId { get; set; }

        [JsonPropertyName("tvdb_id")]
        public int? TvdbId { get; set; }

        [JsonPropertyName("mediatype")]
        public string? MediaType { get; set; }

        [JsonPropertyName("release_year")]
        public int? ReleaseYear { get; set; }

        [JsonPropertyName("ids")]
        public MdbListItemIds? Ids { get; set; }
    }

    /// <summary>
    /// Nested IDs object from the MDBList API response.
    /// </summary>
    public class MdbListItemIds
    {
        [JsonPropertyName("imdb")]
        public string? Imdb { get; set; }

        [JsonPropertyName("tmdb")]
        public int? Tmdb { get; set; }

        [JsonPropertyName("tvdb")]
        public int? Tvdb { get; set; }

        [JsonPropertyName("mdblist")]
        public string? MdbList { get; set; }
    }

    /// <summary>
    /// Response wrapper for the MDBList JustWatch streaming chart endpoint
    /// (/justwatch/streaming-charts/{movie|show}). Items carry the same "ids" object as list items.
    /// </summary>
    public class MdbListJustWatchChartResponse
    {
        [JsonPropertyName("results")]
        public MdbListItem[]? Results { get; set; }

        /// <summary>
        /// Gets or sets the message of an error envelope, which can come with status 200.
        /// </summary>
        [JsonPropertyName("error")]
        public string? Error { get; set; }
    }
}
