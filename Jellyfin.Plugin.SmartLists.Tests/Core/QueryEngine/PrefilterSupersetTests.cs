using System.Reflection;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine.Prefilters;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Globalization;

namespace Jellyfin.Plugin.SmartLists.Tests.Core.QueryEngine;

/// <summary>
/// A tiny stand-in for the server's item database: it answers the prefilter queries (by studio, genre,
/// tag, ancestor, stored stream language, played state) from a fixed set of real items. With it each
/// resolver can be run against the same items the real filter evaluates, and the one property every
/// prefilter must have checked directly: its candidate set is a SUPERSET of what full evaluation keeps.
/// </summary>
internal sealed class FakeItemDb
{
    public List<BaseItem> Items { get; } = [];

    public Dictionary<Guid, string> StudioNamesById { get; } = [];

    /// <summary>Stream languages as STORED (raw, before the read path's B-to-T normalization).</summary>
    public Dictionary<Guid, List<(MediaStreamType Type, string Code)>> StoredLanguages { get; } = [];

    public IUserDataManager? WatchState { get; set; }

    public FakeItemDb Add(params BaseItem[] items)
    {
        Items.AddRange(items);
        return this;
    }

    public ILibraryManager Library(out ScriptedLibraryManager script)
    {
        var library = ScriptedLibraryManager.Create(out script);
        script.OnQuery("GetItemIds", q => Items.Where(i => Matches(i, q)).Select(i => i.Id).ToList())
            .OnQuery("GetItemList", q => Items.Where(i => Matches(i, q)).ToList())
            .On("GetMediaStreamLanguages", args => args is [MediaStreamType type]
                ? StoredLanguages.Values.SelectMany(s => s).Where(s => s.Type == type).Select(s => s.Code).Distinct().ToList()
                : ScriptedLibraryManager.Pass);
        return library;
    }

