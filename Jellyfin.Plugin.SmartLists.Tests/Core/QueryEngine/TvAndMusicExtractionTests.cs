using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.SmartLists.Tests.Core.QueryEngine;

/// <summary>
/// Where the music and TV fields get their values: artists from the item's own artist lists, the
/// series name from the episode's series (bulk-warmed once per refresh, else looked up per series),
/// the last episode air date from the series' episodes, and "next unwatched" from the series' episode
/// list and each user's watch state.
/// </summary>
public class TvAndMusicExtractionTests
{
    // ---------------------------------------------------------------------------------------
    // Artists, album artists, album
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void Track_ArtistsAndAlbumArtists_AreDeduplicated_AndBlankEntriesDropped()
    {
        var track = TestItems.Track("Random Access Memories", 1, 8, "Get Lucky");
        track.Artists = ["Daft Punk", "Pharrell Williams", "Daft Punk", ""];
        track.AlbumArtists = ["Daft Punk", "Daft Punk"];

        var operand = Extraction.Extract(track, ExtractionGroup.AudioMetadata);

        Assert.Equal(["Daft Punk", "Pharrell Williams"], operand.Artists);
        Assert.Equal(["Daft Punk"], operand.AlbumArtists);
        Assert.Equal("Random Access Memories", operand.Album);
    }

    [Fact]
    public void Album_KeepsEveryAlbumArtist_InOrder()
    {
        var album = TestItems.Album("Collaborations");
        album.AlbumArtists = ["Various Artists", "Daft Punk"];
        album.Artists = ["Daft Punk", "Julian Casablancas"];

        var operand = Extraction.Extract(album, ExtractionGroup.AudioMetadata);

        Assert.Equal(["Various Artists", "Daft Punk"], operand.AlbumArtists);
        Assert.Equal(["Daft Punk", "Julian Casablancas"], operand.Artists);
    }

    [Fact]
    public void MusicVideo_GetsItsArtists()
    {
        var video = new MusicVideo { Id = Guid.NewGuid(), Name = "Bohemian Rhapsody", Artists = ["Queen"] };
        video.SortName = video.Name;

        Assert.Equal(["Queen"], Extraction.Extract(video, ExtractionGroup.AudioMetadata).Artists);
    }

    /// <summary>A movie's Album field (its soundtrack, say) is not a music field: only music items fill these.</summary>
    [Fact]
    public void NonMusicItem_GetsNoAlbumOrArtists()
    {
        var movie = TestItems.Mov("Guardians of the Galaxy");
        movie.Album = "Awesome Mix Vol. 1";

        var operand = Extraction.Extract(movie, ExtractionGroup.AudioMetadata);

        Assert.Equal(string.Empty, operand.Album);
        Assert.Empty(operand.Artists);
        Assert.Empty(operand.AlbumArtists);
    }

    [Fact]
    public void WithoutTheAudioMetadataGroup_ArtistsStayEmpty()
    {
        var track = TestItems.Track("Album", 1, 1, artist: "Somebody");

        var operand = Extraction.Extract(track, ExtractionGroup.ItemLists);

        Assert.Empty(operand.Artists);
        Assert.Equal(string.Empty, operand.Album);
    }

    // ---------------------------------------------------------------------------------------
    // Series name
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// The shared stub cannot answer the bulk series dump, so the warmup fails and the episode's
    /// series is looked up by id - once per refresh, sort name cached alongside.
    /// </summary>
    [Fact]
    public void SeriesName_FallsBackToAPerSeriesLookup_WhenTheBulkWarmupFails()
    {
        var show = TestItems.Show("Breaking Bad", "Breaking Bad, The Sort");
        var pilot = TestItems.Ep("ignored denormalized name", 1, 1, show: show);
        var second = TestItems.Ep("ignored denormalized name", 1, 2, show: show);
        var cache = new RefreshQueueService.RefreshCache();

        var first = Extraction.Extract(pilot, ExtractionGroup.SeriesName, cache);
        var again = Extraction.Extract(second, ExtractionGroup.SeriesName, cache);

        Assert.Equal("Breaking Bad", first.SeriesName);
        Assert.Equal("Breaking Bad", again.SeriesName);
        Assert.False(cache.SeriesNameWarmupSucceeded);
        Assert.Equal("Breaking Bad, The Sort", cache.SeriesSortNameById[show.Id]);
        Assert.Equal(1, TestLibraryManager.CallsFor(show.Id));
    }

