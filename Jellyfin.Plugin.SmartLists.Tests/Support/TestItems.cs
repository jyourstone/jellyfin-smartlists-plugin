using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.Orders;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Movie = MediaBrowser.Controller.Entities.Movies.Movie;

namespace Jellyfin.Plugin.SmartLists.Tests.Support;

/// <summary>
/// Stand-in for the server's ILibraryManager, needed because <c>Episode.Series</c> is not a stored
/// property - its getter calls <c>BaseItem.LibraryManager.GetItemById(SeriesId)</c>, which throws
/// <see cref="NullReferenceException"/> when no library manager has been installed.
///
/// That matters for real coverage, not convenience: RoundRobinBase.CompareWithinGroupByAirDate
/// reads <c>episode.Series?.SortName</c> to break same-day ties between episodes of DIFFERENT
/// series - the crossover-night ordering users get by editing a series' Sort Title. Without a
/// library manager that comparison throws, so every air-block test would have to avoid the exact
/// case air blocks exist for.
///
/// Only <c>GetItemById(Guid)</c> and the one-argument <c>GetCollectionFolders(BaseItem)</c> are
/// implemented. Every other member throws <see cref="NotSupportedException"/> on purpose: if
/// production code under test ever starts depending on more of the library manager, these tests
/// must fail loudly rather than quietly sort against a default-valued stub.
/// </summary>
public class TestLibraryManager : DispatchProxy
{
    /// <summary>
    /// Id → item, for <c>GetItemById</c>. Process-wide and never cleared - ids are GUIDs, so
    /// entries from different test classes cannot collide, and leaving them in place keeps the
    /// stub safe under xUnit's parallel test collections.
    /// </summary>
    internal static readonly ConcurrentDictionary<Guid, BaseItem> Items = new();

    /// <summary>
    /// Answers <c>GetCollectionFolders(BaseItem)</c>, keyed by the id of the item the resolver
    /// passes as the anchor - i.e. the CHAIN-TOP folder, deliberately NOT the leaf item id.
    ///
    /// This arm exists because a Jellyfin library (a <c>CollectionFolder</c>) is never in an
    /// item's <c>ParentId</c> chain: it hangs off the UserRootFolder as a sibling structure.
    /// A parents-only walk therefore finds season tags but never library tags, so without this
    /// stub the library half of the ancestor walk could not be tested at all.
    /// </summary>
    internal static readonly ConcurrentDictionary<Guid, List<Folder>> CollectionFolders = new();

    /// <summary>
    /// Answers <c>GetVirtualFolders()</c>. Empty by default, so the path-matching supplement in
    /// <c>LibraryManagerHelper.GetLibraryFoldersForItemPath</c> contributes nothing unless a test
    /// deliberately configures a virtual folder (the symlinked-library case).
    /// </summary>
    internal static readonly List<VirtualFolderInfo> VirtualFolders = [];

    /// <summary>
    /// Per-id <c>GetItemById</c> call counter. Keyed by id rather than being a single total so
    /// it stays meaningful under xUnit's parallel test collections: ids are freshly generated
    /// per test, so no other class can perturb the count for the ids one test cares about.
    /// </summary>
    internal static readonly ConcurrentDictionary<Guid, int> GetItemByIdCalls = new();

    /// <summary>
    /// Answers <c>GetItemList(InternalItemsQuery)</c> and <c>GetItemsResult(InternalItemsQuery)</c>,
    /// keyed by the query's <c>ParentId</c>.
    /// Used to test proactive container-cache warming (SmartList's aggregate-user cache warm-up)
    /// without needing a live Jellyfin: tests register the children a container "has" here, then
    /// assert the refresh cache picks them up for every configured aggregate user. Collections
    /// episode expansion fetches a series' episodes through <c>GetItemsResult</c> the same way.
    /// Queries without a <c>ParentId</c> (such as the all-collections query) stay unstubbed.
    /// </summary>
    internal static readonly ConcurrentDictionary<Guid, List<BaseItem>> ItemListByParentId = new();

