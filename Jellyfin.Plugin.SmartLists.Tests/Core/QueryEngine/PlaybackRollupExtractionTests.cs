using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.SmartLists.Tests.Core.QueryEngine;

/// <summary>
/// Where the per-user playback fields (PlaybackStatus, PlayCount, Rating, IsFavorite, LastPlayedDate)
/// get their values. A leaf item reads its own user-data row; a series, season or album rolls its
/// status, play count and last-played date up from its children - and each user gets their own answer.
/// </summary>
public class PlaybackRollupExtractionTests
{
    private static readonly DateTime LongAgo = new(2023, 5, 1, 20, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Later = new(2024, 2, 10, 21, 30, 0, DateTimeKind.Utc);
    private static readonly long TenMinutes = TimeSpan.FromMinutes(10).Ticks;

    private static Operand Extract(BaseItem item, IUserDataManager? userData, List<string>? additionalUsers = null, RefreshQueueService.RefreshCache? cache = null)
        => Extraction.Extract(item, ExtractionGroup.UserData, cache, userData, additionalUserIds: additionalUsers);

    private static string Me => Extraction.Key(TestItems.User);

    private static string Other => Extraction.Key(TestItems.OtherUser);

    // ---------------------------------------------------------------------------------------
    // Leaf items: the item's own row
    // ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false, 0L, "Unplayed")]
    [InlineData(false, 1L, "InProgress")]
    [InlineData(true, 0L, "Played")]
    [InlineData(true, 5_000L, "Played")] // the Played flag wins over a stale resume point
    public void LeafItem_PlaybackStatus_FromPlayedFlagAndResumePosition(bool played, long ticks, string expected)
    {
        var movie = TestItems.Mov("Leaf");
        var rows = DictionaryUserDataManager.Create(out var data);
        data.Set(movie, TestItems.User, played: played, positionTicks: ticks);

        Assert.Equal(expected, Extract(movie, rows).PlaybackStatusByUser[Me]);
    }

    [Fact]
    public void LeafItem_CountRatingFavoriteAndLastPlayed_ComeFromTheRow()
    {
        var movie = TestItems.Mov("Leaf");
        var cache = new RefreshQueueService.RefreshCache();
        TestUserData.Seed(cache, movie, TestItems.User, played: true, playCount: 3, rating: 7.5, lastPlayed: Later, favorite: true);

        var operand = Extract(movie, TestItems.ThrowingUserData(), cache: cache);

        Assert.Equal(3, operand.PlayCountByUser[Me]);
        Assert.Equal(7.5, operand.RatingByUser[Me]);
        Assert.True(operand.IsFavoriteByUser[Me]);
        Assert.Equal(Extraction.Unix(Later), operand.LastPlayedDateByUser[Me]);
    }

    /// <summary>A rating of 0 is a real rating; only a missing one becomes the -1 "unrated" sentinel.</summary>
    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(null, -1.0)]
    public void LeafItem_ZeroRatingIsKept_MissingRatingIsUnrated(double? stored, double expected)
    {
        var movie = TestItems.Mov("Leaf");
        var cache = new RefreshQueueService.RefreshCache();
        TestUserData.Seed(cache, movie, TestItems.User, rating: stored);

        Assert.Equal(expected, Extract(movie, TestItems.ThrowingUserData(), cache: cache).RatingByUser[Me]);
    }

    [Fact]
    public void LeafItem_NeverPlayed_HasTheNeverPlayedSentinel()
    {
        var movie = TestItems.Mov("Leaf");
        var cache = new RefreshQueueService.RefreshCache();
        TestUserData.Seed(cache, movie, TestItems.User, played: false, lastPlayed: null);

        Assert.Equal(-1, Extract(movie, TestItems.ThrowingUserData(), cache: cache).LastPlayedDateByUser[Me]);
    }

    [Fact]
    public void NoRowForTheItem_GivesTheUnplayedDefaults()
    {
        var movie = TestItems.Mov("No row");
        var cache = new RefreshQueueService.RefreshCache();
        TestItems.SeedNoUserData(cache, movie, TestItems.User);

        var operand = Extract(movie, TestItems.ThrowingUserData(), cache: cache);

        AssertDefaults(operand, Me);
    }

    [Fact]
    public void NoUserDataManager_GivesTheUnplayedDefaults()
    {
        AssertDefaults(Extract(TestItems.Mov("No manager"), userData: null), Me);
    }

