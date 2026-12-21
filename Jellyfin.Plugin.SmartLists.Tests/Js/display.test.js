'use strict';
// DTO -> display text and data: how a saved list's sorts, schedules and runtime are shown,
// and how the editor reads a list's sorts back, including the legacy single-order shape.
const test = require('node:test');
const assert = require('node:assert/strict');
const { loadSmartLists } = require('./support/load-config');
const { asJson } = require('./support/fake-dom');

const SL = loadSmartLists();

// Times go through Intl, whose output depends on the ICU build (some put a narrow no-break
// space before AM/PM). The schedule tests pin everything around the time and replace the
// locale formatter, which formatSingleSchedule reaches through the namespace, with this one.
const scheduleSL = loadSmartLists();
scheduleSL.formatTimeForUser = function (hour, minute) { return '[' + hour + ':' + minute + ']'; };

// ===== Sort options =====

test('parseSortOptions: a list without an Order has the Default sort', function () {
    assert.deepEqual(asJson(SL.parseSortOptions({})), [{ SortBy: 'NoOrder', SortOrder: 'Ascending' }]);
});

test('parseSortOptions: SortOptions are returned as saved', function () {
    const sortOptions = [
        { SortBy: 'Round Robin', SortOrder: 'Ascending', GroupByField: 'Collections', WithinGroupOrder: 'AirDate', AirBlockWindowDays: 7 },
        { SortBy: 'Name (Ignore Articles)', SortOrder: 'Descending' }
    ];
    assert.deepEqual(asJson(SL.parseSortOptions({ Order: { SortOptions: sortOptions, Name: 'Random' } })), sortOptions);
});

test('parseSortOptions: the legacy Order.Name splits into sort and direction', function () {
    function legacy(name) { return asJson(SL.parseSortOptions({ Order: { Name: name, SortOptions: [] } })); }
    assert.deepEqual(legacy('Name Ascending'), [{ SortBy: 'Name', SortOrder: 'Ascending' }]);
    assert.deepEqual(legacy('ProductionYear Descending'), [{ SortBy: 'ProductionYear', SortOrder: 'Descending' }]);
    assert.deepEqual(legacy('Name (Ignore Articles) Descending'), [{ SortBy: 'Name (Ignore Articles)', SortOrder: 'Descending' }]);
    assert.deepEqual(legacy('PlayCount (owner) Descending'), [{ SortBy: 'PlayCount (owner)', SortOrder: 'Descending' }]);
    assert.deepEqual(legacy('Rule Block Order Ascending'), [{ SortBy: 'Rule Block Order', SortOrder: 'Ascending' }]);
});

test('parseSortOptions: legacy sorts without a direction are read as Ascending', function () {
    function legacy(name) { return asJson(SL.parseSortOptions({ Order: { Name: name } })); }
    assert.deepEqual(legacy('Random'), [{ SortBy: 'Random', SortOrder: 'Ascending' }]);
    assert.deepEqual(legacy('Shuffled Round Robin'), [{ SortBy: 'Shuffled Round Robin', SortOrder: 'Ascending' }]);
    assert.deepEqual(legacy('Least Recently Watched Round Robin'), [{ SortBy: 'Least Recently Watched Round Robin', SortOrder: 'Ascending' }]);
    assert.deepEqual(legacy('NoOrder'), [{ SortBy: 'NoOrder', SortOrder: 'Ascending' }]);
    assert.deepEqual(legacy('No Order'), [{ SortBy: 'NoOrder', SortOrder: 'Ascending' }]);
    assert.deepEqual(legacy('Default'), [{ SortBy: 'NoOrder', SortOrder: 'Ascending' }]);
});

test('parseSortOptions: an Order with neither shape falls back to Default', function () {
    assert.deepEqual(asJson(SL.parseSortOptions({ Order: {} })), [{ SortBy: 'NoOrder', SortOrder: 'Ascending' }]);
    assert.deepEqual(asJson(SL.parseSortOptions({ Order: { SortOptions: [], Name: '' } })), [{ SortBy: 'NoOrder', SortOrder: 'Ascending' }]);
});