    /// <summary>
    /// Answers the all-artists query of the ancestor walk (<c>GetItemList</c> with
    /// <c>IncludeItemTypes = [MusicArtist]</c>): every artist a test registered, by id. Process-wide
    /// like <see cref="Items"/>, so tests give their artists names nobody else uses.
    /// </summary>
    internal static readonly ConcurrentDictionary<Guid, BaseItem> Artists = new();

    /// <summary>
    /// A video's alternate versions, keyed by the primary's id: local ones as ids (resolved through
    /// <see cref="Items"/>, like the server does) and linked ones as items. Together they answer
    /// <c>GetItemIdsWithAlternateVersions</c>, <c>GetLocalAlternateVersionIds</c> and
    /// <c>GetLinkedAlternateVersions</c> for Match alternate versions.
    /// </summary>
    internal static readonly ConcurrentDictionary<Guid, List<Guid>> LocalAlternateVersionIds = new();
    internal static readonly ConcurrentDictionary<Guid, List<Video>> LinkedAlternateVersions = new();

    /// <summary>
    /// Answers the bulk <c>GetItemList</c> that <c>Folder.GetLinkedChildren()</c> issues (<c>ItemIds</c> set,
    /// no <c>ParentId</c>) - how a BoxSet's children resolve on the reflection path SmartList's
    /// nested-collection walk takes. Answered only when EVERY requested id is registered here, so no
    /// other query changes behaviour.
    /// </summary>
    internal static readonly ConcurrentDictionary<Guid, BaseItem> LinkedItems = new();

    /// <summary>
    /// An item's cast and crew, keyed by item id, for <c>GetPeople(InternalPeopleQuery)</c> - the call
    /// people extraction and Similar To make. An item without an entry has no people. Lives here rather
    /// than in a separate library manager because OperandFactory caches the GetPeople MethodInfo from the
    /// FIRST library manager type it sees, process-wide: every test that extracts people must use this one.
    /// </summary>
    internal static readonly ConcurrentDictionary<Guid, List<PersonInfo>> People = new();

    /// <summary>Total <c>GetItemById</c> calls recorded for the given ids.</summary>
    internal static int CallsFor(params Guid[] ids)
        => ids.Sum(id => GetItemByIdCalls.TryGetValue(id, out var count) ? count : 0);

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == "GetItemById" && args is { Length: 1 } && args[0] is Guid id)
        {
            GetItemByIdCalls.AddOrUpdate(id, 1, (_, count) => count + 1);
            return Items.TryGetValue(id, out var item) ? item : null;
        }

        if (targetMethod?.Name == "GetCollectionFolders" && args is { Length: 1 } && args[0] is BaseItem anchor)
        {
            return CollectionFolders.TryGetValue(anchor.Id, out var folders) ? folders : new List<Folder>();
        }

        if (targetMethod?.Name == "GetVirtualFolders" && args is null or { Length: 0 })
        {
            return VirtualFolders.ToList();
        }

        if (targetMethod?.Name == "GetItemList" && args is { Length: 1 } && args[0] is InternalItemsQuery { IncludeItemTypes: [BaseItemKind.MusicArtist] })
        {
            return Artists.Values.ToList();
        }

        if (targetMethod?.Name == "GetItemList" && args is { Length: 1 } && args[0] is InternalItemsQuery { ItemIds.Length: > 0 } linkedQuery
            && linkedQuery.ParentId == Guid.Empty && linkedQuery.ItemIds.All(LinkedItems.ContainsKey))
        {
            return linkedQuery.ItemIds.Select(itemId => LinkedItems[itemId]).ToList();
        }

        if (targetMethod?.Name == "GetItemList" && args is { Length: 1 } && args[0] is InternalItemsQuery query && query.ParentId != Guid.Empty)
        {
            // Fail loudly rather than answering []: an unregistered parent means the test reached a
            // query it never set up, and a silent empty result would be asserted against as if real.
            return ItemListByParentId.TryGetValue(query.ParentId, out var children)
                ? children
                : throw new NotSupportedException(
                    $"TestLibraryManager: GetItemList called for unregistered ParentId {query.ParentId}. Seed ItemListByParentId first.");
        }

        if (targetMethod?.Name == "GetItemsResult" && args is { Length: 1 } && args[0] is InternalItemsQuery resultQuery && resultQuery.ParentId != Guid.Empty)
        {
            return ItemListByParentId.TryGetValue(resultQuery.ParentId, out var children)
                ? new QueryResult<BaseItem>(children)
                : throw new NotSupportedException(
                    $"TestLibraryManager: GetItemsResult called for unregistered ParentId {resultQuery.ParentId}. Seed ItemListByParentId first.");
        }

        if (targetMethod?.Name == "GetItemIdsWithAlternateVersions" && args is { Length: 1 } && args[0] is IReadOnlyList<Guid> poolIds)
        {
            return poolIds.Where(i => LocalAlternateVersionIds.ContainsKey(i) || LinkedAlternateVersions.ContainsKey(i)).ToHashSet();
        }

        if (targetMethod?.Name == "GetLocalAlternateVersionIds" && args is { Length: 1 } && args[0] is Video localOf)
        {
            return LocalAlternateVersionIds.TryGetValue(localOf.Id, out var localIds) ? localIds : new List<Guid>();
        }

        if (targetMethod?.Name == "GetLinkedAlternateVersions" && args is { Length: 1 } && args[0] is Video linkedOf)
        {
            return LinkedAlternateVersions.TryGetValue(linkedOf.Id, out var linked) ? linked : new List<Video>();
        }

        if (targetMethod?.Name == "GetPeople" && args is { Length: 1 } && args[0] is InternalPeopleQuery peopleQuery)
        {
            return People.TryGetValue(peopleQuery.ItemId, out var people) ? people : new List<PersonInfo>();
        }

        throw new NotSupportedException(
            $"TestLibraryManager: {targetMethod?.Name} is not stubbed. Add it deliberately - see Support/TestItems.cs.");
    }
}