    [Fact]
    public void SeriesName_ComesFromTheBulkWarmup_WithoutAPerSeriesLookup_AndTheWarmupRunsOnce()
    {
        var office = TestItems.Show("The Office (US)", "Office (US)");
        var outsideTheDump = TestItems.Show("Virtual Show");
        var library = ScriptedLibraryManager.Create(out var script);
        script.On("GetVirtualFolders", _ => new List<VirtualFolderInfo>())
            .OnQuery("GetItemList", q => q.IncludeItemTypes is [BaseItemKind.Series] ? new List<BaseItem> { office } : ScriptedLibraryManager.Pass);
        var cache = new RefreshQueueService.RefreshCache();

        var dumped = Extraction.Extract(TestItems.Ep("x", 1, 1, show: office), ExtractionGroup.SeriesName, cache, library: library);
        var lookedUp = Extraction.Extract(TestItems.Ep("x", 1, 1, show: outsideTheDump), ExtractionGroup.SeriesName, cache, library: library);

        Assert.Equal("The Office (US)", dumped.SeriesName);
        Assert.Equal("Virtual Show", lookedUp.SeriesName);
        Assert.True(cache.SeriesNameWarmupSucceeded);
        Assert.Equal("Office (US)", cache.SeriesSortNameById[office.Id]);
        Assert.Equal(0, TestLibraryManager.CallsFor(office.Id));
        Assert.Equal(1, TestLibraryManager.CallsFor(outsideTheDump.Id));
        Assert.Equal(1, script.CallCount("GetItemList"));

        var dumpQuery = Assert.Single(script.Queries("GetItemList"));
        Assert.False(dumpQuery.GroupByPresentationUniqueKey);
        Assert.Null(dumpQuery.User);
    }

    [Fact]
    public void SeriesName_UnknownSeries_IsEmpty_AndTheMissIsRemembered()
    {
        var orphan = TestItems.Ep("Denormalized Name", 1, 1);
        orphan.SeriesId = Guid.NewGuid(); // a series the library does not know
        var cache = new RefreshQueueService.RefreshCache();

        Assert.Equal(string.Empty, Extraction.Extract(orphan, ExtractionGroup.SeriesName, cache).SeriesName);
        Assert.Equal(string.Empty, Extraction.Extract(orphan, ExtractionGroup.SeriesName, cache).SeriesName);
        Assert.Equal(1, TestLibraryManager.CallsFor(orphan.SeriesId));
    }

    [Fact]
    public void SeriesName_EpisodeWithoutASeriesId_AndNonEpisodes_AreEmpty()
    {
        var detached = TestItems.Ep("Denormalized Name", 1, 1); // no SeriesId

        Assert.Equal(string.Empty, Extraction.Extract(detached, ExtractionGroup.SeriesName).SeriesName);
        Assert.Equal(string.Empty, Extraction.Extract(TestItems.Mov("Heat"), ExtractionGroup.SeriesName).SeriesName);
    }

    /// <summary>
    /// Extras have no parent link to their series; the media fetch records the owner, and the series
    /// name is resolved through that map. An extra the map does not know gets no name.
    /// </summary>
    [Fact]
    public void SeriesName_ForAnExtra_ComesFromTheRecordedOwnerSeries()
    {
        var show = TestItems.Show("The Wire");
        var featurette = new Video { Id = Guid.NewGuid(), Name = "Making of", ExtraType = ExtraType.BehindTheScenes };
        featurette.SortName = featurette.Name;
        var unmapped = new Video { Id = Guid.NewGuid(), Name = "Unmapped extra", ExtraType = ExtraType.Trailer };
        unmapped.SortName = unmapped.Name;
        var cache = new RefreshQueueService.RefreshCache();
        cache.ExtraOwnerSeriesId[featurette.Id] = show.Id;

        Assert.Equal("The Wire", Extraction.Extract(featurette, ExtractionGroup.SeriesName, cache).SeriesName);
        Assert.Equal(string.Empty, Extraction.Extract(unmapped, ExtractionGroup.SeriesName, cache).SeriesName);
    }

    [Fact]
    public void WithoutTheSeriesNameGroup_SeriesNameIsEmpty()
    {
        var show = TestItems.Show("Lost");

        Assert.Equal(string.Empty, Extraction.Extract(TestItems.Ep("Lost", 1, 1, show: show), ExtractionGroup.Dates).SeriesName);
    }

    // ---------------------------------------------------------------------------------------
    // Last episode air date
    // ---------------------------------------------------------------------------------------

    private static ILibraryManager EpisodesByAncestor(Series series, out ScriptedLibraryManager script, params BaseItem[] episodes)
    {
        var library = ScriptedLibraryManager.Create(out script);
        script.OnQuery("GetItemList", q => q.AncestorIds.Contains(series.Id) ? new List<BaseItem>(episodes) : ScriptedLibraryManager.Pass);
        return library;
    }

