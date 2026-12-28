# Release Candidates

Every release candidate, newest first. RCs ship from the
[unstable manifest](../getting-started/installation.md#try-rc-releases-unstable) and their
documentation lives on the
[preview site](https://jellyfin-smartlists-plugin-preview.dinsten.se/).

Each entry covers what changed since the previous RC. Everything here also reaches the next
[stable release](stable.md), whose entry restates the whole cycle in one place.

Version numbers are .NET four-part versions (`Major.Minor.Build.Revision`), not SemVer.
A non-zero final segment is the RC number — older entries instead number the RC in the tag
itself (`v10.10.10.0-rc3`), which is the scheme used before the number moved into the version.


## Unreleased

**Features**

- The **Missing items** dialog now says when and why an external list's last fetch failed, for example a wrong API key or a rate limit. Before, it only said "No data yet", and the reason was found on the Status page only ([Missing Items](../user-guide/external-lists.md#missing-items), [#590](https://github.com/jyourstone/jellyfin-smartlists-plugin/discussions/590)).

## v12.4.0.4-rc

*2026-12-23 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.4.0.4-rc)*

**Features**

- A playlist for several users has a new **Listed users can manage this playlist** option. Turned on, any of those users can edit, refresh, disable, convert or delete it from their user page. It is off by default, also for playlists created before: those playlists stay off the user page and only administrators manage them, and requests their users send to the plugin's API directly are now refused too. Each user still gets their playlist either way ([Letting the Listed Users Manage the Playlist](../user-guide/user-selection.md#letting-the-listed-users-manage-the-playlist)).

**Bug Fixes**

- On the user page, a collection converted into a playlist could be saved as a playlist for all users if the request asked for it. The converted playlist now always belongs only to the user who converted it.
- On the user page, a user without the "manage collections" permission could still upload or delete cover images on their own collections, and "Refresh all" still refreshed those collections. Both now need the permission, as editing, deleting and refreshing a single collection already did.
- "Refresh all" on the user page also queued disabled lists. It now skips them, and its message says how many lists were queued and how many were skipped.
- The media type filter on Manage Lists was missing Album (Music), Collection and Playlist, so lists of those types could not be filtered for.
- A rule on Actor Roles showed as "ActorRoles" on list cards. It now reads "People (Actor Roles)".
- An edit from the user page could change who a list was recorded as created by. It now keeps the stored creator.
- SVG files are no longer accepted as cover images, since an SVG can carry a script that runs when its image link is opened. Covers already stored as SVG still display.
- The Status page showed a refresh's message without escaping quotation marks, so text in it (a list name, for example) could alter the page's markup. The message is now escaped.
- A warning raised while a list was refreshed (why an external list could not be fetched, for example) stayed behind when that refresh failed, and showed up on the next list that refreshed successfully. It now stays with the list it belongs to, and a refresh that fails shows the reason in its message.
- A Letterboxd list longer than 50 pages was cut at page 50 without notice. The refresh now shows a warning that only the first 50 pages were read.
- An external list used for several users was fetched once per user in the same refresh run. It is now fetched once per run. A playlist shared by several users is built from the same fetch for all of them, so when the list can't be fetched none of them is changed.
- When an external list could not be read, the smart list using it could be emptied or cut short instead of being left as it was. This happened when a later page of a TMDB or Trakt list failed, when IMDb did not return the list, when Letterboxd answered with a page without films, when ListenBrainz answered without a playlist, and when MDBList returned an error or was given a URL it could not read. In all these cases the list is now left unchanged and the refresh reports the failure. The same now applies when a service times out, when MDBList, TMDB or Trakt answers without the expected items, when an MDBList list fails partway for any other reason, and when the refresh is cancelled while lists are being fetched. A Letterboxd list that really is empty is treated the same way. A Letterboxd film page that cannot be fetched or read (a bot check answered in its place, for example) and a list URL that no provider recognises (for example a Scrob list after the Scrob server URL setting is changed) now also leave the list unchanged. TMDB and Trakt now ask once more for a page when the service answers that it is busy, instead of failing the whole list.


## v12.4.0.3-rc

*2026-12-21 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.4.0.3-rc)*

**Bug Fixes**

