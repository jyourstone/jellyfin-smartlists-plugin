using System.Text.Json;
using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.Enums;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;

namespace Jellyfin.Plugin.SmartLists.Tests.Core;

/// <summary>
/// How saved lists and request bodies are read back: the abstract list type picked from <c>Type</c>, schedule days
/// written as numbers or (by older versions) as day names, and the legacy fields migrated after loading.
/// </summary>
public class SavedListJsonTests
{
    private static readonly JsonSerializerOptions Options = SmartListFileSystem.SharedJsonOptions;

    // ---- Schedule.DayOfWeek ------------------------------------------------------------------------------

    [Theory]
    [InlineData("0", DayOfWeek.Sunday)]
    [InlineData("5", DayOfWeek.Friday)]
    [InlineData("6", DayOfWeek.Saturday)]
    [InlineData("\"Friday\"", DayOfWeek.Friday)]
    [InlineData("\"monday\"", DayOfWeek.Monday)]
    public void DayOfWeek_ReadsNumbersAndTheDayNamesOlderVersionsWrote(string json, DayOfWeek expected)
    {
        var schedule = JsonSerializer.Deserialize<Schedule>("{ \"Trigger\": \"Weekly\", \"DayOfWeek\": " + json + " }", Options)!;

        Assert.Equal(expected, schedule.DayOfWeek);
    }

    [Fact]
    public void DayOfWeek_NullOrMissing_IsNoDay()
    {
        Assert.Null(JsonSerializer.Deserialize<Schedule>("{ \"Trigger\": \"Daily\", \"DayOfWeek\": null }", Options)!.DayOfWeek);
        Assert.Null(JsonSerializer.Deserialize<Schedule>("{ \"Trigger\": \"Daily\" }", Options)!.DayOfWeek);
    }

