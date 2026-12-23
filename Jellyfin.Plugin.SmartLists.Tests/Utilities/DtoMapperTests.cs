using System.Reflection;
using System.Text.Json;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.Enums;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Utilities;

namespace Jellyfin.Plugin.SmartLists.Tests.Utilities;

/// <summary>
/// Converting a list between playlist and collection must keep everything the two kinds share. The contract is
/// checked by reflection over <see cref="SmartListDto"/>, so a property added to the base class later fails here
/// until the mappers (or the documented exclusions below) say what happens to it.
/// </summary>
public class DtoMapperTests
{
    /// <summary>Never copied by either mapper: the kind is set by the target, and HideWhenEmpty is a legacy input migrated on load.</summary>
    private static readonly string[] NeverCopied = [nameof(SmartListDto.Type), nameof(SmartListDto.HideWhenEmpty)];

    /// <summary>Collection-only options, dropped when a collection becomes a playlist.</summary>
    private static readonly string[] CollectionOnly = [nameof(SmartListDto.MatchByMembers), nameof(SmartListDto.GroupIntoCollections)];

    /// <summary>Playlist-only limit, dropped when a playlist becomes a collection (its input is hidden for collections).</summary>
    private static readonly string[] PlaylistOnly = [nameof(SmartListDto.MaxPlayTimeMinutes)];

    /// <summary>The base properties a request or a saved file can set (response-only ones have non-public setters).</summary>
    private static IEnumerable<PropertyInfo> SharedProperties
        => typeof(SmartListDto).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.SetMethod is { IsPublic: true });

    /// <summary>Guards the other tests: every shared property of the sample differs from a fresh list's, so a copy is visible.</summary>
    [Fact]
    public void Sample_SetsEveryProperty()
    {
        var fresh = new SmartCollectionDto { Name = "x" };
        var sample = Populate(new SmartCollectionDto { Name = "x" });

        Assert.All(
            SharedProperties.Where(p => p.Name != nameof(SmartListDto.Type)),
            p => Assert.NotEqual(Json(p.GetValue(fresh)), Json(p.GetValue(sample))));
    }

    [Fact]
    public void CollectionToPlaylist_KeepsEverySharedProperty()
    {
        var source = Populate(new SmartCollectionDto { Name = "x" });
        source.JellyfinCollectionId = Guid.NewGuid().ToString();

        var playlist = DtoMapper.ToPlaylistDto(source);

        foreach (var property in SharedProperties.Where(p => !NeverCopied.Contains(p.Name) && !CollectionOnly.Contains(p.Name)))
        {
            Assert.True(Json(property.GetValue(source)) == Json(property.GetValue(playlist)), property.Name + " was not copied");
        }

        Assert.Equal(SmartListType.Playlist, playlist.Type);
        Assert.False(playlist.MatchByMembers);
        Assert.False(playlist.GroupIntoCollections);
        Assert.Null(playlist.HideWhenEmpty);
    }

    /// <summary>
    /// The new playlist is not anyone's yet: no Jellyfin playlist, not public, not for all users, no user mappings,
    /// and no say on whether listed users may manage it (the caller that saves it decides).
    /// </summary>
    [Fact]
    public void CollectionToPlaylist_StartsWithoutPlaylistState()
    {
        var playlist = DtoMapper.ToPlaylistDto(Populate(new SmartCollectionDto { Name = "x" }));

        Assert.Null(playlist.JellyfinPlaylistId);
        Assert.False(playlist.Public);
        Assert.False(playlist.AllUsers);
        Assert.Null(playlist.UserPlaylists);
        Assert.Null(playlist.ListedUsersCanManage);
    }

    [Fact]
    public void PlaylistToCollection_KeepsEverySharedPropertyButMaxPlayTime()
    {
        var source = Populate(new SmartPlaylistDto { Name = "x" });
        source.JellyfinPlaylistId = Guid.NewGuid().ToString();
        source.AllUsers = true;

        var collection = DtoMapper.ToCollectionDto(source);

        foreach (var property in SharedProperties.Where(p => !NeverCopied.Contains(p.Name) && !PlaylistOnly.Contains(p.Name)))
        {
            Assert.True(Json(property.GetValue(source)) == Json(property.GetValue(collection)), property.Name + " was not copied");
        }

        Assert.Equal(SmartListType.Collection, collection.Type);
        Assert.Null(collection.MaxPlayTimeMinutes);
        Assert.Null(collection.JellyfinCollectionId);
    }

    [Fact]
    public void SameKind_IsReturnedAsIs()
    {
        var playlist = new SmartPlaylistDto { Name = "x" };
        var collection = new SmartCollectionDto { Name = "x" };

        Assert.Same(playlist, DtoMapper.ToPlaylistDto(playlist));
        Assert.Same(collection, DtoMapper.ToCollectionDto(collection));
        Assert.Throws<ArgumentNullException>(() => DtoMapper.ToPlaylistDto(null!));
        Assert.Throws<ArgumentNullException>(() => DtoMapper.ToCollectionDto(null!));
    }

    private static T Populate<T>(T list)
        where T : SmartListDto
    {
        list.Id = Guid.NewGuid().ToString();
        list.Name = "Sample";
        list.FileName = "config.json";
        list.UserId = Guid.NewGuid().ToString("N");
        list.CreatedByUserId = Guid.NewGuid().ToString("N");
        list.ExpressionSets = [new ExpressionSet { Expressions = [new Expression("Genres", "Contains", "Jazz")] }];
        list.Order = new OrderDto { Name = "Name Ascending", SortOptions = [new SortOption { SortBy = "Name", SortOrder = SortOrder.Ascending }] };
        list.MediaTypes = [MediaTypes.Movie, MediaTypes.Episode];
        list.IncludeExtras = true;
        list.MatchByMembers = true;
        list.MatchAlternateVersions = true;
        list.GroupIntoCollections = true;
        list.MinItems = 3;
        list.HideWhenEmpty = true;
        list.Enabled = false;
        list.MaxItems = 50;
        list.MaxPlayTimeMinutes = 120;
        list.RandomGroupSelection = new RandomGroupSelectionDto { Enabled = true, GroupBy = "SeriesName", MinimumItems = 2 };
        list.AutoRefresh = AutoRefreshMode.OnAllChanges;
        list.Schedules = [new Schedule { Trigger = ScheduleTrigger.Daily, Time = new TimeSpan(3, 0, 0) }];
        list.VisibilitySchedules = [new Schedule { Trigger = ScheduleTrigger.Weekly, DayOfWeek = DayOfWeek.Friday, Time = new TimeSpan(18, 0, 0), Action = ScheduleAction.Enable }];
        list.LastRefreshed = new DateTime(2024, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        list.DateCreated = new DateTime(2023, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        list.ItemCount = 7;
        list.TotalRuntimeMinutes = 12.5;
        list.SimilarityComparisonFields = ["Genre", "Tags"];
        list.CustomImages = new Dictionary<string, string> { ["Primary"] = "primary.png" };
        list.SortTitle = "Sort";
        list.Overview = "Overview";
        list.Tags = ["kids"];
        list.Favorite = true;
        return list;
    }

    private static string Json(object? value) => JsonSerializer.Serialize(value);
}
