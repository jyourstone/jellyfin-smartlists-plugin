'use strict';
// "Listed users can manage this playlist": the admin-only switch for a playlist with several
// users. Pinned here: what the admin form sends, when the switch shows, how a saved list's
// value is read (only true is on; no value, from before the option existed, reads as off),
// and what the list card and the user page's list make of it.
//
// populateFormFromDto itself is not run: it drives the whole form (tab switch, type change,
// async user loading, rules, sorts) and needs a real DOM. The value it puts in the switch
// is SmartLists.listedUsersCanManage, pinned below.
const test = require('node:test');
const assert = require('node:assert/strict');
const { loadSmartLists } = require('./support/load-config');
const { el, asJson } = require('./support/fake-dom');

function noop() {}

const SL = loadSmartLists();
const userSL = loadSmartLists({ page: 'user' });

function shared(value) {
    const playlist = { Type: 'Playlist', UserPlaylists: [{ UserId: 'a' }, { UserId: 'b' }] };
    if (value !== undefined) {
        playlist.ListedUsersCanManage = value;
    }
    return playlist;
}

// ===== Reading a saved list =====

test('listedUsersCanManage: only true is on; a list without a value (saved before the option) reads as off', function () {
    assert.equal(SL.listedUsersCanManage(shared()), false);
    assert.equal(SL.listedUsersCanManage(shared(null)), false);
    assert.equal(SL.listedUsersCanManage(shared(true)), true);
    assert.equal(SL.listedUsersCanManage(shared(false)), false);
});

test('isSharedPlaylist: only a playlist for several named users', function () {
    assert.equal(SL.isSharedPlaylist(shared()), true);
    assert.equal(SL.isSharedPlaylist({ UserPlaylists: [{ UserId: 'a' }] }), false);
    assert.equal(SL.isSharedPlaylist({ UserPlaylists: [] }), false);
    assert.equal(SL.isSharedPlaylist({ UserId: 'a' }), false);
    assert.equal(SL.isSharedPlaylist({ AllUsers: true, UserPlaylists: [{ UserId: 'a' }, { UserId: 'b' }] }), false);
    assert.equal(SL.isSharedPlaylist({ Type: 'Collection', UserId: 'a' }), false);
});

test('isManagedOnUserPage: the user page lists a shared playlist only when switched on, never all-users, as the server does', function () {
    assert.equal(SL.isManagedOnUserPage(shared()), false, 'a shared playlist from before the option');
    assert.equal(SL.isManagedOnUserPage(shared(true)), true);
    assert.equal(SL.isManagedOnUserPage(shared(false)), false);
    assert.equal(SL.isManagedOnUserPage({ UserPlaylists: [{ UserId: 'a' }] }), true, 'one user is always that user\'s own');
    assert.equal(SL.isManagedOnUserPage({ UserPlaylists: [{ UserId: 'a' }], ListedUsersCanManage: false }), true, 'one user is always that user\'s own');
    assert.equal(SL.isManagedOnUserPage({ AllUsers: true, UserPlaylists: [{ UserId: 'a' }], ListedUsersCanManage: true }), false);
    assert.equal(SL.isManagedOnUserPage({ Type: 'Collection', UserId: 'a' }), true);
});

// ===== What the admin form sends =====

function switchPage(checked) {
    return el({}, { '#playlistListedUsersCanManage': el({ checked: checked }) });
}

test('collectListedUsersCanManage: the switch is sent only for several users, not for one or for all users', function () {
    assert.equal(SL.collectListedUsersCanManage(switchPage(true), false, ['a', 'b']), true);
    assert.equal(SL.collectListedUsersCanManage(switchPage(false), false, ['a', 'b']), false);
    assert.equal(SL.collectListedUsersCanManage(switchPage(true), false, ['a']), undefined);
    assert.equal(SL.collectListedUsersCanManage(switchPage(true), true, []), undefined);
});

test('collectListedUsersCanManage: a page without the switch (the user page) sends nothing', function () {
    assert.equal(userSL.collectListedUsersCanManage(el(), false, ['a', 'b']), undefined);
});

// The admin create form for a playlist: a name, a media type, the users ticked, and the switch.
// The fake ApiClient keeps the request and never answers, so nothing after the call runs.
function createRequest(userIds, allUsers, checked) {
    const requests = [];
    const apiClient = {
        getUrl: function (p) { return 'http://jf/' + p; },
        getCurrentUserId: function () { return 'admin-id'; },
        ajax: function (request) { requests.push(request); return new Promise(noop); }
    };
    const sl = loadSmartLists({ globals: { ApiClient: apiClient, scrollTo: noop } });
    const page = el({}, {
        '#playlistName': el({ value: 'Family' }),
        '#listType': el({ value: 'Playlist' }),
        '#mediaTypesMultiSelectOptions': el({}, { '.media-type-multi-select-checkbox:checked': [el({ value: 'Movie' })] }),
        '#playlistAllUsers': el({ checked: allUsers }),
        '#userMultiSelectOptions': el({}, {
            '.user-multi-select-checkbox:checked': userIds.map(function (id) { return el({ value: id }); })
        }),
        '#playlistListedUsersCanManage': el({ checked: checked })
    });
    sl.createPlaylist(page);
    assert.equal(requests.length, 1, 'the form was not sent');
    return asJson(JSON.parse(requests[0].data));
}