    [Fact]
    public void LastEpisodeAirDate_IsTheLatestPremiere_AmongNonVirtualEpisodes()
    {
        var show = TestItems.Show("Severance");
        var latest = new DateTime(2025, 3, 21, 1, 0, 0, DateTimeKind.Utc);
        var library = EpisodesByAncestor(show, out var script,
            TestItems.Ep("Severance", 1, 1, new DateTime(2022, 2, 18, 0, 0, 0, DateTimeKind.Utc)),
            TestItems.Ep("Severance", 2, 10, latest),
            TestItems.Ep("Severance", 2, 1, new DateTime(2025, 1, 17, 0, 0, 0, DateTimeKind.Utc)),
            TestItems.Ep("Severance", 3, 1)); // announced, no date yet
        var cache = new RefreshQueueService.RefreshCache();

        var operand = Extraction.Extract(show, ExtractionGroup.LastEpisodeAirDate, cache, library: library);

        Assert.Equal(Extraction.Unix(latest), operand.LastEpisodeAirDate);
        Assert.Equal(Extraction.Unix(latest), cache.LastEpisodeAirDateById[show.Id]);

        var query = Assert.Single(script.Queries("GetItemList"));
        Assert.Equal([BaseItemKind.Episode], query.IncludeItemTypes);
        Assert.False(query.IsVirtualItem);
        Assert.True(query.Recursive);
    }

    [Fact]
    public void LastEpisodeAirDate_IsReadFromTheCacheOnTheSecondExtraction()
    {
        var show = TestItems.Show("Andor");
        var library = EpisodesByAncestor(show, out var script, TestItems.Ep("Andor", 1, 1, new DateTime(2022, 9, 21, 0, 0, 0, DateTimeKind.Utc)));
        var cache = new RefreshQueueService.RefreshCache();

        var first = Extraction.Extract(show, ExtractionGroup.LastEpisodeAirDate, cache, library: library);
        var second = Extraction.Extract(show, ExtractionGroup.LastEpisodeAirDate, cache, library: library);

        Assert.Equal(first.LastEpisodeAirDate, second.LastEpisodeAirDate);
        Assert.Equal(1, script.CallCount("GetItemList"));
    }

    [Fact]
    public void LastEpisodeAirDate_NoDatedEpisodes_IsZero_AndCachedAsZero()
    {
        var show = TestItems.Show("Undated");
        var library = EpisodesByAncestor(show, out _, TestItems.Ep("Undated", 1, 1));
        var cache = new RefreshQueueService.RefreshCache();

        Assert.Equal(0, Extraction.Extract(show, ExtractionGroup.LastEpisodeAirDate, cache, library: library).LastEpisodeAirDate);
        Assert.Equal(0, cache.LastEpisodeAirDateById[show.Id]);
    }

    /// <summary>Only series have this field; an episode keeps 0 and no query is made for it.</summary>
    [Fact]
    public void LastEpisodeAirDate_ForANonSeries_IsZeroWithoutAQuery()
    {
        var show = TestItems.Show("Fargo");
        var library = EpisodesByAncestor(show, out var script);

        var operand = Extraction.Extract(TestItems.Ep("Fargo", 1, 1, DateTime.UtcNow, show: show), ExtractionGroup.LastEpisodeAirDate, library: library);

        Assert.Equal(0, operand.LastEpisodeAirDate);
        Assert.Equal(0, script.CallCount("GetItemList"));
    }

    // ---------------------------------------------------------------------------------------
    // Next unwatched
    // ---------------------------------------------------------------------------------------

    private static (Series Show, Episode[] Episodes) SeriesWith(params (int? Season, int? Episode)[] numbers)
    {
        var show = TestItems.Show("Next Unwatched " + Guid.NewGuid().ToString("N"));
        var episodes = numbers.Select(n =>
        {
            var episode = TestItems.Ep(show.Name, n.Season ?? 0, n.Episode ?? 0, show: show);
            episode.ParentIndexNumber = n.Season;
            episode.IndexNumber = n.Episode;
            return episode;
        }).ToArray();
        TestLibraryManager.ItemListByParentId[show.Id] = [.. episodes];
        return (show, episodes);
    }

    private static bool NextFor(BaseItem episode, IUserDataManager watched, User? user = null, bool includeUnwatchedSeries = true, RefreshQueueService.RefreshCache? cache = null)
    {
        user ??= TestItems.User;
        var operand = Extraction.Extract(episode, ExtractionGroup.NextUnwatched, cache, watched, user: user, includeUnwatchedSeries: includeUnwatchedSeries);

        // Read it the way a compiled rule does: an episode that never got an entry (no season or
        // episode number) is simply not the next one
        return operand.GetNextUnwatchedByUser(Extraction.Key(user));
    }