test('formatSortDisplay: sorts joined with arrows, Default for none', function () {
    assert.equal(SL.formatSortDisplay({}), 'Default');
    assert.equal(SL.formatSortDisplay({ Order: {} }), 'Default');
    assert.equal(SL.formatSortDisplay({ Order: { SortOptions: [
        { SortBy: 'ProductionYear', SortOrder: 'Descending' },
        { SortBy: 'Name', SortOrder: 'Ascending' }
    ] } }), 'ProductionYear Descending → Name Ascending');
});

test('formatSortDisplay: Ignore Articles, child items, and no direction for orderless sorts', function () {
    function display(opt) { return SL.formatSortDisplay({ Order: { SortOptions: [opt] } }); }
    assert.equal(display({ SortBy: 'Name (Ignore Articles)', SortOrder: 'Ascending' }), 'Name (Ignore Article \'The\') Ascending');
    assert.equal(display({ SortBy: 'SeriesName (Ignore Articles)', SortOrder: 'Descending' }), 'Series Name (Ignore Article \'The\') Descending');
    assert.equal(display({ SortBy: 'DateCreated', SortOrder: 'Descending', UseChildValues: true }), 'DateCreated Descending (child items)');
    assert.equal(display({ SortBy: 'Random', SortOrder: 'Ascending' }), 'Random');
    assert.equal(display({ SortBy: 'Random Round Robin', SortOrder: 'Ascending' }), 'Random Round Robin');
    assert.equal(display({ SortBy: 'NoOrder', SortOrder: 'Ascending' }), 'Default');
    assert.equal(display({ SortBy: 'No Order', SortOrder: 'Ascending' }), 'Default');
    assert.equal(display({ SortBy: 'Default', SortOrder: 'Ascending' }), 'Default');
});

test('formatSortDisplay: the legacy Order.Name is shown as saved', function () {
    assert.equal(SL.formatSortDisplay({ Order: { Name: 'Name Descending' } }), 'Name Descending');
});

// ===== Schedules =====

test('formatSingleSchedule: Daily and Weekly, with defaults for a missing time and day', function () {
    assert.equal(scheduleSL.formatSingleSchedule({ Trigger: 'Daily', Time: '03:05:00' }), 'Daily at [3:5]');
    assert.equal(scheduleSL.formatSingleSchedule({ Trigger: 'Daily' }), 'Daily at [0:0]');
    assert.equal(scheduleSL.formatSingleSchedule({ Trigger: 'Weekly', DayOfWeek: 6, Time: '22:30:00' }), 'Weekly on Saturday at [22:30]');
    assert.equal(scheduleSL.formatSingleSchedule({ Trigger: 'Weekly', DayOfWeek: 0, Time: '07:00:00' }), 'Weekly on Sunday at [7:0]');
    assert.equal(scheduleSL.formatSingleSchedule({ Trigger: 'Weekly', DayOfWeek: null }), 'Weekly on Sunday at [0:0]');
});

test('formatSingleSchedule: Monthly and Yearly ordinals', function () {
    const expected = { 1: '1st', 2: '2nd', 3: '3rd', 4: '4th', 11: '11th', 12: '12th', 13: '13th', 21: '21st', 22: '22nd', 23: '23rd', 30: '30th', 31: '31st' };
    Object.keys(expected).forEach(function (day) {
        assert.equal(scheduleSL.formatSingleSchedule({ Trigger: 'Monthly', DayOfMonth: Number(day), Time: '01:00:00' }),
            'Monthly on the ' + expected[day] + ' at [1:0]');
    });
    assert.equal(scheduleSL.formatSingleSchedule({ Trigger: 'Monthly' }), 'Monthly on the 1st at [0:0]');
    assert.equal(scheduleSL.formatSingleSchedule({ Trigger: 'Yearly', Month: 12, DayOfMonth: 25, Time: '18:45:00' }), 'Yearly on December 25th at [18:45]');
    assert.equal(scheduleSL.formatSingleSchedule({ Trigger: 'Yearly' }), 'Yearly on January 1st at [0:0]');
});