/// <summary>
/// Answers <c>GetMediaStreams(MediaStreamQuery)</c> from <see cref="Streams"/>, keyed by item id; an item
/// without an entry has no streams. Every other member throws, as in <see cref="TestLibraryManager"/>.
/// </summary>
public class TestMediaSourceManager : DispatchProxy
{
    internal static readonly ConcurrentDictionary<Guid, List<MediaStream>> Streams = new();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == "GetMediaStreams" && args is { Length: 1 } && args[0] is MediaStreamQuery query)
        {
            return Streams.TryGetValue(query.ItemId, out var streams) ? streams : new List<MediaStream>();
        }

        throw new NotSupportedException(
            $"TestMediaSourceManager: {targetMethod?.Name} is not stubbed. Add it deliberately - see Support/TestItems.cs.");
    }
}

/// <summary>
/// An <see cref="IRecordingsManager"/> with no active recordings: every call returns null.
/// </summary>
public class NoRecordingsManager : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => null;
}

/// <summary>
/// An <see cref="IUserDataManager"/> that throws on every call.
///
/// Production reads user data through <c>UserDataCacheHelper.GetCachedUserData</c>, which checks
/// <c>RefreshCache.UserDataCache</c> first and only falls through to the manager on a miss. Tests
/// seed the cache instead (see <see cref="TestItems.SeedUserData"/>), so a throwing manager both
/// avoids stubbing a 13-member interface AND proves the cache-first path is the one being taken -
/// a silent regression to per-item DB round-trips would fail the test rather than slow production
/// down unnoticed.
///
/// The manager reference itself still has to be non-null: RoundRobinLeastRecentlyWatchedOrder
/// .BuildGroupRecencyAndHoldState bails out early (groups fall back to alphabetical) when it is
/// null, which would make the recency tests vacuous.
/// </summary>
public class ThrowingUserDataManager : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        throw new NotSupportedException(
            $"ThrowingUserDataManager: {targetMethod?.Name} was called - the RefreshCache user-data cache should have answered instead.");
    }
}

