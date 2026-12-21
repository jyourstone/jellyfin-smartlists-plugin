'use strict';
// Which rule fields and sort options the editor offers for the selected media types and list
// type, and which field switches keep the typed value. The expected tables are written out
// here rather than read from the page's own constants, so a field dropped from one of those
// lists shows up as a change.
const test = require('node:test');
const assert = require('node:assert/strict');
const { loadSmartLists } = require('./support/load-config');
const { asJson } = require('./support/fake-dom');

const SL = loadSmartLists();

const ALL_MEDIA_TYPES = ['Movie', 'Series', 'Season', 'Episode', 'Audio', 'MusicAlbum', 'MusicVideo', 'Video',
    'Photo', 'Book', 'AudioBook', 'LiveTvChannel', 'Collection', 'Playlist'];
const AUDIO_CAPABLE = ['Movie', 'Episode', 'Audio', 'AudioBook', 'MusicVideo', 'Video'];
const VIDEO_CAPABLE = ['Movie', 'Episode', 'MusicVideo', 'Video'];

// For a table of name -> the media types that show it, check every name against each media type alone
function assertShownFor(table, isShown) {
    Object.keys(table).forEach(function (name) {
        const shownFor = ALL_MEDIA_TYPES.filter(function (mediaType) { return isShown(name, [mediaType]); });
        assert.deepEqual(shownFor, ALL_MEDIA_TYPES.filter(function (m) { return table[name].indexOf(m) !== -1; }), name);
    });
}

test('the media type list offered by the page is the one these tables cover', function () {
    assert.deepEqual(asJson(SL.mediaTypes.map(function (m) { return m.Value; })).sort(), ALL_MEDIA_TYPES.slice().sort());
});

// ===== Rule fields =====

const FIELD_MEDIA_TYPES = {
    NextUnwatched: ['Episode'],
    EpisodeNumber: ['Episode'],
    SeasonNumber: ['Episode', 'Season'],
    TrackNumber: ['Audio', 'AudioBook'],
    DiscNumber: ['Audio', 'AudioBook'],
    SeriesName: ['Episode', 'Video'],
    LastEpisodeAirDate: ['Series'],
    SeriesStatus: ['Series'],
    ExtraType: ['Video'],
    Album: ['Audio', 'AudioBook', 'MusicVideo'],
    Artists: ['Audio', 'AudioBook', 'MusicVideo'],
    AlbumArtists: ['Audio', 'AudioBook', 'MusicVideo']
};
['AudioBitrate', 'AudioSampleRate', 'AudioBitDepth', 'AudioCodec', 'AudioProfile', 'AvailableAudioCodecs',
    'AvailableAudioProfiles', 'AudioChannels', 'AudioLanguages', 'SubtitleLanguages'].forEach(function (field) {
    FIELD_MEDIA_TYPES[field] = AUDIO_CAPABLE;
});
['Resolution', 'AspectRatio', 'Framerate', 'VideoCodec', 'VideoProfile', 'VideoRange', 'VideoRangeType', 'Is3D'].forEach(function (field) {
    FIELD_MEDIA_TYPES[field] = VIDEO_CAPABLE;
});
['Name', 'ProductionYear', 'Genres', 'Studios', 'Tags', 'People', 'Actors', 'Collections', 'CommunityRating',
    'CriticRating', 'OfficialRating', 'Overview', 'DateCreated', 'ReleaseDate', 'IsFavorite', 'PlayCount',
    'PlaybackStatus', 'LastPlayedDate', 'SimilarTo', 'ExternalList', 'ItemType', 'FolderPath'].forEach(function (field) {
    FIELD_MEDIA_TYPES[field] = ALL_MEDIA_TYPES;
});

test('shouldShowField: each field is offered for exactly its media types (Collection list)', function () {
    assertShownFor(FIELD_MEDIA_TYPES, function (field, mediaTypes) {
        return SL.shouldShowField(field, mediaTypes, 'Collection', false);
    });
});