test('formatSingleSchedule: Interval names the known intervals and shows others raw', function () {
    const named = {
        '00:15:00': 'Every 15 minutes',
        '00:30:00': 'Every 30 minutes',
        '01:00:00': 'Every hour',
        '02:00:00': 'Every 2 hours',
        '03:00:00': 'Every 3 hours',
        '04:00:00': 'Every 4 hours',
        '06:00:00': 'Every 6 hours',
        '08:00:00': 'Every 8 hours',
        '12:00:00': 'Every 12 hours',
        '24:00:00': 'Every 24 hours',
        '1.00:00:00': 'Every 24 hours'
    };
    Object.keys(named).forEach(function (interval) {
        assert.equal(SL.formatSingleSchedule({ Trigger: 'Interval', Interval: interval }), named[interval]);
    });
    assert.equal(SL.formatSingleSchedule({ Trigger: 'Interval' }), 'Every 24 hours');
    assert.equal(SL.formatSingleSchedule({ Trigger: 'Interval', Interval: '05:00:00' }), 'Every 05:00:00');
});

test('formatSingleSchedule: an unknown trigger is shown by name', function () {
    assert.equal(SL.formatSingleSchedule({ Trigger: 'None' }), 'None');
    assert.equal(SL.formatSingleSchedule({}), 'Unknown');
});

test('formatScheduleDisplay and formatVisibilityScheduleDisplay join schedules with bullets', function () {
    assert.equal(SL.formatScheduleDisplay({}), 'None');
    assert.equal(SL.formatScheduleDisplay({ Schedules: [] }), 'None');
    assert.equal(SL.formatScheduleDisplay({ Schedules: [
        { Trigger: 'Interval', Interval: '01:00:00' }, { Trigger: 'Interval', Interval: '00:15:00' }
    ] }), 'Every hour • Every 15 minutes');
    assert.equal(SL.formatVisibilityScheduleDisplay({}), 'None');
    // anything but Enable is shown as Disable
    assert.equal(SL.formatVisibilityScheduleDisplay({ VisibilitySchedules: [
        { Action: 'Enable', Trigger: 'Interval', Interval: '06:00:00' },
        { Action: 'Disable', Trigger: 'Interval', Interval: '12:00:00' },
        { Trigger: 'Interval', Interval: '24:00:00' }
    ] }), 'Enable: Every 6 hours • Disable: Every 12 hours • Disable: Every 24 hours');
});

test('formatTimeFallback: 12-hour and 24-hour clocks', function () {
    assert.equal(SL.formatTimeFallback(0, 5, true), '12:05 AM');
    assert.equal(SL.formatTimeFallback(11, 59, true), '11:59 AM');
    assert.equal(SL.formatTimeFallback(12, 0, true), '12:00 PM');
    assert.equal(SL.formatTimeFallback(13, 30, true), '1:30 PM');
    assert.equal(SL.formatTimeFallback(9, 7, false), '09:07');
    assert.equal(SL.formatTimeFallback(23, 45, false), '23:45');
});

test('getDayNameFromValue: numbers and numeric strings, Sunday for anything else', function () {
    assert.equal(SL.getDayNameFromValue(0), 'Sunday');
    assert.equal(SL.getDayNameFromValue(3), 'Wednesday');
    assert.equal(SL.getDayNameFromValue('6'), 'Saturday');
    assert.equal(SL.getDayNameFromValue(7), 'Sunday');
    assert.equal(SL.getDayNameFromValue('x'), 'Sunday');
});

// ===== Runtime =====