/// <summary>
/// A minimal <see cref="IUserManager"/> backed by a fixed user list, for testing that "all users"
/// aggregate sorts resolve EVERY server user (via <c>PlaylistUserResolver.GetAllUsers</c>) rather
/// than only the users a list happens to be shared with. Answers <c>GetUsers()</c> and
/// <c>GetUserById(Guid)</c>; everything else throws so an unexpected dependency fails loudly.
/// </summary>
public class TestUserManager : DispatchProxy
{
    public List<User> Users { get; set; } = [];

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == "GetUsers" && args is null or { Length: 0 })
        {
            return Users.ToList();
        }

        if (targetMethod?.Name == "GetUserById" && args is { Length: 1 } && args[0] is Guid id)
        {
            return Users.FirstOrDefault(u => u.Id == id);
        }

        throw new NotSupportedException(
            $"TestUserManager: {targetMethod?.Name} is not stubbed. Add it deliberately - see Support/TestItems.cs.");
    }
}

/// <summary>
/// Builders for the item shapes the round-robin orders group and interleave.
///
/// Two Jellyfin traps these builders exist to close, both of which throw
/// <see cref="NullReferenceException"/> rather than failing an assertion, and both of which have
/// already cost a debugging session:
///
/// 1. Reading <c>item.SortName</c> that was never assigned throws. Every builder assigns it.
/// 2. Assigning <c>Name</c> RESETS the cached sort name, so <c>Name</c> must be set BEFORE
///    <c>SortName</c>. The object-initializer-then-assign shape below is deliberate.
/// </summary>
public static class TestItems
{
    /// <summary>Installs the library manager stub once per test process, before any test runs.</summary>
    [ModuleInitializer]
    internal static void InstallLibraryManager()
    {
        BaseItem.LibraryManager = DispatchProxy.Create<ILibraryManager, TestLibraryManager>();

        // Video.SourceType (read by IsVisibleStandalone) asks the recordings manager whether the file is
        // being recorded; no recordings are ever active in tests
        Video.RecordingsManager = DispatchProxy.Create<IRecordingsManager, NoRecordingsManager>();

        // BaseItem.GetMediaStreams() reads streams through the media source manager
        BaseItem.MediaSourceManager = DispatchProxy.Create<IMediaSourceManager, TestMediaSourceManager>();
    }

    public static readonly User User = new("tester", "authProviderId", "pwResetProviderId");

    /// <summary>A second user, for asserting that per-user state is actually keyed by user.</summary>
    public static readonly User OtherUser = new("other", "authProviderId", "pwResetProviderId");

    public static IUserDataManager ThrowingUserData() => DispatchProxy.Create<IUserDataManager, ThrowingUserDataManager>();

    /// <summary>An <see cref="IUserManager"/> that knows only the given users - see <see cref="TestUserManager"/>.</summary>
    public static IUserManager UserManagerWithUsers(params User[] users)
    {
        var proxy = DispatchProxy.Create<IUserManager, TestUserManager>();
        ((TestUserManager)proxy).Users = [.. users];
        return proxy;
    }

    /// <summary>
    /// A Series registered with the library manager stub, so episodes pointing at it can resolve
    /// <c>episode.Series</c>. <paramref name="sortName"/> is the custom Sort Title users edit to
    /// order a crossover night; it defaults to the name.
    /// </summary>
    public static Series Show(string name, string? sortName = null)
    {
        var series = new Series { Id = Guid.NewGuid(), Name = name };
        series.SortName = sortName ?? name;
        TestLibraryManager.Items[series.Id] = series;
        return series;
    }

    /// <summary>
    /// An Episode. Pass <paramref name="show"/> to attach it to a registered Series (needed for
    /// the same-day cross-series tie-break); otherwise only the denormalized SeriesName is set,
    /// which is what <c>ExtractGroupKey</c> groups on.
    /// </summary>
    public static Episode Ep(
        string seriesName,
        int season,
        int episode,
        DateTime? aired = null,
        string? name = null,
        Series? show = null)
    {
        var item = new Episode
        {
            Id = Guid.NewGuid(),
            Name = name ?? $"{seriesName} S{season:00}E{episode:00}",
            SeriesName = seriesName,
            ParentIndexNumber = season,
            IndexNumber = episode,
            PremiereDate = aired,
        };

        item.SortName = item.Name;

        if (show != null)
        {
            item.SeriesId = show.Id;
        }

        return item;
    }