    /// <summary>Lists that use no playback field skip the lookup entirely - even a played item reads as unplayed.</summary>
    [Fact]
    public void WithoutTheUserDataGroup_TheRowIsNotRead()
    {
        var movie = TestItems.Mov("Not read");

        var operand = Extraction.Extract(movie, ExtractionGroup.ItemLists, userData: TestItems.ThrowingUserData());

        AssertDefaults(operand, Me);
    }

    private static void AssertDefaults(Operand operand, string user)
    {
        Assert.Equal("Unplayed", operand.PlaybackStatusByUser[user]);
        Assert.Equal(0, operand.PlayCountByUser[user]);
        Assert.Equal(-1, operand.RatingByUser[user]);
        Assert.False(operand.IsFavoriteByUser[user]);
        Assert.Equal(-1, operand.LastPlayedDateByUser[user]);
    }

    [Fact]
    public void AdditionalUser_GetsTheirOwnValues()
    {
        var movie = TestItems.Mov("Shared");
        var rows = DictionaryUserDataManager.Create(out var data);
        data.Set(movie, TestItems.User, played: true, playCount: 4, lastPlayed: Later, favorite: true);
        data.Set(movie, TestItems.OtherUser, positionTicks: TenMinutes);

        var operand = Extract(movie, rows, [TestItems.OtherUser.Id.ToString()]);

        Assert.Equal("Played", operand.PlaybackStatusByUser[Me]);
        Assert.Equal("InProgress", operand.PlaybackStatusByUser[Other]);
        Assert.Equal(4, operand.PlayCountByUser[Me]);
        Assert.Equal(0, operand.PlayCountByUser[Other]);
        Assert.True(operand.IsFavoriteByUser[Me]);
        Assert.False(operand.IsFavoriteByUser[Other]);
        Assert.Equal(-1, operand.LastPlayedDateByUser[Other]);
    }

    [Fact]
    public void AdditionalUserWithNoRow_GetsTheDefaults_AndAMalformedIdIsIgnored()
    {
        var movie = TestItems.Mov("Shared");
        var rows = DictionaryUserDataManager.Create(out var data);
        data.Set(movie, TestItems.User, played: true);

        var operand = Extract(movie, rows, [TestItems.OtherUser.Id.ToString(), "not-a-user-id"]);

        AssertDefaults(operand, Other);
        Assert.Equal(2, operand.PlaybackStatusByUser.Count);
    }

    /// <summary>
    /// A rule naming a user that no longer exists stops the list instead of silently treating every
    /// item as unplayed for them.
    /// </summary>
    [Fact]
    public void AdditionalUserThatNoLongerExists_StopsExtraction()
    {
        var rows = DictionaryUserDataManager.Create(out _);

        Assert.Throws<InvalidOperationException>(() => Extract(TestItems.Mov("Shared"), rows, [Guid.NewGuid().ToString()]));
    }

    // ---------------------------------------------------------------------------------------
    // Series: rolled up from the season 1+ episodes
    // ---------------------------------------------------------------------------------------

    private static (Series Show, Episode[] Episodes) Series(params (int Season, int Episode)[] numbers)
    {
        var show = TestItems.Show("Rollup " + Guid.NewGuid().ToString("N"));
        var episodes = numbers.Select(n => TestItems.Ep(show.Name, n.Season, n.Episode, show: show)).ToArray();
        TestLibraryManager.ItemListByParentId[show.Id] = [.. episodes];
        return (show, episodes);
    }

    /// <summary>Specials never count: a series whose numbered episodes are all watched is Played.</summary>
    [Theory]
    [InlineData(new bool[] { false, false, false }, "Unplayed")]
    [InlineData(new bool[] { true, false, false }, "InProgress")]
    [InlineData(new bool[] { true, true, false }, "Played")]
    [InlineData(new bool[] { false, false, true }, "Unplayed")]
    public void Series_PlaybackStatus_CountsWatchedNumberedEpisodes(bool[] watched, string expected)
    {
        var (show, eps) = Series((1, 1), (1, 2), (0, 1)); // the last one is a special
        var rows = DictionaryUserDataManager.Create(out var data);
        data.Set(show, TestItems.User);
        for (var i = 0; i < eps.Length; i++)
        {
            data.Set(eps[i], TestItems.User, played: watched[i]);
        }

        Assert.Equal(expected, Extract(show, rows).PlaybackStatusByUser[Me]);
    }

    [Fact]
    public void Series_WithOnlySpecials_IsUnplayed()
    {
        var (show, eps) = Series((0, 1), (0, 2));
        var rows = DictionaryUserDataManager.Create(out var data);
        data.Set(show, TestItems.User).Set(eps[0], TestItems.User, played: true).Set(eps[1], TestItems.User, played: true);

        Assert.Equal("Unplayed", Extract(show, rows).PlaybackStatusByUser[Me]);
    }