test('formatRuntime: hours and minutes under a day, rounded to the minute', function () {
    assert.equal(SL.formatRuntime(0), null);
    assert.equal(SL.formatRuntime(-5), null);
    assert.equal(SL.formatRuntime(undefined), null);
    assert.equal(SL.formatRuntime(0.4), '0m');
    assert.equal(SL.formatRuntime(0.5), '1m');
    assert.equal(SL.formatRuntime(45), '45m');
    assert.equal(SL.formatRuntime(59.6), '1h'); // rounds up to a whole hour
    assert.equal(SL.formatRuntime(60), '1h');
    assert.equal(SL.formatRuntime(222), '3h 42m');
});

test('formatRuntime: a day or more is rounded to the hour', function () {
    assert.equal(SL.formatRuntime(1440), '1d');
    assert.equal(SL.formatRuntime(1469), '1d');
    assert.equal(SL.formatRuntime(1470), '1d 1h');
    assert.equal(SL.formatRuntime(3240), '2d 6h');
    assert.equal(SL.formatRuntime(2879.9), '2d');
});

test('formatRuntime: just under a day that rounds up to 24 hours reads as a day', { todo: 'shows "24h"; formatRuntimeLong rolls the same value over to "1 day"' }, function () {
    assert.equal(SL.formatRuntime(1439.6), '1d');
});

test('formatRuntimeLong: days, hours and minutes in words, with roll-over on rounding', function () {
    assert.equal(SL.formatRuntimeLong(0), null);
    assert.equal(SL.formatRuntimeLong(-1), null);
    assert.equal(SL.formatRuntimeLong(0.3), '0 minutes');
    assert.equal(SL.formatRuntimeLong(1), '1 minute');
    assert.equal(SL.formatRuntimeLong(61), '1 hour 1 minute');
    assert.equal(SL.formatRuntimeLong(122), '2 hours 2 minutes');
    assert.equal(SL.formatRuntimeLong(59.5), '1 hour');
    assert.equal(SL.formatRuntimeLong(1439.5), '1 day');
    assert.equal(SL.formatRuntimeLong(1440), '1 day');
    assert.equal(SL.formatRuntimeLong(2 * 1440 + 3 * 60 + 1), '2 days 3 hours 1 minute');
});

// ===== People fields =====

test('getPeopleFieldDisplayName: people roles read "People (role)", other fields pass through', function () {
    const expected = {
        People: 'People (All)', Actors: 'People (Actors)', Directors: 'People (Directors)', Composers: 'People (Composers)',
        Writers: 'People (Writers)', GuestStars: 'People (Guest Stars)', Producers: 'People (Producers)',
        Conductors: 'People (Conductors)', Lyricists: 'People (Lyricists)', Arrangers: 'People (Arrangers)',
        SoundEngineers: 'People (Sound Engineers)', Mixers: 'People (Mixers)', Remixers: 'People (Remixers)',
        Creators: 'People (Creators)', PersonArtists: 'People (Artists)', PersonAlbumArtists: 'People (Album Artists)',
        Authors: 'People (Authors)', Illustrators: 'People (Illustrators)', Pencilers: 'People (Pencilers)',
        Inkers: 'People (Inkers)', Colorists: 'People (Colorists)', Letterers: 'People (Letterers)',
        CoverArtists: 'People (Cover Artists)', Editors: 'People (Editors)', Translators: 'People (Translators)'
    };
    Object.keys(expected).forEach(function (field) {
        assert.equal(SL.getPeopleFieldDisplayName(field), expected[field]);
    });
    assert.equal(SL.getPeopleFieldDisplayName('Genres'), 'Genres');
    assert.equal(SL.getPeopleFieldDisplayName('Artists'), 'Artists'); // the music field, not the people role
});

test('getPeopleFieldDisplayName: every people field the rule editor knows has a display name', { todo: 'ActorRoles has none, so a rule card shows the raw "ActorRoles"' }, function () {
    Object.keys(SL.getPeopleFieldMap()).forEach(function (field) {
        assert.match(SL.getPeopleFieldDisplayName(field), /^People \(/, field);
    });
});
