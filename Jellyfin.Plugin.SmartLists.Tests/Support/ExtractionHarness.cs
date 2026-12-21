using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.SmartLists.Tests.Support;

/// <summary>
/// Runs <see cref="OperandFactory.GetMediaType"/> - the step that turns a real Jellyfin item into the
/// <see cref="Operand"/> every rule is evaluated against - with only the extraction groups a test asks
/// for, so each test pins where one field's value comes from.
/// </summary>
internal static class Extraction
{
    public static Operand Extract(
        BaseItem item,
        ExtractionGroup groups,
        RefreshQueueService.RefreshCache? cache = null,
        IUserDataManager? userData = null,
        ILibraryManager? library = null,
        User? user = null,
        List<string>? additionalUserIds = null,
        bool includeUnwatchedSeries = true,
        ListOrigin? origin = null,
        int collectionDepth = 1)
    {
        var options = new MediaTypeExtractionOptions
        {
            RequiredGroups = groups,
            IncludeUnwatchedSeries = includeUnwatchedSeries,
            AdditionalUserIds = additionalUserIds ?? [],
            Origin = origin,
            CollectionRecursionDepth = collectionDepth,
        };

        return OperandFactory.GetMediaType(
            library ?? BaseItem.LibraryManager,
            item,
            user ?? TestItems.User,
            userData,
            TestItems.UserManagerWithUsers(TestItems.User, TestItems.OtherUser),
            null,
            options,
            cache ?? new RefreshQueueService.RefreshCache());
    }

    /// <summary>The key per-user dictionaries on the operand use: the user id in "N" format.</summary>
    public static string Key(User user) => user.Id.ToString("N");

    /// <summary>Unix seconds for a UTC wall-clock time, the unit every date field is stored in.</summary>
    public static double Unix(DateTime utc) => new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeSeconds();
}

/// <summary>
/// Full per-user watch state, for the fields <see cref="TestItems.SeedUserData"/> does not set
/// (resume position, play count, rating).
/// </summary>
internal static class TestUserData
{
    public static UserItemData Row(
        BaseItem item,
        bool played = false,
        long positionTicks = 0,
        int playCount = 0,
        double? rating = null,
        DateTime? lastPlayed = null,
        bool favorite = false)
        => new()
        {
            Key = item.Id.ToString("N"),
            Played = played,
            PlaybackPositionTicks = positionTicks,
            PlayCount = playCount,
            Rating = rating,
            LastPlayedDate = lastPlayed,
            IsFavorite = favorite,
        };

    /// <summary>Seeds the refresh cache the way a real refresh would after its first read.</summary>
    public static void Seed(
        RefreshQueueService.RefreshCache cache,
        BaseItem item,
        User user,
        bool played = false,
        long positionTicks = 0,
        int playCount = 0,
        double? rating = null,
        DateTime? lastPlayed = null,
        bool favorite = false)
        => cache.UserDataCache[(item.Id, user.Id)] = Row(item, played, positionTicks, playCount, rating, lastPlayed, favorite);
}

/// <summary>
/// An <see cref="IUserDataManager"/> that answers <c>GetUserData(User, BaseItem)</c> from <see cref="Rows"/>
/// (null for an item/user with no row) and counts the calls. Needed where production reads the manager
/// directly instead of through the refresh cache - the next-unwatched calculation does. Every other
/// member throws, as in the other fakes.
/// </summary>
public class DictionaryUserDataManager : DispatchProxy
{
    public ConcurrentDictionary<(Guid ItemId, Guid UserId), UserItemData> Rows { get; } = new();

    public int GetUserDataCalls;

    public static IUserDataManager Create(out DictionaryUserDataManager rows)
    {
        var proxy = DispatchProxy.Create<IUserDataManager, DictionaryUserDataManager>();
        rows = (DictionaryUserDataManager)(object)proxy;
        return proxy;
    }

    public DictionaryUserDataManager Set(BaseItem item, User user, bool played = false, long positionTicks = 0, int playCount = 0, DateTime? lastPlayed = null, bool favorite = false)
    {
        Rows[(item.Id, user.Id)] = TestUserData.Row(item, played, positionTicks, playCount, lastPlayed: lastPlayed, favorite: favorite);
        return this;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == "GetUserData" && args is [User user, BaseItem item])
        {
            Interlocked.Increment(ref GetUserDataCalls);
            return Rows.TryGetValue((item.Id, user.Id), out var row) ? row : null;
        }

        throw new NotSupportedException(
            $"DictionaryUserDataManager: {targetMethod?.Name} is not stubbed. Add it deliberately - see Support/ExtractionHarness.cs.");
    }
}

/// <summary>
/// An <see cref="ILibraryManager"/> for one test: calls a test scripted with <see cref="On"/> are answered
/// here, everything else goes to the process-wide <see cref="TestLibraryManager"/> (so item lookups by id
/// and parent links keep working, and unknown members still throw). Every call is recorded, which is how
/// tests prove a cache was used instead of a second query.
///
/// Never pass this one where people are extracted: OperandFactory caches the GetPeople MethodInfo from the
/// first library manager type it meets, so people extraction must always see <see cref="TestLibraryManager"/>.
/// </summary>
public class ScriptedLibraryManager : DispatchProxy
{
    /// <summary>Returned by a handler to let the call fall through to the next handler or the shared stub.</summary>
    public static readonly object Pass = new();

    private readonly List<(string Method, Func<object?[], object?> Handler)> _handlers = [];

    public ConcurrentQueue<(string Method, object?[] Args)> Calls { get; } = new();

    public static ILibraryManager Create(out ScriptedLibraryManager script)
    {
        var proxy = DispatchProxy.Create<ILibraryManager, ScriptedLibraryManager>();
        script = (ScriptedLibraryManager)(object)proxy;
        return proxy;
    }

    public ScriptedLibraryManager On(string method, Func<object?[], object?> handler)
    {
        _handlers.Add((method, handler));
        return this;
    }

    /// <summary>Scripts a one-argument query call (GetItemList, GetItemIds, GetItemsResult) by the query's shape.</summary>
    public ScriptedLibraryManager OnQuery(string method, Func<InternalItemsQuery, object?> handler)
        => On(method, args => args is [InternalItemsQuery query] ? handler(query) : Pass);

    public int CallCount(string method) => Calls.Count(c => c.Method == method);

    public IEnumerable<InternalItemsQuery> Queries(string method)
        => Calls.Where(c => c.Method == method).Select(c => c.Args).OfType<object?[]>().Select(a => a[0]).OfType<InternalItemsQuery>();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        args ??= [];
        Calls.Enqueue((targetMethod.Name, args));

        foreach (var (method, handler) in _handlers)
        {
            if (method == targetMethod.Name)
            {
                var result = handler(args);
                if (!ReferenceEquals(result, Pass))
                {
                    return result;
                }
            }
        }

        try
        {
            return targetMethod.Invoke(BaseItem.LibraryManager, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
}