test('shouldShowField: one qualifying media type among several is enough', function () {
    assert.equal(SL.shouldShowField('NextUnwatched', ['Book', 'Episode'], 'Playlist'), true);
    assert.equal(SL.shouldShowField('AudioLanguages', ['Book', 'Photo'], 'Playlist'), false);
    assert.equal(SL.shouldShowField('AudioLanguages', ['Book', 'Audio'], 'Playlist'), true);
    assert.equal(SL.shouldShowField('Resolution', ['Audio', 'MusicVideo'], 'Playlist'), true);
});

test('shouldShowField: with no media type selected every field is offered, except SeriesStatus outside collections', function () {
    ['NextUnwatched', 'TrackNumber', 'ExtraType', 'Resolution', 'LastEpisodeAirDate'].forEach(function (field) {
        assert.equal(SL.shouldShowField(field, [], 'Playlist'), true, field);
        assert.equal(SL.shouldShowField(field, undefined, 'Playlist'), true, field);
    });
    assert.equal(SL.shouldShowField('SeriesStatus', [], 'Collection'), true);
    assert.equal(SL.shouldShowField('SeriesStatus', [], 'Playlist'), false);
    assert.equal(SL.shouldShowField('SeriesStatus', ['Series'], 'Playlist'), false);
    assert.equal(SL.shouldShowField('SeriesStatus', [], undefined), false);
});

test('shouldShowField: container-only selection limits fields to container metadata', function () {
    const containerFields = ['Name', 'Genres', 'Studios', 'ProductionYear', 'OfficialRating', 'DateCreated',
        'DateLastRefreshed', 'DateLastSaved', 'ReleaseDate', 'Collections'];
    containerFields.forEach(function (field) {
        assert.equal(SL.shouldShowField(field, ['Collection'], 'Collection', true), true, field);
    });
    ['People', 'Tags', 'CommunityRating', 'PlayCount', 'IsFavorite', 'SimilarTo'].forEach(function (field) {
        assert.equal(SL.shouldShowField(field, ['Collection', 'Playlist'], 'Collection', true), false, field);
        // the same fields come back once rules match by members
        assert.equal(SL.shouldShowField(field, ['Collection', 'Playlist'], 'Collection', false), true, field);
    });
});

test('filterFieldsByMediaType: nothing to filter returns the groups as given', function () {
    const groups = { Content: [{ Value: 'Name' }, { Value: 'SeriesStatus' }] };
    assert.equal(SL.filterFieldsByMediaType(groups, [], 'Collection'), groups);
    assert.equal(SL.filterFieldsByMediaType(groups, undefined, undefined), groups);
});

test('filterFieldsByMediaType: filters every group, keeping group order and non-list values', function () {
    const groups = {
        Content: [{ Value: 'Name' }, { Value: 'TrackNumber' }, { Value: 'SeriesStatus' }, { Value: 'Album' }],
        Video: [{ Value: 'Resolution' }, { Value: 'Is3D' }],
        Note: 'not a field list'
    };
    assert.deepEqual(asJson(SL.filterFieldsByMediaType(groups, ['Audio'], 'Playlist')), {
        Content: [{ Value: 'Name' }, { Value: 'TrackNumber' }, { Value: 'Album' }],
        Video: [],
        Note: 'not a field list'
    });
    // no media types on a playlist still drops the collection-only SeriesStatus
    assert.deepEqual(asJson(SL.filterFieldsByMediaType(groups, [], 'Playlist')).Content,
        [{ Value: 'Name' }, { Value: 'TrackNumber' }, { Value: 'Album' }]);
    assert.deepEqual(asJson(SL.filterFieldsByMediaType(groups, ['Collection'], 'Collection', true)).Content,
        [{ Value: 'Name' }]);
});

// ===== Sort options =====

const SORT_MEDIA_TYPES = {
    SeasonNumber: ['Episode'],
    EpisodeNumber: ['Episode'],
    SeriesName: ['Episode'],
    LastEpisodeAirDate: ['Series'],
    TrackNumber: ['Audio', 'MusicVideo', 'AudioBook'],
    AlbumName: ['Audio', 'MusicVideo'],
    Artist: ['Audio', 'MusicVideo'],
    Resolution: ['Movie', 'Episode', 'MusicVideo', 'Video'],
    Runtime: ['Movie', 'Episode', 'Audio', 'MusicVideo', 'Video', 'AudioBook']
};