- A change saved to a list while that list was still refreshing could be undone when the refresh finished, so the old settings came back. This could affect any setting, and was most likely on lists that take long to refresh. Changes saved during a refresh are now kept ([#593](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/593)).
- Disabling a list while it was refreshing could turn the list back on, leave its playlist or collection in Jellyfin, or fail with an error. Taking a user off a playlist or converting a list between playlist and collection during a refresh could leave the old playlist or collection behind in the same way. These changes now wait for the running refresh to finish, so they can take a moment, and nothing is left behind. Other edits are saved at once, as before.
- Turning a list off from the user page's edit form now removes its playlist or collection, as it does for an admin.


## v12.4.0.2-rc

*2026-12-19 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.4.0.2-rc)*

**Features**

- MDBList **franchise** pages work as an External List, for example `https://mdblist.com/franchises/dc-extended-universe` ([MDBList](../user-guide/external-lists.md#mdblist), [#590](https://github.com/jyourstone/jellyfin-smartlists-plugin/discussions/590)).
- For music, the **album artist** now counts as a parent in any folder layout. A tag, genre, studio or favorite on an artist was only seen by the parent options when the album sat inside the artist's folder; it now also applies when albums are kept side by side in one folder, such as `Artist - Album` ([Parent metadata options](../user-guide/fields-and-operators.md#parent-metadata-options), [#586](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/586)). Lists that use a parent option on music can match more items than before: a track or an album inherits from each of its album artists, wherever it is stored.

**Bug Fixes**

- Editing the tags, studios or genres of an album, artist, series, season or folder did not refresh lists that read those from parents, even with auto-refresh set to **On All Changes**. It does now ([Parent metadata options](../user-guide/fields-and-operators.md#parent-metadata-options)).
- An MDBList list that could not be fetched, for example at the rate limit, during a server error or after the list was removed, emptied the smart lists using it. They are now left unchanged and the refresh shows a warning with the URL ([External Lists](../user-guide/external-lists.md)).


## v12.4.0.1-rc

*2026-12-07 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.4.0.1-rc)*

**Features**

- Add **Available Audio Codecs** and **Available Audio Profiles** rules to find formats such as TrueHD, Dolby Atmos, and DTS:X on any audio track ([Audio fields](../user-guide/fields-and-operators.md#available-audio-codecs-and-available-audio-profiles)).
- New **is empty** and **is not empty** operators for text and list fields, to find items with missing metadata, for example movies without a studio ([Finding Missing Metadata](../examples/common-use-cases.md#finding-missing-metadata), [#585](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/585)).

**Bug Fixes**

- A **matches regex** rule for an empty value (`^$`) on Studios and other list fields also matched items that do have a value, because Jellyfin stores a blank entry on some of them. Blank entries are now ignored.
- **Include episodes within series** on a **Collection name** rule now works per rule group ([Collection options](../user-guide/fields-and-operators.md#collection-name)). Three things were wrong before:
    - A list with only slower rules, for example **Collection name** and **Series Name**, returned no episodes from a series that did not itself pass the other rules.
    - With several rule groups, an episode could come in through a group whose collection its series is not in.
    - A **Similar To** rule in the group was ignored for these episodes when the list also had a simple rule such as Name. Only episodes of similar series are returned now.


## v12.3.0.2-rc

*2026-11-21 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.3.0.2-rc)*

**Features**

- **Genres** rules have a new option for music, **Only check album genres**. It matches on the album's genres alone, so a track is no longer picked up because of its artist's genres ([Parent metadata options](../user-guide/fields-and-operators.md#parent-metadata-options), [#580](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/580)).

**Bug Fixes**

- Sorting **Manage lists** by **Sort Title** now gives the same order as Jellyfin's own playlist and collection pages. Lists sharing a Sort Title, names starting with "The" and names with numbers were out of place ([Manage Lists](../user-guide/configuration.md#2-manage-lists), [#566](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/566)).


## v12.3.0.1-rc

*2026-11-15 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.3.0.1-rc)*

**Features**

- **Least Recently Watched Round Robin** can now be given a starting order: a sort added after it decides the order of the shows it leaves tied, most often shows nobody has watched yet. Add **Release Date** to start with the oldest show, for example. Without a second sort they stay alphabetical ([Least Recently Watched Round Robin](../user-guide/sorting-and-limits.md#least-recently-watched-round-robin-interleave), [#578](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/578)).

**Bug Fixes**

- **Round Robin Descending** combined with another sort played the whole list backwards, last episodes first. It now plays the same order with or without additional sorts.
- **Max Items** on a rule group, combined with a **Similarity** sort, kept the first matches found instead of the most similar ones.


## v12.2.0.1-rc

*2026-11-08 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.2.0.1-rc)*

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


## v12.0.4.3-rc

*2026-10-17 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.4.3-rc)*

**Improvements**

- **Match alternate versions** now only appears when it can change the list: when a rule checks something that can differ between versions of a video, such as **Is 3D**, **Resolution**, **File Name** or audio languages. It is now shown below the rules and stays off by default ([Alternate Versions](../user-guide/media-types.md#alternate-versions)).


## v12.0.4.2-rc

*2026-10-17 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.4.2-rc)*

**Features**

- **Is 3D** rule field for videos. Jellyfin detects 3D from tags in the file name, such as `[3D MVC]` or `.3D.hsbs` ([Fields](../user-guide/fields-and-operators.md#video), [#538](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/538)).
- **Match alternate versions**: rules can also check each alternate version of a movie or episode, such as a 3D or 1080p copy behind a 4K version. The video is added when any of its versions matches ([Alternate Versions](../user-guide/media-types.md#alternate-versions), [#538](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/538)).
- The **SmartLists** sidebar entry is now hidden from users who can't use the user page: while it's disabled, or when they're not in **Allowed Users**. Administrators always see it. Requires Plugin Pages 3.0.0.0 or later ([User Page Access Control](../user-guide/configuration.md#user-page-access-control), [#558](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/558)).

**Bug Fixes**

- When an external list can't be fetched (for example the provider is down or there's a network error), lists that use it are now left unchanged for that refresh instead of being emptied, and the refresh shows as failed ([External Lists](../user-guide/external-lists.md#how-it-works), [#555](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/555)).
- The page shown to users without access to the user page no longer breaks the Jellyfin layout.


## v12.0.4.1-rc

*2026-10-12 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.4.1-rc)*

**Features**

- **Bumpers per break**: a break can now play up to 10 bumpers back to back. The new **Take turns between bumper rule groups** option gives each bumper rule group its own pool, so every break can follow a pattern such as ident, commercial, ident. With take turns on, Bumpers per break must be at least the number of bumper rule groups ([Bumpers](../user-guide/bumpers.md#multi-bumper-breaks), [#542](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/542)).
- **Missing items** (admin page): see which entries of a list's external lists are not in your library, with their position, title, type and IDs, and download them as CSV. It uses each external list as it was last fetched, so refresh the list first ([External lists](../user-guide/external-lists.md#missing-items), [#544](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/544)).
- **Is Favorite** has a new parent favorite option, to match items whose album, season, series or folder is a favorite — for example every track on the albums you have favorited ([Fields](../user-guide/fields-and-operators.md#parent-favorite-options), [#535](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/535)).

**Bug Fixes**

- **Security:** smart playlists and user-owned smart collections could include items from libraries the user has no access to. Lists now only contain items from libraries the user can see.
- **External List Order** could sort by positions from other playlists' external lists when several lists refreshed together, such as with Refresh All ([#543](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/543)).
- **Resolution** rules could skip a movie whose alternate version has a higher resolution than its main version ([#546](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/546)).
- During a refresh of several lists, a list with a **Library Name** rule and a list without one could share the same item pool, so one could show missing (virtual) items or the other could miss them.
- Scheduled playlist refreshes now run through the same refresh queue as every other refresh ([#539](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/539)).
- An all-users playlist with a rule tied to one user (for example Is Favorite for user B) now refreshes every user's copy when that user's data changes, not only that user's own copy.
- Per-group **Max Items** and **Rule Group Order** no longer drop or misplace episodes added through a Collections rule's *include episodes within series* option.

**Improvements**

- Cover images now use the image library built into Jellyfin. **Manual installs:** delete `SixLabors.ImageSharp.dll` from the plugin folder; repository installs are not affected. Uploaded GIF, BMP and TIFF covers are no longer badged or cropped, and an animated WebP keeps only its first frame while the badge is on.
- The refresh status API no longer returns `batchCurrentIndex` and `batchTotalCount`; they were always empty.


## v12.0.0.21-rc

*2026-09-08 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.21-rc)*

**Bug Fixes**

- Updated for the final Jellyfin 12.0.0 release. Jellyfin changed one of its internal interfaces between its release candidates and the finished release, so this is the first build of the plugin compiled against the final one.
- List names can contain `:`, `*`, `?`, `<`, `>`, `|`, `"`, `/` and `\` again. Names like *Marvel: Phase One* were rejected outright on the premise that a list name becomes a file name, which it never does here — the plugin stores lists by ID, and Jellyfin itself already rewrites the name when it builds the collection or playlist folder, keeping the original as the display name. Only two names are still refused: one made up entirely of characters Jellyfin strips (`***`), and a bare `.` or `..` ([#514](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/514)).
- Lists whose names already contained one of those characters — created before the rule was applied to the admin page, or restored from a backup — could not be saved at all, even when only a rule was edited. They save normally again.
- **Saving a list now reports why it failed.** A rejected update showed no message whatsoever: a bug in the error handler threw before the notification was reached, so the save simply appeared to do nothing. Converting lists between playlist and collection was similarly silent, in both the single and bulk actions, and now shows the server's reason.
- A failed update no longer discards the edits in the form. The form was being reloaded from the saved copy, wiping out whatever had just been typed; it now stays as-is so the change can be corrected and resubmitted.
- List names are escaped in the notifications that show them, so a name containing HTML can no longer affect the page.
- Two smart collections whose names differ only in the characters Jellyfin rewrites — *Marvel: Phase One* and *Marvel? Phase One* — can no longer be created. Both names become the same folder, so Jellyfin quietly gave the two lists **one shared collection**: each refresh renamed it and took it over from the other, with nothing reported in either list. Naming a collection so that it would collide with an existing one is now refused up front, and the message names the collection it clashes with ([#515](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/515)).
- **Deleting a list right after editing it no longer brings it back.** Saving a change queues a refresh, and a delete arriving before that refresh ran did not stop it: the refresh rebuilt the list from the copy captured when it was queued, restoring its folder, its images and its stored configuration, so the deleted list reappeared in the list view ([#515](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/518)).
- Converting a playlist into a collection is now refused when the resulting collection would share a folder with an existing one. Conversion previously skipped the duplicate-name check entirely, so it could produce the shared-collection state described above; the playlist is left untouched when the conversion is refused.


## v12.0.0.20-rc

*2026-08-26 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.20-rc)*

**Features**

- New **Group results into collections** toggle for smart collections. Every matched item that sits in a Jellyfin collection is replaced by that collection, turning an item search into a collection of collections — "every collection holding a highly-rated action movie" instead of the movies themselves. Items that aren't in any collection are kept as-is, duplicates collapse into one entry, and grouping runs before sorting and Max Items so the limit counts collections ([Media types](../user-guide/media-types.md#group-into-collections)).

**Bug Fixes**

- Creating a smart **collection** with the **Collection** or **Playlist** media type from the user configuration page failed with *"media type is not supported for playlists"*. The user page sends every new list in the playlist shape and only converts it afterwards, so the check saw a playlist no matter what the list type was set to.
- Smart collections no longer inherit the server-wide **Default Max Playtime**. Max Playtime applies to playlists only and its input is hidden for collections, but the default was written into every new list and sent anyway — so an admin with a non-zero default got collections quietly truncated by a limit their form never showed. Existing collections carrying a leaked value have it cleared on load, and **Convert to Collection** no longer carries the playlist's limit across.


## v12.0.0.19-rc

*2026-08-24 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.19-rc)*

**Features**

- New **Play Count (all users)** and **Last Played (all users)** sort options. Play Count (all users) adds up every server user's play count; Last Played (all users) takes the most recent date any of them played the item. Useful for "most popular in this household" lists, where the owner-scoped sorts only see one person's viewing ([Sorting](../user-guide/sorting-and-limits.md#play-count-all-users)).

**Bug Fixes**

- Series, seasons and albums now resolve their episodes/tracks whenever a playback sort needs them. Previously **Play Count (owner)**, **Last Played (owner)** and **Least Recently Watched Round Robin** only aggregated a container's children if some unrelated rule on the list happened to have loaded them first; otherwise the container fell back to its own (usually empty) playback row and sorted as never-played.
- A series, season or album that gains or loses an item while lists are refreshing no longer sorts from its old contents. The cached child list is now dropped as soon as the library reports the change, instead of surviving until the whole refresh queue drains — which previously meant even the refresh triggered *by* that change could still see the stale list.
- A fully watched series is no longer reported as **In Progress**, which could place it on the wrong side of a **Playback Status** rule.


## v12.0.0.18-rc

*2026-08-24 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.18-rc)*

**Features**

- New **Collection** and **Playlist** media types for smart collections: build collections *of* collections or playlists, filtered by any rule, and mix them freely with the other media types (see [Media Types](../user-guide/media-types.md#container-media-types)). A new list-level toggle — **"Match collections/playlists by the items inside them"** — chooses what the rules check. Off (default): the collection/playlist's own metadata (name, genres, studios, year, parental rating). On: the items inside it — a collection is included when at least one of its items passes all rules in a rule group, so `Actors contains "Arnold Schwarzenegger" AND Production Year less than 1990` finds exactly the collections containing a pre-1990 Arnold movie. Replaces the per-rule **"Include collections only"** / **"Include playlist only"** checkboxes, whose sibling rules could only see the little metadata a collection carries itself (follow-up to [#479](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/479)).
- Smart collections now aggregate **genres, studios, parental rating and total runtime** from their members, like smart playlists already did. They now display this metadata in the Jellyfin UI, and other smart lists' rules on those fields can match them.

**Bug Fixes**

- **Similar To now belongs to its rule block** instead of silently filtering the whole list. Previously a Similar To rule acted as a hidden extra condition on *every* block: `[Similar To "Predator"]` in one block and `[Genre is Drama]` in another returned only dramas that also happened to resemble Predator — usually an empty list. Each block now stands on its own, so that list returns movies similar to Predator *plus* all dramas, as the OR blocks suggest ([Similar To](../user-guide/fields-and-operators.md#similar-to)).
- A rule block containing only a **Similar To** rule no longer produces an empty list when that block has a **"Max Items for this OR block"** limit or the list sorts by **Rule Block Order**. The block's matches were never assigned to a block, so the per-block limiter discarded every one of them.

**Existing lists may change**

- Because Similar To no longer filters the whole list, lists combining a Similar To rule with *other* rule blocks may gain items: the other blocks' matches are no longer discarded for being insufficiently similar, and a Similar To-only block now contributes its own matches. Lists with several Similar To rules in *different* blocks now score each block against its own reference items instead of one blended pool. Lists whose Similar To rules all sit in a single block (the common case) are unchanged.
- Lists using the old include-only checkboxes are migrated automatically. Lists whose every rule group had the checkbox (the common case) keep their membership: the include-only rule becomes a **Name** rule against the collection/playlist and the matching media type is selected. Lists that *mixed* include-only rule groups with normal item rule groups may change contents, because rule groups now apply to every selected media type — an item group can now also match collections, and the rewritten Name rule also applies to items. One exception applies to any list: include-only rules using a negative operator (**not equals** / **not contains** / **is not in**) previously matched nothing at all; after migration they evaluate normally, so such lists may gain members.
- Because smart collections now carry aggregated genres/studios/runtime, other lists with rules on those fields may start matching them.


## v12.0.0.17-rc

*2026-08-17 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.17-rc)*

**Features**

- New **User Rating** rule field: filter on the rating a user has given items.

**Improvements**

- Big performance boost for expensive rules. **People** fields (Director, Actors, Writers, ...), **Series Name**, **Resolution**, **Audio/Subtitle Languages**, **Next Unwatched**, **Last Episode Air Date** and parent **Tags/Genres/Studios** rules now ask the database for matching items up front instead of inspecting every library item one by one. A Director rule that took 20+ minutes on a large library now finishes in seconds ([#501](https://github.com/jyourstone/jellyfin-smartlists-plugin/discussions/501)).
- A **Framerate** rule no longer re-reads media stream data that other rules already loaded during the same refresh.

**Bug Fixes**

- Smart collections no longer see themselves when a rule checks **Collection name**. A collection whose own name matched its rule — easy with the default `[Smart]` suffix — flipped between full and empty on every refresh ([#499](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/499)).
- A list is now recognised by identity rather than by name, so a separate collection or playlist that merely shares the name is matched normally, and renaming the Jellyfin list does not break the exclusion.
- Fixed **Collection name** and **Playlist name** rules returning wrong results when several lists were refreshed in one batch: the first list's self-exclusion leaked into the lists refreshed after it.
- Lists that depend on another smart list's contents no longer lag a refresh behind when several lists refresh together.

**Existing lists may change**

- Collections with a **Collection name** rule matching their own name will settle on the correct contents instead of alternating. Lists affected by the batch-refresh problem may gain items they were previously missing.


## v12.0.0.16-rc

*2026-08-15 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.16-rc)*

**Improvements**

- Rules that check parent tags, studios or genres now look at **every** level above an item — season, series, album, artist folder, the folders they sit in, and the library itself — instead of stopping at the parent series or album. A tag set on a season or on a whole library now applies to everything inside it. The option is also no longer limited to episodes and music, so it works for movies and every other media type ([#495](https://github.com/jyourstone/jellyfin-smartlists-plugin/issues/495)).
- Library-level tags, studios and genres are now also found for symlinked and plugin-created libraries.

**Existing lists may change**

- Lists that already had "also check parent" enabled will change contents on their first refresh, because more levels now count. Rules that look for a match (equals, contains, is in) will match **more** items. Rules that exclude (not equals, not contains, is not in) will match **fewer**.
- Music lists are the most visible case: values from the artist folder and the library now count alongside the album.
## v12.0.0.15-rc

*2026-08-14 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.15-rc)*

**Features**

- New external list provider: Scrob
- New integration API so other tools can create and manage smart lists

**Bug Fixes**

- Titles containing numbers now sort in the expected order - "Season 2" before "Season 10" instead of after it. Affects music tracks and episodes sorted by Name, and round robin group order. Works with non-Latin digits too.
- The Resolution sort option did nothing and quietly left lists sorted by name
- Some sorts produced a different order depending on how many sort options you had configured
- Episodes came back unordered when Season/Episode was combined with another sort
- Lists sorted by Play Count ordered equally-played items inconsistently
- A series showed a play count of 0 even when all of its episodes were watched
- "Last Played is <date>" matched nothing unless playback happened exactly at midnight UTC
- A complex regex rule could tie up a CPU core for an entire refresh
- Saving the User-Agent setting could overwrite another setting saved at the same moment
- External lists from Scrob with no items are now handled cleanly

## v12.0.0.14-rc

*2026-08-13 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.14-rc)*

**Features**

- New User-Agent setting for external lists: choose Default, Auto Clone, Clone, or a custom value if a list provider starts blocking requests (Settings > External Lists)
- New default media types setting: pre-select which media types new smart lists start with (Settings > Default Settings)

**Bug Fixes**

- Rule groups mixing collection/playlist rules with other rules now correctly apply AND logic
- Per-group limits no longer drop items from include-only collection/playlist rules
- Nested collections shared by several rule groups now count toward every matching group

## v12.0.0.13-rc

*2026-08-08 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.13-rc)*

**Features**

- New option for Release Date and Last Episode Air Date rules: include items whose date is missing from metadata, so brand-new episodes show up in "newer than" lists even before their release date arrives

**Bug Fixes**

- Items with an unknown release date no longer incorrectly match "before", "older than" and "not equals" date rules (they previously counted as released in 1970)

## v12.0.0.12-rc

*2026-08-05 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.12-rc)*

**Bug Fixes**

- Fixed the configuration pages loading blank when Jellyfin is served through Cloudflare with Rocket Loader enabled
- Trakt now explains that a "Forbidden" error means a rejected or missing client ID, instead of showing a raw status that looked like a problem with the list's privacy setting

## v12.0.0.11-rc

*2026-07-31 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.11-rc)*

**Bug Fixes**

- Fixed IMDb lists, charts and awards failing to load with a "Forbidden" error after a change on IMDb's side

## v12.0.0.10-rc

*2026-07-28 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.10-rc)*

**Features**

- New setting to control whether newly created lists hide themselves when empty

**Bug Fixes**

- Fixed the configuration page loading blank when Jellyfin runs behind a reverse proxy using the recommended Nginx security headers

## v12.0.0.9-rc

*2026-07-23 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.9-rc)*

**Features**

- List templates: one-click starting points on the Create tab

**Improvements**

- External music lists now add one library item per matched track, with more accurate MusicBrainz-based matching

**Bug Fixes**

- Playlists again show total duration, genres, studios and parental rating (broken since the cover badge update)

## v12.0.0.8-rc

*2026-07-22 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.8-rc)*

**Features**

- New external list provider: ListenBrainz. Build smart music playlists from any public ListenBrainz playlist, or from auto-updating recommendation feeds like Weekly Jams. Tracks are matched by MusicBrainz tags, with title + artist fallback for untagged libraries. An optional user token enables private playlists.

**Bug Fixes**

- Fixed the "All Users" checkbox showing the wrong state when editing or cloning a playlist, which could silently change which users a playlist applies to on save.

## v12.0.0.7-rc

*2026-07-17 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.7-rc)*

**Improvements**

- Crossover episodes airing on the same day now play in the order of each show's Sort Title, so you can control the order within a crossover night by editing the Sort Title on the series
- The weekly cleanup task now also removes leftover Jellyfin playlists and collections whose smart list configuration no longer exists

## v12.0.0.6-rc

*2026-07-15 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.6-rc)*

**Features**

- Smart list badge: playlist and collection covers created by the plugin now show a smart list badge, with a new admin setting to turn it off ("Cover Images" section). Playlist covers are generated by the plugin and crop cleanly to Jellyfin's tiles.
- Least Recently Watched Round Robin holds a collection at the front of the rotation while you are mid-way through a crossover air block - watching part 1 of a crossover night no longer pushes parts 2 and 3 to the bottom of the playlist.

**Improvements**

- Only fully watched episodes advance the Least Recently Watched rotation - stopping half-way through an episode no longer sends the show to the back.

## v12.0.0.5-rc

*2026-07-14 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.5-rc)*

**Bug Fixes**

- Fixed smart collections disappearing when the TMDbBoxSets plugin is installed. Jellyfin's metadata matching could tag smart collections with an incorrect TMDB ID, causing TMDbBoxSets to delete them as orphaned. Smart collections are now locked against metadata matching, and already-affected collections heal automatically on their next refresh.
- Fixed "Error in metadata saver" errors caused by multiple refreshes writing collection metadata at the same time.

## v12.0.0.4-rc

*2026-07-14 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.4-rc)*

**Features**

- Crossover air blocks for Round Robin with collection grouping: episodes from different shows that aired close together (same-night crossovers, franchise weeks) now play back-to-back instead of a full rotation apart
- New "Air Window (days)" setting on the sort controls how close together episodes must have aired (default 3 days, 0 = same day only)

## v12.0.0.3-rc

*2026-07-13 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.3-rc)*

**Features**

- New "Hide when empty" option: hides a playlist or collection while its rules match no items, and brings it back automatically once items match again
- Round Robin sorting can now group by Collection and control the order of items within each group

**Bug Fixes**

- Fixed duplicate smart playlists and collections that could appear after failed deletions; leftover orphans are now detected and cleaned up automatically

## v12.0.0.2-rc

*2026-07-11 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.2-rc)*

**New Features**

- Added a new random group selection feature ([#437](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/437))
- Added Shuffled Round Robin sorting and Bumpers ([#438](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/438))
- Added Least Recently Watched Round Robin sort ([#441](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/441))
**Other Changes**

- SmartLists no longer does unconditional metadata saves just to re-set the same collection name/display order ([#436](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/436))
- Added "More options" collapsable section when creating/editing lists. ([#442](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/442))
- Added search and section groups to the Sort By dropdown ([#443](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/443))

## v12.0.0.1-rc

*2026-06-28 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.1-rc)*

**Bug Fixes**

- Improved image handling to prevent conflicts between jpg and jpeg ([#428](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/428))

## v12.0.0.0-rc

*2026-06-23 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v12.0.0.0-rc)*

**New Features**

- Added support for Jellyfin 12.0-rc1 ([#426](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/426))

## v10.11.24.102-rc

*2026-04-01 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.24.102-rc)*

**New Features**

- Added Random Round Robin sorting option ([#350](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/350))

## v10.11.24.101-rc

*2026-03-31 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.24.101-rc)*

**New Features**

- Added new Series Status field ([#349](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/349))

## v10.11.24.100-rc

*2026-03-30 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.24.100-rc)*

**New Features**

- Added support for Series Season media type for collections ([#344](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/344))
- Add Round Robin sorting feature ([#346](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/346))
**Other Changes**

- Create configuration directory for logging.json ([#345](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/345))

**New Contributors**

- @adripo made their first contribution in [#345](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/345)

## v10.11.22.103-rc

*2026-02-27 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.22.103-rc)*

**Bug Fixes**

- Fixed an issue when using multiple external lists ([#318](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/318))

## v10.11.22.102-rc

*2026-02-26 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.22.102-rc)*

**New Features**

- Added Letterboxd support for external lists and optimized fetching logic ([#316](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/316))
**Other Changes**

- Modified sorting precision for DateCreated ([#315](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/315))

## v10.11.22.101-rc

*2026-02-22 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.22.101-rc)*

**New Features**

- Added support for configuring Sort Title and Overview. ([#312](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/312))

## v10.11.22.100-rc

*2026-02-22 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.22.100-rc)*

**New Features**

- Added support for 'Music Album' media type in Collections ([#309](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/309))

## v10.11.21.102-rc

*2026-02-18 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.21.102-rc)*

**New Features**

- Added Last Episode Air Date sorting option ([#306](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/306))
**Bug Fixes**

- The equal/not equal operators now work properly with list fields, such as Studios. ([#304](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/304))

## v10.11.21.101-rc

*2026-02-13 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.21.101-rc)*

**New Features**

- Added support for sorting by External List Order ([#298](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/298))
- Added support for including extras ([#300](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/300))

## v10.11.21.100-rc

*2026-02-11 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.21.100-rc)*

**New Features**

- Added support for grabbing external lists from MDBList, IMDb, Trakt, and TMDB ([#296](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/296))
**Other Changes**

- Improved music collection cover generation ([#292](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/292))

## v10.11.20.102-rc

*2026-01-28 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.20.102-rc)*

**New Features**

- Added support for automated backups in settings ([#288](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/288))

## v10.11.20.101-rc

*2026-01-27 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.20.101-rc)*

**New Features**

- You can now bulk convert playlists/collections ([#285](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/285))

## v10.11.20.100-rc

*2026-01-26 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.20.100-rc)*

**New Features**

- Added new 'Library Name' field ([#277](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/277))
**Other Changes**

- Refactored field definitions and extraction logic ([#278](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/278))
- Refactored rule field extraction to increase performance ([#279](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/279))
- Minor UX fixes ([#282](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/282))

## v10.11.16.105-rc

*2026-01-21 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.16.105-rc)*

**New Features**

- Added support for uploading images ([#268](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/268))
- Support nested collection searches with customizable search depth property ([#272](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/272))
- Added support for custom rating, subtitle languages, and last episode air date. ([#273](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/273))
**Other Changes**

- Changed file storage structure ([#270](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/270))

## v10.11.16.104-rc

*2026-01-18 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.16.104-rc)*

**New Features**

- Added support for sorting collections by aggregated child item values in collections/playlists ([#266](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/266))

## v10.11.16.103-rc

*2026-01-17 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.16.103-rc)*

**Other Changes**

- Changed styling for compability with other Jellyfin themes ([#265](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/265))

## v10.11.16.102-rc

*2026-01-16 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.16.102-rc)*

**Bug Fixes**

- Fixed an issue with clone logic ([#264](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/264))

## v10.11.16.101-rc

*2026-01-12 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.16.101-rc)*

**Bug Fixes**

- Fixed an issue where the new user config page would not load properly in some cases. ([#258](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/258))
**Other Changes**

- Prevent refresh of disabled lists ([#259](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/259))

## v10.11.16.100-rc

*2026-01-12 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.16.100-rc)*

**New Features**

- Users can now create and manage their own smart lists (requires the plugins 'File Transformation' and 'Plugin Pages'). Read more in the documentation: https://jellyfin-smartlists-plugin.dinsten.se/getting-started/quick-start/ ([#257](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/257))

## v10.11.15.101-rc

*2026-01-06 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.15.101-rc)*

**Other Changes**

- Removed interleaved sorting and fixed some issues with rule group sorting ([#253](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/253))

## v10.11.15.100-rc

*2026-01-04 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.15.100-rc)*

**New Features**

- You can now sort by rule groups (including interleaved sorting) ([#251](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/251))

## v10.11.10.101-rc

*2025-11-25 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.10.101-rc)*

**Bug Fixes**

- Fixed an issue where lists wouldn't update automatically when a media item was marked as unwatched. ([#217](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/217))

## v10.11.10.100-rc

*2025-11-25 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.10.100-rc)*

**New Features**

- Added support for multiple playlist users. ([#214](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/214))
- Added support for choosing only Audio Languages marked as default ([#215](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/215))
**Bug Fixes**

- Fixed issue where user names could show up twice in the list filters. ([#211](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/211))
**Other Changes**

- Added a multi-select dropdown for media types. ([#216](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/216))

## v10.11.9.104-rc

*2025-11-23 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.9.104-rc)*

**Bug Fixes**

- Fixed an issue where the status page wouldn't load properly in some cases ([#205](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/205))
- Fixed an issue where you could not leave Suffix Text blank. ([#207](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/207))

## v10.11.9.103-rc

*2025-11-20 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.9.103-rc)*

**New Features**

- Added weekday operator support for date fields ([#202](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/202))
- Added support for bulk refreshing lists ([#204](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/204))
**Other Changes**

- Minor UI improvements ([#203](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/203))

## v10.11.9.102-rc

*2025-11-19 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.9.102-rc)*

**Bug Fixes**

- Fixed issue where Collections would not get properly deleted ([#197](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/197))
- Fixed issues when sorting by series name and episode name ([#199](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/199))
**Other Changes**

- Implemented a new queue system along with a new cache system for increased performance when multiple lists are refreshed ([#196](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/196))
- Sorting by name and series name now sorts by SortTitle metadata first ([#198](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/198))

## v10.11.9.101-rc

*2025-11-18 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.9.101-rc)*

**New Features**

- Notification message changes ([#193](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/193))
**Other Changes**

- Fixed formatting for JellyfinPlaylistId ([#194](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/194))

## v10.11.9.100-rc

*2025-11-17 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.9.100-rc)*

**Major update with support for Collections!**

- Name changed from SmartPlaylist to **SmartLists**
- The entire codebase has been **refactored**
- Support for **Collections** has been added.
- A **status page** has been added
- And **many** other backend changes

**Breaking changes**

- Migration logic from older versions has been removed, you must be running **Jellyfin 10.11.2.0** and have **refreshed all playlists** prior to updating — skipping this may result in broken playlists.
- The legacy Jellyfin tasks have been removed. Make sure no playlists are using these, and if so, set a custom schedule for them instead.

If you find any bugs, please report them here: https://github.com/jyourstone/jellyfin-smartlists-plugin/issues

## v10.11.1.101-rc

*2025-11-10 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.1.101-rc)*

**Other Changes**

- Improved performance by using parallel processing for more fields. ([#183](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/183))

## v10.11.1.100-rc

*2025-11-09 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.1.100-rc)*

**New Features**

- Added support for multiple sorting options. Added Episode and Season as sorting options. ([#175](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/175))
- Add sorting options for Last Played, Runtime, Series Name, Album Name and Artist. ([#180](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/180))
- The rule fields Studios and Genres can now search parent series for episodes. ([#181](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/181))
**Bug Fixes**

- Fixed a bug where the UI would incorrectly always show "Sunday" for weekly schedules. ([#179](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/179))
**Other Changes**

- Only show sort options related to the media type(s) selected. ([#177](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/177))

## v10.11.0.102-rc

*2025-11-03 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.0.102-rc)*

**New Features**

- Added conditional rule field visibility logic, only displaying the rule fields related to the chosen media type. ([#167](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/167))
- Added support for all Jellyfin people fields. ([#168](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/168))

## v10.11.0.101-rc

*2025-10-29 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.0.101-rc)*

_No release notes were recorded for this version._

## v10.11.0.100-rc

*2025-10-28 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.0.100-rc)*

**New Features**

- You can now add multiple schedules. ([#155](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/155))
- Added rule field support for: Actors, Directors, Producers, Writers, Guest Stars ([#157](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/157))
- You can now choose which metadata properties to include when selecting the 'Similar To' rule field. ([#158](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/158))
- Added support for the following audio metadata: Bitrate, Sample Rate, Bit Depth, Codec, Channels. ([#160](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/160))
**Bug Fixes**

- Fixed issue where equals/not equals operators were missing for some rule fields. ([#148](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/148))
**Other Changes**

- Simplified and optimized the AutoRefresh setting logic ([#161](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/161))

## v10.11.0.0-rc8

*2025-10-10 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.11.0.0-rc8)*

**New Features**

- Added a link to the Jellyfin playlist in the properties table. ([#137](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/137))
- Use parallel scans under specific conditions, added "Parallel Concurrency Limit" setting. ([#140](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/140))

## v10.10.10.0-rc8

*2025-10-06 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.10.0-rc8)*

**New Features**

- Sorting by name now takes into account if the name begins with numbers and sorts them properly. ([#133](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/133))
- Added playlist statistics ([#134](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/134))

## v10.10.10.0-rc7

*2025-10-02 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.10.0-rc7)*

**New Features**

- Added option to ignore leading article 'The' when sorting by name ([#127](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/127))
- You can now choose to include tags from parent Series for episodes. ([#130](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/130))

## v10.10.10.0-rc6

*2025-09-30 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.10.0-rc6)*

_No release notes were recorded for this version._

## v10.10.10.0-rc5

*2025-09-29 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.10.0-rc5)*

**Other Changes**

- Implement time buffer checks for playlist refresh scheduling ([#125](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/125))

## v10.10.10.0-rc4

*2025-09-28 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.10.0-rc4)*

**New Features**

- Added "hours" option to the Newer Than/Older than operators and allow zero as value. ([#123](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/123))
**Other Changes**

- Removed 'Series' media type due to Jellyfin limitations ([#120](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/120))

## v10.10.10.0-rc3

*2025-09-10 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.10.0-rc3)*

**Bug Fixes**

- Some minor UI fixes and tweaks ([#115](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/115))
**Other Changes**

- Various minor fixes and tweaks. ([#117](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/117))

## v10.10.10.0-rc2

*2025-09-08 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.10.0-rc2)*

**New Features**

- Major improvements to the 'Manage Playlists' page (filter, bulk select, clone playlists, etc). ([#113](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/113))
**Bug Fixes**

- Fixed issue where the scheduled time for refresh would show wrong in the UI ([#111](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/111))

## v10.10.10.0-rc1

*2025-09-06 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.10.0-rc1)*

**New Features**

- Added option to update playlists automatically based on library updates. ([#98](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/98))
- You can now set individual playlist refresh schedules ([#103](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/103))
- You can now sort by play count. ([#106](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/106))
**Other Changes**

- Separated "Refresh All Playlists" logic from Jellyfin tasks. ([#105](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/105))
- Minor sorting UI changes. ([#107](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/107))
- Styling adjustments ([#108](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/108))

## v10.10.6.1-rc4

*2025-08-20 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.6.1-rc4)*

**New Features**

- Improvements to release date sorting ([#77](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/77))
**Other Changes**

- Code optimizations ([#78](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/78))

## v10.10.6.1-rc3

*2025-08-19 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.6.1-rc3)*

_No release notes were recorded for this version._

## v10.10.6.1-rc2

*2025-08-19 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.6.1-rc2)*

_No release notes were recorded for this version._

## v10.10.6.1-rc

*2025-08-18 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v10.10.6.1-rc)*

**New Features**

- You can now include individual episodes from series within the Collections rule field ([#74](https://github.com/jyourstone/jellyfin-smartlists-plugin/pull/74))

## v2.2.0

*2025-07-04 · [release notes](https://github.com/jyourstone/jellyfin-smartlists-plugin/releases/tag/v2.2.0)*

Jellyfin 10.11 support and new features:

- You can now choose and mix AND/OR logic when creating rules
- Option to select media type first to go well in hand with the new rules logic
- Added flexible deletion options (config only vs config + playlist)
- Works with Jellyfin 10.11.0.0-rc2
