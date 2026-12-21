'use strict';
// Manage Lists: the sort orders, the search box and the filter dropdowns.
const test = require('node:test');
const assert = require('node:assert/strict');
const { loadSmartLists } = require('./support/load-config');
const { el, asJson } = require('./support/fake-dom');

const SL = loadSmartLists();

function names(lists) {
    return lists.map(function (l) { return l.Name; });
}

function sorted(lists, sortBy) {
    return names(SL.sortPlaylists(lists, sortBy));
}

// ===== sortPlaylists =====

test('sortPlaylists: no sort or no lists returns what it was given', function () {
    const lists = [{ Name: 'b' }, { Name: 'a' }];
    assert.equal(SL.sortPlaylists(lists, ''), lists);
    assert.equal(SL.sortPlaylists(lists, undefined), lists);
    assert.deepEqual(asJson(SL.sortPlaylists(null, 'name-asc')), []);
    assert.deepEqual(asJson(SL.sortPlaylists({ Name: 'a' }, 'name-asc')), []);
});

test('sortPlaylists: sorts a copy; an unknown sort keeps the order', function () {
    const lists = [{ Name: 'b' }, { Name: 'c' }, { Name: 'a' }];
    assert.deepEqual(sorted(lists, 'name-asc'), ['a', 'b', 'c']);
    assert.deepEqual(names(lists), ['b', 'c', 'a']);
    const copy = SL.sortPlaylists(lists, 'no-such-sort');
    assert.notEqual(copy, lists);
    assert.deepEqual(names(copy), ['b', 'c', 'a']);
});

test('sortPlaylists: name ignores case', function () {
    const lists = [{ Name: 'banana' }, { Name: 'Apple' }, { Name: 'cherry' }, {}];
    assert.deepEqual(sorted(lists, 'name-asc'), [undefined, 'Apple', 'banana', 'cherry']);
    assert.deepEqual(sorted(lists, 'name-desc'), ['cherry', 'banana', 'Apple', undefined]);
});

// Sort Title order (#566) matches the order Jellyfin shows the same playlists and collections in.
test('sortPlaylists: Sort Title uses the sort name Jellyfin generated', function () {
    const lists = [
        { Name: 'List 10', JellyfinSortName: 'list 0000000010' },
        { Name: 'Batman', JellyfinSortName: 'batman' },
        { Name: 'List 2', JellyfinSortName: 'list 0000000002' },
        { Name: 'The Abyss', JellyfinSortName: 'abyss' }
    ];
    assert.deepEqual(sorted(lists, 'sorttitle-asc'), ['The Abyss', 'Batman', 'List 2', 'List 10']);
});

test('sortPlaylists: Sort Title falls back to the trimmed Sort Title, then the Name, lowercased', function () {
    const lists = [
        { Name: 'Mango', SortTitle: '   ' },
        { Name: 'Zebra', SortTitle: ' Aardvark ' },
        { Name: 'kiwi' },
        { Name: 'Banana', SortTitle: 'Lemon', JellyfinSortName: 'cherry' }
    ];
    assert.deepEqual(sorted(lists, 'sorttitle-asc'), ['Zebra', 'Banana', 'kiwi', 'Mango']);
});

test('sortPlaylists: Sort Title compares code units, not locale order', function () {
    const lists = [{ Name: 'eclair', JellyfinSortName: 'éclair' }, { Name: 'zebra', JellyfinSortName: 'zebra' }, { Name: 'under', JellyfinSortName: '_under' }];
    // 'é' (U+00E9) sorts after 'z'; a locale compare would put it before
    assert.deepEqual(sorted(lists, 'sorttitle-asc'), ['under', 'zebra', 'eclair']);
});