test('shouldShowSortOption: each media-specific sort is offered for exactly its media types', function () {
    assertShownFor(SORT_MEDIA_TYPES, function (sort, mediaTypes) {
        return SL.shouldShowSortOption(sort, mediaTypes, false, false);
    });
});

test('shouldShowSortOption: every other sort is offered for every media type', function () {
    const general = SL.SORT_OPTIONS.map(function (o) { return o.value; }).filter(function (value) {
        return !SORT_MEDIA_TYPES[value] && value !== 'Similarity' && value !== 'External List Order';
    });
    assert.ok(general.indexOf('Name') !== -1 && general.indexOf('Round Robin') !== -1);
    const table = {};
    general.forEach(function (value) { table[value] = ALL_MEDIA_TYPES; });
    assertShownFor(table, function (sort, mediaTypes) { return SL.shouldShowSortOption(sort, mediaTypes, false, false); });
});

test('shouldShowSortOption: Similarity and External List Order need their rule', function () {
    assert.equal(SL.shouldShowSortOption('Similarity', ['Movie'], true, false), true);
    assert.equal(SL.shouldShowSortOption('Similarity', ['Movie'], false, true), false);
    assert.equal(SL.shouldShowSortOption('Similarity', ['Movie'], 'true', false), false);
    assert.equal(SL.shouldShowSortOption('External List Order', ['Movie'], false, true), true);
    assert.equal(SL.shouldShowSortOption('External List Order', ['Movie'], true, false), false);
});

test('shouldShowSortOption: with no media type selected every sort is offered, rule-gated ones too', function () {
    SL.SORT_OPTIONS.forEach(function (o) {
        assert.equal(SL.shouldShowSortOption(o.value, [], false, false), true, o.value);
    });
});

// ===== Field type categories =====

test('getFieldTypeCategory: the value editor category of each field', function () {
    const expected = {
        Genres: 'list', People: 'list', Directors: 'list', AudioLanguages: 'list', Collections: 'list',
        ProductionYear: 'numeric', RuntimeMinutes: 'numeric', CommunityRating: 'numeric',
        DateCreated: 'date', ReleaseDate: 'date', LastPlayedDate: 'date',
        IsFavorite: 'boolean', NextUnwatched: 'boolean', Is3D: 'boolean',
        ItemType: 'simple',
        // SeriesStatus is in SIMPLE_FIELDS, so getFieldTypeCategory's own 'seriesstatus' branch is never reached
        SeriesStatus: 'simple',
        Resolution: 'resolution',
        AspectRatio: 'aspectratio',
        PlaybackStatus: 'playback',
        ExtraType: 'extratype',
        Name: 'string', Overview: 'string', SimilarTo: 'string', FieldAddedLater: 'string'
    };
    Object.keys(expected).forEach(function (field) {
        assert.equal(SL.getFieldTypeCategory(field), expected[field], field);
    });
    assert.equal(SL.getFieldTypeCategory(''), 'unknown');
    assert.equal(SL.getFieldTypeCategory(undefined), 'unknown');
});

test('areFieldTypesCompatible: the value survives a switch within a category and between text and list', function () {
    const compatible = [
        ['Name', 'Overview'], ['Name', 'Genres'], ['Genres', 'Name'], ['Genres', 'Tags'],
        ['ProductionYear', 'PlayCount'], ['DateCreated', 'ReleaseDate'], ['IsFavorite', 'Is3D'],
        ['ItemType', 'SeriesStatus']
    ];
    const incompatible = [
        ['Name', 'ProductionYear'], ['ProductionYear', 'DateCreated'], ['Genres', 'IsFavorite'],
        ['PlaybackStatus', 'Name'], ['Resolution', 'AspectRatio'], ['ExtraType', 'ItemType'], ['DateCreated', 'Name']
    ];
    compatible.forEach(function (pair) { assert.equal(SL.areFieldTypesCompatible(pair[0], pair[1]), true, pair.join(' -> ')); });
    incompatible.forEach(function (pair) { assert.equal(SL.areFieldTypesCompatible(pair[0], pair[1]), false, pair.join(' -> ')); });
});
