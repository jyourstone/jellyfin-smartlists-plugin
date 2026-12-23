'use strict';
// HTML escaping, API error messages, the endpoint sets for the admin and user pages, and the
// two renderers that build list cards from saved lists: a list name or rule value must never
// reach the page as markup.
const test = require('node:test');
const assert = require('node:assert/strict');
const { loadSmartLists } = require('./support/load-config');
const { asJson } = require('./support/fake-dom');

// Just enough of Jellyfin's ApiClient for the renderers: URLs, the current user, and the
// /users call that resolves a rule's user id to a name.
function fakeApiClient(users) {
    return {
        getUrl: function (p) { return 'http://jf/' + p; },
        getCurrentUserId: function () { return 'me'; },
        serverId: function () { return 'srv'; },
        serverAddress: function () { return 'http://jf'; },
        ajax: function () {
            return Promise.resolve({ ok: true, json: function () { return Promise.resolve(users || []); } });
        }
    };
}

const SL = loadSmartLists();

// ===== Escaping =====

test('escapeHtml and escapeHtmlAttribute escape & < > " \' / and `', function () {
    [SL.escapeHtml, SL.escapeHtmlAttribute].forEach(function (escape) {
        assert.equal(escape('&'), '&amp;');
        assert.equal(escape('<'), '&lt;');
        assert.equal(escape('>'), '&gt;');
        assert.equal(escape('"'), '&quot;');
        assert.equal(escape('\''), '&#39;');
        assert.equal(escape('/'), '&#x2F;');
        assert.equal(escape('`'), '&#96;');
        assert.equal(escape('<a href="x" onclick=\'y\'>`z`</a>'),
            '&lt;a href=&quot;x&quot; onclick=&#39;y&#39;&gt;&#96;z&#96;&lt;&#x2F;a&gt;');
    });
});

test('escapeHtml: & is escaped first, so entities in the input stay visible as text', function () {
    assert.equal(SL.escapeHtml('&lt;b&gt;'), '&amp;lt;b&amp;gt;');
});

test('escapeHtml: null and undefined become empty, other values their string', function () {
    [SL.escapeHtml, SL.escapeHtmlAttribute].forEach(function (escape) {
        assert.equal(escape(null), '');
        assert.equal(escape(undefined), '');
        assert.equal(escape(0), '0');
        assert.equal(escape(false), 'false');
        assert.equal(escape('Ångström – plain text'), 'Ångström – plain text');
    });
});

// ===== API errors =====

test('pickErrorText: ProblemDetails detail first, then legacy message/error, then title', function () {
    assert.equal(SL.pickErrorText({ title: 'Bad Request', detail: 'Name is required', message: 'm', error: 'e' }), 'Name is required');
    assert.equal(SL.pickErrorText({ title: 'Bad Request', message: 'm', error: 'e' }), 'm');
    assert.equal(SL.pickErrorText({ title: 'Bad Request', error: 'e' }), 'e');
    assert.equal(SL.pickErrorText({ title: 'Not Found', status: 404 }), 'Not Found');
    assert.equal(SL.pickErrorText({ status: 500 }), null);
});

test('pickErrorText: validation errors list each field, ahead of the detail', function () {
    assert.equal(SL.pickErrorText({
        detail: 'One or more validation errors occurred.',
        errors: { Name: ['Required', 'Too short'], MaxItems: 'Must be positive' }
    }), 'Name: Required, Too short; MaxItems: Must be positive');
    assert.equal(SL.pickErrorText({ detail: 'd', errors: {} }), 'd');
});

test('pickErrorText: a string body is the message; empty and non-object bodies have none', function () {
    assert.equal(SL.pickErrorText('plain text'), 'plain text');
    assert.equal(SL.pickErrorText(''), null);
    assert.equal(SL.pickErrorText(null), null);
    assert.equal(SL.pickErrorText(42), null);
});

function response(body) {
    return { text: function () { return Promise.resolve(body); } };
}

test('extractErrorMessage: reads a Response body as ProblemDetails, or as plain text', async function () {
    assert.equal(await SL.extractErrorMessage(response(JSON.stringify({ title: 'Bad', detail: 'Name is required' })), 'dflt'), 'Name is required');
    assert.equal(await SL.extractErrorMessage(response(JSON.stringify({ message: 'legacy text' })), 'dflt'), 'legacy text');
    assert.equal(await SL.extractErrorMessage(response('Gateway timeout'), 'dflt'), 'Gateway timeout');
    assert.equal(await SL.extractErrorMessage(response(JSON.stringify({ status: 500 })), 'dflt'), 'dflt');
    assert.equal(await SL.extractErrorMessage(response(''), 'dflt'), 'dflt');
    assert.equal(await SL.extractErrorMessage({ text: function () { return Promise.reject(new Error('used')); } }, 'dflt'), 'dflt');
});

