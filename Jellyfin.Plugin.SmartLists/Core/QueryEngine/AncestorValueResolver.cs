using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Data.Enums;
using Jellyfin.Extensions;
using Jellyfin.Plugin.SmartLists.Utilities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartLists.Core.QueryEngine
{
    /// <summary>
    /// Ancestor-inherited Tags/Studios/Genres for one node of the item tree.
    /// IMMUTABLE: instances are shared across operands via the per-refresh memo and are
    /// assigned to Operand properties BY REFERENCE. Members are IReadOnlyList so that
    /// mutation is a compile error rather than a comment-enforced convention — Empty is a
    /// process-lifetime singleton and a stray mutation would corrupt every list, for every
    /// user, for the rest of the process.
    /// </summary>
    public sealed class AncestorValues
    {
        /// <summary>
        /// Shared, process-lifetime "nothing inherited" instance. The three members are empty
        /// but NEVER null: AnyRegexMatch's empty-list branch tests the pattern against
        /// string.Empty, whereas a null list returns false, so null and empty are observably
        /// different for MatchRegex.
        /// </summary>
        public static readonly AncestorValues Empty = new([], [], [], []);

        public IReadOnlyList<string> Tags { get; }
        public IReadOnlyList<string> Studios { get; }
        public IReadOnlyList<string> Genres { get; }

        /// <summary>The share of <see cref="Genres"/> that comes from MusicAlbum ancestors ("only album genres").</summary>
        public IReadOnlyList<string> AlbumGenres { get; }

        private AncestorValues(
            IReadOnlyList<string> tags,
            IReadOnlyList<string> studios,
            IReadOnlyList<string> genres,
            IReadOnlyList<string> albumGenres)
        {
            Tags = tags;
            Studios = studios;
            Genres = genres;
            AlbumGenres = albumGenres;
        }

        /// <summary>
        /// Returns a NEW instance holding this instance's values plus the node's own
        /// Tags/Studios/Genres. Returns <c>this</c> unchanged when the node contributes
        /// nothing, so a chain of value-less folders allocates nothing.
        /// </summary>
        /// <param name="node">The ancestor node whose own values are folded in.</param>
        /// <returns>The combined values.</returns>
        public AncestorValues Union(BaseItem node)
        {
            if (node is null)
            {
                return this;
            }

            // BaseItem is nullable-OBLIVIOUS in both ABIs (no NullableContextAttribute), so these
            // three are declared string[] yet can be null at runtime and nothing warns under
            // Nullable=enable. Guard each one individually.
            var nodeTags = node.Tags;
            var nodeStudios = node.Studios;
            var nodeGenres = node.Genres;

            var hasTags = nodeTags is { Length: > 0 };
            var hasStudios = nodeStudios is { Length: > 0 };
            var hasGenres = nodeGenres is { Length: > 0 };

            if (!hasTags && !hasStudios && !hasGenres)
            {
                return this;
            }

            var tags = hasTags ? Combine(Tags, nodeTags) : Tags;
            var studios = hasStudios ? Combine(Studios, nodeStudios) : Studios;
            var genres = hasGenres ? Combine(Genres, nodeGenres) : Genres;
            var albumGenres = hasGenres && node is MusicAlbum ? Combine(AlbumGenres, nodeGenres) : AlbumGenres;

            // Also nothing new when every value is already here: an artist that is both a folder above
            // the item and its album artist is met twice, once per track, and must not allocate each time
            return ReferenceEquals(tags, Tags) && ReferenceEquals(studios, Studios) && ReferenceEquals(genres, Genres) && ReferenceEquals(albumGenres, AlbumGenres)
                ? this
                : new AncestorValues(tags, studios, genres, albumGenres);
        }

        private static IReadOnlyList<string> Combine(IReadOnlyList<string> existing, string[] additions)
        {
            if (additions.All(value => value is null || existing.Contains(value)))
            {
                return existing;
            }

            var combined = new List<string>(existing.Count + additions.Length);

            // Ordinal, deliberately NOT OrdinalIgnoreCase (which is what core's GetInheritedTags uses).
            // Six of the seven operators are OrdinalIgnoreCase so dedup strength is invisible to them,
            // but MatchRegex is case-SENSITIVE (GetOrCreateRegex passes RegexOptions.None) — case-insensitive
            // dedup could discard the only casing a pattern would have matched.
            var seen = new HashSet<string>(existing.Count + additions.Length, StringComparer.Ordinal);

            foreach (var value in existing)
            {
                if (value is not null && seen.Add(value))
                {
                    combined.Add(value);
                }
            }

            foreach (var value in additions)
            {
                if (value is not null && seen.Add(value))
                {
                    combined.Add(value);
                }
            }

            return combined;
        }
    }

    /// <summary>
    /// The library's artist items by name, loaded with one query on first use and kept for one list
    /// refresh. Names are compared the way the server compares them (its clean value: no accents,
    /// case or punctuation), so "Sigur Ros" finds "Sigur Rós". Several artist items can share a name
    /// (a folder in each of two libraries, or a folder and an artist that is nobody's folder); they
    /// are one artist to the server and to this index.
    /// </summary>
    public sealed class AlbumArtistIndex
    {
        private ILookup<string, BaseItem>? _byName;

        /// <summary>
        /// Gets a value indicating whether the artists could not be read. Every match that comes from an
        /// album artist is then missing, so the refresh must leave its list as it is.
        /// </summary>
        public bool LoadFailed { get; private set; }

        internal IEnumerable<BaseItem> Find(string name, ILibraryManager libraryManager, ILogger? logger)
            => (_byName ??= Load(libraryManager, logger))[name.GetCleanValue()];

        /// <summary>Drops the loaded artists, so the next lookup reads them again.</summary>
        public void Clear()
        {
            _byName = null;
            LoadFailed = false;
        }

        // A query, not ILibraryManager.GetArtist: that one CREATES the artist, folder and all, for a
        // name it does not know. All artists at once, because a list that walks a whole music
        // library would otherwise ask for each of them
        private ILookup<string, BaseItem> Load(ILibraryManager libraryManager, ILogger? logger)
        {
            IReadOnlyList<BaseItem> artists = [];
            try
            {
                artists = libraryManager.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.MusicArtist], GroupByPresentationUniqueKey = false });
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "SmartLists failed to load the artists for album artist lookups");
                LoadFailed = true;
            }

            return artists.Where(artist => !string.IsNullOrWhiteSpace(artist.Name)).ToLookup(artist => artist.Name.GetCleanValue(), StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// The ONE ancestor walk. It serves both the ancestor-inherited Tags/Studios/Genres
    /// (<see cref="Resolve"/>) and parent favorites (<see cref="ResolveAncestors"/>), so both
    /// share a single set of boundary, cycle, depth-cap, truncation, owner-fallback and
    /// library-union rules. Do NOT add a second walker next to this one.
    /// </summary>
    internal static class AncestorValueResolver
    {
        // Runaway/cycle insurance ONLY; it must never bind. Measured real depth in the dev
        // library is 4 (episode->season->series->folder), 2 (movie), 3 (audio);
        // /music/Artist/Album/Disc/track reaches 5 and deep genre trees maybe 7.
        // Do NOT "tighten" this to 10 — a binding cap produces truncated results.
        private const int MaxAncestorDepth = 20;

        /// <summary>
        /// Ancestor-inherited values for <paramref name="item"/>, EXCLUDING the item's own
        /// values (Engine unions the item's own field separately).
        ///
        /// The walk is: parent chain (stopping BEFORE AggregateFolder/UserRootFolder/UserView)
        /// UNION libraryManager.GetCollectionFolders(chainTop). The second half is NOT optional:
        /// a CollectionFolder (a Jellyfin library) is never in the ParentId chain — it hangs off
        /// the UserRootFolder as a sibling structure — so a parents-only walk finds season tags
        /// but never library tags. Core's BaseItem.GetInheritedTags()/GetAncestorIds() have the
        /// same two-part shape.
        ///
        /// COST: the memo is keyed on the IMMEDIATE PARENT id and is consulted BEFORE any parent
        /// is materialized, so a hit costs one dictionary lookup and ZERO ILibraryManager calls —
        /// parity with the code this replaces. A miss costs O(distinct containers) GetItemById
        /// plus one GetCollectionFolders path-scan per top physical folder.
        /// NOTE: when a list's ONLY rule is parent-aware, SmartList takes the expensive-only path
        /// (SmartList.cs:3026) and this runs once per CANDIDATE item, not per Phase-2 survivor.
        /// </summary>
        /// <param name="item">The item whose ancestors are walked.</param>
        /// <param name="libraryManager">Library manager used for the library (CollectionFolder) union.</param>
        /// <param name="memo">Per-refresh memo keyed by ANCESTOR NODE id.</param>
        /// <param name="albumArtists">Per-refresh artist items by name.</param>
        /// <param name="logger">Optional logger.</param>
        /// <returns>The inherited values; never null.</returns>
        internal static AncestorValues Resolve(
            BaseItem item,
            ILibraryManager libraryManager,
            ConcurrentDictionary<Guid, AncestorValues> memo,
            AlbumArtistIndex albumArtists,
            ILogger? logger)
            => Walk(item, libraryManager, memo, albumArtists, AncestorValues.Empty, static (acc, node) => acc.Union(node), logger);

        /// <summary>
        /// Every ancestor NODE of <paramref name="item"/> — the same walk as <see cref="Resolve"/>
        /// with the same memo keying, EXCLUDING the item itself. Parent favorites need the nodes
        /// rather than folded values because favorite state is per user and is read through the
        /// per-refresh user-data cache. Order: library/top first, immediate parent last.
        /// The returned lists are shared through the memo — never mutate them.
        /// </summary>
        /// <param name="item">The item whose ancestors are walked.</param>
        /// <param name="libraryManager">Library manager used for the library (CollectionFolder) union.</param>
        /// <param name="memo">Per-refresh memo keyed by ANCESTOR NODE id.</param>
        /// <param name="albumArtists">Per-refresh artist items by name.</param>
        /// <param name="logger">Optional logger.</param>
        /// <returns>The ancestor nodes; never null.</returns>
        internal static IReadOnlyList<BaseItem> ResolveAncestors(
            BaseItem item,
            ILibraryManager libraryManager,
            ConcurrentDictionary<Guid, IReadOnlyList<BaseItem>> memo,
            AlbumArtistIndex albumArtists,
            ILogger? logger)
            => Walk<IReadOnlyList<BaseItem>>(item, libraryManager, memo, albumArtists, Array.Empty<BaseItem>(), AppendAncestor, logger);

        /// <summary>
        /// Returns a NEW list holding <paramref name="acc"/> plus <paramref name="node"/>, or
        /// <paramref name="acc"/> unchanged when the node is null or already present (a library
        /// found by both GetCollectionFolders and path matching contributes once).
        /// </summary>
        private static IReadOnlyList<BaseItem> AppendAncestor(IReadOnlyList<BaseItem> acc, BaseItem node)
            => node is null || acc.Any(a => a.Id == node.Id) ? acc : [.. acc, node];

        /// <summary>
        /// The parent chain of <paramref name="item"/> plus, for a track or an album, its album
        /// artists. Those count as its parents in any folder layout: with "Artist/Album" folders the
        /// artist already is above the item and the union adds nothing, with albums kept side by side
        /// in one folder the artist is nobody's parent and is found by name. This step is per item and
        /// not memoized: the memo is keyed by parent, and items sharing a folder do not share artists.
        /// </summary>
        private static TAcc Walk<TAcc>(
            BaseItem item,
            ILibraryManager libraryManager,
            ConcurrentDictionary<Guid, TAcc> memo,
            AlbumArtistIndex albumArtists,
            TAcc empty,
            Func<TAcc, BaseItem, TAcc> union,
            ILogger? logger)
            where TAcc : class
        {
            var acc = WalkParents(item, libraryManager, memo, empty, union, logger);

            if (item is IHasAlbumArtist { AlbumArtists: { } names })
            {
                foreach (var name in names)
                {
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    foreach (var artist in albumArtists.Find(name, libraryManager, logger))
                    {
                        acc = union(acc, artist);
                    }
                }
            }

            return acc;
        }

        private static TAcc WalkParents<TAcc>(
            BaseItem item,
            ILibraryManager libraryManager,
            ConcurrentDictionary<Guid, TAcc> memo,
            TAcc empty,
            Func<TAcc, BaseItem, TAcc> union,
            ILogger? logger)
            where TAcc : class
        {
            // MEMO-FIRST on the raw ParentId Guid — do NOT call GetParent() before this line.
            // GetParent() is `ParentId.IsEmpty() ? null : LibraryManager.GetItemById(ParentId)`,
            // so materializing the parent first would cost a library round-trip per ITEM.
            var parentId = item.ParentId;
            if (!parentId.IsEmpty() && memo.TryGetValue(parentId, out var cached))
            {
                return cached;
            }

            var node = item.GetParent() ?? item.GetOwner();   // GetOwner() covers extras (empty ParentId, set OwnerId)
            if (node is null || IsWalkBoundary(node))
            {
                // No walkable ancestors — either the parent could not be resolved at all, or the
                // item sits directly under the AggregateFolder/UserRootFolder boundary. The library
                // still counts in both cases: GetCollectionFolders resolves independently of the
                // parent chain, so returning Empty here would drop library values for these items
                // exactly the way the old one-level extractors dropped season values in #495.
                return GetLibraryValues(item, libraryManager, empty, union, logger);
            }

            var chain = new List<BaseItem>();
            var visited = new HashSet<Guid>();
            TAcc? seed = null;
            var truncated = false;

            while (node is not null && !IsWalkBoundary(node))
            {
                if (memo.TryGetValue(node.Id, out var hit)) { seed = hit; break; }
                if (!visited.Add(node.Id) || chain.Count >= MaxAncestorDepth)
                {
                    logger?.LogWarning(
                        "SmartLists ancestor walk stopped early at '{Name}' ({Id}) - cycle or depth cap",
                        node.Name, node.Id);
                    truncated = true;
                    break;
                }
                chain.Add(node);
                node = node.GetParent() ?? node.GetOwner();
            }

            if (seed is null)
            {
                // Library values are resolved from the deepest node reached. GetCollectionFolders
                // walks independently of our chain, so it is valid (and required) even when the
                // chain was truncated — dropping it on truncation would silently reproduce #495.
                seed = GetLibraryValues(chain[^1], libraryManager, empty, union, logger);
            }

            var acc = seed;
            for (var i = chain.Count - 1; i >= 0; i--)
            {
                acc = union(acc, chain[i]);

                // NEVER memoize a truncated (partial) result. A truncated walk is missing the TOP
                // of the chain, so caching it would make later walks return a value that depends on
                // WHICH ITEM WARMED THE CACHE FIRST (an episode 4 levels down vs a series 1 level down).
                if (!truncated) { memo[chain[i].Id] = acc; }
            }

            return acc;
        }

        private static bool IsWalkBoundary(BaseItem node)
            => node is AggregateFolder || node is UserRootFolder || node is UserView;

        private static TAcc GetLibraryValues<TAcc>(
            BaseItem anchor,
            ILibraryManager libraryManager,
            TAcc empty,
            Func<TAcc, BaseItem, TAcc> union,
            ILogger? logger)
            where TAcc : class
        {
            try
            {
                var acc = empty;
                foreach (var folder in libraryManager.GetCollectionFolders(anchor)) { acc = union(acc, folder); }

                // Symlinked and plugin-created virtual libraries: GetCollectionFolders can resolve to the
                // SOURCE library instead of the virtual one, so it returns a wrong-but-non-empty result and
                // the library's own tags/studios/genres never appear. Path-matching against the configured
                // virtual folders catches those. Union rather than fall back, for exactly that reason.
                // Union de-duplicates, so a library found by both routes contributes once.
                //
                // Matched on the ANCHOR, not the leaf item, and that is deliberate: this result is memoized
                // against ANCESTOR NODE ids and shared by every item under that container, so anything
                // derived from a single item's path would poison the memo for its siblings. The anchor is
                // the chain-top folder, which lives under the same library location as its contents.
                foreach (var folder in LibraryManagerHelper.GetLibraryFoldersForItemPath(libraryManager, anchor))
                {
                    acc = union(acc, folder);
                }

                return acc;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "SmartLists failed to resolve library values for '{Name}'", anchor.Name);
                return empty;
            }
        }
    }
}