    /// <summary>
    /// A series with numbered episodes, registered under its id so the episodes are its children. A null
    /// season or episode number leaves that number unset on the episode.
    /// </summary>
    public static (Series Show, Episode[] Episodes) SeriesWith(params (int? Season, int? Episode)[] numbers)
    {
        var show = Show("Series " + Guid.NewGuid().ToString("N"));
        var episodes = numbers.Select(n =>
        {
            var episode = Ep(show.Name, n.Season ?? 0, n.Episode ?? 0, show: show);
            episode.ParentIndexNumber = n.Season;
            episode.IndexNumber = n.Episode;
            return episode;
        }).ToArray();
        TestLibraryManager.ItemListByParentId[show.Id] = [.. episodes];
        return (show, episodes);
    }

    /// <summary>
    /// A Season - a container whose recency is aggregated over cached children rather than read
    /// from its own user-data row.
    /// </summary>
    public static Season SeasonOf(string name)
    {
        var season = new Season { Id = Guid.NewGuid(), Name = name };
        season.SortName = name;
        return season;
    }

    /// <summary>
    /// Links <paramref name="child"/> to <paramref name="parent"/> through <c>ParentId</c> - the
    /// only link the ancestor walk follows - and registers BOTH with the library-manager stub so
    /// <c>GetParent()</c> can resolve them.
    ///
    /// Deliberately does NOT touch <c>SeriesId</c>/<c>SeasonId</c>: those drift from the real
    /// tree, and reaching for them instead of the parent chain is exactly what issue #495 was.
    /// </summary>
    public static T Under<T>(T child, BaseItem parent)
        where T : BaseItem
    {
        child.ParentId = parent.Id;
        TestLibraryManager.Items[child.Id] = child;
        TestLibraryManager.Items[parent.Id] = parent;
        return child;
    }

    /// <summary>
    /// A plain physical folder - the <c>/shows</c> or <c>/movies</c> level of the tree, and the
    /// stand-in for a library's CollectionFolder. Returned UNREGISTERED: <see cref="Under{T}"/>
    /// registers it when it is linked into a chain, and library folders are reached through
    /// <see cref="TestLibraryManager.CollectionFolders"/> rather than through <c>GetItemById</c>.
    /// </summary>
    public static Folder PhysicalFolder(string name, params string[] tags)
    {
        var folder = new Folder { Id = Guid.NewGuid(), Name = name };
        folder.SortName = name;

        if (tags.Length > 0)
        {
            folder.Tags = tags;
        }

        return folder;
    }

    /// <summary>A MusicAlbum - the audio equivalent of <see cref="SeasonOf"/>.</summary>
    public static MusicAlbum Album(string name)
    {
        var album = new MusicAlbum { Id = Guid.NewGuid(), Name = name };
        album.SortName = name;
        return album;
    }

    /// <summary>A BoxSet (collection) with its SortName set. Returned unregistered.</summary>
    public static BoxSet Box(string name)
    {
        var box = new BoxSet { Id = Guid.NewGuid(), Name = name };
        box.SortName = name;
        return box;
    }

    /// <summary>An Audio track. Disc is ParentIndexNumber, track is IndexNumber.</summary>
    public static Audio Track(string album, int disc, int track, string? name = null, string? artist = null)
    {
        var item = new Audio
        {
            Id = Guid.NewGuid(),
            Name = name ?? $"{album} D{disc}T{track:00}",
            Album = album,
            ParentIndexNumber = disc,
            IndexNumber = track,
        };

        item.SortName = item.Name;

        if (artist != null)
        {
            item.Artists = [artist];
        }

        return item;
    }

    /// <summary>A Movie - the generic non-episode, non-audio item.</summary>
    public static Movie Mov(string name, DateTime? aired = null, string? sortName = null, string[]? genres = null, string[]? studios = null)
    {
        var item = new Movie { Id = Guid.NewGuid(), Name = name, PremiereDate = aired };
        item.SortName = sortName ?? name;

        if (genres != null)
        {
            item.Genres = genres;
        }

        if (studios != null)
        {
            item.Studios = studios;
        }

        return item;
    }