test('sortPlaylists: equal sort names are ordered by the Jellyfin item name, case-sensitive', function () {
    // uppercase before lowercase, as Jellyfin orders them
    assert.deepEqual(sorted([
        { Name: 'brott', JellyfinSortName: 'same', JellyfinName: 'brott' },
        { Name: 'Mini', JellyfinSortName: 'same', JellyfinName: 'Mini' }
    ], 'sorttitle-asc'), ['Mini', 'brott']);
    // the item name carries the configured prefix/suffix, which can reverse the list Names' order
    assert.deepEqual(sorted([
        { Name: 'Rock', JellyfinSortName: 'rock', JellyfinName: 'Rock [Smart]' },
        { Name: 'Rock Classics', JellyfinSortName: 'rock', JellyfinName: 'Rock Classics [Smart]' }
    ], 'sorttitle-asc'), ['Rock Classics', 'Rock']);
    // without a Jellyfin item the list Name breaks the tie
    assert.deepEqual(sorted([
        { Name: 'b', SortTitle: 'Same' },
        { Name: 'B', SortTitle: 'same' },
        { Name: 'a', SortTitle: 'SAME' }
    ], 'sorttitle-asc'), ['B', 'a', 'b']);
});

test('sortPlaylists: Sort Title descending is the exact reverse, ties included', function () {
    const lists = [
        { Name: 'Rock', JellyfinSortName: 'rock', JellyfinName: 'Rock [Smart]' },
        { Name: 'Abyss', JellyfinSortName: 'abyss' },
        { Name: 'Rock Classics', JellyfinSortName: 'rock', JellyfinName: 'Rock Classics [Smart]' },
        { Name: 'Zoo' }
    ];
    const ascending = sorted(lists, 'sorttitle-asc');
    assert.deepEqual(ascending, ['Abyss', 'Rock Classics', 'Rock', 'Zoo']);
    assert.deepEqual(sorted(lists, 'sorttitle-desc'), ascending.slice().reverse());
});

test('sortPlaylists: created and refreshed dates; a missing date counts as the oldest', function () {
    const lists = [
        { Name: 'mid', DateCreated: '2024-06-01T00:00:00Z', LastRefreshed: '2024-01-01T00:00:00Z' },
        { Name: 'none' },
        { Name: 'new', DateCreated: '2025-01-01T00:00:00Z', LastRefreshed: '2023-01-01T00:00:00Z' },
        { Name: 'old', DateCreated: '2020-01-01T00:00:00Z', LastRefreshed: '2025-01-01T00:00:00Z' }
    ];
    assert.deepEqual(sorted(lists, 'created-desc'), ['new', 'mid', 'old', 'none']);
    assert.deepEqual(sorted(lists, 'created-asc'), ['none', 'old', 'mid', 'new']);
    assert.deepEqual(sorted(lists, 'refreshed-desc'), ['old', 'mid', 'new', 'none']);
    assert.deepEqual(sorted(lists, 'refreshed-asc'), ['none', 'new', 'mid', 'old']);
});

test('sortPlaylists: enabled or disabled first, then by name; unset Enabled counts as enabled', function () {
    const lists = [
        { Name: 'delta', Enabled: false },
        { Name: 'Charlie' },
        { Name: 'alpha', Enabled: false },
        { Name: 'bravo', Enabled: true }
    ];
    assert.deepEqual(sorted(lists, 'enabled-first'), ['bravo', 'Charlie', 'alpha', 'delta']);
    assert.deepEqual(sorted(lists, 'disabled-first'), ['alpha', 'delta', 'bravo', 'Charlie']);
});

// ===== filterPlaylists (the search box) =====

// A list with no field that matches the search terms used below unless a test sets it
function list(overrides) {
    return Object.assign({
        Id: 'x1', Name: 'Qq', Type: 'Playlist', MediaTypes: ['Movie'], Enabled: true, Public: true,
        AutoRefresh: 'OnLibraryChanges', MaxItems: 5, MaxPlayTimeMinutes: 7, Schedules: [{ Trigger: 'Daily' }]
    }, overrides);
}

// The search term reaches filterPlaylists lowercased (see the search filter's getValue)
function matches(term, overrides, page) {
    return SL.filterPlaylists([list(overrides)], term, page).length === 1;
}