test('extractErrorMessage: json() responses, legacy responseText, Error messages, and the default', async function () {
    assert.equal(await SL.extractErrorMessage({ json: function () { return Promise.resolve({ detail: 'from json' }); } }, 'dflt'), 'from json');
    assert.equal(await SL.extractErrorMessage({ json: function () { return Promise.reject(new Error('bad json')); } }, 'dflt'), 'dflt');
    assert.equal(await SL.extractErrorMessage({ responseText: JSON.stringify({ error: 'from xhr' }) }, 'dflt'), 'from xhr');
    assert.equal(await SL.extractErrorMessage({ responseText: 'raw xhr text' }, 'dflt'), 'raw xhr text');
    assert.equal(await SL.extractErrorMessage(new Error('network down'), 'dflt'), 'network down');
    assert.equal(await SL.extractErrorMessage({}, 'dflt'), 'dflt');
    assert.equal(await SL.extractErrorMessage(null, 'dflt'), 'dflt');
});

// ===== Endpoints =====

test('buildEndpoints: list endpoints move under /User on the user page; shared ones do not', function () {
    assert.deepEqual(asJson(SL.buildEndpoints(false)), {
        fields: 'Plugins/SmartLists/fields',
        base: 'Plugins/SmartLists',
        users: 'Plugins/SmartLists/users',
        libraries: 'Plugins/SmartLists/libraries',
        refresh: 'Plugins/SmartLists/refresh',
        refreshDirect: 'Plugins/SmartLists/refresh-direct',
        backups: 'Plugins/SmartLists/backups',
        backupUpload: 'Plugins/SmartLists/backups/upload',
        backupPreview: 'Plugins/SmartLists/backups/preview'
    });
    assert.deepEqual(asJson(SL.buildEndpoints(true)), {
        fields: 'Plugins/SmartLists/User/fields',
        base: 'Plugins/SmartLists/User',
        users: 'Plugins/SmartLists/users',
        libraries: 'Plugins/SmartLists/libraries',
        refresh: 'Plugins/SmartLists/User/refresh',
        refreshDirect: 'Plugins/SmartLists/User/refresh-direct',
        backups: 'Plugins/SmartLists/backups',
        backupUpload: 'Plugins/SmartLists/backups/upload',
        backupPreview: 'Plugins/SmartLists/backups/preview'
    });
});

test('setPageContext: each page loads with its own endpoints, and switches with the page shown', function () {
    const userSL = loadSmartLists({ page: 'user' });
    assert.equal(SL.IS_USER_PAGE, false);
    assert.deepEqual(asJson(SL.ENDPOINTS), asJson(SL.buildEndpoints(false)));
    assert.equal(userSL.IS_USER_PAGE, true);
    assert.deepEqual(asJson(userSL.ENDPOINTS), asJson(userSL.buildEndpoints(true)));

    // SPA navigation: the page element decides, not whichever page loaded the scripts
    const switching = loadSmartLists();
    switching.setPageContext({ classList: { contains: function (c) { return c === 'SmartListsUserPage'; } } });
    assert.equal(switching.ENDPOINTS.base, 'Plugins/SmartLists/User');
    switching.setPageContext({ classList: { contains: function () { return false; } } });
    assert.equal(switching.ENDPOINTS.base, 'Plugins/SmartLists');
});

// ===== Rendering saved lists =====

// A hostile string for each place a saved list's text can reach the page
function evil(tag) {
    return '<' + tag + ' onerror="x">\'`';
}

function assertInert(html, tags) {
    assert.ok(html.indexOf('onerror="x"') === -1, 'an attribute quote got through unescaped');
    tags.forEach(function (tag) {
        assert.ok(html.indexOf('<' + tag) === -1, '<' + tag + ' reached the HTML as markup');
    });
}

function assertShownEscaped(html, tags) {
    tags.forEach(function (tag) {
        assert.ok(html.indexOf(SL.escapeHtml(evil(tag))) !== -1, tag + ' is not shown escaped');
    });
}

