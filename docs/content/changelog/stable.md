# Stable Releases

Every stable release, newest first. Each entry covers everything that changed since the
previous stable release — so this page alone is the full upgrade story, with no need to
read the release candidates in between.

Looking for what is in the current RCs? See [Release Candidates](rc.md).

Version numbers are .NET four-part versions (`Major.Minor.Build.Revision`), not SemVer.
Stable releases end in `.0`.


## v12.3.1.0

*2026-12-04 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.3.1.0)*

**Features**

- **Least Recently Watched Round Robin** can now be given a starting order: a sort added after it decides the order of the shows it leaves tied, most often shows nobody has watched yet. Add **Release Date** to start with the oldest show, for example. Without a second sort they stay alphabetical ([Least Recently Watched Round Robin](../user-guide/sorting-and-limits.md#least-recently-watched-round-robin-interleave), [#578](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/578)).
- **Genres** rules have a new option for music, **Only check album genres**. It matches on the album's genres alone, so a track is no longer picked up because of its artist's genres ([Parent metadata options](../user-guide/fields-and-operators.md#parent-metadata-options), [#580](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/580)).

**Bug Fixes**

- **Round Robin Descending** combined with another sort played the whole list backwards, last episodes first. It now plays the same order with or without additional sorts.
- **Max Items** on a rule group, combined with a **Similarity** sort, kept the first matches found instead of the most similar ones.
- Sorting **Manage lists** by **Sort Title** now gives the same order as Jellyfin's own playlist and collection pages. Lists sharing a Sort Title, names starting with "The" and names with numbers were out of place ([Manage Lists](../user-guide/configuration.md#2-manage-lists), [#566](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/566)).


## v12.2.1.0

*2026-11-14 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.2.1.0)*

**Features**

- **Season Number**, **Episode Number**, **Track Number** and **Disc Number** rule fields, for example to pick specific episodes of a show or the first track of each album. Specials are season 0 ([Fields](../user-guide/fields-and-operators.md#fields), [#573](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/573)).
- **Manage lists** can now sort by **Sort Title (A-Z/Z-A)**. Lists without a Sort Title sort by their name ([Metadata](../user-guide/configuration.md#metadata), [#566](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/566)).
- Keeping the Jellyfin playlist or collection when you delete a smart list now removes the smart list badge from its covers ([Smart List Badge](../user-guide/configuration.md#smart-list-badge), [#567](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/567)).

**Improvements**

- Covers made from two images now place them diagonally, so neither image sits directly above its own copy ([Automatic Image Generation](../user-guide/configuration.md#automatic-image-generation), [#576](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/576)).

**Bug Fixes**

- MDBList lists made up of individual episodes no longer refresh as empty. Your episodes need TMDB IDs to match ([MDBList](../user-guide/external-lists.md#mdblist), [#565](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/565)).
- Deleting a list from the user page while keeping its Jellyfin playlist or collection could still delete it later, during cleanup. The kept list now stays.
- A playlist kept after deleting its smart list could still carry the smart list name prefix or suffix.
- Converting a list between playlist and collection no longer loses its uploaded cover images, and the converted list keeps refreshing automatically without a Jellyfin restart ([Converting Between Types](../user-guide/configuration.md#converting-between-types)).
- Collection covers no longer show a black square when one of the item images is missing from disk.


## v12.1.0.0

*2026-10-24 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.1.0.0)*

**Features**

- **Bumpers per break**: a break can now play up to 10 bumpers back to back. The new **Take turns between bumper rule groups** option gives each bumper rule group its own pool, so every break can follow a pattern such as ident, commercial, ident. With take turns on, Bumpers per break must be at least the number of bumper rule groups ([Bumpers](../user-guide/bumpers.md#multi-bumper-breaks), [#542](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/542)).
- **Missing items** (admin page): see which entries of a list's external lists are not in your library, with their position, title, type and IDs, and download them as CSV. It uses each external list as it was last fetched, so refresh the list first ([External lists](../user-guide/external-lists.md#missing-items), [#544](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/544)).
- **Is 3D** rule field for videos. Jellyfin detects 3D from tags in the file name, such as `[3D MVC]` or `.3D.hsbs` ([Fields](../user-guide/fields-and-operators.md#video), [#538](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/538)).
- **Match alternate versions**: rules can also check each alternate version of a movie or episode, such as a 3D or 1080p copy behind a 4K version. The video is added when any of its versions matches. The option appears below the rules when a rule checks something that can differ between versions, such as **Is 3D**, **Resolution**, **File Name** or audio languages ([Alternate Versions](../user-guide/media-types.md#alternate-versions), [#538](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/538)).
- **Is Favorite** has a new parent favorite option, to match items whose album, season, series or folder is a favorite — for example every track on the albums you have favorited ([Fields](../user-guide/fields-and-operators.md#parent-favorite-options), [#535](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/535)).
- The **SmartLists** sidebar entry is now hidden from users who can't use the user page: while it's disabled, or when they're not in **Allowed Users**. Administrators always see it. Requires Plugin Pages 3.0.0.0 or later ([User Page Access Control](../user-guide/configuration.md#user-page-access-control), [#558](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/558)).

**Bug Fixes**

- **Security:** smart playlists and user-owned smart collections could include items from libraries the user has no access to. Lists now only contain items from libraries the user can see. The same applies to bumpers: bumpers from a library the playlist's user can't access are left out.
- When an external list can't be fetched (for example the provider is down or there's a network error), lists that use it are now left unchanged for that refresh instead of being emptied, and the refresh shows as failed ([External Lists](../user-guide/external-lists.md#how-it-works), [#555](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/555)).
- **External List Order** could sort by positions from other playlists' external lists when several lists refreshed together, such as with Refresh All ([#543](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/543)).
- **Resolution** rules could skip a movie whose alternate version has a higher resolution than its main version ([#546](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/546)).
- Scheduled playlist refreshes now run through the same refresh queue as every other refresh, so they no longer overlap other refreshes ([#539](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/539)).
- An all-users playlist with a rule tied to one user (for example Is Favorite for user B) now refreshes every user's copy when that user's data changes, not only that user's own copy.
- Per-group **Max Items** and **Rule Group Order** no longer drop or misplace episodes added through a Collections rule's *include episodes within series* option.
- During a refresh of several lists, a list with a **Library Name** rule and a list without one could share the same item pool, so one could show missing (virtual) items or the other could miss them.
- The list **Actions** menu now opens upward when it would otherwise be cut off at the bottom of the screen ([#561](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/561)).
- The page shown to users without access to the user page no longer breaks the Jellyfin layout.

**Improvements**

- Cover images now use the image library built into Jellyfin. **Manual installs:** delete `SixLabors.ImageSharp.dll` from the plugin folder; repository installs are not affected. Uploaded GIF, BMP and TIFF covers are no longer badged or cropped, and an animated WebP keeps only its first frame while the badge is on.
- The refresh status API no longer returns `batchCurrentIndex` and `batchTotalCount`; they were always empty.


## v12.0.3.0

*2026-09-21 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.3.0)*

**Features**

- New rule field: **Aspect Ratio** (under Video). Filter by a video's display aspect ratio such as `16:9` or `2.35:1`. Comparisons are proportional, so *less than* `1:1` matches every portrait video and *greater than* `1:1` every landscape one — no need to list each ratio ([Aspect Ratio](../user-guide/fields-and-operators.md#aspect-ratio)).
- **Live TV Channel** media type for smart collections. Group channels from any Live TV tuner into a collection with rules such as Name, Tags or Is Favorite. Collections only — Jellyfin playlists cannot hold channels ([#290](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/290), [Media types](../user-guide/media-types.md)).
- **Hide when empty** is now **Min Items**: a list stays hidden until it holds at least that many items, instead of only while it is completely empty. Found under Limits next to Max Items, with a matching default in Settings. Existing lists keep their current behaviour with no changes needed ([Min Items](../user-guide/configuration.md#min-items)).

**Bug Fixes**

- MDBList official list URLs (`mdblist.com/lists/official/movies/…` and `…/shows/…`) returned no items. They now load, and the JustWatch Streaming Charts list keeps the country, period, provider and genre filters from the pasted URL ([#525](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/525)).

## v12.0.2.0

*2026-09-08 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.2.0)*

Same plugin as v12.0.1.0 — no functional changes. It exists so that servers upgraded from Jellyfin 10.11 to Jellyfin 12 automatically pick up the correct build.

**Bug Fixes**

- **Upgrading Jellyfin from 10.11 to 12 left the plugin showing "Not supported".** Each release published its 10.11 and its 12 build under the *same* version number, so a server that had installed the 10.11 build kept it after the upgrade — Jellyfin saw no newer version to offer, and the 10.11 build cannot run on Jellyfin 12. This release is published for Jellyfin 12 only, so those servers now see an update and repair themselves. Jellyfin 10.11 servers are unaffected and stay on v12.0.1.0.

## v12.0.1.0

*2026-09-08 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.1.0)*

The first stable release for Jellyfin 12, and the biggest update yet — 22 release candidates of work since v10.11.30.2. Jellyfin 10.11 is still fully supported.

**Jellyfin 12**

- Full support for Jellyfin 12, including the final 12.0.0 release.
- Jellyfin 10.11 continues to receive the same updates.

**New Features**

- List templates: one-click starting points on the Create tab.
- Hide when empty: a list disappears while nothing matches, and returns on its own.
- Group results into collections: turn an item search into a collection of collections.
- Collection and Playlist media types: build collections *of* collections or playlists.
- Smart collections now carry genres, studios, parental rating and total runtime.
- Smart list badge on generated covers, with a setting to turn it off.
- Integration API so other tools can create and manage smart lists.
- Bumpers, and random group selection.
- New rule field: User Rating.
- Date rules can include items whose date is missing from metadata.
- New settings for default media types and for hiding new lists when empty.

**External Lists**

- New providers: ListenBrainz and Scrob.
- Music lists match tracks via MusicBrainz, one library item per matched track.
- User-Agent setting for when a provider starts blocking requests.

**Sorting**

- Least Recently Watched Round Robin, and Shuffled Round Robin.
- Round Robin can group by Collection and order items within each group.
- Crossover episodes that aired close together play back-to-back, with an Air Window setting.
- Play Count (all users) and Last Played (all users).

**Improvements**

- Large speed-up for expensive rules — people, languages, resolution and more are read once per refresh.
- Parent tags, studios and genres are found at every level above an item, including the library.
- Only fully watched episodes advance the Least Recently Watched rotation.
- Weekly cleanup removes leftover playlists and collections whose list is gone.
- Rule groups are named consistently throughout; the sort option is now **Rule Group Order**.

**Bug Fixes**

- Titles containing numbers sort correctly — "Season 2" before "Season 10".
- The Resolution sort did nothing and left lists sorted by name.
- Episodes came back unordered when Season/Episode was combined with another sort.
- A series showed a play count of 0 even when every episode was watched.
- Items with no release date no longer match "before", "older than" and "not equals".
- IMDb lists, charts and awards failed to load with a "Forbidden" error.
- Configuration pages loaded blank behind a reverse proxy, or with Cloudflare Rocket Loader.
- Smart collections disappeared when the TMDbBoxSets plugin was installed.
- Duplicates left behind by a failed deletion are detected and cleaned up.
- List names can contain `:` `*` `?` `<` `>` `|` `"` `/` `\` again.
- Saving a list now reports why it failed instead of appearing to do nothing.
- A failed save no longer discards what you typed.
- Deleting a list right after editing it no longer brings it back.

**Existing lists may change**

- Rules checking parent values now look at every level above an item, so they match more.
- Music lists are the most visible case: artist folder and library values now count.
- Similar To applies within its own rule group instead of filtering the whole list.
- Smart collections now carry aggregated genres/studios/runtime, so other lists may match them.
- Include-only checkboxes are migrated automatically to Name rules.

## v10.11.30.2

*2026-06-28 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.30.2)*

_No release notes were recorded for this version._

## v10.11.30.1

*2026-06-23 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.30.1)*

**Other Changes**

- Enhanced support for virtual folders in movie libraries ([#423](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/423))

## v10.11.30.0

*2026-06-15 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.30.0)*

**New Features**

- Added support for virtual movie libraries ([#419](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/419))

## v10.11.29.0

*2026-06-07 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.29.0)*

**New Features**

- Added support for seconds with the Runtime filter ([#409](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/409))
**Bug Fixes**

- Fixed an issue with max items for external lists ([#415](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/415))

## v10.11.28.0

*2026-05-26 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.28.0)*

**New Features**

- Added support for season playback status ([#401](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/401))
- Added "only parent" option for tags, studios, and genres rules ([#403](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/403))
- You can now reorder rule blocks with up/down arrows ([#408](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/408))

## v10.11.27.0

*2026-05-21 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.27.0)*

**New Features**

- You can now choose to include parent album genres for music ([#389](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/389))
**Bug Fixes**

- Fixed an issue with release date sorting ([#387](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/387))
- Added compability with Jellyfin 10.11.9 ([#393](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/393))

## v10.11.26.1

*2026-05-17 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.26.1)*

**Bug Fixes**

- Fixed an issue with populating incorrect items for external lists ([#383](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/383))

## v10.11.26.0

*2026-05-09 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.26.0)*

**New Features**

- Added support for metadata tags and favorite state ([#374](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/374))
- Added support for all-user playlists ([#378](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/378))

## v10.11.25.1

*2026-04-13 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.25.1)*

_No release notes were recorded for this version._

## v10.11.25.0

*2026-04-04 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.25.0)*

**New Features**

- Added support for Series Season media type for collections ([#344](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/344))
- Add Round Robin sorting feature ([#346](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/346))
- Added new Series Status field ([#349](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/349))
- Added Random Round Robin sorting option ([#350](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/350))
- Added support for TMDB Collections ([#356](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/356))
**Bug Fixes**

- Fixed issue with NotEqual operator ([#352](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/352))
**Other Changes**

- Create configuration directory for logging.json ([#345](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/345))

**New Contributors**

- @adripo made their first contribution in [#345](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/345)

## v10.11.24.0

*2026-03-23 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.24.0)*

**New Features**

- Added support for IMDb, TMDb, and TVDb IDs ([#338](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/338))
**Other Changes**

- Added support for IMDb award lists ([#337](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/337))
- Changed field dropdown to a custom dropdown with a search function plus some other minor styling changes. ([#339](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/339))

## v10.11.23.4

*2026-03-21 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.23.4)*

**Other Changes**

- Changed IMDb integration to use GraphQL API instead of scraping ([#332](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/332))

## v10.11.23.3

*2026-03-14 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.23.3)*

**New Features**

- Renamed sort option "No Order" to "Default". When using Default, it can change automatically depending on the rule field selected, for example External List will by default sort by the extern list order. ([#327](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/327))
**Bug Fixes**

- Playback status now works correctly with albums in collections ([#330](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/330))

## v10.11.23.2

*2026-03-05 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.23.2)*

**Bug Fixes**

- Enhanced error handling in backup restore process and increased upload size limit ([#324](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/324))

## v10.11.23.1

*2026-03-04 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.23.1)*

**Bug Fixes**

- Fixed an issue with ReleaseDate sorting using multiple sort orders ([#320](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/320))
- Add support for episode-level sorting in Trakt integration and update documentation ([#322](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/322))

## v10.11.23.0

*2026-03-01 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.23.0)*

**New Features**

- Added support for 'Music Album' media type in Collections ([#309](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/309))
- Added support for configuring Sort Title and Overview. IMPORTANT NOTE: Any manual edits for Sort Title or Overview directly in Jellyfin playlists/collections will be overwritten by SmartLists. ([#312](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/312))
- Added Letterboxd support for external lists and optimized fetching logic ([#316](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/316))
**Bug Fixes**

- Fixed an issue when using multiple external lists ([#318](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/318))
**Other Changes**

- Modified sorting precision for DateCreated ([#315](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/315))

## v10.11.22.0

*2026-02-20 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.22.0)*

**New Features**

- Added support for grabbing external lists from MDBList, IMDb, Trakt, and TMDB ([#296](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/296))
- Added support for sorting by External List Order ([#298](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/298))
- Added support for including extras ([#300](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/300))
- Added Last Episode Air Date sorting option ([#306](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/306))
**Bug Fixes**

- The equal/not equal operators now work properly with list fields, such as Studios. ([#304](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/304))
**Other Changes**

- Improved music collection cover generation ([#292](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/292))

## v10.11.21.0

*2026-01-29 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.21.0)*

**New Features**

- Added new 'Library Name' field ([#277](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/277))
- You can now bulk convert playlists/collections ([#285](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/285))
- Added support for automated backups in settings ([#288](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/288))
**Other Changes**

- Optimized rule field extraction logic - Major increase in performance ([#279](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/279))
- Minor UX fixes ([#282](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/282))

## v10.11.20.0

*2026-01-24 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.20.0)*

**New Features**

- Users can now create and manage their own smart lists (requires the plugins 'File Transformation' and 'Plugin Pages'). Read more in the documentation: https://jellyfin-smartlists-plugin.dinsten.se/getting-started/quick-start/ ([#257](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/257))
- Added support for sorting collections by aggregated child item values in collections/playlists ([#266](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/266))
- Added support for uploading images ([#268](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/268))
- Support nested collection searches with customizable search depth property ([#272](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/272))
- Added support for production locations, custom rating, subtitle languages, and last episode air date. ([#273](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/273))
**Bug Fixes**

- Fixed an issue where the new user config page would not load properly in some cases. ([#258](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/258))
- Fixed an issue with clone logic ([#264](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/264))
- Fixed two issues when switching between collection/playlist, wrong user and unknown creation date ([#275](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/275))
**Other Changes**

- Prevent refresh of disabled lists ([#259](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/259))
- Changed styling for compability with other Jellyfin themes ([#265](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/265))
- Changed file storage structure ([#270](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/270))
- Some minor styling and UI changes ([#274](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/274))
- Added quick menu actions for lists in collapsed view ([#276](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/276))

## v10.11.16.0

*2026-01-09 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.16.0)*

**New Features**

- You can now sort by rule groups (including interleaved sorting) ([#251](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/251))
- Added support for Actor Roles in people metadata. ([#256](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/256))
**Bug Fixes**

- Fixed a bug where negated operators did not work with playlist/collection rules ([#255](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/255))
**Other Changes**

- Removed interleaved sorting and fixed some issues with rule group sorting ([#253](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/253))

## v10.11.15.0

*2025-12-30 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.15.0)*

**New Features**

- Collection thumbnails are now generated automatically ([#245](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/245))
- You can now schedule list visibility (enable/disable) ([#248](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/248))

## v10.11.14.0

*2025-12-20 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.14.0)*

**New Features**

- Added support for Playlists in rule fields ([#239](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/239))
**Bug Fixes**

- Fix API doc generation error ([#242](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/242))
**Other Changes**

- Added plugin shortcut in the main sidebar. ([#237](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/237))

**New Contributors**

- @RedStylzZ made their first contribution in [#242](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/242)

## v10.11.13.0

*2025-12-15 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.13.0)*

**New Features**

- You can now clone rule fields as well as clone and delete whole ruleblocks. ([#229](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/229))
- You can now sort collections! (requires Jellyfin version 10.11.5) ([#235](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/235))
**Bug Fixes**

- Fixed an issue where the wrong user would be pre-selected when creating and cloning collections. ([#233](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/233))
**Other Changes**

- You can now close the notification popups ([#234](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/234))

## v10.11.12.1

*2025-12-07 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.12.1)*

**New Features**

- The LastPlayedDate rule now works with Collections as well. ([#225](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/225))
**Bug Fixes**

- Fixed an issue where audio playlists couldn't be sorted by name (track title). ([#227](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/227))
- Fixed an issue where playback status wasn't working properly in somecases. ([#228](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/228))

## v10.11.12.0

*2025-12-01 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.12.0)*

**New Features**

- Refactored playback status rule field. You can now also choose 'In Progress' for media items. ([#222](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/222))
**Bug Fixes**

- Fixed an issue where collections containing series would not get automatically updated. ([#220](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/220))
- Fixed an issue where Jellyfin playlists wouldn't get deleted when disabled or converted into Collections. ([#223](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/223))
**Other Changes**

- Poster images in collections with episodes are now fetched from the parent series. ([#221](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/221))

## v10.11.11.0

*2025-11-28 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.11.0)*

**New Features**

- Added support for multiple playlist users. ([#214](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/214))
- Added support for choosing only Audio Languages marked as default ([#215](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/215))
**Bug Fixes**

- Fixed issue where user names could show up twice in the list filters. ([#211](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/211))
- Fixed an issue where lists wouldn't update automatically when a media item was marked as unwatched. ([#217](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/217))
**Other Changes**

- Added a multi-select dropdown for media types. ([#216](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/216))

## v10.11.10.0

*2025-11-24 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.10.0)*

**New Features**

- Added the following new rule fields: Audio Codec, Video Codec, VideoProfile, Video Range, and Video Range Type ([#186](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/186))

## v10.11.2.0

*2025-11-11 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.2.0)*

**New Features**

- Added support for multiple sorting options. Added Episode and Season as sorting options. ([#175](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/175))
- Add sorting options for Last Played, Runtime, Series Name, Album Name and Artist. ([#180](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/180))
- The rule fields Studios and Genres can now search parent series for episodes. ([#181](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/181))
**Bug Fixes**

- Fixed a bug where the UI would incorrectly always show "Sunday" for weekly schedules. ([#179](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/179))
**Other Changes**

- Only show sort options related to the media type(s) selected. ([#177](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/177))
- Improved performance by using parallel processing for more fields. ([#183](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/183))

## v10.11.1.0

*2025-11-06 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.1.0)*

**New Features**

- You can now add multiple schedules. ([#155](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/155))
- Added rule field support for: Actors, Directors, Producers, Writers, Guest Stars ([#157](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/157))
- You can now choose which metadata properties to include when selecting the 'Similar To' rule field. ([#158](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/158))
- Added support for the following audio metadata: Bitrate, Sample Rate, Bit Depth, Codec, Channels. ([#160](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/160))
- Added conditional rule field visibility logic, only displaying the rule fields related to the chosen media type. ([#167](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/167))
- Added support for all Jellyfin people fields. ([#168](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/168))
**Bug Fixes**

- Fixed issue where equals/not equals operators were missing for some rule fields. ([#148](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/148))
- Fixed issue with the Collections rule field. ([#174](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/174))
**Other Changes**

- Simplified and optimized the AutoRefresh setting logic ([#161](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/161))

## v10.11.0.1

*2025-10-20 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.0.1)*

**New Features**

- Added option to update playlists automatically based on library updates. ([#98](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/98))
- You can now set individual playlist refresh schedules ([#103](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/103))
- You can now sort by play count. ([#106](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/106))
- Major improvements to the 'Manage Playlists' page (filter, bulk select, clone playlists, etc). ([#113](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/113))
- Added "hours" option to the Newer Than/Older than operators and allow zero as value. ([#123](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/123))
- Added option to ignore leading article 'The' when sorting by name ([#127](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/127))
- You can now choose to include tags from parent Series for episodes. ([#130](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/130))
- Sorting by name now takes into account if the name begins with numbers and sorts them properly. ([#133](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/133))
- Added playlist statistics ([#134](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/134))
- Added a link to the Jellyfin playlist in the properties table. ([#137](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/137))
- Use parallel scans under specific conditions, added "Parallel Concurrency Limit" setting. ([#140](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/140))
- You can now sort by track number ([#143](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/143))
- Added "Similar To" rule field which finds items similar to a reference item based on shared metadata. ([#146](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/146))
**Bug Fixes**

- Fixed issue where the scheduled time for refresh would show wrong in the UI ([#111](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/111))
- Some minor UI fixes and tweaks ([#115](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/115))
**Other Changes**

- Separated "Refresh All Playlists" logic from Jellyfin tasks. ([#105](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/105))
- Minor sorting UI changes. ([#107](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/107))
- Styling adjustments ([#108](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/108))
- Various minor fixes and tweaks. ([#117](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/117))
- Removed 'Series' media type due to Jellyfin limitations ([#120](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/120))
- Implement time buffer checks for playlist refresh scheduling ([#125](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/125))

## v10.10.9.1

*2025-09-02 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.9.1)*

**Bug Fixes**

- Fixed rare race condition that could affect the media types of smart playlists ([#100](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/100))

## v10.10.9.0

*2025-09-01 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.9.0)*

**New Features**

- Added support for media types Home Videos and Photos. ([#94](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/94))
- Added support for Books and Audio Books. ([#96](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/96))
**Other Changes**

- Performance optimizations ([#97](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/97))

## v10.10.8.1

*2025-08-25 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.8.1)*

**Bug Fixes**

- Fixed issue with user matching on playlist import ([#90](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/90))

## v10.10.8.0

*2025-08-25 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.8.0)*

**New Features**

- Added new Export/Import functionality in Settings. ([#88](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/88))
- Some styling changes to mimic Jellyfin layout. ([#89](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/89))

## v10.10.7.0

*2025-08-24 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.7.0)*

**New Features**

- Added new Resolution rule field ([#83](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/83))
- Added new Framerate rule field ([#85](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/85))
- Added Series Name rule field ([#86](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/86))

## v10.10.6.1

*2025-08-21 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.6.1)*

**New Features**

- You can now include individual episodes from series within the Collections rule field ([#74](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/74))
- Improvements to release date sorting ([#77](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/77))
**Other Changes**

- Code optimizations ([#78](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/78))

## v10.10.6.0

*2025-08-16 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.6.0)*

**New Features**

- Added new IsIn/IsNotIn operator for matching multiple words ([#68](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/68))
- Added new "Collections" rule field that searches for items belonging to a specific collection. ([#72](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/72))

## v10.10.5.3

*2025-08-09 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.5.3)*

**Bug Fixes**

- Fixed caching issue which could cause wrong contents showing up in playlists ([#64](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/64))

## v10.10.5.2

*2025-08-07 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.5.2)*

- PlaylistMediaType is now set to Video when the playlist only contains video files.

## v10.10.5.1

*2025-08-05 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.5.1)*

- Added support for Music Videos, thank you guluarte!
- Prevent search while playlists are loading
- Code optimizations

## v10.10.5.0

*2025-07-31 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.5.0)*

Added new rule field properties:
- 'Overview': For the media item description
- 'Last Played': When the media item was last played
- 'Next Unwatched': The next unwatched episode

Other changes:
- Changed the rule field categories to make a bit more sense
- Media type pre-filtering now uses API to increase performance
- Restructured code to make it easier to add new features

## v10.10.4.1

*2025-07-27 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.4.1)*

- You can now set a max play time for playlists
- Split scheduled tasks into two, one for video (hourly) and one for audio (daily)
- Fixed issue with config page causing styling errors

## v10.10.4.0

*2025-07-26 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.4.0)*

- You can now set your own suffix/prefix or even remove them completely
- Playlists are now connected with ID instead of name

NOTE: This change comes with a lot of backend changes. Make sure your playlists have refreshed once before changing name and/or owner to avoid duplicate Jellyfin playlists

## v10.10.3.3

*2025-07-25 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.3.3)*

New features:
- You can now choose an item limit when playlists are generated
- Added a 'Random' sort option for playlists

Fix:
- Now works properly with all Jellyfin 10.10.x versions

## v10.10.3.2

*2025-07-19 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.3.2)*

- Fix: Artists fields now work properly

## v10.10.3.1

*2025-07-18 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.3.1)*

Added support for Artists and Album Artists

## v10.10.3.0

*2025-07-15 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.3.0)*

New features:
- You can now target specific users for playback fields, such as IsPlayed.
- Added support for relative date comparisons ('Newer Than' and 'Older Than')
- Added 'After' and 'Before' operators for date fields (removed 'LessThan' and 'GreaterThan')
- Added support for Release Date

Fixes:
- Fixed bug for config page event listeners when using back/forward in browser.
- Date fields now work properly

## v10.10.2.3

*2025-07-12 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.2.3)*

- Added Series media type and renamed TV Shows to Episodes for clarity
- You can now search for users as well
- More styling changes to better match Jellyfin

## v10.10.2.2

*2025-07-10 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.2.2)*

- You can now search for playlists under Manage Playlists
- Styling changes to better match Jellyfin
- Various other tweaks and fixes

## v10.10.2.1

*2025-07-09 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.2.1)*

- Fix: Playlist covers are now regenerated properly (metadata refresh) when editing and refreshing playlists.
- Changed refresh task to trigger every hour instead instead of every 30 minutes.
- Various other enhancements and stability improvements.

## v10.10.2.0

*2025-07-06 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.2.0)*

New features and optimizations:

- You can now choose and mix AND/OR logic when creating rules
- Option to select media type first to go well in hand with the new rules logic
- Added flexible deletion options (config only vs config + playlist)
- Added regex validation
- Added option to enable/disable playlists
- Various performance optimizations

Also switched to Jellyfin version semantics.

## v2.1.2

*2025-07-02 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v2.1.2)*

Fixes:
- Prevent duplicate names when renaming smart playlists
- Delete old playlist when renaming a smart playlist

Optimizations:
- When creating and editing smart playlists, only refresh that specific list.
- Optimized and cleaned up code

## v2.1.1

*2025-07-02 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v2.1.1)*

Fix: Multiple playlists could get deleted after cancellation

## v2.1.0

*2025-07-01 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v2.1.0)*

New features:
- Edit existing playlists directly in the UI!
- Choose playlist owner from dropdown of all Jellyfin users
- User ID Migration: Automatic migration from usernames to User IDs for reliability

Plus some other fixes, enhancements and performance tweaks.

## v2.0.8

*2025-06-30 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v2.0.8)*

Changed release pipeline version history back to tag messages

## v2.0.7

*2025-06-30 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v2.0.7)*

Added support for People metadata.

## v2.0.6

*2025-06-29 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v2.0.6)*

Refactor item type rule evaluation to check all rules within each rule set, improving filtering logic for pre-filtered items.

## v2.0.5

*2025-06-29 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v2.0.5)*

Fixes:
- Playlist images are now populating again.
- Proper fix for null exception.

## v2.0.4

*2025-06-29 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v2.0.4)*

Fixes + audio language support (#4)

## v2.0.3

*2025-06-28 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v2.0.3)*

- Merge pull request #1 from jyourstone/dev
- Added contribution guidelines

## v2.0.2

*2025-06-27 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v2.0.2)*

- Added support for field rules: Is Played, Is Favorite, Play Count, Runtime, Parental Rating

## v2.0.1

*2025-06-27 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v2.0.1)*

- Added support for "Tags" field in rules.

## v2.0.0

*2025-06-27 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v2.0.0)*

_No release notes were recorded for this version._
