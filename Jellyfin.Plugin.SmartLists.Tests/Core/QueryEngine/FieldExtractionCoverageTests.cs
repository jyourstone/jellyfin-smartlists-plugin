using System.Collections;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;

namespace Jellyfin.Plugin.SmartLists.Tests.Core.QueryEngine;

/// <summary>
/// Guard for new fields: every field in <see cref="FieldRegistry"/> must come out of
/// <see cref="OperandFactory.GetMediaType"/> with a real value for at least one fully populated real
/// item. A field added to the registry and the operand but never extracted stays at its default for
/// every item - every rule on it silently matches nothing, or everything - and fails here.
/// </summary>
public class FieldExtractionCoverageTests
{
    /// <summary>Fields no fixture below can fill, and why.</summary>
    private static readonly Dictionary<string, string> NotFilledHere = new()
    {
        ["SimilarTo"] = "not an item value: the engine scores items against reference items (see FieldRegistryApiTests)",
        ["ExternalList"] = "needs a fetched external list in the refresh cache (see ExternalListScopeTests)",
        ["SoundEngineers"] = "never filled today: Jellyfin's PersonKind is Engineer, extraction matches \"SoundEngineer\" (reported as a bug)",
        ["Pencilers"] = "never filled today: Jellyfin's PersonKind is Penciller, extraction matches \"Penciler\" (reported as a bug)",
    };

    /// <summary>Groups that need a scripted library: they run in a second pass, never together with People.</summary>
    private const ExtractionGroup ScriptedGroups = ExtractionGroup.Collections | ExtractionGroup.Playlists | ExtractionGroup.LastEpisodeAirDate;

    private static readonly ExtractionGroup AllGroups = Enum.GetValues<ExtractionGroup>().Aggregate((a, b) => a | b);

    [Fact]
    public void EveryRegistryField_IsFilledFromARealItem()
    {
        var watched = DictionaryUserDataManager.Create(out var rows);
        var fixtures = Fixtures(rows, out var library);

        var filled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in fixtures)
        {
            var cache = new RefreshQueueService.RefreshCache();
            filled.UnionWith(FilledFields(Extraction.Extract(item, AllGroups & ~ScriptedGroups, cache, watched)));
            filled.UnionWith(FilledFields(Extraction.Extract(item, ScriptedGroups, cache, watched, library)));
        }

        var unfilled = FieldRegistry.GetAllFieldNames().Where(f => !filled.Contains(f)).Order(StringComparer.Ordinal).ToArray();