test('filterPlaylists: an empty search returns the lists as given', function () {
    const lists = [list()];
    assert.equal(SL.filterPlaylists(lists, ''), lists);
});

test('filterPlaylists: name, id, type and media types', function () {
    assert.equal(matches('alien', { Name: 'Alien Movies' }), true);
    assert.equal(matches('alien', {}), false);
    assert.equal(matches('abc-123', { Id: 'ABC-123' }), true);
    assert.equal(matches('collection', { Type: 'Collection' }), true);
    assert.equal(matches('collection', {}), false);
    assert.equal(matches('episode', { MediaTypes: ['Movie', 'Episode'] }), true);
});

test('filterPlaylists: rule fields, operators and values, numbers and false included', function () {
    const sets = function (expr) { return { ExpressionSets: [{ Expressions: [] }, { Expressions: [expr] }] }; };
    assert.equal(matches('genres', sets({ MemberName: 'Genres', Operator: 'Contains', TargetValue: 'x' })), true);
    assert.equal(matches('matchregex', sets({ MemberName: 'Name', Operator: 'MatchRegex', TargetValue: 'x' })), true);
    assert.equal(matches('drama', sets({ MemberName: 'Name', Operator: 'Equal', TargetValue: 'Drama' })), true);
    assert.equal(matches('0', sets({ MemberName: 'Name', Operator: 'Equal', TargetValue: 0 })), true);
    assert.equal(matches('false', sets({ MemberName: 'Name', Operator: 'Equal', TargetValue: false })), true);
    assert.equal(matches('drama', sets({ MemberName: 'Name', Operator: 'Equal', TargetValue: null })), false);
});

test('filterPlaylists: sort, both the legacy name and the sort options', function () {
    assert.equal(matches('name descending', { Order: { Name: 'Name Descending' } }), true);
    assert.equal(matches('name descending', { Order: { SortOptions: [{ SortBy: 'Name', SortOrder: 'Descending' }] } }), true);
    // the sort options are searched as one text, so a term can span two of them
    assert.equal(matches('descending random', { Order: { SortOptions: [
        { SortBy: 'Name', SortOrder: 'Descending' }, { SortBy: 'Random', SortOrder: 'Ascending' }
    ] } }), true);
});

test('filterPlaylists: public/private and enabled/disabled are whole-word searches', function () {
    assert.equal(matches('public', {}), true);
    assert.equal(matches('private', {}), false);
    assert.equal(matches('private', { Public: false }), true);
    assert.equal(matches('priv', { Public: false }), false);
    assert.equal(matches('enabled', { Enabled: undefined }), true);
    assert.equal(matches('disabled', {}), false);
    assert.equal(matches('disabled', { Enabled: false }), true);
});

test('filterPlaylists: auto refresh; "never" also matches an unset mode', function () {
    assert.equal(matches('library', {}), true);
    assert.equal(matches('never', {}), false);
    assert.equal(matches('never', { AutoRefresh: 'Never' }), true);
    assert.equal(matches('never', { AutoRefresh: undefined }), true);
});

test('filterPlaylists: limits and statistics as numbers; "unlimited" and "none" for no limit', function () {
    assert.equal(matches('25', { MaxItems: 250 }), true);
    assert.equal(matches('90', { MaxPlayTimeMinutes: 90 }), true);
    assert.equal(matches('42', { ItemCount: 42 }), true);
    assert.equal(matches('0', { ItemCount: 0 }), true);
    assert.equal(matches('125', { TotalRuntimeMinutes: 125.5 }), true);
    assert.equal(matches('unlimited', {}), false);
    assert.equal(matches('unlimited', { MaxItems: 0 }), true);
    assert.equal(matches('unlimited', { MaxPlayTimeMinutes: null }), true);
    assert.equal(matches('none', { MaxItems: undefined }), true);
});

test('filterPlaylists: similarity comparison fields', function () {
    assert.equal(matches('studio', { SimilarityComparisonFields: ['Genre', 'Studios'] }), true);
    assert.equal(matches('studio', { SimilarityComparisonFields: ['Genre'] }), false);
});

