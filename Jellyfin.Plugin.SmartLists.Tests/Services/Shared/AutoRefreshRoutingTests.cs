using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.Enums;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.Playlists;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.Shared;

/// <summary>
/// The static helpers <see cref="AutoRefreshService"/> uses to decide which library or user-data event refreshes
/// which list, and the clock arithmetic of its schedule timer. The service itself is never constructed here: its
/// constructor sets a process-wide instance and starts timers.
/// </summary>
public class AutoRefreshRoutingTests
{
    public static TheoryData<BaseItem, string> ItemsAndMediaTypes => new()
    {
        { new Movie(), MediaTypes.Movie },
        { new Series(), MediaTypes.Series },
        { new Season(), MediaTypes.Season },
        { new Episode(), MediaTypes.Episode },
        { new Audio(), MediaTypes.Audio },
        { new MusicAlbum(), MediaTypes.MusicAlbum },
        { new MusicVideo(), MediaTypes.MusicVideo },
        { new Video(), MediaTypes.Video },
        { new Photo(), MediaTypes.Photo },
        { new Book(), MediaTypes.Book },
        { new LiveTvChannel(), MediaTypes.LiveTvChannel },
        { new BoxSet(), MediaTypes.Collection },
        { new Playlist(), MediaTypes.Playlist },
        { new Folder(), MediaTypes.Unknown },
    };

    /// <summary>
    /// The media-type caches route an event by the item's media type, so this must name the same type a list's
    /// MediaTypes use - subclasses (Episode, MusicVideo are Videos) included.
    /// </summary>
    [Theory]
    [MemberData(nameof(ItemsAndMediaTypes))]
    public void MediaType_OfAnItem_IsTheListMediaTypeName(BaseItem item, string expected)
    {
        Assert.Equal(expected, AutoRefreshService.GetMediaTypeForItem(item));
    }

    /// <summary>
    /// Added items refresh lists set to refresh on library changes or on all changes; metadata and user-data updates
    /// only lists set to all changes; removals never (Jellyfin drops removed items from playlists and collections).
    /// </summary>
    [Theory]
    [InlineData(AutoRefreshMode.Never, LibraryChangeType.Added, false)]
    [InlineData(AutoRefreshMode.OnLibraryChanges, LibraryChangeType.Added, true)]
    [InlineData(AutoRefreshMode.OnAllChanges, LibraryChangeType.Added, true)]
    [InlineData(AutoRefreshMode.Never, LibraryChangeType.Updated, false)]
    [InlineData(AutoRefreshMode.OnLibraryChanges, LibraryChangeType.Updated, false)]
    [InlineData(AutoRefreshMode.OnAllChanges, LibraryChangeType.Updated, true)]
    [InlineData(AutoRefreshMode.Never, LibraryChangeType.Removed, false)]
    [InlineData(AutoRefreshMode.OnLibraryChanges, LibraryChangeType.Removed, false)]
    [InlineData(AutoRefreshMode.OnAllChanges, LibraryChangeType.Removed, false)]
    [InlineData(AutoRefreshMode.OnAllChanges, (LibraryChangeType)99, false)]
    public void ChangeType_DecidesByAutoRefreshMode_ForBothKinds(AutoRefreshMode mode, LibraryChangeType change, bool expected)
    {
        Assert.Equal(expected, AutoRefreshService.ShouldPlaylistRefreshForChangeType(new SmartPlaylistDto { Name = "p", AutoRefresh = mode }, change, null));
        Assert.Equal(expected, AutoRefreshService.ShouldPlaylistRefreshForChangeType(new SmartPlaylistDto { Name = "p", AutoRefresh = mode }, change, Guid.NewGuid()));
        Assert.Equal(expected, AutoRefreshService.ShouldCollectionRefreshForChangeType(new SmartCollectionDto { Name = "c", AutoRefresh = mode }, change));
    }

    [Fact]
    public void PlaylistRelevance_ByItsMediaTypes_OrItsBumpersMediaTypes()
    {
        var movies = new SmartPlaylistDto { Name = "p", MediaTypes = [MediaTypes.Movie] };
        var moviesWithEpisodeBumpers = new SmartPlaylistDto
        {
            Name = "p",
            MediaTypes = [MediaTypes.Movie],
            Bumpers = new BumperConfigDto { MediaTypes = [MediaTypes.Episode] },
        };

        Assert.True(AutoRefreshService.IsItemRelevantToPlaylist(new Movie(), movies));
        Assert.False(AutoRefreshService.IsItemRelevantToPlaylist(new Episode(), movies));
        Assert.True(AutoRefreshService.IsItemRelevantToPlaylist(new Episode(), moviesWithEpisodeBumpers));
        Assert.False(AutoRefreshService.IsItemRelevantToPlaylist(new Audio(), moviesWithEpisodeBumpers));
    }

