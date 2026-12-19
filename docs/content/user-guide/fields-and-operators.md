# Fields and Operators

This page documents all available fields and operators for creating smart list rules.

## Fields

Fields are organized into categories that match the dropdown menu in the UI. Some fields have additional options that appear when selected.

The **JSON name** column shows each field's internal identifier — the value used for `MemberName` when [editing list files directly](advanced-configuration.md#creating-lists-from-files).

### Content

| Field | JSON name | Description |
|-------|-----------|-------------|
| **Name** | `Name` | Title of the media item |
| **Series Name** | `SeriesName` | Name of the parent series (episodes only) |
| **Season Number** | `SeasonNumber` | Season number as Jellyfin parsed it (episodes and seasons). Specials are season 0. |
| **Episode Number** | `EpisodeNumber` | Episode number as Jellyfin parsed it (episodes only). A double episode such as E11-E12 uses its first number. |
| **Parental Rating** | `OfficialRating` | Age rating (G, PG, PG-13, R, etc.) |
| **Custom Rating** | `CustomRating` | Custom/user-defined rating string |
| **Overview** | `Overview` | Description/summary of the content |
| **Production Year** | `ProductionYear` | Original production year |
| **Release Date** | `ReleaseDate` | Original release date of the media |
| **Last Episode Air Date** | `LastEpisodeAirDate` | Air date of the most recent episode (TV series only). Useful for finding actively airing shows. |
| **Series Status** | `SeriesStatus` | Current status of a TV series — select from a dropdown: Continuing, Ended, or Unreleased. Only shown when the **Series** media type is selected and the list type is **Collection**. |
| **Production Locations** | `ProductionLocations` | Countries/regions where the content was produced (e.g., "United States", "Japan") |
| **Extra Type** | `ExtraType` | Type of extra — select from a dropdown (Behind the Scenes, Deleted Scene, Featurette, Trailer, etc.). Requires **Include Extras** enabled. |
| **IMDb ID** | `ImdbId` | IMDb identifier (e.g., `tt15574124`). Use **is in** with semicolons to match multiple IDs. |
| **TMDb ID** | `TmdbId` | TheMovieDb identifier (e.g., `875828`). Use **is in** with semicolons to match multiple IDs. |
| **TVDb ID** | `TvdbId` | TheTVDB identifier. Use **is in** with semicolons to match multiple IDs. |

#### Release Date / Last Episode Air Date

These dates come from metadata providers and can be missing — for example, an episode downloaded before its metadata is published. By default, items with an unknown date never match a date rule.

**Options:**

- **When the date is unknown** (default: Exclude) - Choose **Include items with an unknown date** to also match items whose date is missing. Useful for "new releases" lists so freshly added episodes appear even before their release date metadata arrives; once the metadata is filled in, the next refresh re-evaluates the rule normally.

#### Similar To

JSON name: `SimilarTo`

Find items similar to a reference item based on metadata.

**Options:**

- **Comparison fields** (default: Genre + Tags) - Select which metadata fields to use for similarity matching:
    - Genre, Tags, Actors, Actor Roles, Writers, Producers, Directors, Studios, Audio Languages, Name, Production Year, Parental Rating

The more fields selected, the more comprehensive but potentially stricter the matching.

!!! info "Similar To belongs to its rule group"
    A Similar To rule applies within the rule group it sits in, like any other rule. An item matches the group when it passes the similarity check **and** the group's other rules; other groups are unaffected. So `[Similar To "Predator"]` in one group and `[Genre is Drama]` in another returns movies similar to Predator *plus* all dramas. Several Similar To rules in the *same* group blend their reference items into one similarity pool for that group; Similar To rules in *different* groups each score against their own group's references.

### Video