test('filterPlaylists: schedules by trigger, action, day and month name; "none" or "manual" for no schedule', function () {
    assert.equal(matches('weekly', { Schedules: [{ Trigger: 'Weekly' }] }), true);
    assert.equal(matches('disable', { Schedules: [], VisibilitySchedules: [{ Trigger: 'Daily', Action: 'Disable' }] }), true);
    assert.equal(matches('sunday', { Schedules: [{ Trigger: 'Weekly', DayOfWeek: 0 }] }), true);
    assert.equal(matches('saturday', { Schedules: [{ Trigger: 'Weekly', DayOfWeek: 6 }] }), true);
    assert.equal(matches('sunday', { Schedules: [{ Trigger: 'Weekly', DayOfWeek: 7 }] }), false);
    assert.equal(matches('december', { Schedules: [{ Trigger: 'Yearly', Month: 12 }] }), true);
    assert.equal(matches('january', { Schedules: [{ Trigger: 'Yearly', Month: 0 }] }), false);
    ['none', 'unscheduled', 'noscheduled', 'manual'].forEach(function (term) {
        assert.equal(matches(term, { Schedules: [] }), true, term);
        assert.equal(matches(term, {}), false, term);
    });
});

test('filterPlaylists: all users, and usernames from the page cache', function () {
    assert.equal(matches('everyone', { AllUsers: true }), true);
    assert.equal(matches('all users', { AllUsers: true }), true);
    assert.equal(matches('everyone', {}), false);
    const page = { _usernameCache: new Map([['aaaa1111', 'Alice'], ['bbbb2222', 'Bob'], ['cccc3333', 'Carol']]) };
    // cache keys are user ids without dashes, lowercased
    assert.equal(matches('alice', { UserPlaylists: [{ UserId: 'AAAA-1111' }] }, page), true);
    assert.equal(matches('bob', { UserId: 'bbbb-2222' }, page), true);
    assert.equal(matches('carol', { CreatedByUserId: 'CCCC3333' }, page), true);
    assert.equal(matches('alice', { UserPlaylists: [{ UserId: 'AAAA-1111' }] }), false);
});

test('filterPlaylists: custom images and the collection auto-generated images', function () {
    assert.equal(matches('custom images', { CustomImages: { Backdrop: 'x' } }), true);
    assert.equal(matches('backdrop', { CustomImages: { Backdrop: 'x' } }), true);
    assert.equal(matches('custom images', {}), false);
    assert.equal(matches('thumbnail', { Type: 'Collection' }), true);
    assert.equal(matches('auto', { Type: 'Collection', CustomImages: { Primary: 'x' } }), true);
    assert.equal(matches('auto', { Type: 'Collection', CustomImages: { Primary: 'x', Thumb: 'y' } }), false);
    assert.equal(matches('auto', {}), false);
});

// ===== The filter dropdowns =====

test('PLAYLIST_FILTER_CONFIGS: the values read from the controls, and their defaults', function () {
    const configs = SL.PLAYLIST_FILTER_CONFIGS;
    assert.equal(configs.search.getValue(el({ value: '  Rock Hits ' })), 'rock hits');
    assert.equal(configs.search.getValue(null), '');
    assert.equal(configs.type.getValue(null), 'all');
    assert.equal(configs.mediaType.getValue(null), 'all');
    assert.equal(configs.user.getValue(null), 'all');
    assert.equal(configs.sort.getValue(null), 'name-asc');
    assert.equal(configs.sort.getValue(el({ value: 'created-desc' })), 'created-desc');
    assert.equal(configs.sort.filterFn, undefined);
});