    public static string[] Names(IEnumerable<BaseItem> items) => items.Select(i => i.Name).ToArray();

    /// <summary>
    /// Sorts through both paths - OrderBy (single sort) and GetSortKey through ApplySortingCore (multi
    /// sort) - asserts they agree, and returns the names. A null cache reaches OrderBy as null.
    /// </summary>
    public static string[] SortBothWays(Order order, RefreshQueueService.RefreshCache? cache, params BaseItem[] items)
    {
        var single = Names(order.OrderBy(items, User, null, null, cache));
        var multi = Names(SmartList.ApplySortingCore([.. items], [order], User, null, null, cache ?? new RefreshQueueService.RefreshCache()));

        Assert.Equal(single, multi);
        return single;
    }

    /// <summary><see cref="SortBothWays(Order, RefreshQueueService.RefreshCache?, BaseItem[])"/> with a fresh cache.</summary>
    public static string[] SortBothWays(Order order, params BaseItem[] items)
        => SortBothWays(order, new RefreshQueueService.RefreshCache(), items);

    /// <summary>Runs <paramref name="pool"/> through the list's real filter for <see cref="User"/>.</summary>
    public static Guid[] Filter(SmartList list, RefreshQueueService.RefreshCache cache, params BaseItem[] pool)
        => [.. list.FilterPlaylistItems(pool, BaseItem.LibraryManager, User, cache)];

    /// <summary><see cref="Filter(SmartList, RefreshQueueService.RefreshCache, BaseItem[])"/> with a fresh cache.</summary>
    public static Guid[] Filter(SmartList list, params BaseItem[] pool)
        => Filter(list, new RefreshQueueService.RefreshCache(), pool);

    /// <summary>
    /// Filters <paramref name="pool"/> for <see cref="User"/> through a list of the given media types with
    /// <paramref name="rule"/> as its only rule, the way a refresh does.
    /// </summary>
    public static Guid[] FilterByRule(Expression rule, string[] mediaTypes, BaseItem[] pool, IUserDataManager? userData = null, IUserManager? users = null)
    {
        var list = new SmartList(new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "One rule",
            MediaTypes = [.. mediaTypes],
            ExpressionSets = [new() { Expressions = [rule] }],
        });
        if (users != null)
        {
            list.UserManager = users;
        }

        return [.. list.FilterPlaylistItems(pool, BaseItem.LibraryManager, User, new RefreshQueueService.RefreshCache(), userData)];
    }

    /// <summary>
    /// Seeds one item's per-user watch state into the refresh cache, the way a real refresh would
    /// after its first read. <paramref name="lastPlayed"/> null means "no timestamp".
    /// </summary>
    public static void SeedUserData(
        RefreshQueueService.RefreshCache cache,
        BaseItem item,
        User user,
        bool played = false,
        DateTime? lastPlayed = null,
        bool isFavorite = false)
    {
        cache.UserDataCache[(item.Id, user.Id)] = new UserItemData
        {
            Key = item.Id.ToString("N"),
            Played = played,
            LastPlayedDate = lastPlayed,
            IsFavorite = isFavorite,
        };
    }

    /// <summary>
    /// Records that an item has no user-data row at all, which is distinct from having a row with
    /// Played=false: production memoizes the miss in a separate negative cache.
    /// </summary>
    public static void SeedNoUserData(RefreshQueueService.RefreshCache cache, BaseItem item, User user)
    {
        cache.UserDataNegativeCache[(item.Id, user.Id)] = 0;
    }

    /// <summary>
    /// Builds the item id → collection name map SmartList hands the order for "Collections"
    /// grouping. Items not passed here are absent from the map on purpose - production falls back
    /// to series-name grouping for them.
    /// </summary>
    public static Dictionary<Guid, string> CollectionMap(params (string Collection, BaseItem[] Items)[] groups)
    {
        var map = new Dictionary<Guid, string>();
        foreach (var (collection, items) in groups)
        {
            foreach (var item in items)
            {
                map[item.Id] = collection;
            }
        }

        return map;
    }
}
