# Jellyfin Smart Lists Plugin

A Jellyfin plugin that creates dynamic playlists and collections based on user-defined rules (genres, ratings, years, etc.) with automatic refresh capabilities.

## Development Commands

```bash
# Build + restart local Jellyfin Docker container (from /dev directory)
./build-local.sh                        # builds for Jellyfin 12 (net10.0)

# View logs
docker logs jellyfin 2>&1 | grep -i "Smart"
# or
tail -f dev/jellyfin-data/config/log/log_*.log | grep "Smart"

# Run the test suite
dotnet test Jellyfin.Plugin.SmartLists.Tests/Jellyfin.Plugin.SmartLists.Tests.csproj

# Run the config page (JS) tests and the template validator
node --test "Jellyfin.Plugin.SmartLists.Tests/Js/*.test.js"
node dev/validate-templates.js
```

The project targets `net10.0` (Jellyfin 12). The build treats all warnings as errors with `AnalysisMode=Recommended` — CA analyzer warnings (e.g. CA1822 make-static, CA1305 locale) fail the build.

### Tests

Unit tests live in `Jellyfin.Plugin.SmartLists.Tests` (xunit, ~3,200 tests, about two seconds). They cover the query engine (operators, field extraction from real Jellyfin entity objects, prefilter resolvers, `FieldRegistry` invariants), the filtering pipeline in `SmartList.cs`, the sort implementations in `Core/Orders/`, the external-list providers, the list controllers, the refresh queue's bookkeeping, the stores, cleanup, backup and `Utilities/`. None of it needs a running Jellyfin. There is no mocking library: Jellyfin's services are hand-rolled `DispatchProxy` fakes under `Support/` that throw on any member a test did not stub on purpose.

- `Support/TestItems.cs` — factories for real entity objects, and the process-wide `TestLibraryManager` (keyed by GUID, because test classes run in parallel).
- `Support/ControllerHarness.cs` — builds the controllers over the real stores, image service and refresh queue in a temp folder.
- `Support/StubHttp.cs` — fake HTTP for the list providers; provider tests never call the real services.
- `Contracts/` — structural guards: controller authorization, upload binding, `FieldRegistry` against the field arrays in `config-core.js`, the config script rules, embedded pages.

The config page scripts have their own tests in `Jellyfin.Plugin.SmartLists.Tests/Js/` (plain `node:test`, no npm packages). The shipped `config-*.js` files are loaded into a vm context in page order, and the form-to-JSON collectors, formatters, filters and escaping are checked; code that builds DOM is not covered. `dev/validate-templates.js` validates the built-in list templates.

The `CollageBuilder` tests run real SkiaSharp, so the test project carries its own SkiaSharp runtime packages (including the Linux native library for CI) — the plugin's reference is compile-only.

The test project targets `net10.0`, same as the plugin. Warnings-as-errors and analyzers are deliberately relaxed in the test project, since tests do things production code must not.