    [Fact]
    public void Series_LastPlayedDate_IsTheMostRecentEpisode_PerUser()
    {
        var (show, eps) = Series((1, 1), (1, 2), (2, 1));
        var rows = DictionaryUserDataManager.Create(out var data);
        data.Set(show, TestItems.User).Set(show, TestItems.OtherUser);
        data.Set(eps[0], TestItems.User, played: true, lastPlayed: LongAgo);
        data.Set(eps[2], TestItems.User, played: true, lastPlayed: Later);
        data.Set(eps[1], TestItems.OtherUser, played: true, lastPlayed: LongAgo);

        var operand = Extract(show, rows, [TestItems.OtherUser.Id.ToString()]);

        Assert.Equal(Extraction.Unix(Later), operand.LastPlayedDateByUser[Me]);
        Assert.Equal(Extraction.Unix(LongAgo), operand.LastPlayedDateByUser[Other]);
        Assert.Equal("InProgress", operand.PlaybackStatusByUser[Me]);
        Assert.Equal("InProgress", operand.PlaybackStatusByUser[Other]);
    }

    [Fact]
    public void Series_NothingWatched_HasTheNeverPlayedSentinel()
    {
        var (show, _) = Series((1, 1));
        var rows = DictionaryUserDataManager.Create(out var data);
        data.Set(show, TestItems.User);

        Assert.Equal(-1, Extract(show, rows).LastPlayedDateByUser[Me]);
    }

    // ---------------------------------------------------------------------------------------
    // Season: rolled up from its episodes, resume points included
    // ---------------------------------------------------------------------------------------

    private static (Season Season, Episode[] Episodes) SeasonWith(int episodeCount)
    {
        var season = TestItems.SeasonOf("Season " + Guid.NewGuid().ToString("N"));
        var episodes = Enumerable.Range(1, episodeCount).Select(e => TestItems.Ep("Show", 1, e)).ToArray();
        TestLibraryManager.ItemListByParentId[season.Id] = [.. episodes];
        return (season, episodes);
    }

    [Theory]
    [InlineData(new[] { false, false }, new[] { 0L, 0L }, "Unplayed")]
    [InlineData(new[] { false, false }, new[] { 1L, 0L }, "InProgress")] // started, nothing finished
    [InlineData(new[] { true, false }, new[] { 0L, 0L }, "InProgress")]
    [InlineData(new[] { true, true }, new[] { 0L, 0L }, "Played")]
    public void Season_PlaybackStatus_RollsUpEpisodes(bool[] played, long[] ticks, string expected)
    {
        var (season, eps) = SeasonWith(2);
        var rows = DictionaryUserDataManager.Create(out var data);
        data.Set(season, TestItems.User);
        for (var i = 0; i < eps.Length; i++)
        {
            data.Set(eps[i], TestItems.User, played: played[i], positionTicks: ticks[i]);
        }

        Assert.Equal(expected, Extract(season, rows).PlaybackStatusByUser[Me]);
    }

    [Fact]
    public void Season_WithNoEpisodes_IsUnplayed_WithZeroPlaysAndNoLastPlayed()
    {
        var (season, _) = SeasonWith(0);
        var rows = DictionaryUserDataManager.Create(out var data);
        data.Set(season, TestItems.User, playCount: 9, lastPlayed: Later); // the season's own row is not what counts

        var operand = Extract(season, rows);

        Assert.Equal("Unplayed", operand.PlaybackStatusByUser[Me]);
        Assert.Equal(0, operand.PlayCountByUser[Me]);
        Assert.Equal(-1, operand.LastPlayedDateByUser[Me]);
    }

    /// <summary>
    /// Play count is the number of complete passes through the season (the lowest episode count) and
    /// last played is the most recent episode - with or without a row for the season itself.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Season_PlayCountIsTheLowestEpisodeCount_LastPlayedTheLatest(bool seasonHasItsOwnRow)
    {
        var (season, eps) = SeasonWith(3);
        var rows = DictionaryUserDataManager.Create(out var data);
        if (seasonHasItsOwnRow)
        {
            data.Set(season, TestItems.User, playCount: 50);
        }

        data.Set(eps[0], TestItems.User, played: true, playCount: 3, lastPlayed: LongAgo);
        data.Set(eps[1], TestItems.User, played: true, playCount: 2, lastPlayed: Later);
        data.Set(eps[2], TestItems.User, played: true, playCount: 4, lastPlayed: LongAgo);

        var operand = Extract(season, rows);

        Assert.Equal(2, operand.PlayCountByUser[Me]);
        Assert.Equal(Extraction.Unix(Later), operand.LastPlayedDateByUser[Me]);
    }

