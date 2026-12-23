'use strict';
// "Listed users can manage this playlist": the admin-only switch for a playlist with several
// users. Pinned here: what the admin form sends, when the switch shows, how a saved list's
// value is read (only true is on; no value, from before the option existed, reads as off),
// what filling the form from a saved list leaves in the Sharing fields, and what the list
// card makes of it.
//
// populateFormFromDto drives the whole form (tab switch, type change, async user loading,
// rules, sorts); it is run here with everything it calls stubbed out but the helpers that
// set the Sharing fields.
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

// ===== What the admin form sends =====

// The fake ApiClient keeps each request and never answers, so nothing after the call runs
const requests = [];
const sender = loadSmartLists({
    globals: {
        ApiClient: {
            getUrl: function (p) { return 'http://jf/' + p; },
            getCurrentUserId: function () { return 'admin-id'; },
            ajax: function (request) { requests.push(request); return new Promise(noop); }
        },
        scrollTo: noop
    }
});

// The admin create form for a playlist: a name, a media type, the users ticked, and the switch
function createRequest(userIds, allUsers, checked) {
    requests.length = 0;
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
    sender.createPlaylist(page);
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
    assert.equal('ListedUsersCanManage' in createRequest(['a', 'b'], true, true), false, 'all users, with users still ticked under it');
});

// ===== When the switch shows =====

// A hidden-or-shown element, with the inline style the page code sets
function styled() {
    return el({ style: { display: '' } });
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

// ===== Filling the form from a saved list =====

// populateFormFromDto, with every other SmartLists function it calls a no-op but the ones that
// read a saved list or set a field, on a page holding only the Sharing fields
function formFiller(page) {
    const sl = loadSmartLists({ page: page });
    const real = ['populateFormFromDto', 'setElementChecked', 'setElementValue', 'isSharedPlaylist', 'listedUsersCanManage'];
    Object.keys(sl).forEach(function (key) {
        if (typeof sl[key] === 'function' && real.indexOf(key) === -1) {
            sl[key] = noop;
        }
    });
    // Edit mode loads the list's images, then re-syncs the fold
    sl.loadExistingImages = function () { return new Promise(noop); };
    const form = {
        manage: el({ checked: false }),
        public: styled(),
        title: styled()
    };
    form.page = el({}, {
        '#playlistListedUsersCanManage': page === 'user' ? null : form.manage,
        '#publicCheckboxContainer': form.public,
        '#sharingSectionTitle': form.title
    });
    form.edit = function (playlist) {
        sl.populateFormFromDto(form.page, playlist, { editMode: true, playlistId: 'abc' });
        return form;
    };
    // Cloning fills the form from the source list without edit mode: saving creates a new list
    form.copy = function (playlist) {
        sl.populateFormFromDto(form.page, playlist, { name: 'Copy' });
        return form;
    };
    return form;
}

test('populateFormFromDto: the switch takes a saved playlist\'s value, and a collection unticks it', function () {
    const form = formFiller('admin');
    assert.equal(form.edit(shared(true)).manage.checked, true);
    // Converting this collection to a playlist for several users must not send the previous list's tick
    assert.equal(form.edit({ Type: 'Collection', UserId: 'a' }).manage.checked, false);
    assert.equal(form.edit(shared(true)).edit(shared()).manage.checked, false, 'from before the option');
});

test('populateFormFromDto: a template has no users and leaves the switch as it is, like the users', function () {
    const form = formFiller('admin').edit(shared(true));
    assert.equal(form.edit({ Type: 'Playlist', Name: 'Template' }).manage.checked, true);
});

test('populateFormFromDto: the user page hides "Make playlist public" for a playlist for several users, and shows it for the next list', function () {
    const form = formFiller('user');
    const shown = function () {
        return { public: form.public.style.display !== 'none', title: form.title.style.display !== 'none' };
    };
    form.edit(shared(true));
    assert.deepEqual(shown(), { public: false, title: false });
    form.edit({ Type: 'Playlist', UserPlaylists: [{ UserId: 'a' }] });
    assert.deepEqual(shown(), { public: true, title: true });
});

// A copy made on the user page belongs to that user alone, whatever the list it was copied from
test('populateFormFromDto: the user page shows "Make playlist public" for a copy of a playlist for several users', function () {
    const form = formFiller('user');
    form.edit(shared(true));
    assert.equal(form.public.style.display, 'none');
    form.copy(shared(true));
    assert.notEqual(form.public.style.display, 'none');
    assert.notEqual(form.title.style.display, 'none');
});

test('populateFormFromDto: the admin page leaves "Make playlist public" to the user selection', function () {
    const form = formFiller('admin').edit(shared(true));
    assert.equal(form.public.style.display, '');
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