Tests do **not** cover what only Jellyfin itself can do — creating playlists and collections, covers, library events and schedules firing, or the config pages in a browser. Verify those by building and exercising the plugin against the local Jellyfin instance (<http://localhost:8096>); the `/verify` skill drives that flow.

CI (`.github/workflows/ci.yml`) builds the plugin, runs both test suites and the template validator, and writes a per-area coverage table to the job summary (informational, no threshold), on every pull request and on pushes to `main` and `10.11-release`.

## Project Structure

```text
Jellyfin.Plugin.SmartLists/
├── Core/                    # Business logic
│   ├── Constants/           # MediaTypes, Operators, ResolutionTypes, AspectRatioTypes, ProviderKeys
│   ├── Enums/               # SmartListType, RuleLogic, AutoRefreshMode, etc.
│   ├── Models/              # DTOs: SmartListDto, SmartPlaylistDto, SmartCollectionDto
│   ├── Orders/              # 25+ sort implementations (NameOrder, RandomOrder, etc.)
│   ├── QueryEngine/         # Rule evaluation: Engine, Expression, Factory, Operand, FieldRegistry
│   └── SmartList.cs         # Main filtering logic
├── Api/Controllers/         # SmartListController, UserSmartListController
├── Services/
│   ├── Abstractions/        # ISmartListService, ISmartListStore
│   ├── Playlists/           # PlaylistService, PlaylistStore
│   ├── Collections/         # CollectionService, CollectionStore
│   ├── ExternalList/        # External list providers: MDBList, IMDb, Trakt, TMDB
│   ├── Users/               # User resolution/lookup services
│   └── Shared/              # AutoRefreshService, RefreshQueueService, etc.
├── Configuration/           # Two HTML pages + shared config-*.js modules
│   ├── config.html          # Admin configuration page
│   └── user-playlists.html  # User configuration page
└── Utilities/               # DtoMapper, InputValidator, LibraryManagerHelper, etc.
```

## Key Principles

### DRY (Don't Repeat Yourself)
Extract duplicated code into helpers. Check `Utilities/` and existing helpers before creating new functionality.

### Thread Safety
List item processing is sequential (enforced by `SemaphoreSlim(1,1)` in `RefreshQueueService`), but background task scheduling and cache access use concurrent collections (`ConcurrentDictionary`, `ConcurrentQueue`). Use thread-safe collections for shared caches accessed across the background refresh task and API layer.

### Two-Phase Filtering
Expensive fields (People, AudioLanguages, Collections, etc.) use two-phase filtering in `SmartList.cs`:
1. Phase 1: Evaluate cheap rules first
2. Phase 2: Only extract expensive data for items passing Phase 1

Expensive fields are defined in `FieldRegistry.cs` via `ExtractionGroup` flags. Use `FieldRegistry.IsExpensiveField(fieldName)` to check if a field is expensive.

### Adding New Rule Fields
`FieldRegistry.cs` is the single source of truth for field definitions. Adding a new field requires updates in: `FieldRegistry.cs` (definition), `Operand.cs` (property), and `Factory.cs` (extraction logic). The field dropdown in the UI is populated from the API, but `config-core.js` has hardcoded `FIELD_TYPES` arrays (e.g., `STRING_FIELDS`, `LIST_FIELDS`, `NUMERIC_FIELDS`) that control which input controls and operators are shown. New fields must be added to the appropriate array in `config-core.js`.

## Critical Gotchas

### Sorting Architecture
Sorting uses `Order` classes in `Core/Orders/`. Each order must implement:
- `GetSortKey()` - Returns `IComparable` for multi-sort scenarios
- `OrderBy()` - Single-sort optimization path

**Multi-sort flow**: `ApplyMultipleOrders()` → `WrapOrdersWithChildAggregation()` → `ApplySortingCore()`

**Early return paths**: `FilterPlaylistItems()` has multiple early returns (e.g., when all rules use `IncludeCollectionOnly`). These must still apply sorting - check that `ApplyMultipleOrders()` is called before returning.

Adding new sort options requires updates in: `Core/Orders/`, `OrderFactory.cs`, `IsDescendingOrder()` in SmartList.cs, and frontend `config-sorts.js`.

### Jellyfin UI (config-*.js)
- **No ES6 template literals** - use string concatenation
- **Never use `is="emby-input"`** - causes htmlFor errors, use `class="emby-input"` instead
- Use `showNotification()` for user messages, not `Dashboard.alert()`
- **New JS files must be registered in TWO places**: `.csproj` (as `<EmbeddedResource>`) AND `Plugin.cs` (in `GetPages()` as `PluginPageInfo`)

### Multipart uploads break OpenAPI if bound wrong
Bind uploaded files as a bare `IFormFile` parameter — **never** `[FromForm] IFormFile`. MVC already
binds `IFormFile` from the multipart body, so the attribute is a runtime no-op, but it downgrades the
binding source to `BindingSource.Form`, which makes Swashbuckle throw and return **HTTP 500 for
`/api-docs/openapi.json` server-wide** — breaking API-doc generation for all of Jellyfin, not just this
plugin. Add `[Consumes("multipart/form-data")]` alongside so the schema declares the right shape.
`[FromForm]` on plain scalar parameters (e.g. `string imageType`) is fine.

### SkiaSharp comes from Jellyfin — never bundle it
Cover images (`Utilities/CollageBuilder.cs`, `CoverBadgeHelper.cs`) use SkiaSharp referenced compile-only
(`IncludeAssets="compile"`); at runtime the plugin binds to the copy Jellyfin ships. Never put `SkiaSharp.dll`
in the build output or the release zip. Keep the reference **at or below** the SkiaSharp of the lowest
Jellyfin the release `targetAbi` admits (12.0 → 3.119.4, per Jellyfin's own `Directory.Packages.props`): a
higher reference fails to load on that server, and Jellyfin then disables the whole plugin. Raise it only
together with the `targetAbi` floor (`TARGETS` in `release.yml`, `JELLYFIN_ABI` in `dev/build-local.sh`) and
the test project's SkiaSharp packages.

### Media Type Constants
Use `MediaTypes.Episode` instead of `"Episode"` - see `Core/Constants/MediaTypes.cs`.

### Manual Service Construction
`RefreshQueueService` creates `PlaylistService`/`CollectionService` via `new`, not DI. New constructor dependencies for those services must be threaded through `RefreshQueueService` manually.

## Versioning & Releases

Releases are triggered by pushing a git tag matching `v*` (see `.github/workflows/release.yml`).

### Cutting releases

Releases are tagged with the `/release` skill; the project-specific flow (branch lines, RC-in-Revision numbering, tag-message format) lives in `.claude/skills/release/SKILL.md` — the personal `/release` skill reads it as a reference document, since personal skills shadow same-named project skills. The workflow publishes the annotated tag message body (`%(contents:body)` — everything after the first line) as both the GitHub release body and the plugin-manifest changelog. Tags without an annotated message fall back to GitHub auto-generated notes (PR titles + labels per `.github/release.yml`).

### Version Format

Jellyfin plugins use .NET `System.Version` (`Major.Minor.Build.Revision` — four integers). Unlike SemVer, there are **no pre-release labels** (`-rc.1`, `-alpha`, etc.) and comparison is purely numeric left-to-right. The convention below encodes RC status into the four-part version instead:

- **Revision > 0** → Release Candidate (the revision number is the RC number)
- **Revision = 0** → Stable release

What each segment means:

- **Minor** bumps for a release with new features. **Build** bumps for a fixes-only release. **Major** only moves as a deliberate decision.
- **An RC is `X.Y.B.N`; its stable is `X.Y.(B+1).0`.** A new minor's RCs start at Build 0 (`12.2.0.1-rc`), so its first stable is `12.2.1.0`. A fixes-only RC sits on the current stable's Build (`12.2.2.0` → `12.2.2.1-rc` → `12.2.3.0`).

The `-rc` suffix on the git tag is only a workflow marker — it routes the build to the **unstable** manifest branch and marks the GitHub release as a prerelease. It is stripped before building (the .NET version is the four-part number).

### Tag Examples

| Git Tag | Manifest Version | Manifest Branch | Notes |
|---|---|---|---|
| `v12.2.0.1-rc` | `12.2.0.1` | unstable | First RC for the next minor |
| `v12.2.0.2-rc` | `12.2.0.2` | unstable | Second RC |
| `v12.2.1.0` | `12.2.1.0` | stable (main) | Stable for that minor |
| `v12.2.2.0` | `12.2.2.0` | stable (main) | Fixes-only release (no RC) |
| `v12.2.2.1-rc` | `12.2.2.1` | unstable | Fixes-only RC |
| `v12.2.3.0` | `12.2.3.0` | stable (main) | Its stable |

Ordering always holds: `12.2.0.1 < 12.2.0.2 < 12.2.1.0 < 12.2.2.0 < 12.2.2.1 < 12.2.3.0` — so RC users auto-update through RCs and into the final stable release. Never use Revision for a stable, and never tag `X.Y.0.0` after RCs at `X.Y.0.N`: it sorts below them, so RC users would never be offered it.

Until `v12.0.4.3-rc` every release bumped Build, features included (`v12.0.3.0` → RCs `v12.0.4.1-rc`…`v12.0.4.3-rc`). `v12.1.0.0` (2026-10-24) switched feature releases to Minor bumps; it is the one stable at Build 0, since no `12.1.0.x` RCs existed.

### Release Line — single `12.x` line (decided 2026-08-14)

**All version numbers are `v12.x.y.z`.** The old split scheme (RCs on `main`, `v10.11.X.0` stables on `10.11-release`) is **retired** — no routine stable releases are cut on the `10.11-release` branch. It is kept as history and as the escape hatch for a Jellyfin 10.11 hotfix (see the branch table below).

Releases now **ship forward to Jellyfin 12 only** — `TARGETS` in release.yml is `[{"abi":"12.0.0.0","framework":"net10.0"}]`, and each tag writes a single `targetAbi` entry to the manifest. The manifest branch (stable = main, unstable) is the release *channel*; git branches only anchor where tags are cut.

**Jellyfin 10.11 servers are not broken by this, but they stop receiving new releases.** Jellyfin offers every version whose `targetAbi` is at or below the running server, so a 10.11 server simply stays on `v12.0.1.0` — the last version published with a 10.11 build — and keeps working. `main` builds `net10.0` only; a 10.11 hotfix is still possible from `10.11-release`, which sits at `v12.0.1.0`, the last commit that carried the `net9.0` target. This replaces the old dual-ABI-per-tag scheme, which had two problems: `targetAbi` is a *minimum* supported version with no maximum, so two entries sharing one version number showed as duplicate rows in the plugin UI; and worse, a server running the 10.11 build that upgraded to Jellyfin 12 was stranded — Jellyfin compares version numbers only, and since the version hadn't changed it offered no update, while the installed net9.0 build could not load on Jellyfin 12, leaving the plugin stuck showing "Not supported" with no way out but a manual reinstall.

#### Branches

| Branch | Role |
|---|---|
| `main` | Trunk. All development lands here. **RCs are tagged here.** |
| `12-release` | Tracks the **last stable release**. Fast-forwarded to `main` at each stable. **Stables are tagged here.** The mkdocs Cloudflare Worker publishes from this branch, so the docs site shows released state rather than unreleased trunk. |
| `10.11-release` | Pinned at `v12.0.1.0` — the last commit that still built `net9.0`, and the last version 10.11 servers were offered. Outside the normal release flow — tag here **only** for a Jellyfin 10.11 hotfix, with `TARGETS` temporarily set to `[{"abi":"10.11.0.0","framework":"net9.0"}]` so the build targets `net9.0`. Never merge into. |

#### Cutting a release

- **RC** — on `main`: tag `v12.x.y.z-rc` → unstable manifest, GitHub prerelease. Revision *is* the RC number.
- **Stable** — fast-forward `12-release` up to `main`, then tag there:

  ```bash
  git checkout 12-release
  git fetch origin main
  git merge --ff-only origin/main   # origin/main, not local main — a stale local ref ships old code
  git push origin 12-release        # the docs Worker publishes from this branch
  git tag -a v12.Y.B.0 -m "..."     # see Version Format; Revision resets to 0
  ```

  `--ff-only` is deliberate: `12-release` must never carry commits of its own, or it stops being a pointer at a `main` commit and the next fast-forward fails. This is the key difference from `10.11-release`, which did carry its own commits and needed merging both ways.

Stables bump Minor (features) or Build (fixes only), per Version Format; Revision is reserved exclusively for RC numbers. Ordering holds across the whole line, so RC users now roll straight into stables — the old trade-off where a `10.11.X.0` stable sorted *below* the `12.x` RCs and was never offered to RC users is gone with the split.

Smoke testing the 10.11 ABI is no longer a routine pre-stable step, since 10.11 is no longer shipped by normal releases. 10.11 can't be smoke-tested from `main` any more (no `net9.0` target); when preparing a 10.11 hotfix, check out `10.11-release` and use that branch's own `build-local.sh` with `JELLYFIN_ABI=10.11.0`.

## When Making Changes


- Update the mkdocs `/docs/content/` when adding user-facing features. Put any examples in the example sections.
- **UI changes must update both HTML files**: `config.html` (admin) and `user-playlists.html` (user) - the JS modules are shared
- Form fields need updates in: HTML (both pages), JS (create/edit/display), and backend DTOs
- **Create-form fields and the "More options" fold**: required inputs must never
  be placed inside `#advanced-options-body` (collapsed `display:none` hides native
  validation). New advanced fields go under the matching sub-heading inside the fold
  (Limits / Bumpers / Automation / Sharing / Presentation); new core fields go above
  it. If a new advanced field has an unambiguous non-default state, add a signal for
  it in `syncAdvancedSection` (config-lists.js) so edit mode surfaces it as a chip
  and auto-expands.