    [Theory]
    [InlineData("7")]
    [InlineData("-1")]
    [InlineData("\"Someday\"")]
    [InlineData("\"\"")]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("[5]")]
    [InlineData("5.5")]
    public void DayOfWeek_AnythingElse_IsRefused(string json)
    {
        Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize<Schedule>("{ \"Trigger\": \"Weekly\", \"DayOfWeek\": " + json + " }", Options));
    }

    [Fact]
    public void DayOfWeek_IsWrittenAsANumber()
    {
        var json = JsonSerializer.Serialize(new Schedule { Trigger = ScheduleTrigger.Weekly, DayOfWeek = DayOfWeek.Friday }, Options);

        Assert.Contains("\"DayOfWeek\": 5", json);
        Assert.Equal("null", Write(new DayOfWeekAsIntegerConverter(), null));
        Assert.Equal("0", Write(new DayOfWeekAsIntegerConverter(), DayOfWeek.Sunday));
    }

    /// <summary>Unset fields are left out of the file, and every trigger's fields survive a save and load.</summary>
    [Fact]
    public void Schedules_RoundTrip_AndOmitUnsetFields()
    {
        Schedule[] schedules =
        [
            new() { Trigger = ScheduleTrigger.Daily, Time = new TimeSpan(15, 30, 0) },
            new() { Trigger = ScheduleTrigger.Weekly, DayOfWeek = DayOfWeek.Sunday, Time = new TimeSpan(4, 0, 0) },
            new() { Trigger = ScheduleTrigger.Monthly, DayOfMonth = 31, Time = TimeSpan.Zero },
            new() { Trigger = ScheduleTrigger.Yearly, Month = 2, DayOfMonth = 29, Time = new TimeSpan(23, 59, 0) },
            new() { Trigger = ScheduleTrigger.Interval, Interval = TimeSpan.FromHours(6), Action = ScheduleAction.Disable },
        ];

        var json = JsonSerializer.Serialize(schedules, Options);
        var read = JsonSerializer.Deserialize<Schedule[]>(json, Options)!;

        Assert.Equal(JsonSerializer.Serialize(schedules, Options), JsonSerializer.Serialize(read, Options));
        Assert.DoesNotContain("null", json);
        Assert.Contains("\"Action\": \"Disable\"", json);
        Assert.Null(read[0].Action);
    }

    // ---- The abstract list type --------------------------------------------------------------------------

    [Theory]
    [InlineData("\"Collection\"", typeof(SmartCollectionDto))]
    [InlineData("\"collection\"", typeof(SmartCollectionDto))]
    [InlineData("\"Playlist\"", typeof(SmartPlaylistDto))]
    [InlineData("1", typeof(SmartCollectionDto))]
    [InlineData("0", typeof(SmartPlaylistDto))]
    public void ListType_IsPickedFromType_AsNameOrNumber(string typeJson, Type expected)
    {
        var list = JsonSerializer.Deserialize<SmartListDto>("{ \"Type\": " + typeJson + ", \"Name\": \"x\" }");

        Assert.IsType(expected, list);
    }

    [Fact]
    public void ListType_PropertyNameIsMatchedWhateverItsCase()
    {
        Assert.IsType<SmartCollectionDto>(JsonSerializer.Deserialize<SmartListDto>("{ \"Name\": \"x\", \"type\": \"Collection\" }"));
        Assert.IsType<SmartCollectionDto>(JsonSerializer.Deserialize<SmartListDto>("{ \"name\": \"x\", \"TYPE\": \"Collection\" }", JsonSerializerOptions.Web));
    }

    /// <summary>
    /// A request body must say what it is: the converter never guesses. (Files on disk are read differently - see
    /// <see cref="LegacyFileWithoutType_LoadsAsAPlaylist"/>.)
    /// </summary>
    [Theory]
    [InlineData("{ \"Name\": \"x\" }", "missing required Type")]
    [InlineData("{ \"Type\": \"Smart\", \"Name\": \"x\" }", "must be either a string or numeric")]
    [InlineData("{ \"Type\": 2, \"Name\": \"x\" }", "'2' is not supported")]
    [InlineData("{ \"Type\": \"2\", \"Name\": \"x\" }", "'2' is not supported")]
    [InlineData("{ \"Type\": null, \"Name\": \"x\" }", "must be either a string or numeric")]
    [InlineData("{ \"Type\": true, \"Name\": \"x\" }", "must be either a string or numeric")]
    public void ListType_MissingOrUnknown_IsRefused(string json, string message)
    {
        var error = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SmartListDto>(json));

        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void Collection_RoundTripsAsTheAbstractType()
    {
        SmartListDto collection = new SmartCollectionDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Kids",
            MediaTypes = [MediaTypes.Movie, MediaTypes.Series],
            JellyfinCollectionId = Guid.NewGuid().ToString("N"),
            GroupIntoCollections = true,
            Schedules = [new Schedule { Trigger = ScheduleTrigger.Weekly, DayOfWeek = DayOfWeek.Saturday, Time = new TimeSpan(6, 0, 0) }],
        };

        var json = JsonSerializer.Serialize(collection, Options);
        var read = Assert.IsType<SmartCollectionDto>(JsonSerializer.Deserialize<SmartListDto>(json, Options));

        Assert.Contains("\"Type\": \"Collection\"", json);
        Assert.Equal(json, JsonSerializer.Serialize<SmartListDto>(read, Options));
        Assert.Equal(DayOfWeek.Saturday, read.Schedules[0].DayOfWeek);
    }

    [Fact]
    public void Playlist_RoundTripsAsTheAbstractType()
    {
        SmartListDto playlist = new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Mix",
            MediaTypes = [MediaTypes.Audio],
            AllUsers = true,
            UserPlaylists = [new SmartPlaylistDto.UserPlaylistMapping { UserId = Guid.NewGuid().ToString("N"), JellyfinPlaylistId = "abc" }],
        };

        var json = JsonSerializer.Serialize(playlist, Options);
        var read = Assert.IsType<SmartPlaylistDto>(JsonSerializer.Deserialize<SmartListDto>(json, Options));

        Assert.Equal(json, JsonSerializer.Serialize<SmartListDto>(read, Options));
        Assert.Equal("abc", Assert.Single(read.UserPlaylists!).JellyfinPlaylistId);
    }

    [Fact]
    public void UnknownListSubclass_CannotBeWritten()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Serialize<SmartListDto>(new ThirdKindOfList { Name = "x" }));
    }

    /// <summary>The oldest files have no Type at all: the store reads them as playlists.</summary>
    [Fact]
    public async Task LegacyFileWithoutType_LoadsAsAPlaylist()
    {
        using var data = new TempDataFolder();
        var id = Guid.NewGuid().ToString();
        data.Write("smartlists/" + id + "/config.json", "{ \"Id\": \"" + id + "\", \"Name\": \"Old\", \"MediaTypes\": [\"Movie\"] }");

        var (playlists, collections, skipped) = await new SmartListFileSystem(data.Paths).GetAllSmartListsAsync();

        var playlist = Assert.Single(playlists);
        Assert.Equal((id, SmartListType.Playlist), (playlist.Id, playlist.Type));
        Assert.Empty(collections);
        Assert.Equal(0, skipped);
    }

    // ---- ListedUsersCanManage ----------------------------------------------------------------------------

    /// <summary>
    /// A playlist saved before the option existed has no value, which counts as off. Loading and saving it must
    /// keep it that way: written back with a value, it would be read as one the admin chose.
    /// </summary>
    [Fact]
    public async Task ListedUsersCanManage_MissingFromAFile_LoadsAsNoValue_AndIsNotWrittenBack()
    {
        using var data = new TempDataFolder();
        var id = Guid.NewGuid().ToString();
        data.Write(
            "smartlists/" + id + "/config.json",
            "{ \"Type\": \"Playlist\", \"Id\": \"" + id + "\", \"Name\": \"Shared\", \"MediaTypes\": [\"Movie\"],"
            + " \"UserPlaylists\": [ { \"UserId\": \"" + Guid.NewGuid().ToString("N") + "\" }, { \"UserId\": \"" + Guid.NewGuid().ToString("N") + "\" } ] }");
        var fileSystem = new SmartListFileSystem(data.Paths);

        var playlist = Assert.Single((await fileSystem.GetAllSmartListsAsync()).Playlists);
        Assert.Null(playlist.ListedUsersCanManage);

        playlist.Name = "Renamed";
        await new Jellyfin.Plugin.SmartLists.Services.Playlists.PlaylistStore(fileSystem).SaveAsync(playlist);

        var saved = File.ReadAllText(data.PathOf("smartlists/" + id + "/config.json"));
        Assert.Contains("Renamed", saved);
        Assert.DoesNotContain("ListedUsersCanManage", saved);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ListedUsersCanManage_RoundTrips(bool value)
    {
        SmartListDto playlist = new SmartPlaylistDto { Id = Guid.NewGuid().ToString(), Name = "Shared", MediaTypes = [MediaTypes.Movie], ListedUsersCanManage = value };

        var json = JsonSerializer.Serialize(playlist, Options);
        var read = Assert.IsType<SmartPlaylistDto>(JsonSerializer.Deserialize<SmartListDto>(json, Options));

        Assert.Contains("\"ListedUsersCanManage\": " + (value ? "true" : "false"), json);
        Assert.Equal(value, read.ListedUsersCanManage);
    }

    // ---- Legacy fields -----------------------------------------------------------------------------------

    [Theory]
    [InlineData(true, null, 1)]
    [InlineData(false, null, null)]
    [InlineData(true, 5, 5)]
    [InlineData(false, 3, 3)]
    public void HideWhenEmpty_BecomesMinItems_WithoutOverridingAnExplicitValue(bool hideWhenEmpty, int? minItems, int? expected)
    {
        var list = new SmartPlaylistDto { Name = "x", HideWhenEmpty = hideWhenEmpty, MinItems = minItems };

        list.MigrateLegacyFields();

        Assert.Equal(expected, list.MinItems);
        Assert.Null(list.HideWhenEmpty);
    }

    [Fact]
    public void IsPlayedRules_BecomePlaybackStatusRules_InEveryGroup()
    {
        var list = new SmartCollectionDto
        {
            Name = "x",
            ExpressionSets =
            [
                new ExpressionSet { Expressions = [new Expression("IsPlayed", "Equal", "true"), new Expression("Name", "Contains", "true")] },
                new ExpressionSet { Expressions = [new Expression("IsPlayed", "NotEqual", "false")] },
                new ExpressionSet { Expressions = null },
            ],
        };

        list.MigrateLegacyFields();

        Assert.Equal(
            [("PlaybackStatus", "Equal", "Played"), ("Name", "Contains", "true"), ("PlaybackStatus", "NotEqual", "Unplayed")],
            list.ExpressionSets.SelectMany(s => s.Expressions ?? []).Select(e => (e.MemberName, e.Operator, e.TargetValue)));
    }

    [Fact]
    public void Migration_WithNothingLegacy_ChangesNothing()
    {
        var list = new SmartPlaylistDto { Name = "x", MinItems = 2, ExpressionSets = [new ExpressionSet { Expressions = [new Expression("PlaybackStatus", "Equal", "Played")] }] };
        var before = JsonSerializer.Serialize(list, Options);

        list.MigrateLegacyFields();

        Assert.Equal(before, JsonSerializer.Serialize(list, Options));
    }

    /// <summary>A file an older version wrote, with HideWhenEmpty and an IsPlayed rule, loads migrated.</summary>
    [Fact]
    public async Task OldFile_LoadsWithItsLegacyFieldsMigrated()
    {
        using var data = new TempDataFolder();
        var id = Guid.NewGuid().ToString();
        data.Write(
            "smartlists/" + id + "/config.json",
            "{ \"Type\": \"Playlist\", \"Id\": \"" + id + "\", \"Name\": \"Unwatched\", \"MediaTypes\": [\"Movie\"], \"HideWhenEmpty\": true,"
            + " \"ExpressionSets\": [ { \"Expressions\": [ { \"MemberName\": \"IsPlayed\", \"Operator\": \"Equal\", \"TargetValue\": \"false\" } ] } ] }");

        var playlist = Assert.Single((await new SmartListFileSystem(data.Paths).GetAllSmartListsAsync()).Playlists);

        Assert.Equal(1, playlist.MinItems);
        Assert.Null(playlist.HideWhenEmpty);
        var rule = Assert.Single(playlist.ExpressionSets.Single().Expressions!);
        Assert.Equal(("PlaybackStatus", "Unplayed"), (rule.MemberName, rule.TargetValue));
    }

    private static string Write(DayOfWeekAsIntegerConverter converter, DayOfWeek? value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            converter.Write(writer, value, Options);
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private sealed class ThirdKindOfList : SmartListDto
    {
    }
}
