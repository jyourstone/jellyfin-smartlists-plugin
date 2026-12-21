using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using Expression = Jellyfin.Plugin.SmartLists.Core.QueryEngine.Expression;
using MediaTypeConstants = Jellyfin.Plugin.SmartLists.Core.Constants.MediaTypes;

namespace Jellyfin.Plugin.SmartLists.Tests.Core;

/// <summary>
/// Compiled rules are cached process-wide, keyed by a hash of the list id, the user the rules are
/// compiled for, and every option that changes what a rule compiles to. A key that misses one of
/// those hands a list someone else's rules: an edited list keeps filtering by its old option until the
/// server restarts, or one user's list reads another user's favorites. Each test therefore compiles
/// the SAME list id twice, differing in exactly one ingredient, and checks the second run answers for
/// itself. Distinct list ids never share an entry, so the trap only exists within one id.
/// </summary>
public class RuleCacheTests
{
    private static SmartList MakeList(string id, Expression rule)
        => new(new SmartPlaylistDto
        {
            Id = id,
            Name = "Rule Cache Test List",
            MediaTypes = [MediaTypeConstants.Movie],
            ExpressionSets = [new ExpressionSet { Expressions = [rule] }],
        });

    private static Guid[] Filter(SmartList list, params BaseItem[] pool)
        => [.. list.FilterPlaylistItems(pool, BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache())];

    [Fact]
    public void OneListRunForTwoUsers_ReadsEachUsersOwnFavorites()
    {
        // A favorite rule without an explicit user compiles against the user the list is run for.
        var mine = TestItems.Mov("Mine");
        var theirs = TestItems.Mov("Theirs");
        var cache = new RefreshQueueService.RefreshCache();
        TestItems.SeedUserData(cache, mine, TestItems.User, isFavorite: true);
        TestItems.SeedUserData(cache, theirs, TestItems.User, isFavorite: false);
        TestItems.SeedUserData(cache, mine, TestItems.OtherUser, isFavorite: false);
        TestItems.SeedUserData(cache, theirs, TestItems.OtherUser, isFavorite: true);

        var list = MakeList(Guid.NewGuid().ToString(), new Expression("IsFavorite", "Equal", "true"));

        Guid[] RunFor(Jellyfin.Database.Implementations.Entities.User user)
            => [.. list.FilterPlaylistItems([mine, theirs], BaseItem.LibraryManager, user, cache, TestItems.ThrowingUserData())];

        Assert.Equal([mine.Id], RunFor(TestItems.User));
        Assert.Equal([theirs.Id], RunFor(TestItems.OtherUser));
    }

    [Fact]
    public void EditingTheRuntimeUnit_RecompilesTheRule()
    {
        // Same id, same value "90": in minutes it is the feature film, in seconds the short.
        var feature = TestItems.Mov("Feature");
        feature.RunTimeTicks = TimeSpan.FromMinutes(90).Ticks;
        var shortFilm = TestItems.Mov("Short");
        shortFilm.RunTimeTicks = TimeSpan.FromSeconds(90).Ticks;
        var id = Guid.NewGuid().ToString();

        var minutes = Filter(MakeList(id, new Expression("RuntimeMinutes", "Equal", "90")), feature, shortFilm);
        var seconds = Filter(MakeList(id, new Expression("RuntimeMinutes", "Equal", "90") { RuntimeUnit = "seconds" }), feature, shortFilm);

        Assert.Equal([feature.Id], minutes);
        Assert.Equal([shortFilm.Id], seconds);
    }

    [Fact]
    public void EditingIncludeUnknownDates_RecompilesTheRule()
    {
        var dated = TestItems.Mov("Dated", aired: new DateTime(1990, 6, 1, 0, 0, 0, DateTimeKind.Utc));
        var undated = TestItems.Mov("Undated");
        var id = Guid.NewGuid().ToString();

        var without = Filter(MakeList(id, new Expression("ReleaseDate", "Before", "2000-01-01")), dated, undated);
        var with = Filter(MakeList(id, new Expression("ReleaseDate", "Before", "2000-01-01") { IncludeUnknownDates = true }), dated, undated);

        Assert.Equal([dated.Id], without);
        Assert.Equal([dated.Id, undated.Id], with);
    }
}