    [Fact]
    public void Season_AnUnwatchedEpisode_MakesThePlayCountZero()
    {
        var (season, eps) = SeasonWith(2);
        var rows = DictionaryUserDataManager.Create(out var data);
        data.Set(season, TestItems.User).Set(eps[0], TestItems.User, played: true, playCount: 5);

        Assert.Equal(0, Extract(season, rows).PlayCountByUser[Me]);
    }

    // ---------------------------------------------------------------------------------------
    // Album: rolled up from its tracks
    // ---------------------------------------------------------------------------------------

    private static (MusicAlbum Album, Audio[] Tracks) AlbumWith(int trackCount)
    {
        var album = TestItems.Album("Album " + Guid.NewGuid().ToString("N"));
        var tracks = Enumerable.Range(1, trackCount).Select(t => TestItems.Track(album.Name, 1, t)).ToArray();
        TestLibraryManager.ItemListByParentId[album.Id] = [.. tracks];
        return (album, tracks);
    }

    [Theory]
    [InlineData(new[] { false, false, false }, "Unplayed")]
    [InlineData(new[] { true, false, false }, "InProgress")]
    [InlineData(new[] { true, true, true }, "Played")]
    public void Album_PlaybackStatus_RollsUpTracks(bool[] played, string expected)
    {
        var (album, tracks) = AlbumWith(3);
        var rows = DictionaryUserDataManager.Create(out var data);
        data.Set(album, TestItems.User);
        for (var i = 0; i < tracks.Length; i++)
        {
            data.Set(tracks[i], TestItems.User, played: played[i]);
        }

        Assert.Equal(expected, Extract(album, rows).PlaybackStatusByUser[Me]);
    }

    [Fact]
    public void Album_WithNoTracks_IsUnplayed()
    {
        var (album, _) = AlbumWith(0);
        var rows = DictionaryUserDataManager.Create(out var data);
        data.Set(album, TestItems.User, played: true);

        var operand = Extract(album, rows);

        Assert.Equal("Unplayed", operand.PlaybackStatusByUser[Me]);
        Assert.Equal(0, operand.PlayCountByUser[Me]);
        Assert.Equal(-1, operand.LastPlayedDateByUser[Me]);
    }

    [Fact]
    public void Album_PlayCountCountsCompleteListens_LastPlayedIsTheLatestTrack_PerUser()
    {
        var (album, tracks) = AlbumWith(2);
        var rows = DictionaryUserDataManager.Create(out var data);
        data.Set(album, TestItems.User).Set(album, TestItems.OtherUser);
        data.Set(tracks[0], TestItems.User, played: true, playCount: 7, lastPlayed: LongAgo);
        data.Set(tracks[1], TestItems.User, played: true, playCount: 5, lastPlayed: Later);
        data.Set(tracks[0], TestItems.OtherUser, played: true, playCount: 1, lastPlayed: Later);

        var operand = Extract(album, rows, [TestItems.OtherUser.Id.ToString()]);

        Assert.Equal(5, operand.PlayCountByUser[Me]);
        Assert.Equal(Extraction.Unix(Later), operand.LastPlayedDateByUser[Me]);
        Assert.Equal("Played", operand.PlaybackStatusByUser[Me]);
        Assert.Equal(0, operand.PlayCountByUser[Other]);
        Assert.Equal(Extraction.Unix(Later), operand.LastPlayedDateByUser[Other]);
        Assert.Equal("InProgress", operand.PlaybackStatusByUser[Other]);
    }

    /// <summary>End to end: a per-user playback rule picks the right season through the real filter.</summary>
    [Fact]
    public void SeasonPlaybackRule_MatchesThroughTheFilter()
    {
        var (started, startedEps) = SeasonWith(2);
        var (untouched, _) = SeasonWith(2);
        var rows = DictionaryUserDataManager.Create(out var data);
        data.Set(started, TestItems.User).Set(untouched, TestItems.User);
        data.Set(startedEps[0], TestItems.User, positionTicks: TenMinutes);

        var list = new SmartList(new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "In progress seasons",
            MediaTypes = ["Season"],
            ExpressionSets = [new() { Expressions = [new Expression("PlaybackStatus", "Equal", "InProgress")] }],
        })
        {
            UserManager = TestItems.UserManagerWithUsers(TestItems.User),
        };

        var kept = list.FilterPlaylistItems([started, untouched], BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache(), rows);

        Assert.Equal([started.Id], kept);
    }
}