        Assert.All(NotFilledHere.Keys, f => Assert.NotNull(FieldRegistry.GetField(f)));
        Assert.Empty(unfilled.Where(f => !NotFilledHere.ContainsKey(f)));
        // An exempted field that does get filled now must leave NotFilledHere.
        Assert.Empty(NotFilledHere.Keys.Where(filled.Contains));
    }

    private static IEnumerable<string> FilledFields(Operand operand)
    {
        var me = Extraction.Key(TestItems.User);
        foreach (var field in FieldRegistry.GetAllFieldNames())
        {
            var filled = field switch
            {
                "PlaybackStatus" => operand.GetPlaybackStatusByUser(me) != "Unplayed",
                "PlayCount" => operand.GetPlayCountByUser(me) > 0,
                "Rating" => operand.GetRatingByUser(me) >= 0,
                "IsFavorite" => operand.GetIsFavoriteByUser(me),
                "LastPlayedDate" => operand.GetLastPlayedDateByUser(me) > 0,
                "NextUnwatched" => operand.GetNextUnwatchedByUser(me),
                _ => HasValue(typeof(Operand).GetProperty(FieldRegistry.GetField(field)!.OperandPropertyName)?.GetValue(operand)),
            };

            if (filled)
            {
                yield return field;
            }
        }
    }

    private static bool HasValue(object? value) => value switch
    {
        null => false,
        string s => s.Length > 0,
        bool b => b,
        double d => d != 0,
        float f => f != 0,
        int i => i != 0,
        IEnumerable list => list.Cast<object>().Any(),
        _ => true,
    };

    private static List<BaseItem> Fixtures(DictionaryUserDataManager rows, out ILibraryManager library)
    {
        var movie = TestItems.Mov("Heat", new DateTime(1995, 12, 15, 0, 0, 0, DateTimeKind.Utc), genres: ["Crime"], studios: ["Warner Bros."]);
        movie.Tags = ["heist"];
        movie.OfficialRating = "R";
        movie.CustomRating = "Mature";
        movie.Overview = "A heist on the streets of Los Angeles.";
        movie.ProductionYear = 1995;
        movie.ProductionLocations = ["USA"];
        movie.CommunityRating = 7.9f;
        movie.CriticRating = 88;
        movie.RunTimeTicks = TimeSpan.FromMinutes(170).Ticks;
        movie.Path = "/movies/Heat (1995)/Heat.mkv";
        movie.DateCreated = movie.DateModified = movie.DateLastRefreshed = movie.DateLastSaved = new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        movie.Video3DFormat = Video3DFormat.HalfSideBySide;
        movie.SetProviderId(MetadataProvider.Imdb, "tt0113277");
        movie.SetProviderId(MetadataProvider.Tmdb, "949");
        movie.SetProviderId(MetadataProvider.Tvdb, "123");
        TestMediaSourceManager.Streams[movie.Id] =
        [
            new MediaStream { Type = MediaStreamType.Video, Codec = "hevc", Profile = "Main 10", Height = 1600, Width = 3840, AspectRatio = "12:5", RealFrameRate = 23.976f, ColorTransfer = "smpte2084", ColorPrimaries = "bt2020" },
            new MediaStream { Type = MediaStreamType.Audio, Language = "eng", IsDefault = true, Codec = "truehd", Profile = "Dolby TrueHD + Dolby Atmos", BitRate = 4_000_000, SampleRate = 48_000, BitDepth = 24, Channels = 8 },
            new MediaStream { Type = MediaStreamType.Subtitle, Language = "eng", Codec = "subrip" },
        ];
        TestLibraryManager.People[movie.Id] =
            [.. Enum.GetValues<PersonKind>().Select(kind => new PersonInfo { Name = "Person " + kind, Type = kind, Role = kind is PersonKind.Actor ? "Vincent Hanna" : null })];
        TestLibraryManager.CollectionFolders[movie.Id] = [new Folder { Id = Guid.NewGuid(), Name = "Movies" }];
        rows.Set(movie, TestItems.User, played: true, playCount: 2, lastPlayed: new DateTime(2024, 6, 1, 0, 0, 0, DateTimeKind.Utc), favorite: true);
        rows.Rows[(movie.Id, TestItems.User.Id)].Rating = 8;

        var show = TestItems.Show("Fixture Show");
        show.Status = SeriesStatus.Continuing;
        var episode = TestItems.Ep(show.Name, 2, 5, new DateTime(2024, 3, 1, 0, 0, 0, DateTimeKind.Utc), show: show);
        TestLibraryManager.ItemListByParentId[show.Id] = [episode];

        var track = TestItems.Track("Fixture Album", 2, 7, artist: "Fixture Artist");
        track.AlbumArtists = ["Fixture Album Artist"];

        var extra = new Video { Id = Guid.NewGuid(), Name = "Fixture trailer", ExtraType = ExtraType.Trailer };
        extra.SortName = extra.Name;

        var collection = new BoxSet { Id = Guid.NewGuid(), Name = "Fixture Collection" };
        collection.SortName = collection.Name;
        TestLibraryManager.ItemListByParentId[collection.Id] = [movie];
        var playlist = new Playlist
        {
            Id = Guid.NewGuid(),
            Name = "Fixture Playlist",
            OwnerUserId = TestItems.User.Id,
            LinkedChildren = [new LinkedChild { ItemId = movie.Id, Type = LinkedChildType.Manual }],
        };
        playlist.SortName = playlist.Name;
        TestLibraryManager.Items[movie.Id] = movie;

        library = ScriptedLibraryManager.Create(out var script);
        script.OnQuery("GetItemsResult", q => q.IncludeItemTypes switch
            {
                [BaseItemKind.BoxSet] => new QueryResult<BaseItem>([collection]),
                [BaseItemKind.Playlist] => new QueryResult<BaseItem>([playlist]),
                _ => ScriptedLibraryManager.Pass,
            })
            .OnQuery("GetItemList", q => q.AncestorIds.Contains(show.Id) ? new List<BaseItem> { episode } : ScriptedLibraryManager.Pass);

        return [movie, show, episode, track, extra];
    }
}