const renderSL = loadSmartLists({ globals: { ApiClient: fakeApiClient([{ Id: 'u-1', Name: evil('username') }]) } });

test('generateRulesHtml: field names, values, user names and comparison fields are escaped', async function () {
    const html = await renderSL.generateRulesHtml({
        SimilarityComparisonFields: [evil('simfield')],
        ExpressionSets: [
            { Expressions: [
                { MemberName: evil('field'), Operator: evil('operator'), TargetValue: evil('value') },
                { MemberName: 'PlayCount', Operator: 'GreaterThan', TargetValue: '1', UserId: 'u-1' }
            ], MaxItems: evil('groupmax') },
            { Expressions: [{ MemberName: 'SimilarTo', Operator: 'Equal', TargetValue: 'Alien' }] }
        ]
    }, renderSL.getApiClient());
    const tags = ['field', 'operator', 'value', 'username', 'simfield', 'groupmax'];
    assertInert(html, tags);
    assertShownEscaped(html, tags);
});

// The text of each rendered rule, in order
function ruleTexts(html) {
    return Array.from(html.matchAll(/border-radius: 3px;">(.*?)<\/span>/g), function (m) { return m[1]; });
}

test('generateRulesHtml: how each kind of rule reads on the card', async function () {
    const html = await renderSL.generateRulesHtml({
        ExpressionSets: [{ Expressions: [
            { MemberName: 'ItemType', Operator: 'Equal', TargetValue: 'Movie' },
            { MemberName: 'RuntimeMinutes', Operator: 'GreaterThan', TargetValue: '90' },
            { MemberName: 'RuntimeMinutes', Operator: 'LessThan', TargetValue: '30', RuntimeUnit: 'seconds' },
            { MemberName: 'Directors', Operator: 'Contains', TargetValue: 'Nolan' },
            { MemberName: 'Overview', Operator: 'IsEmpty', TargetValue: '' },
            { MemberName: 'PlaybackStatus', Operator: 'Equal', TargetValue: 'InProgress' },
            { MemberName: 'NextUnwatched', Operator: 'Equal', TargetValue: 'true', IncludeUnwatchedSeries: false },
            { MemberName: 'DateCreated', Operator: 'Weekday', TargetValue: '1' },
            { MemberName: 'ReleaseDate', Operator: 'NewerThan', TargetValue: '3:months', IncludeUnknownDates: true },
            { MemberName: 'Collections', Operator: 'Contains', TargetValue: 'Marvel', IncludeEpisodesWithinSeries: true, CollectionSearchDepth: 2 },
            { MemberName: 'Tags', Operator: 'IsIn', TargetValue: 'a;b', OnlyParentTags: true, IncludeParentTags: true },
            { MemberName: 'Tags', Operator: 'Contains', TargetValue: 'kids', IncludeParentSeriesTags: true },
            { MemberName: 'Genres', Operator: 'Contains', TargetValue: 'Rock', OnlyAlbumGenres: true, OnlyParentGenres: true },
            { MemberName: 'Studios', Operator: 'Contains', TargetValue: 'Pixar', IncludeParentAlbumStudios: true },
            { MemberName: 'IsFavorite', Operator: 'Equal', TargetValue: 'true', OnlyParentFavorite: true },
            { MemberName: 'AudioLanguages', Operator: 'Contains', TargetValue: 'eng', OnlyDefaultAudioLanguage: true },
            { MemberName: 'SimilarTo', Operator: 'Equal', TargetValue: 'Alien' },
            { MemberName: 'PlayCount', Operator: 'GreaterThanOrEqual', TargetValue: '2', UserId: 'u-1' },
            { MemberName: 'PlayCount', Operator: 'LessThanOrEqual', TargetValue: '9', UserId: '00000000-0000-0000-0000-000000000000' }
        ] }]
    }, renderSL.getApiClient());
    assert.deepEqual(ruleTexts(html), [
        'Media Type equals "Movie"',
        'Runtime &gt; "90 minutes"',
        'Runtime &lt; "30 seconds"',
        'People (Directors) contains "Nolan"',
        'Overview is empty',
        'PlaybackStatus equals "In Progress"',
        'NextUnwatched equals "Yes (Next to Watch)" (excluding unwatched series)',
        'DateCreated Weekday "Monday"',
        'ReleaseDate NewerThan "3:months" (including unknown dates)',
        'Collections contains "Marvel" (including episodes within series, depth: 2)',
        'Tags is in "a;b" (only parent tags)',
        'Tags contains "kids" (including parent tags)',
        'Genres contains "Rock" (only album genres)',
        'Studios contains "Pixar" (including parent studios)',
        'IsFavorite equals "true" (only parent favorites)',
        'AudioLanguages contains "eng" (default only)',
        'SimilarTo equals "Alien" (comparing: Genre, Tags)',
        'PlayCount &gt;= "2" for ' + SL.escapeHtml(evil('username')),
        'PlayCount &lt;= "9"'
    ]);
});

test('generateRulesHtml: groups are joined with OR, rules with AND, and show their limit', async function () {
    const html = await renderSL.generateRulesHtml({ ExpressionSets: [
        { Expressions: [{ MemberName: 'Name', Operator: 'Contains', TargetValue: 'a' }, { MemberName: 'Name', Operator: 'Contains', TargetValue: 'b' }], MaxItems: 5 },
        { Expressions: [{ MemberName: 'Name', Operator: 'Contains', TargetValue: 'c' }] }
    ] }, renderSL.getApiClient());
    assert.equal((html.match(/>OR</g) || []).length, 1);
    assert.equal((html.match(/>AND</g) || []).length, 1);
    assert.equal((html.match(/↳ Max 5 items from this group/g) || []).length, 1);
    assert.equal(await renderSL.generateRulesHtml({ ExpressionSets: [] }, renderSL.getApiClient()), 'No rules defined');
    assert.equal(await renderSL.generateRulesHtml({}, renderSL.getApiClient()), 'No rules defined');
});

test('generateRulesHtml: the user page does not name a rule\'s user', async function () {
    const userSL = loadSmartLists({ page: 'user', globals: { ApiClient: fakeApiClient([{ Id: 'u-1', Name: 'Alice' }]) } });
    const html = await userSL.generateRulesHtml({ ExpressionSets: [{ Expressions: [
        { MemberName: 'PlayCount', Operator: 'GreaterThan', TargetValue: '1', UserId: 'u-1' }
    ] }] }, userSL.getApiClient());
    assert.deepEqual(ruleTexts(html), ['PlayCount &gt; "1"']);
});

// A saved list with hostile text in every displayed field
function hostileList() {
    const customImages = {};
    customImages[evil('img')] = 'x';
    return {
        Id: evil('id'),
        Name: evil('name'),
        Type: 'Playlist',
        Enabled: true,
        MediaTypes: ['Movie', evil('media')],
        Tags: [evil('tag')],
        AutoRefresh: evil('refresh'),
        Order: { SortOptions: [{ SortBy: evil('sort'), SortOrder: evil('dir') }] },
        Schedules: [{ Trigger: evil('trigger') }],
        VisibilitySchedules: [{ Action: 'Enable', Trigger: evil('vtrigger') }],
        CustomImages: customImages,
        RandomGroupSelection: { Enabled: true, GroupBy: evil('group') },
        Bumpers: { ExpressionSets: [{}], MediaTypes: [evil('bumpermedia')], BumperOrder: evil('bumperorder'), Interval: 2 },
        UserPlaylists: [{ UserId: 'me', JellyfinPlaylistId: evil('jfid') }],
        MaxItems: evil('max'),
        MaxPlayTimeMinutes: evil('maxplay'),
        MinItems: evil('min'),
        // ItemCount is an int on the server; see the todo test below for the hostile case
        ItemCount: 3,
        DateCreated: evil('created'),
        LastRefreshed: evil('refreshed'),
        ExpressionSets: [{ Expressions: [{ MemberName: 'ExternalList', Operator: 'Equal', TargetValue: 'https://example.invalid/list' }] }]
    };
}

const SHOWN_ESCAPED = ['id', 'name', 'media', 'tag', 'refresh', 'sort', 'dir', 'trigger', 'vtrigger', 'img', 'group',
    'bumpermedia', 'bumperorder', 'max', 'maxplay', 'owner', 'creator'];

test('generatePlaylistCardHtml: no saved text reaches the card as markup', function () {
    const html = renderSL.generatePlaylistCardHtml(hostileList(), '', evil('owner'), evil('creator'));
    assertInert(html, SHOWN_ESCAPED.concat(['jfid', 'min', 'created', 'refreshed']));
    assertShownEscaped(html, SHOWN_ESCAPED);
    // the Jellyfin link carries the id URL-encoded, then attribute-escaped
    assert.ok(html.indexOf(SL.escapeHtmlAttribute(encodeURIComponent(evil('jfid')))) !== -1);
});

test('generatePlaylistCardHtml: the Item Count row is escaped like the header stats', { todo: 'the Properties row writes ItemCount raw (config-lists.js, "Item Count"); the server sends an int, so not reachable today' }, function () {
    const list = hostileList();
    list.ItemCount = evil('count');
    assertInert(renderSL.generatePlaylistCardHtml(list, '', 'owner', 'creator'), ['count']);
});

test('generatePlaylistCardHtml: a hostile list Type is escaped too', function () {
    const list = hostileList();
    list.Type = evil('type');
    const html = renderSL.generatePlaylistCardHtml(list, '', 'owner', 'creator');
    assertInert(html, SHOWN_ESCAPED.concat(['type']));
    assert.ok(html.indexOf('data-list-type="' + SL.escapeHtmlAttribute(evil('type')) + '"') !== -1);
});

test('generatePlaylistCardHtml: the user page hides admin-only rows and the Missing items action', function () {
    const list = {
        Id: 'abc', Name: 'Watchlist', Type: 'Playlist', Enabled: true, MediaTypes: ['Movie'],
        ExpressionSets: [{ Expressions: [{ MemberName: 'ExternalList', Operator: 'Equal', TargetValue: 'https://example.invalid/list' }] }]
    };
    const userSL = loadSmartLists({ page: 'user', globals: { ApiClient: fakeApiClient() } });
    const adminHtml = renderSL.generatePlaylistCardHtml(list, '', 'Owner Name', 'Creator Name');
    const userHtml = userSL.generatePlaylistCardHtml(list, '', 'Owner Name', 'Creator Name');
    ['kebab-missing-items-btn', '>ID<', '>Users<', '>Created By<', 'Owner Name', 'Creator Name'].forEach(function (marker) {
        assert.ok(adminHtml.indexOf(marker) !== -1, 'admin card lacks ' + marker);
        assert.ok(userHtml.indexOf(marker) === -1, 'user card shows ' + marker);
    });
    // without an External List rule there is nothing to report missing, on either page
    list.ExpressionSets = [{ Expressions: [{ MemberName: 'Name', Operator: 'Contains', TargetValue: 'x' }] }];
    assert.ok(renderSL.generatePlaylistCardHtml(list, '', 'o', 'c').indexOf('kebab-missing-items-btn') === -1);
});

// ===== Refresh status =====

// The status page puts a refresh's message in an attribute of its status link. The message carries
// text from outside (a list name, an external list URL, what a provider answered), so a quotation
// mark in it must not end the attribute.
test('refresh history: a message stays inside the attribute it is put in', async function () {
    const container = { innerHTML: '', querySelectorAll: function () { return []; } };
    const page = { querySelector: function (s) { return s === '#refresh-history-container' ? container : null; } };
    const root = { classList: { contains: function (c) { return c === 'SmartListsConfigurationPage'; } } };
    const entry = {
        listName: 'L', listType: 'Playlist', triggerType: 'Manual', success: false, duration: 1500,
        endTime: '2026-01-01T00:00:00Z', errorMessage: 'Could not fetch "list" <b>x</b> data-probe="1'
    };
    const status = loadSmartLists({
        globals: {
            document: {
                readyState: 'loading',
                addEventListener: function () {},
                querySelector: function (s) {
                    if (s === '.SmartListsConfigurationPage:not(.hide)') { return page; }
                    return s === '.SmartListsConfigurationPage' ? root : null;
                },
                // As a browser's element answers: its markup escapes & < > and leaves quotation marks alone
                createElement: function () {
                    return {
                        set textContent(value) { this.text = String(value); },
                        get innerHTML() { return this.text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;'); }
                    };
                }
            },
            ApiClient: {
                getUrl: function (p) { return p; },
                ajax: function () {
                    return Promise.resolve({ ok: true, json: function () { return Promise.resolve({ history: [entry] }); } });
                }
            }
        }
    }).Status;

    status.loadStatusPage();
    await new Promise(function (resolve) { setImmediate(resolve); });

    const attribute = /data-message="([^"]*)"/.exec(container.innerHTML);
    assert.ok(attribute, container.innerHTML);
    assert.equal(attribute[1], 'Could not fetch &quot;list&quot; &lt;b&gt;x&lt;&#x2F;b&gt; data-probe=&quot;1');
});