    private static Episode[] NextUnwatchedOf(Episode[] episodes, IUserDataManager watched, User? user = null, bool includeUnwatchedSeries = true)
    {
        var cache = new RefreshQueueService.RefreshCache();
        return [.. episodes.Where(e => NextFor(e, watched, user, includeUnwatchedSeries, cache))];
    }

    [Fact]
    public void NextUnwatched_IsTheFirstUnplayedEpisode_AfterThePlayedOnes()
    {
        var (_, eps) = SeriesWith((1, 1), (1, 2), (1, 3));
        var watched = DictionaryUserDataManager.Create(out var rows);
        rows.Set(eps[0], TestItems.User, played: true);

        Assert.Equal([eps[1]], NextUnwatchedOf(eps, watched));
    }

    /// <summary>
    /// Specials (season 0) and episodes without numbers never count, and the library's own order does
    /// not matter: S1E2 is next even though S2E1 and an unnumbered episode come first in the list.
    /// </summary>
    [Fact]
    public void NextUnwatched_SkipsSpecialsAndUnnumberedEpisodes_AndSortsBySeasonThenEpisode()
    {
        var (_, eps) = SeriesWith((2, 1), (0, 1), (null, 4), (1, 2), (1, 1));
        var watched = DictionaryUserDataManager.Create(out var rows);
        rows.Set(eps[4], TestItems.User, played: true); // S1E1

        Assert.Equal([eps[3]], NextUnwatchedOf(eps, watched)); // S1E2
    }

    [Fact]
    public void NextUnwatched_AFullyWatchedSeries_HasNone()
    {
        var (_, eps) = SeriesWith((1, 1), (1, 2), (0, 1));
        var watched = DictionaryUserDataManager.Create(out var rows);
        rows.Set(eps[0], TestItems.User, played: true).Set(eps[1], TestItems.User, played: true);

        Assert.Empty(NextUnwatchedOf(eps, watched));
    }

    /// <summary>
    /// A series nobody has started offers its first episode - unless the rule excludes unwatched
    /// series. An in-progress episode is not played, so it does not count as started.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void NextUnwatched_AnUnstartedSeries_DependsOnIncludeUnwatchedSeries(bool includeUnwatchedSeries, bool firstEpisodeIsNext)
    {
        var (_, eps) = SeriesWith((1, 1), (1, 2));
        var watched = DictionaryUserDataManager.Create(out var rows);
        rows.Set(eps[0], TestItems.User, positionTicks: TimeSpan.FromMinutes(10).Ticks);

        Assert.Equal(firstEpisodeIsNext ? [eps[0]] : [], NextUnwatchedOf(eps, watched, includeUnwatchedSeries: includeUnwatchedSeries));
    }

    [Fact]
    public void NextUnwatched_IsPerUser()
    {
        var (_, eps) = SeriesWith((1, 1), (1, 2));
        var watched = DictionaryUserDataManager.Create(out var rows);
        rows.Set(eps[0], TestItems.User, played: true);

        var operand = Extraction.Extract(eps[0], ExtractionGroup.NextUnwatched, userData: watched,
            additionalUserIds: [TestItems.OtherUser.Id.ToString()]);

        Assert.False(operand.NextUnwatchedByUser[Extraction.Key(TestItems.User)]);
        Assert.True(operand.NextUnwatchedByUser[Extraction.Key(TestItems.OtherUser)]);
        Assert.Equal([eps[1]], NextUnwatchedOf(eps, watched, TestItems.User));
        Assert.Equal([eps[0]], NextUnwatchedOf(eps, watched, TestItems.OtherUser));
    }

    /// <summary>The answer is computed once per series and user per refresh and reused for every episode.</summary>
    [Fact]
    public void NextUnwatched_IsComputedOncePerSeriesPerRefresh()
    {
        var (_, eps) = SeriesWith((1, 1), (1, 2));
        var watched = DictionaryUserDataManager.Create(out var rows);
        var cache = new RefreshQueueService.RefreshCache();

        Assert.True(NextFor(eps[0], watched, cache: cache));
        rows.Set(eps[0], TestItems.User, played: true); // watched mid-refresh
        Assert.False(NextFor(eps[1], watched, cache: cache));
        Assert.True(NextFor(eps[1], watched));
    }

    [Fact]
    public void NextUnwatched_IsNotSetForNonEpisodes()
    {
        var watched = DictionaryUserDataManager.Create(out _);

        var operand = Extraction.Extract(TestItems.Mov("Heat"), ExtractionGroup.NextUnwatched, userData: watched);

        Assert.Empty(operand.NextUnwatchedByUser);
    }
}