test('PLAYLIST_FILTER_CONFIGS: type filter; a list without a Type is a playlist', function () {
    const lists = [{ Name: 'p', Type: 'Playlist' }, { Name: 'c', Type: 'Collection' }, { Name: 'legacy' }];
    const type = SL.PLAYLIST_FILTER_CONFIGS.type.filterFn;
    assert.equal(type(lists, 'all'), lists);
    assert.equal(type(lists, ''), lists);
    assert.deepEqual(names(type(lists, 'Playlist')), ['p', 'legacy']);
    assert.deepEqual(names(type(lists, 'Collection')), ['c']);
});

test('PLAYLIST_FILTER_CONFIGS: media type filter', function () {
    const lists = [{ Name: 'a', MediaTypes: ['Movie', 'Episode'] }, { Name: 'b', MediaTypes: ['Audio'] }, { Name: 'c' }];
    const mediaType = SL.PLAYLIST_FILTER_CONFIGS.mediaType.filterFn;
    assert.equal(mediaType(lists, 'all'), lists);
    assert.deepEqual(names(mediaType(lists, 'Episode')), ['a']);
    assert.deepEqual(names(mediaType(lists, 'Book')), []);
});

test('PLAYLIST_FILTER_CONFIGS: user filter matches owners, users and creators, ignoring dashes and case', function () {
    const lists = [
        { Name: 'shared', UserPlaylists: [{ UserId: 'bbbb2222' }, { UserId: 'AAAA1111' }] },
        { Name: 'created', CreatedByUserId: 'aaaa-1111' },
        { Name: 'legacy', UserId: 'AAAA-1111' },
        { Name: 'everyone', AllUsers: true },
        { Name: 'other', UserPlaylists: [{ UserId: 'bbbb2222' }], CreatedByUserId: 'bbbb2222', UserId: 'bbbb2222' },
        { Name: 'nobody' }
    ];
    const user = SL.PLAYLIST_FILTER_CONFIGS.user.filterFn;
    assert.equal(user(lists, 'all'), lists);
    assert.deepEqual(names(user(lists, 'aaaa-1111')), ['shared', 'created', 'legacy', 'everyone']);
});

test('applyFilter and getFilterValue: unknown keys and the sort key change nothing', function () {
    const lists = [{ Name: 'a' }];
    assert.equal(SL.applyFilter(lists, 'sort', 'name-desc'), lists);
    assert.equal(SL.applyFilter(lists, 'no-such-filter', 'x'), lists);
    assert.equal(SL.getFilterValue(el(), 'no-such-filter'), '');
});

test('applyAllFiltersAndSort: search, type, media type and user filters, then the sort (Name by default)', function () {
    const lists = [
        { Name: 'Rock Mix', Type: 'Playlist', MediaTypes: ['Audio'], UserId: 'u1' },
        { Name: 'Rock Movies', Type: 'Playlist', MediaTypes: ['Movie'], UserId: 'u1' },
        { Name: 'Classic Rock', Type: 'Playlist', MediaTypes: ['Audio'], UserId: 'u1' },
        { Name: 'Rock Box', Type: 'Collection', MediaTypes: ['Audio'], UserId: 'u1' },
        { Name: 'Rock Other', Type: 'Playlist', MediaTypes: ['Audio'], UserId: 'u2' },
        { Name: 'Jazz', Type: 'Playlist', MediaTypes: ['Audio'], UserId: 'u1' }
    ];
    function page(sort) {
        const controls = {
            '#playlistSearchInput': el({ value: ' ROCK ' }),
            '#typeFilter': el({ value: 'Playlist' }),
            '#mediaTypeFilter': el({ value: 'Audio' }),
            '#userFilter': el({ value: 'U1' })
        };
        if (sort) {
            controls['#playlistSortSelect'] = el({ value: sort });
        }
        return el({}, controls);
    }
    assert.deepEqual(names(SL.applyAllFiltersAndSort(page(), lists)), ['Classic Rock', 'Rock Mix']);
    assert.deepEqual(names(SL.applyAllFiltersAndSort(page('name-desc'), lists)), ['Rock Mix', 'Classic Rock']);
    assert.deepEqual(asJson(SL.applyAllFiltersAndSort(page(), null)), []);
});