test('createPlaylist: a playlist for several users sends the switch as ticked', function () {
    assert.equal(createRequest(['a', 'b'], false, true).ListedUsersCanManage, true);
    assert.equal(createRequest(['a', 'b'], false, false).ListedUsersCanManage, false);
});

test('createPlaylist: a playlist for one user or for all users leaves the switch out', function () {
    assert.equal('ListedUsersCanManage' in createRequest(['a'], false, true), false);
    assert.equal('ListedUsersCanManage' in createRequest([], true, true), false);
});

// ===== When the switch shows =====

// A hidden-or-shown element, with the inline style updatePublicCheckboxVisibility sets
function styled() {
    const style = { display: '' };
    style.removeProperty = function (name) { style[name] = ''; };
    return el({ style: style });
}

// Which Sharing parts show after the update, starting with all of them shown or all hidden
function sharingVisibility(userIds, allUsers, startShown) {
    const parts = { public: styled(), manage: styled(), title: styled() };
    const page = el({}, {
        '#listType': el({ value: 'Playlist' }),
        '#playlistAllUsers': el({ checked: allUsers }),
        '#userMultiSelectOptions': el({}, {
            '.user-multi-select-checkbox:checked': userIds.map(function (id) { return el({ value: id }); })
        }),
        '#publicCheckboxContainer': parts.public,
        '#listedUsersCanManageContainer': parts.manage,
        '#sharingSectionTitle': parts.title
    });
    Object.keys(parts).forEach(function (key) { parts[key].style.display = startShown ? '' : 'none'; });
    SL.updatePublicCheckboxVisibility(page);
    return {
        public: parts.public.style.display !== 'none',
        manage: parts.manage.style.display !== 'none',
        title: parts.title.style.display !== 'none'
    };
}

test('updatePublicCheckboxVisibility: public for one user, the switch for several, neither for all users', function () {
    [false, true].forEach(function (startShown) {
        assert.deepEqual(sharingVisibility(['a'], false, startShown), { public: true, manage: false, title: true });
        assert.deepEqual(sharingVisibility([], false, startShown), { public: true, manage: false, title: true });
        assert.deepEqual(sharingVisibility(['a', 'b'], false, startShown), { public: false, manage: true, title: true });
        assert.deepEqual(sharingVisibility([], true, startShown), { public: false, manage: false, title: false });
    });
});

// ===== The More options fold =====

function advancedSummary(sl, playlist) {
    const summary = el({ textContent: '' });
    sl.syncAdvancedSection(el({}, { '#advanced-summary': summary }), playlist);
    return summary.textContent;
}

test('syncAdvancedSection: a shared playlist switched on is a signal, on the admin page only', function () {
    assert.ok(advancedSummary(SL, shared(true)).indexOf('Users can manage') !== -1);
    assert.equal(advancedSummary(SL, shared()).indexOf('Users can manage'), -1, 'from before the option');
    assert.equal(advancedSummary(SL, shared(false)).indexOf('Users can manage'), -1);
    assert.equal(advancedSummary(SL, { UserPlaylists: [{ UserId: 'a' }], ListedUsersCanManage: true }).indexOf('Users can manage'), -1);
    assert.equal(advancedSummary(userSL, shared(true)).indexOf('Users can manage'), -1);
});

// ===== The list card =====

function card(sl, playlist) {
    const list = Object.assign({ Id: 'abc', Name: 'Family', Enabled: false, MediaTypes: ['Movie'] }, playlist);
    return sl.generatePlaylistCardHtml(list, '', 'Owner', 'Creator');
}

test('generatePlaylistCardHtml: a shared playlist says whether its users can manage it, on the admin page', function () {
    assert.ok(card(SL, shared()).indexOf('>Listed users can manage<') !== -1);
    assert.ok(card(SL, shared(true)).indexOf('Yes, on their user page') !== -1);
    assert.ok(card(SL, shared()).indexOf('No, administrators only') !== -1, 'from before the option');
    assert.ok(card(SL, shared(false)).indexOf('No, administrators only') !== -1);
});

test('generatePlaylistCardHtml: no such row for one user, all users, a collection, or on the user page', function () {
    [
        { Type: 'Playlist', UserPlaylists: [{ UserId: 'a' }], ListedUsersCanManage: false },
        { Type: 'Playlist', AllUsers: true, UserPlaylists: [{ UserId: 'a' }, { UserId: 'b' }] },
        { Type: 'Collection', UserId: 'a' }
    ].forEach(function (playlist) {
        assert.equal(card(SL, playlist).indexOf('Listed users can manage'), -1, JSON.stringify(playlist));
    });
    assert.equal(card(userSL, shared(true)).indexOf('Listed users can manage'), -1);
});
