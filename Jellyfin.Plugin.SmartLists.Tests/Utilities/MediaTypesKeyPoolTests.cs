using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Utilities;

namespace Jellyfin.Plugin.SmartLists.Tests.Utilities;

/// <summary>
/// The rest of the per-user pool cache key (see also <see cref="MediaTypesKeyTests"/>): the media types as a set,
/// and every list option that changes the pool query - extras, and expanding series from Collections rules.
/// </summary>
public class MediaTypesKeyPoolTests
{
    [Fact]
    public void MediaTypes_AreASet()
    {
        var key = MediaTypesKey.Create([MediaTypes.Movie, MediaTypes.Episode, MediaTypes.Movie]);

        Assert.Equal(MediaTypesKey.Create([MediaTypes.Episode, MediaTypes.Movie]), key);
        Assert.Equal("Episode,Movie", key.ToString());
        Assert.NotEqual(MediaTypesKey.Create([MediaTypes.Movie]), key);
    }

    /// <summary>No media types, an empty list and the default key are the same empty key.</summary>
    [Fact]
    public void NoMediaTypes_IsTheEmptyKey()
    {
        Assert.Equal(default, MediaTypesKey.Create([]));
        Assert.Equal(default, MediaTypesKey.Create(null!, List()));
        Assert.Equal(default(MediaTypesKey).GetHashCode(), MediaTypesKey.Create([]).GetHashCode());
        Assert.False(default(MediaTypesKey).ContainsType(MediaTypes.Movie));
        Assert.Equal(string.Empty, default(MediaTypesKey).ToString());
    }

    [Fact]
    public void ContainsType_IsExact()
    {
        var key = MediaTypesKey.Create([MediaTypes.Collection, MediaTypes.Movie]);

        Assert.True(key.ContainsType(MediaTypes.Collection));
        Assert.False(key.ContainsType(MediaTypes.Playlist));
        Assert.False(key.ContainsType("collection"));
    }

    [Fact]
    public void IncludeExtras_GetsItsOwnPool()
    {
        var plain = MediaTypesKey.Create([MediaTypes.Movie], List());
        var extras = MediaTypesKey.Create([MediaTypes.Movie], List(includeExtras: true));

        Assert.NotEqual(plain, extras);
        Assert.Equal("Movie[IncludeExtras]", extras.ToString());
        Assert.Equal(plain, MediaTypesKey.Create([MediaTypes.Movie]));
    }

    /// <summary>
    /// Expanding series from a Collections rule changes the query only for an Episode pool without Series (see
    /// MediaTypeConverter), so only then does it get its own key.
    /// </summary>
    [Fact]
    public void CollectionsSeriesExpansion_GetsItsOwnPool_OnlyWhereItChangesTheQuery()
    {
        var expanding = List(rules: [new Expression("Collections", "Contains", "Box") { IncludeEpisodesWithinSeries = true }]);

        var episodes = MediaTypesKey.Create([MediaTypes.Episode], expanding);
        Assert.NotEqual(MediaTypesKey.Create([MediaTypes.Episode], List()), episodes);
        Assert.Equal("Episode[CollectionsExpansion]", episodes.ToString());

        Assert.Equal(MediaTypesKey.Create([MediaTypes.Episode, MediaTypes.Series]), MediaTypesKey.Create([MediaTypes.Episode, MediaTypes.Series], expanding));
        Assert.Equal(MediaTypesKey.Create([MediaTypes.Movie]), MediaTypesKey.Create([MediaTypes.Movie], expanding));
        Assert.Equal(
            MediaTypesKey.Create([MediaTypes.Episode]),
            MediaTypesKey.Create([MediaTypes.Episode], List(rules: [new Expression("Collections", "Contains", "Box") { IncludeEpisodesWithinSeries = false }])));
    }

    [Fact]
    public void AllFlags_ShowInTheKeyText()
    {
        var key = MediaTypesKey.Create(
            [MediaTypes.Episode],
            List(includeExtras: true, rules:
            [
                new Expression("Collections", "Contains", "Box") { IncludeEpisodesWithinSeries = true },
                new Expression("LibraryName", "Equal", "TV"),
            ]));

        Assert.Equal("Episode[CollectionsExpansion][IncludeExtras][VirtualItems]", key.ToString());
    }

    private static SmartPlaylistDto List(bool includeExtras = false, params Expression[] rules) => new()
    {
        Name = "Test",
        IncludeExtras = includeExtras,
        ExpressionSets = [new ExpressionSet { Expressions = [.. rules] }],
    };
}