    [Fact]
    public void CollectionRelevance_ByItsMediaTypes_ContainersIncluded()
    {
        var collections = new SmartCollectionDto { Name = "c", MediaTypes = [MediaTypes.Collection, MediaTypes.Series] };

        Assert.True(AutoRefreshService.IsItemRelevantToCollection(new BoxSet(), collections));
        Assert.True(AutoRefreshService.IsItemRelevantToCollection(new Series(), collections));
        Assert.False(AutoRefreshService.IsItemRelevantToCollection(new Episode(), collections));
        Assert.False(AutoRefreshService.IsItemRelevantToCollection(new Playlist(), collections));
    }

    /// <summary>A list without media types (only possible in old or hand-edited files) is treated as interested in everything.</summary>
    [Fact]
    public void Relevance_WithoutMediaTypes_IsEverything()
    {
        Assert.True(AutoRefreshService.IsItemRelevantToPlaylist(new Photo(), new SmartPlaylistDto { Name = "p" }));
        Assert.True(AutoRefreshService.IsItemRelevantToCollection(new Photo(), new SmartCollectionDto { Name = "c" }));
    }

    [Fact]
    public void UserIds_CompareInTheNFormat()
    {
        var id = Guid.NewGuid();

        Assert.Equal(id.ToString("N"), AutoRefreshService.NormalizeUserIdForComparison(id.ToString("D").ToUpperInvariant()));
        Assert.Equal(id.ToString("N"), AutoRefreshService.NormalizeUserIdForComparison(id.ToString("N")));
        Assert.Equal("someone", AutoRefreshService.NormalizeUserIdForComparison("someone"));
        Assert.Equal("", AutoRefreshService.NormalizeUserIdForComparison(""));
        Assert.Null(AutoRefreshService.NormalizeUserIdForComparison(null!));
    }

    // ---- Schedule timer arithmetic -----------------------------------------------------------------------

    /// <summary>
    /// The schedule check runs on quarter hours. Just after a boundary (within 5 s, i.e. the check that boundary
    /// triggered) the next check is pushed 5 s past the following boundary, so it is not missed to a late timer.
    /// </summary>
    [Theory]
    [InlineData("2024-05-01T10:07:30.999", "2024-05-01T10:15:00")]
    [InlineData("2024-05-01T10:00:02", "2024-05-01T10:15:05")]
    [InlineData("2024-05-01T10:00:05", "2024-05-01T10:15:00")]
    [InlineData("2024-05-01T10:15:00", "2024-05-01T10:30:05")]
    [InlineData("2024-05-01T10:44:59", "2024-05-01T10:45:00")]
    [InlineData("2024-05-01T10:52:00", "2024-05-01T11:00:00")]
    [InlineData("2024-02-29T23:50:00", "2024-03-01T00:00:00")]
    [InlineData("2024-12-31T23:46:00", "2025-01-01T00:00:00")]
    public void NextQuarterHour_IsTheNextBoundary(string now, string expected)
    {
        var next = AutoRefreshService.CalculateNextQuarterHour(DateTime.SpecifyKind(DateTime.Parse(now, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc));

        Assert.Equal(DateTime.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), next);
        Assert.Equal(DateTimeKind.Utc, next.Kind);
    }

    [Theory]
    [InlineData(-120, true)]
    [InlineData(120, true)]
    [InlineData(0, true)]
    [InlineData(-121, false)]
    [InlineData(121, false)]
    public void TimeBuffer_IsTwoMinutesEitherSide(int offsetSeconds, bool expected)
    {
        var target = new DateTime(2024, 5, 1, 15, 0, 0, DateTimeKind.Local);

        Assert.Equal(expected, AutoRefreshService.IsWithinTimeBuffer(target.AddSeconds(offsetSeconds), target));
        Assert.Equal(offsetSeconds is >= -30 and <= 30, AutoRefreshService.IsWithinTimeBuffer(target.AddSeconds(offsetSeconds), target, bufferSeconds: 30));
    }

    /// <summary>Interval boundaries count from midnight; a check within two minutes of one, before or after, is due.</summary>
    [Theory]
    [InlineData("10:16:00", 15, true)]
    [InlineData("10:17:00", 15, true)]
    [InlineData("10:17:01", 15, false)]
    [InlineData("10:22:30", 15, false)]
    [InlineData("10:28:00", 15, true)]
    [InlineData("10:00:00", 60, true)]
    [InlineData("10:30:00", 60, false)]
    [InlineData("23:59:00", 60, true)]
    [InlineData("00:01:30", 90, true)]
    [InlineData("01:31:00", 90, true)]
    [InlineData("01:00:00", 90, false)]
    public void IntervalBuffer_IsNearAnIntervalBoundary(string time, int intervalMinutes, bool expected)
    {
        var now = DateTime.Parse("2024-05-01T" + time, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(expected, AutoRefreshService.IsWithinIntervalBuffer(now, intervalMinutes));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-15)]
    public void IntervalBuffer_NonPositiveInterval_Throws(int intervalMinutes)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoRefreshService.IsWithinIntervalBuffer(DateTime.UtcNow, intervalMinutes));
    }
}