| Field | JSON name | Description |
|-------|-----------|-------------|
| **Resolution** | `Resolution` | Video resolution (480p, 720p, 1080p, 1440p, 4K, 8K) |
| **Aspect Ratio** | `AspectRatio` | Jellyfin's display aspect ratio (for example, `16:9`, `2.35:1`, `9:16`, or `80:29`) |
| **Framerate** | `Framerate` | Video framerate in fps (e.g., 23.976, 29.97, 59.94) |
| **Video Codec** | `VideoCodec` | Codec format (e.g., HEVC, H264, AV1, VP9) |
| **Video Profile** | `VideoProfile` | Codec profile (e.g., Main 10, High) |
| **Video Range** | `VideoRange` | Dynamic range (e.g., SDR, HDR) |
| **Video Range Type** | `VideoRangeType` | Specific HDR format (e.g., HDR10, DOVIWithHDR10, HDR10Plus, HLG) |
| **Is 3D** | `Is3D` | Whether Jellyfin has a 3D format (side-by-side, top-and-bottom or MVC) for the video. Jellyfin detects 3D from tags in the file name (see [Jellyfin's movie naming](https://jellyfin.org/docs/general/server/media/movies/)), so a 3D file without one counts as not 3D. For a movie with several versions, only the primary version is checked unless [Match alternate versions](media-types.md#alternate-versions) is on. |

#### Aspect Ratio

Aspect Ratio uses the display ratio reported by Jellyfin for the video's first stream with valid
ratio metadata. Enter ratios as `width:height`; both whole-number and decimal components work.
There is no fixed list of possible values, so the field uses a text input.

Equality and comparison operators compare the proportions rather than the text. For example,
`160:58` equals `80:29`. This also makes orientation rules possible without listing every phone
format:

- **less than `1:1`** — portrait video
- **greater than `1:1`** — landscape video
- **equals `1:1`** — square video

**is in** and **is not in** compare against multiple exact ratios. **matches regex** is the one
operator that works against Jellyfin's original ratio text. Items without a valid video aspect
ratio never match an Aspect Ratio rule, including negative rules.

### Audio

| Field | JSON name | Description |
|-------|-----------|-------------|
| **Subtitle Languages** | `SubtitleLanguages` | Available subtitle tracks (e.g., eng, spa, fra) |
| **Audio Bitrate (kbps)** | `AudioBitrate` | Audio bitrate (e.g., 128, 256, 320, 1411) |
| **Audio Sample Rate (Hz)** | `AudioSampleRate` | Sample rate (e.g., 44100, 48000, 96000) |
| **Audio Bit Depth** | `AudioBitDepth` | Bit depth (e.g., 16, 24) |
| **Audio Codec** | `AudioCodec` | Codec of the first audio track (e.g., FLAC, MP3, AAC, ALAC) |
| **Audio Profile** | `AudioProfile` | Profile of the first audio track (e.g., Dolby TrueHD, Dolby Atmos) |
| **Available Audio Codecs** | `AvailableAudioCodecs` | Codecs across all audio tracks in a version |
| **Available Audio Profiles** | `AvailableAudioProfiles` | Profiles across all audio tracks in a version |
| **Audio Channels** | `AudioChannels` | Number of channels (e.g., 2 for stereo, 6 for 5.1) |

#### Available Audio Codecs and Available Audio Profiles

These fields use [list operators](#list-operators). Each rule checks every audio track in one media version, including tracks that Jellyfin does not mark as default. With **Match alternate versions** enabled, SmartLists checks each version separately.

**Examples**

- **Available Audio Profiles contains Atmos** matches an Atmos track in any position.
- **Available Audio Profiles contains DTS:X** matches a DTS:X track in any position.
- **Available Audio Codecs equals TRUEHD** matches any TrueHD track.

#### Audio Languages

JSON name: `AudioLanguages`

The audio language tracks available for the media item.

**Options:**

- **Must be the default language** (default: No) - When enabled, only matches items where the specified language is the default audio track. This excludes items that merely have dubs in that language.

### Ratings & Playback

| Field | JSON name | Description |
|-------|-----------|-------------|
| **Community Rating** | `CommunityRating` | User ratings (0-10) |
| **Critic Rating** | `CriticRating` | Professional critic ratings |
| **Runtime** | `RuntimeMinutes` | Duration of the content. Runtime rules can use minutes or seconds. |

#### User-Specific Fields

The following fields track per-user data and support an optional **user selector**:

| Field | JSON name | Description |
|-------|-----------|-------------|
| **Is Favorite** | `IsFavorite` | Whether the item is marked as a favorite. [See parent favorite options below.](#parent-favorite-options) |
| **Play Count** | `PlayCount` | Number of times the item has been played |
| **User Rating** | `Rating` | The personal rating the user gave the item (0-10) |
| **Last Played** | `LastPlayedDate` | When the item was last played |
| **Playback Status** | `PlaybackStatus` | Played, In Progress, or Unplayed |
| **Next Unwatched** | `NextUnwatched` | Shows only the next unwatched episode for each series |

**How user selection works:**

- **Playlists**: By default, uses each playlist user's own data (personalized per user). You can optionally select a specific user to check their data instead.
- **Collections**: By default, uses the collection's reference user. You can optionally select a different user.

**Playback Status values:**

- **Played** - Fully watched/listened to
- **In Progress** - Partially watched (has playback position but not marked complete)
- **Unplayed** - Not started

!!! note "Series Behavior"
    For TV series:

    - **Playback Status**: Played = all episodes watched, In Progress = some watched, Unplayed = none watched
    - **Last Played**: Uses the most recent episode watch date (excludes season 0 specials)

!!! note "Unrated items"
    Items the user hasn't rated never match a **User Rating** rule - not even `not equal` or
    `less than`. A rating of `0` is a real rating and does match.

**Next Unwatched options:**

- **Include unwatched series** (default: Yes) - When enabled, includes the first episode of series that haven't been started. When disabled, only shows next episodes from partially watched series.

#### Parent favorite options {#parent-favorite-options}

**Is Favorite** can also match favorites set on the item's parents: favorite an album and its tracks match, favorite a series or a season and its episodes match. The option is available for **every media type**.

It has three options:

- **No - Only check the item itself** (default) - Only checks whether the item itself is a favorite.
- **Yes - Also check parent favorites (season, series, album, folder, library)** - Matches if the item **or** any of its parents is a favorite.
- **Yes - Only check parent favorites (season, series, album, folder, library)** - Ignores the item's own favorite and checks only its parents.

**What counts as a parent?** The same parents as the [parent metadata options](#parent-metadata-options): everything above the item, all the way up to and including the Jellyfin library it lives in. Collections and playlists are not parents - favoriting a collection or playlist does not count for the items inside it.

Favorites are per user, so the parents are checked for the same user as the rule itself: each playlist user by default, the collection's reference user, or the user selected in the rule.

!!! warning "Is Favorite = Yes matches more items, Is Favorite = No matches fewer"
    - **Is Favorite = Yes** matches the item if *any checked source* is a favorite.
    - **Is Favorite = No** only matches if *every checked source* is not a favorite - so favoriting an album removes its tracks from the list.

    With **Also check parent favorites**, the checked sources are the item and all its parents. With **Only check parent favorites**, they are the parents alone, so the item's own favorite never includes or excludes it.

    **not equals** works the other way round: **not equals No** behaves like **= Yes**, and **not equals Yes** like **= No**.

!!! note "Auto-refresh"
    With auto-refresh set to **On All Changes**, favoriting or unfavoriting an album, artist, series, season, or folder refreshes the lists that use this option.

!!! note "Favorite artists"
    Favoriting an artist on Jellyfin's **Artists** page counts for the albums and tracks that have it as their album artist, however your music folders are laid out.

### Library

| Field | JSON name | Description |
|-------|-----------|-------------|
| **Library Name** | `LibraryName` | The Jellyfin library the item belongs to |
| **Date Added to Library** | `DateCreated` | When added to your Jellyfin library |
| **Last Metadata Refresh** | `DateLastRefreshed` | When Jellyfin last updated metadata from online sources |
| **Last Database Save** | `DateLastSaved` | When the item's data was last saved to the database |

### File Info

| Field | JSON name | Description |
|-------|-----------|-------------|
| **File Name** | `FileName` | Name of the media file |
| **Folder Path** | `FolderPath` | File location in your library |
| **Date Modified** | `DateModified` | Last file modification date |

### People

Filter by cast and crew members. Select "People" in the field dropdown, then choose a specific role type.

**General roles:**

| Field | JSON name | Description |
|-------|-----------|-------------|
| **People (All)** | `People` | Any cast or crew member |
| **Actors** | `Actors` | Actors |
| **Actor Roles (Character Names)** | `ActorRoles` | Character names played by actors |
| **Directors** | `Directors` | Directors |
| **Writers** | `Writers` | Writers/screenwriters |
| **Producers** | `Producers` | Producers |
| **Guest Stars** | `GuestStars` | Guest stars (TV episodes) |
| **Creators** | `Creators` | General content creators |

**Music-related roles:**

| Field | JSON name | Description |
|-------|-----------|-------------|
| **Composers** | `Composers` | Music composers |
| **Conductors** | `Conductors` | Orchestra/music conductors |
| **Lyricists** | `Lyricists` | Song lyricists |
| **Arrangers** | `Arrangers` | Music arrangers |
| **Sound Engineers** | `SoundEngineers` | Audio/sound engineers |
| **Mixers** | `Mixers` | Audio mixers |
| **Remixers** | `Remixers` | Remix artists |
| **Artists (Person Role)** | `PersonArtists` | Track-level artists (person metadata) |
| **Album Artists (Person Role)** | `PersonAlbumArtists` | Album-level artists (person metadata) |

**Books & Comics roles:**

| Field | JSON name | Description |
|-------|-----------|-------------|
| **Authors** | `Authors` | Book authors |
| **Illustrators** | `Illustrators` | Illustrators |
| **Pencilers** | `Pencilers` | Comic book pencil artists |
| **Inkers** | `Inkers` | Comic book inkers |
| **Colorists** | `Colorists` | Comic book colorists |
| **Letterers** | `Letterers` | Comic book letterers |
| **Cover Artists** | `CoverArtists` | Cover artwork artists |
| **Editors** | `Editors` | Editors |
| **Translators** | `Translators` | Translators |

### Membership

| Field | JSON name | Description |
|-------|-----------|-------------|
| **Genres** | `Genres` | Content genres. [See parent metadata options below.](#parent-metadata-options) |
| **Studios** | `Studios` | Production studios. With TMDB metadata, series also list their TV network here (e.g. Netflix). [See parent metadata options below.](#parent-metadata-options) |
| **Tags** | `Tags` | Custom tags assigned to media items. [See parent metadata options below.](#parent-metadata-options) |
| **Album** | `Album` | Album name (music) |
| **Artists** | `Artists` | Track-level artists (music) |
| **Album Artists** | `AlbumArtists` | Album-level primary artists (music) |
| **Track Number** | `TrackNumber` | Track number from the file's tags (music) |
| **Disc Number** | `DiscNumber` | Disc number from the file's tags (music) |
| **External List** | `ExternalList` | Match items from an external list (MDBList, IMDb, Letterboxd, Trakt, TMDB, ListenBrainz, Scrob). [See details below.](#external-list) |

#### Parent metadata options {#parent-metadata-options}

**Tags**, **Studios**, and **Genres** can also match values inherited from the item's parents. The option is available for **every media type**.

Each of these fields has three options:

- **No - Only check item [tags/studios/genres]** (default) - Only checks the item's own metadata.
- **Yes - Also check parent [tags/studios/genres] (season, series, album, folder, library)** - Matches if the item **or** any of its parents has the value. Useful when the metadata lives higher up than the item itself.
- **Yes - Only check parent [tags/studios/genres] (season, series, album, folder, library)** - Skips the item's own metadata entirely and checks only its parents.

**Genres** has a fourth option for music:

- **Yes - Only check album genres (music)** - Checks only the genres of the track's album. The track's own genres, the album artist and the library are all left out, so a pop album by an artist tagged *Electronic* does not match an *Electronic* rule. Items that are not inside an album have no album genres, and that includes albums themselves - for a list of albums, use the item option instead.

**What counts as a parent?** Everything above the item, all the way up to and including the Jellyfin library it lives in:

| Item | What is checked |
|-------|-----------|
| **Episode** | Season → series → the folders they sit in → library |
| **Season** | Series → the folders it sits in → library |
| **Track** | Album → the folders it sits in → library, and the track's album artist |
| **Album** | The folders it sits in → library, and its album artist |
| **Movie, series, video, photo, book** | The folders it sits in → library |
| **Extras** (trailers, behind the scenes, ...) | The movie or series they belong to → everything above that |

So a tag set on a single **season** now applies to that season's episodes, and a tag set on the **library itself** applies to everything inside it.

For music, the **album artist** counts as a parent however the folders are laid out: with `Artist/Album` folders, and with albums kept side by side in one folder (`Artist - Album`). A tag, genre or studio set on an artist applies to the albums and tracks that have that artist as their album artist. The artist is matched by name.

!!! note "Auto-refresh"
    With auto-refresh set to **On All Changes**, editing the tags, studios or genres of an album, artist, series, season, or folder refreshes the lists that use this option.

!!! note "Collections and playlists are not parents"
    Being a member of a Jellyfin **collection** or **playlist** does not count — those are links, not folders, so their tags, studios, and genres never flow down to the items inside them. Use the [Collection Name](#collection-name) or [Playlist Name](#playlist-name) fields to filter on membership instead.

!!! warning "Positive operators match more items, negative operators match fewer"
    Enabling the option adds the parents' values to what gets checked, which pulls the two families of operators in opposite directions:

    - **equals**, **contains**, **is in**, **matches regex** match **more** items - the item matches if it *or any parent* matches.
    - **not equals**, **not contains**, **is not in** match **fewer** items - *every* checked source has to not match, so a value sitting on a season, folder, or library is now enough to exclude the item.

    Lists that already had the option enabled before the plugin gained the full parent walk will therefore change contents on their first refresh - music lists most of all, since they now also see values from the artist folder and the library, not just the album.

#### Collection Name

JSON name: `Collections`

Filter items based on Jellyfin collection membership.

**Behavior:**

- **Playlists**: Fetches items *from within* matching collections
- **Collections**: Fetches items *from within* matching collections. To include collection objects themselves, select the **Collection** [media type](media-types.md#container-media-types) instead.

**Options:**

- **Include episodes within series** (Playlists with Episodes, default: No) - Include individual episodes from series in collections. The series is checked on the **Collection name** and **Similar To** rules of its rule group, and its episodes on the group's other rules. An episode only comes in through a rule group its series passes.

!!! note "Collections of collections"
    The **Include collections only** checkbox from older versions has been replaced by the **Collection** [media type](media-types.md#container-media-types). Select it to include collection objects themselves, filtered either by their own metadata or by the items inside them.

##### Collection Search Depth {#collection-search-depth}

How deep to traverse nested collections (default: 0). The option appears under a **Collection Name** rule's options, and under a **Name** rule's options when the **Collection** [media type](media-types.md#container-media-types) is selected:

- 0 = Only items directly in the collection
- 1 = Items in collection + one level of sub-collections
- 2+ = Continue traversing nested collections

**[Group results into collections](media-types.md#group-into-collections)** never uses this setting to decide which collections a matched item is replaced by — that is always direct membership. It does still apply to the *results* of grouping in the usual way: at depth 1 or higher, sorts like Community Rating or Production Year [aggregate over each collection's children](sorting-and-limits.md#child-item-sorting) instead of reading the collection's own (usually empty) value.

!!! warning "Performance"
    Higher search depths require more database queries. Start with depth 0 and increase only if needed.

!!! note "Self-Reference Prevention"
    Smart collections never include themselves in results, even if they match the rule criteria. The collection is recognised by identity, not by name, so a separate collection or playlist that merely shares the name is still matched normally, and renaming the Jellyfin collection does not break the exclusion.

#### Playlist Name

JSON name: `Playlists`

Filter items based on Jellyfin playlist membership.

**Behavior:**

- **Playlists**: Fetches items *from within* matching playlists (create "super playlists")
- **Collections**: Fetches items *from within* matching playlists. To include playlist objects themselves, select the **Playlist** [media type](media-types.md#container-media-types) instead.

!!! note "Collections of playlists"
    The **Include playlist only** checkbox from older versions has been replaced by the **Playlist** [media type](media-types.md#container-media-types). Select it to include playlist objects themselves, filtered either by their own metadata or by the items inside them.

!!! note "Permissions"
    Only playlists you own or that are marked as public are accessible.

!!! note "Self-Reference Prevention"
    Smart playlists never include themselves in results, even if they match the rule criteria. The playlist is recognised by identity, not by name, so a separate playlist or collection that merely shares the name is still matched normally, and renaming the Jellyfin playlist does not break the exclusion.

#### External List

Filter items based on membership in an external list. Supports [MDBList](https://mdblist.com), [IMDb](https://www.imdb.com), [Letterboxd](https://letterboxd.com), [Trakt](https://trakt.tv), [TMDB](https://www.themoviedb.org), [ListenBrainz](https://listenbrainz.org), and [Scrob](https://github.com/ellite/scrob) — including user lists, watchlists, charts/trending, and music playlists.

| Provider | API key required | Matches by |
|----------|-----------------|------------|
| **MDBList** | Yes | IMDb, TMDB, TVDB |
| **IMDb** | No | IMDb |
| **Letterboxd** | No | TMDB |
| **ListenBrainz** | No (optional user token) | MusicBrainz recording ID (title + artist fallback) |
| **Scrob** | Yes | TMDB, TVDB |
| **Trakt** | Yes (client ID) | IMDb, TMDB, TVDB |
| **TMDB** | Yes | TMDB |

Use `equals` to include items from a list, or `not equals` to exclude them.

For setup instructions, supported URL formats, and examples, see the [External Lists](external-lists.md) page.

---

## Operators

Different operators are available depending on the field type.

The **JSON name** column shows the value used for `Operator` when [editing list files directly](advanced-configuration.md#creating-lists-from-files).

### Text Operators

| Operator | JSON name | Description |
|----------|-----------|-------------|
| **equals** / **not equals** | `Equal` / `NotEqual` | Exact match |
| **contains** / **not contains** | `Contains` / `NotContains` | Partial text match |
| **is in** / **is not in** | `IsIn` / `IsNotIn` | Match any of multiple values (semicolon-separated) |
| **matches regex** | `MatchRegex` | Pattern matching using .NET regex syntax |
| **is empty** / **is not empty** | `IsEmpty` / `IsNotEmpty` | The field has no value / has a value. No value to enter |

### List Operators

For list fields (Genres, Studios, Tags, Actors, Directors, Collections, Playlists, etc.), operators work against the individual entries in the list:

| Operator | JSON name | Description |
|----------|-----------|-------------|
| **equals** | `Equal` | Any entry in the list is exactly this value (other entries may also be present) |
| **not equals** | `NotEqual` | No entry in the list is exactly this value |
| **contains** / **not contains** | `Contains` / `NotContains` | Any entry in the list contains the text (partial match) |
| **is in** / **is not in** | `IsIn` / `IsNotIn` | Any entry in the list matches one of the semicolon-separated values |
| **matches regex** | `MatchRegex` | Any entry in the list matches the regex pattern |
| **is empty** / **is not empty** | `IsEmpty` / `IsNotEmpty` | The list has no values / has at least one value. No value to enter |

!!! tip "Equals vs Contains on list fields"
    - **Studios equals "Marvel"** — matches items with a studio named exactly "Marvel", even if other studios are also listed
    - **Studios contains "Marvel"** — also matches partial names such as "Marvel Studios" and "Marvel Entertainment"

!!! tip "Finding missing metadata"
    **is empty** finds items a field has no value for, such as **Studios is empty** or **TMDb ID is empty**. A [parent metadata option](#parent-metadata-options) applies here as well: with the parents also checked, Genres, Studios and Tags are empty only when the item and its parents all have none, and with only the parents checked, the item's own values are ignored. A field that does not apply to an item is empty too, so **Album is empty** matches every movie. See the [examples](../examples/common-use-cases.md#finding-missing-metadata).

### Numeric Operators

| Operator | JSON name | Description |
|----------|-----------|-------------|
| **equals** / **not equals** | `Equal` / `NotEqual` | Exact match |
| **greater than** / **less than** | `GreaterThan` / `LessThan` | Comparison |
| **greater than or equal** / **less than or equal** | `GreaterThanOrEqual` / `LessThanOrEqual` | Comparison |

Season Number, Episode Number, Track Number and Disc Number only match items that have that number, so a rule on them never matches anything else (a movie, or a song without a track tag), even with **not equals**.

Aspect Ratio supports these numeric operators using `width:height` values. It additionally supports
**is in**, **is not in**, and **matches regex**, as described in the Aspect Ratio section above.

### Date Operators

| Operator | JSON name | Description |
|----------|-----------|-------------|
| **equals** / **not equals** | `Equal` / `NotEqual` | Exact date match |
| **after** / **before** | `After` / `Before` | Absolute date comparison |
| **newer than** / **older than** | `NewerThan` / `OlderThan` | Relative date (days, weeks, months, years) |
| **weekday** | `Weekday` | Day of week (Monday, Tuesday, etc.) |

### Boolean Operators

| Operator | JSON name | Description |
|----------|-----------|-------------|
| **equals** / **not equals** | `Equal` / `NotEqual` | True or False |

### Using "Is In" for Multiple Values

The **is in** operator lets you match multiple values in a single rule using semicolons, instead of creating multiple OR rule groups.

**Syntax:** `value1;value2;value3`

See [Common Use Cases](../examples/common-use-cases.md/#using-is-in-for-multiple-values) for examples.

### Using Regex

The **matches regex** operator uses .NET regular expression syntax (not JavaScript-style `/pattern/flags`).

**Quick reference:**

| Pattern | Description |
|---------|-------------|
| `(?i)text` | Case-insensitive match |
| `^text` | Starts with |
| `text$` | Ends with |
| `\bword\b` | Whole word match |
| `(a\|b\|c)` | Match any of a, b, or c |

Test patterns at [Regex101.com](https://regex101.com/) using the **.NET** flavor.

---

## Rule Logic

Rules are organized into groups with two types of logic:

- **Within a group**: AND logic - all rules must match
- **Between groups**: OR logic - any group can match

**Example:** A list with two rule groups:

```
Group 1: Genre contains "Action" AND Playback Status = Unplayed
Group 2: Genre contains "Comedy" AND Playback Status = Unplayed
```

Matches: (Action AND Unplayed) OR (Comedy AND Unplayed)

!!! tip "Per-Group Limits"
    Each OR group can have its own **Max Items** limit. See [Per-Group Max Items](sorting-and-limits.md#per-group-max-items).

For more examples, see [Common Use Cases](../examples/common-use-cases.md).