    private bool Matches(BaseItem item, InternalItemsQuery q)
    {
        if (q.IncludeItemTypes.Length > 0 && !q.IncludeItemTypes.Contains(item.GetBaseItemKind()))
        {
            return false;
        }

        if (q.IsFolder.HasValue && item.IsFolder != q.IsFolder.Value)
        {
            return false;
        }

        if (q.StudioIds.Length > 0 && !q.StudioIds.Any(id => StudioNamesById.TryGetValue(id, out var name) && item.Studios.Contains(name, StringComparer.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (q.Genres.Count > 0 && !q.Genres.Any(g => item.Genres.Contains(g, StringComparer.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (q.Tags.Length > 0 && !q.Tags.Any(t => item.Tags.Contains(t, StringComparer.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (q.AncestorIds.Length > 0 && !Ancestors(item).Any(a => q.AncestorIds.Contains(a)))
        {
            return false;
        }

        if (q.AlbumArtistIds.Length > 0)
        {
            return false; // no music in these worlds
        }

        if (!HasStoredLanguage(item, MediaStreamType.Audio, q.AudioLanguages) || !HasStoredLanguage(item, MediaStreamType.Subtitle, q.SubtitleLanguages))
        {
            return false;
        }

        if (q.IsPlayed.HasValue)
        {
            var played = WatchState?.GetUserData(q.User!, item)?.Played == true;
            if (played != q.IsPlayed.Value)
            {
                return false;
            }
        }

        return true;
    }

    private bool HasStoredLanguage(BaseItem item, MediaStreamType type, IReadOnlyList<string> wanted)
        => wanted.Count == 0
            || (StoredLanguages.TryGetValue(item.Id, out var streams) && streams.Any(s => s.Type == type && wanted.Contains(s.Code)));

    private static IEnumerable<Guid> Ancestors(BaseItem item)
    {
        var parentId = item.ParentId;
        while (parentId != Guid.Empty && TestLibraryManager.Items.TryGetValue(parentId, out var parent))
        {
            yield return parent.Id;
            parentId = parent.ParentId;
        }
    }
}

/// <summary>An <see cref="IItemRepository"/> that serves only the three name dumps the prefilters read.</summary>
public class NameDumpRepository : DispatchProxy
{
    public List<string> Genres { get; set; } = [];

    public List<string> MusicGenres { get; set; } = [];

    public List<string> Studios { get; set; } = [];

    public static IItemRepository Create(out NameDumpRepository dumps)
    {
        var proxy = DispatchProxy.Create<IItemRepository, NameDumpRepository>();
        dumps = (NameDumpRepository)(object)proxy;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
    {
        "GetGenreNames" => Genres,
        "GetMusicGenreNames" => MusicGenres,
        "GetStudioNames" => Studios,
        _ => throw new NotSupportedException($"NameDumpRepository: {targetMethod?.Name} is not stubbed."),
    };
}

/// <summary>
/// Parent-aware Studios/Genres rules: the candidate set (direct value matches, plus everything under a
/// matching container) must cover every item the ancestor walk matches - here, episodes of a series
/// whose studio or genre the episodes do not carry themselves.
/// </summary>
public class ParentValuesPrefilterSupersetTests
{
    private static (FakeItemDb Db, BaseItem[] Pool, Guid Unrelated) World()
    {
        var top = TestItems.PhysicalFolder("shows");
        var series = TestItems.Show("Spirited Series");
        series.Studios = ["Studio Ghibli"];
        series.Genres = ["Animation"];
        TestItems.Under(series, top);
        var season = TestItems.Under(TestItems.SeasonOf("Season 1"), series);
        var e1 = TestItems.Under(TestItems.Ep("Spirited Series", 1, 1), season);
        var e2 = TestItems.Under(TestItems.Ep("Spirited Series", 1, 2), season);
        var ownStudio = TestItems.Mov("Ghibli Feature", studios: ["Studio Ghibli"], genres: ["Fantasy"]);
        var unrelated = TestItems.Mov("Pixar Feature", studios: ["Pixar"], genres: ["Comedy"]);

        var db = new FakeItemDb().Add(top, series, season, e1, e2, ownStudio, unrelated);
        foreach (var name in new[] { "Studio Ghibli", "Pixar" })
        {
            var studio = new Studio { Id = Guid.NewGuid(), Name = name };
            db.StudioNamesById[studio.Id] = name;
            db.Add(studio);
        }

        return (db, [e1, e2, ownStudio, unrelated], unrelated.Id);
    }

    private static Guid[] Evaluate(Expression rule, BaseItem[] pool)
    {
        var list = new SmartList(new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Parent values",
            MediaTypes = ["Episode", "Movie"],
            ExpressionSets = [new() { Expressions = [rule] }],
        });
        return [.. list.FilterPlaylistItems(pool, BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache())];
    }

    private static HashSet<Guid>? Resolve(Expression rule, FakeItemDb db, IItemRepository? repository)
        => new ParentValuesPrefilterResolver().Resolve(rule, new PrefilterContext(db.Library(out _), TestItems.User, null, null) { ItemRepository = repository });

    [Theory]
    [InlineData("Contains", "ghibli")]
    [InlineData("Equal", "studio ghibli")]
    [InlineData("IsIn", "Disney;Ghibli")]
    public void Studios_CandidatesCoverEveryItemTheWalkMatches(string op, string value)
    {
        var (db, pool, unrelated) = World();
        var repository = NameDumpRepository.Create(out var dumps);
        dumps.Studios = ["Studio Ghibli", "Pixar"];
        var rule = new Expression("Studios", op, value) { IncludeParentStudios = true };

        var matched = Evaluate(rule, pool);
        var candidates = Resolve(rule, db, repository);

        Assert.Equal(3, matched.Length); // both episodes through the series, the movie by its own studio
        Assert.NotNull(candidates);
        Assert.Subset(candidates, matched.ToHashSet());
        Assert.DoesNotContain(unrelated, candidates);
    }

    [Theory]
    [InlineData("Equal", "animation", false)] // Equal needs no name dump
    [InlineData("Contains", "anim", true)]
    public void Genres_CandidatesCoverEveryItemTheWalkMatches(string op, string value, bool needsDump)
    {
        var (db, pool, unrelated) = World();
        var repository = NameDumpRepository.Create(out var dumps);
        dumps.Genres = ["Animation", "Fantasy", "Comedy"];
        dumps.MusicGenres = ["Ambient"];
        var rule = new Expression("Genres", op, value) { IncludeParentGenres = true };

        var matched = Evaluate(rule, pool);
        var candidates = Resolve(rule, db, needsDump ? repository : null);

        Assert.Equal(2, matched.Length);
        Assert.NotNull(candidates);
        Assert.Subset(candidates, matched.ToHashSet());
        Assert.DoesNotContain(unrelated, candidates);
    }

    /// <summary>Without the name dumps a studio rule, or a genre rule that needs one, stays per-item.</summary>
    [Theory]
    [InlineData("Studios", "Equal", "Studio Ghibli")]
    [InlineData("Genres", "Contains", "anim")]
    public void WithoutTheNameDump_TheRuleStaysPerItem(string field, string op, string value)
    {
        var (db, _, _) = World();
        var rule = new Expression(field, op, value) { IncludeParentStudios = true, IncludeParentGenres = true };

        Assert.Null(Resolve(rule, db, repository: null));
    }

    /// <summary>
    /// A studio name the database has as a value but not yet as a studio item cannot be reached by a
    /// studio-id query, so the rule must stay per-item rather than lose those items.
    /// </summary>
    [Fact]
    public void Studios_AMatchingNameWithoutAStudioItem_StaysPerItem()
    {
        var (db, _, _) = World();
        var repository = NameDumpRepository.Create(out var dumps);
        dumps.Studios = ["Studio Ghibli", "Ghibli Museum Library"];
        var rule = new Expression("Studios", "Contains", "ghibli") { IncludeParentStudios = true };

        Assert.Null(Resolve(rule, db, repository));
    }

    /// <summary>A library folder carrying the value could be a symlinked library the walk resolves differently: stay per-item.</summary>
    [Fact]
    public void AMatchingLibraryFolder_MakesTheRuleStayPerItem()
    {
        var (db, _, _) = World();
        var library = new CollectionFolder { Id = Guid.NewGuid(), Name = "Anime", Genres = ["Animation"] };
        db.Add(library);
        var rule = new Expression("Genres", "Equal", "Animation") { IncludeParentGenres = true };

        Assert.Null(Resolve(rule, db, repository: null));
    }
}

/// <summary>
/// NextUnwatched "is the next episode" rules ride an unplayed-episodes query for the rule's user; the
/// next unwatched episode is by definition unplayed, so that set must cover every match.
/// </summary>
public class NextUnwatchedPrefilterSupersetTests
{
    private static (FakeItemDb Db, BaseItem[] Episodes, IUserDataManager Watched) World()
    {
        var show = TestItems.Show("Superset " + Guid.NewGuid().ToString("N"));
        var episodes = new BaseItem[] { TestItems.Ep(show.Name, 1, 1, show: show), TestItems.Ep(show.Name, 1, 2, show: show), TestItems.Ep(show.Name, 1, 3, show: show) };
        TestLibraryManager.ItemListByParentId[show.Id] = [.. episodes];
        var watched = DictionaryUserDataManager.Create(out var rows);
        rows.Set(episodes[0], TestItems.User, played: true);
        var db = new FakeItemDb { WatchState = watched }.Add(episodes);
        db.Add(TestItems.Mov("Not an episode"));
        return (db, episodes, watched);
    }

    private static Guid[] Evaluate(Expression rule, BaseItem[] pool, IUserDataManager watched)
    {
        var list = new SmartList(new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Next up",
            MediaTypes = ["Episode"],
            ExpressionSets = [new() { Expressions = [rule] }],
        })
        {
            UserManager = TestItems.UserManagerWithUsers(TestItems.User, TestItems.OtherUser),
        };
        return [.. list.FilterPlaylistItems(pool, BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache(), watched)];
    }

    private static PrefilterContext Context(FakeItemDb db, out ScriptedLibraryManager script, IUserManager? users = null)
        => new(db.Library(out script), TestItems.User, ["Episode"], null) { UserManager = users };

    [Theory]
    [InlineData("Equal", "true")]
    [InlineData("NotEqual", "false")]
    public void ListUsersRule_CandidatesCoverTheNextEpisode(string op, string value)
    {
        var (db, episodes, watched) = World();
        var rule = new Expression("NextUnwatched", op, value);

        var matched = Evaluate(rule, episodes, watched);
        var candidates = new NextUnwatchedPrefilterResolver().Resolve(rule, Context(db, out var script));

        Assert.Equal([episodes[1].Id], matched);
        Assert.NotNull(candidates);
        Assert.Subset(candidates, matched.ToHashSet());
        Assert.DoesNotContain(episodes[0].Id, candidates); // played
        var query = Assert.Single(script.Queries("GetItemIds"));
        Assert.Same(TestItems.User, query.User);
        Assert.False(query.IsPlayed);
    }

    /// <summary>A rule naming another user is answered with THAT user's unplayed episodes.</summary>
    [Fact]
    public void AnotherUsersRule_UsesThatUsersWatchState()
    {
        var (db, episodes, watched) = World();
        var rule = new Expression("NextUnwatched", "Equal", "true") { UserId = TestItems.OtherUser.Id.ToString() };

        var matched = Evaluate(rule, episodes, watched);
        var candidates = new NextUnwatchedPrefilterResolver().Resolve(rule, Context(db, out var script, TestItems.UserManagerWithUsers(TestItems.User, TestItems.OtherUser)));

        Assert.Equal([episodes[0].Id], matched);
        Assert.NotNull(candidates);
        Assert.Subset(candidates, matched.ToHashSet());
        Assert.Same(TestItems.OtherUser, Assert.Single(script.Queries("GetItemIds")).User);
    }

    [Fact]
    public void TwoRulesForTheSameUser_ShareOneQuery()
    {
        var (db, _, _) = World();
        var resolver = new NextUnwatchedPrefilterResolver();
        var context = Context(db, out var script);

        var first = resolver.Resolve(new Expression("NextUnwatched", "Equal", "true"), context);
        var second = resolver.Resolve(new Expression("NextUnwatched", "NotEqual", "false") { UserId = TestItems.User.Id.ToString() }, context);

        Assert.Equal(first, second);
        Assert.NotSame(first, second); // each caller owns and may mutate its set
        Assert.Equal(1, script.CallCount("GetItemIds"));
    }

    /// <summary>
    /// "Not the next episode" cannot shrink anything, and a rule user the resolver cannot resolve is
    /// left per-item rather than guessed.
    /// </summary>
    [Theory]
    [InlineData("Equal", "false", null)]
    [InlineData("NotEqual", "true", null)]
    [InlineData("Equal", "maybe", null)]
    [InlineData("Equal", "true", "not-a-guid")]
    [InlineData("Equal", "true", "unknown")]
    public void RulesThatCannotRide_StayPerItem(string op, string value, string? userId)
    {
        var (db, _, _) = World();
        var rule = new Expression("NextUnwatched", op, value) { UserId = userId == "unknown" ? Guid.NewGuid().ToString() : userId };

        Assert.Null(new NextUnwatchedPrefilterResolver().Resolve(rule, Context(db, out _, TestItems.UserManagerWithUsers(TestItems.User))));
    }

    [Fact]
    public void AnotherUserWithoutAUserManager_StaysPerItem()
    {
        var (db, _, _) = World();
        var rule = new Expression("NextUnwatched", "Equal", "true") { UserId = TestItems.OtherUser.Id.ToString() };

        Assert.Null(new NextUnwatchedPrefilterResolver().Resolve(rule, Context(db, out _, users: null)));
    }
}

/// <summary>Runs alone: these tests swap the process-wide <c>BaseItem.LocalizationManager</c>.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LocalizationManagerCollection
{
    public const string Name = "BaseItem.LocalizationManager";
}

/// <summary>
/// Audio/subtitle language rules: the resolver matches the rule against each STORED code's normalized
/// form (the read path turns ISO 639-2/B "ger" into T "deu" before extraction sees it), then queries by
/// the raw stored codes. The candidates must cover what per-item extraction - which only ever sees the
/// normalized codes - matches.
/// </summary>
[Collection(LocalizationManagerCollection.Name)]
public class StreamLanguagePrefilterSupersetTests
{
    /// <summary>B-to-T mapping for the fixture codes; GetRatingScore answered like the neutral stub elsewhere.</summary>
    public class BToTLocalization : DispatchProxy
    {
        private static readonly Dictionary<string, string> TByB = new() { ["ger"] = "deu", ["fre"] = "fra" };

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case "TryGetISO6392TFromB" when args is [string b, _]:
                    var found = TByB.TryGetValue(b, out var t);
                    args[1] = t;
                    return found;
                case "GetRatingScore":
                    return null;
                default:
                    throw new NotSupportedException($"BToTLocalization: {targetMethod?.Name} is not stubbed.");
            }
        }
    }

    private static T WithLocalization<T>(ILocalizationManager? localization, Func<T> run)
    {
        var previous = BaseItem.LocalizationManager;
        BaseItem.LocalizationManager = localization!;
        try
        {
            return run();
        }
        finally
        {
            BaseItem.LocalizationManager = previous;
        }
    }

    private static ILocalizationManager Localization() => DispatchProxy.Create<ILocalizationManager, BToTLocalization>();

    private static BaseItem MovieWith(FakeItemDb db, MediaStreamType type, string storedCode, string servedCode)
    {
        var movie = TestItems.Mov($"{type} {storedCode}");
        TestMediaSourceManager.Streams[movie.Id] = [new MediaStream { Type = type, Language = servedCode }];
        db.StoredLanguages[movie.Id] = [(type, storedCode)];
        db.Add(movie);
        return movie;
    }

    private static Guid[] Evaluate(Expression rule, BaseItem[] pool)
    {
        var list = new SmartList(new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Languages",
            MediaTypes = ["Movie"],
            ExpressionSets = [new() { Expressions = [rule] }],
        });
        return [.. list.FilterPlaylistItems(pool, BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache())];
    }

    [Theory]
    [InlineData("AudioLanguages", "Equal", "deu")]
    [InlineData("AudioLanguages", "Contains", "DE")]
    [InlineData("SubtitleLanguages", "IsIn", "fra;ita")]
    public void Candidates_CoverEveryItemExtractionMatches_IncludingBCodeLibraries(string field, string op, string value)
    {
        var db = new FakeItemDb();
        var german = MovieWith(db, MediaStreamType.Audio, "ger", "deu");
        var english = MovieWith(db, MediaStreamType.Audio, "eng", "eng");
        var frenchSubs = MovieWith(db, MediaStreamType.Subtitle, "fre", "fra");
        var rule = new Expression(field, op, value);

        var matched = Evaluate(rule, [german, english, frenchSubs]);
        var candidates = WithLocalization(Localization(), () =>
            new StreamLanguagePrefilterResolver().Resolve(rule, new PrefilterContext(db.Library(out _), TestItems.User, null, null)));

        Assert.Single(matched);
        Assert.NotNull(candidates);
        Assert.Subset(candidates, matched.ToHashSet());
        Assert.DoesNotContain(english.Id, candidates);
    }

    /// <summary>No stored code satisfies the rule: an empty set, a hard "nothing matches" claim.</summary>
    [Fact]
    public void NoStoredCodeMatches_GivesAnEmptySet_WithoutAnItemQuery()
    {
        var db = new FakeItemDb();
        MovieWith(db, MediaStreamType.Audio, "eng", "eng");
        var library = db.Library(out var script);

        var candidates = WithLocalization(Localization(), () =>
            new StreamLanguagePrefilterResolver().Resolve(new Expression("AudioLanguages", "Equal", "jpn"), new PrefilterContext(library, TestItems.User, null, null)));

        Assert.NotNull(candidates);
        Assert.Empty(candidates);
        Assert.Equal(0, script.CallCount("GetItemIds"));
    }

    [Fact]
    public void TheLanguageDump_IsReadOncePerStreamKind()
    {
        var db = new FakeItemDb();
        MovieWith(db, MediaStreamType.Audio, "eng", "eng");
        var library = db.Library(out var script);
        var resolver = new StreamLanguagePrefilterResolver();
        var context = new PrefilterContext(library, TestItems.User, null, null);

        WithLocalization(Localization(), () =>
        {
            resolver.Resolve(new Expression("AudioLanguages", "Equal", "eng"), context);
            resolver.Resolve(new Expression("AudioLanguages", "Contains", "en"), context);
            return 0;
        });

        Assert.Equal(1, script.CallCount("GetMediaStreamLanguages"));
    }

    /// <summary>
    /// Without the server's localization manager the B-to-T step cannot run, and a failed dump gives
    /// nothing to match against: both leave the rule per-item. A regex matching the empty string never rides.
    /// </summary>
    [Fact]
    public void MissingLocalization_FailedDump_OrEmptyMatchingRegex_StayPerItem()
    {
        var db = new FakeItemDb();
        MovieWith(db, MediaStreamType.Audio, "eng", "eng");
        var failing = ScriptedLibraryManager.Create(out var failingScript);
        failingScript.On("GetMediaStreamLanguages", _ => throw new InvalidOperationException("database is busy"));
        var rule = new Expression("AudioLanguages", "Equal", "eng");

        Assert.Null(WithLocalization(null, () => new StreamLanguagePrefilterResolver().Resolve(rule, new PrefilterContext(db.Library(out _), TestItems.User, null, null))));
        Assert.Null(WithLocalization(Localization(), () => new StreamLanguagePrefilterResolver().Resolve(rule, new PrefilterContext(failing, TestItems.User, null, null))));
        Assert.Null(WithLocalization(Localization(), () => new StreamLanguagePrefilterResolver().Resolve(new Expression("AudioLanguages", "MatchRegex", ".*"), new PrefilterContext(db.Library(out _), TestItems.User, null, null))));
        Assert.Null(WithLocalization(Localization(), () => new StreamLanguagePrefilterResolver().Resolve(new Expression("Genres", "Equal", "eng"), new PrefilterContext(db.Library(out _), TestItems.User, null, null))));
    }
}
