'use strict';
// The form -> JSON collectors: what the list editor sends to the API on save. A rule or an
// option lost or mis-set here is saved without any error, so every test pins the exact JSON.
const test = require('node:test');
const assert = require('node:assert/strict');
const { loadSmartLists } = require('./support/load-config');
const { el, asJson } = require('./support/fake-dom');

const SL = loadSmartLists();

// ===== Rules =====

// A rule row: field and operator selects, the visible value input, plus any option controls
function ruleRow(field, operator, value, controls) {
    return el({}, Object.assign({
        '.rule-field-select': el({ value: field }),
        '.rule-operator-select': el({ value: operator }),
        '.rule-value-input': el({ value: value })
    }, controls));
}

// The value container of an IsIn/IsNotIn rule; its hidden input holds the joined values
function hiddenValue(value) {
    return { '.rule-value-container': el({}, { 'input[type="hidden"].rule-value-input': el({ value: value }) }) };
}

function control(selector, value) {
    const controls = {};
    controls[selector] = el({ value: value });
    return controls;
}

function group(rows, maxItems) {
    const children = { '.rule-row': rows };
    if (maxItems !== undefined) {
        children['.group-max-items-input'] = el({ value: maxItems });
    }
    return el({}, children);
}

// The edit page: the main rule groups and the media types ticked in the media type multi-select
function rulesPage(groups, mediaTypes) {
    return el({}, {
        '#rules-container': el({}, { '.logic-group': groups }),
        '#mediaTypesMultiSelectOptions': el({}, {
            '.media-type-multi-select-checkbox:checked': (mediaTypes || []).map(function (m) { return el({ value: m }); })
        })
    });
}

function collectRules(groups, mediaTypes) {
    return asJson(SL.collectRulesFromForm(rulesPage(groups, mediaTypes)));
}

// The expressions saved for one group of rows; [] when the whole group is dropped
function expressions(rows, mediaTypes) {
    const sets = collectRules([group(rows)], mediaTypes);
    return sets.length ? sets[0].Expressions : [];
}

function rule(memberName, operator, targetValue, options) {
    return Object.assign({ MemberName: memberName, Operator: operator, TargetValue: targetValue }, options);
}

test('collectRulesFromForm: a page without a rules container yields no expression sets', function () {
    assert.deepEqual(asJson(SL.collectRulesFromForm(el())), []);
});

test('collectRulesFromForm: a plain rule saves only MemberName, Operator and TargetValue', function () {
    assert.deepEqual(expressions([ruleRow('Name', 'Contains', 'Alien')], ['Movie']), [
        rule('Name', 'Contains', 'Alien')
    ]);
});

test('collectRulesFromForm: rows without a field, an operator or a value are dropped', function () {
    assert.deepEqual(expressions([
        ruleRow('', 'Contains', 'x'),
        ruleRow('Name', '', 'x'),
        ruleRow('Name', 'Contains', ''),
        ruleRow('Name', 'Contains', 'kept')
    ]), [rule('Name', 'Contains', 'kept')]);
});

test('collectRulesFromForm: IsEmpty and IsNotEmpty are kept without a value', function () {
    assert.deepEqual(expressions([
        ruleRow('Overview', 'IsEmpty', ''),
        ruleRow('Tags', 'IsNotEmpty', '')
    ]), [rule('Overview', 'IsEmpty', ''), rule('Tags', 'IsNotEmpty', '')]);
});

test('collectRulesFromForm: the value is sent as typed; "0" and whitespace count as values', function () {
    assert.deepEqual(expressions([
        ruleRow('PlayCount', 'Equal', '0'),
        ruleRow('Name', 'Contains', ' ')
    ]), [rule('PlayCount', 'Equal', '0'), rule('Name', 'Contains', ' ')]);
});

test('collectRulesFromForm: a group whose rows are all dropped is left out, MaxItems included', function () {
    assert.deepEqual(collectRules([
        group([ruleRow('Name', 'Contains', '')], '5'),
        group([ruleRow('Name', 'Contains', 'b')])
    ]), [{ Expressions: [rule('Name', 'Contains', 'b')] }]);
});

test('collectRulesFromForm: IsIn and IsNotIn read the hidden input in the value container', function () {
    assert.deepEqual(expressions([
        // the hidden input wins over the visible one, which holds the half-typed next value
        ruleRow('Genres', 'IsIn', 'Dra', hiddenValue('Action;Comedy')),
        ruleRow('Genres', 'IsNotIn', 'typed', hiddenValue('')),
        // a value container with no hidden input means no value: dropped
        ruleRow('Genres', 'IsIn', 'typed', { '.rule-value-container': el() }),
        // no value container at all: falls back to the visible input
        ruleRow('Studios', 'IsNotIn', 'Pixar')
    ]), [rule('Genres', 'IsIn', 'Action;Comedy'), rule('Studios', 'IsNotIn', 'Pixar')]);
});

test('collectRulesFromForm: NewerThan and OlderThan save number:unit, dropped when either is missing', function () {
    assert.deepEqual(expressions([
        ruleRow('DateCreated', 'NewerThan', '3', control('.rule-value-unit', 'months')),
        ruleRow('LastPlayedDate', 'OlderThan', '2', control('.rule-value-unit', 'weeks')),
        ruleRow('DateCreated', 'NewerThan', '', control('.rule-value-unit', 'days')),
        ruleRow('DateCreated', 'OlderThan', '4', control('.rule-value-unit', '')),
        // no unit select: the raw number
        ruleRow('ReleaseDate', 'NewerThan', '5')
    ]), [
        rule('DateCreated', 'NewerThan', '3:months'),
        rule('LastPlayedDate', 'OlderThan', '2:weeks'),
        rule('ReleaseDate', 'NewerThan', '5')
    ]);
});

test('collectRulesFromForm: People saves the role picked in the people submenu', function () {
    assert.deepEqual(expressions([
        ruleRow('People', 'Contains', 'Nolan', control('.rule-people-select', 'Directors')),
        ruleRow('People', 'Contains', 'Hanks', control('.rule-people-select', '')),
        ruleRow('People', 'Contains', 'Weaver')
    ]), [
        rule('Directors', 'Contains', 'Nolan'),
        rule('People', 'Contains', 'Hanks'),
        rule('People', 'Contains', 'Weaver')
    ]);
});

test('collectRulesFromForm: RuntimeUnit is saved only for a RuntimeMinutes rule in seconds', function () {
    assert.deepEqual(expressions([
        ruleRow('RuntimeMinutes', 'LessThan', '90', control('.rule-runtime-unit', 'seconds')),
        ruleRow('RuntimeMinutes', 'LessThan', '90', control('.rule-runtime-unit', 'minutes')),
        ruleRow('PlayCount', 'LessThan', '90', control('.rule-runtime-unit', 'seconds'))
    ], ['Movie']), [
        rule('RuntimeMinutes', 'LessThan', '90', { RuntimeUnit: 'seconds' }),
        rule('RuntimeMinutes', 'LessThan', '90'),
        rule('PlayCount', 'LessThan', '90')
    ]);
});

test('collectRulesFromForm: UserId is saved when a specific user is picked', function () {
    assert.deepEqual(expressions([
        ruleRow('IsFavorite', 'Equal', 'true', control('.rule-user-select', 'user-1')),
        ruleRow('IsFavorite', 'Equal', 'true', control('.rule-user-select', ''))
    ]), [
        rule('IsFavorite', 'Equal', 'true', { UserId: 'user-1' }),
        rule('IsFavorite', 'Equal', 'true')
    ]);
});

test('collectRulesFromForm: IncludeUnwatchedSeries is saved only as false, and only with Episode selected', function () {
    const rows = [
        ruleRow('NextUnwatched', 'Equal', 'true', control('.rule-nextunwatched-select', 'false')),
        ruleRow('NextUnwatched', 'Equal', 'true', control('.rule-nextunwatched-select', 'true'))
    ];
    assert.deepEqual(expressions(rows, ['Episode']), [
        rule('NextUnwatched', 'Equal', 'true', { IncludeUnwatchedSeries: false }),
        rule('NextUnwatched', 'Equal', 'true')
    ]);
    assert.deepEqual(expressions(rows, ['Movie']), [
        rule('NextUnwatched', 'Equal', 'true'),
        rule('NextUnwatched', 'Equal', 'true')
    ]);
});

test('collectRulesFromForm: IncludeUnknownDates is saved for ReleaseDate and LastEpisodeAirDate only', function () {
    assert.deepEqual(expressions([
        ruleRow('ReleaseDate', 'After', '2020-01-01', control('.rule-unknowndate-select', 'true')),
        ruleRow('LastEpisodeAirDate', 'After', '2020-01-01', control('.rule-unknowndate-select', 'true')),
        ruleRow('ReleaseDate', 'After', '2020-01-01', control('.rule-unknowndate-select', 'false')),
        ruleRow('DateCreated', 'After', '2020-01-01', control('.rule-unknowndate-select', 'true'))
    ]), [
        rule('ReleaseDate', 'After', '2020-01-01', { IncludeUnknownDates: true }),
        rule('LastEpisodeAirDate', 'After', '2020-01-01', { IncludeUnknownDates: true }),
        rule('ReleaseDate', 'After', '2020-01-01'),
        rule('DateCreated', 'After', '2020-01-01')
    ]);
});

test('collectRulesFromForm: Collections saves IncludeEpisodesWithinSeries only with Episode selected', function () {
    const row = ruleRow('Collections', 'Contains', 'Marvel', control('.rule-collections-select', 'true'));
    assert.deepEqual(expressions([row], ['Episode']), [
        rule('Collections', 'Contains', 'Marvel', { IncludeEpisodesWithinSeries: true })
    ]);
    assert.deepEqual(expressions([row], ['Movie']), [rule('Collections', 'Contains', 'Marvel')]);
    assert.deepEqual(expressions([
        ruleRow('Collections', 'Contains', 'Marvel', control('.rule-collections-select', 'false'))
    ], ['Episode']), [rule('Collections', 'Contains', 'Marvel')]);
});

test('collectRulesFromForm: CollectionSearchDepth is a whole number from 1 to 10, left out at 0', function () {
    function depth(value) {
        return expressions([
            ruleRow('Collections', 'Contains', 'Marvel', control('.rule-collections-depth-input', value))
        ], ['Movie'])[0].CollectionSearchDepth;
    }
    assert.equal(depth('3'), 3);
    assert.equal(depth('10'), 10);
    assert.equal(depth('15'), 10);
    assert.equal(depth('2.7'), 2);
    assert.equal(depth('0'), undefined);
    assert.equal(depth('-2'), undefined);
    assert.equal(depth(''), undefined);
    assert.equal(depth('abc'), undefined);
});

test('collectRulesFromForm: Name rules carry the search depth only when Collection is a selected media type', function () {
    const row = ruleRow('Name', 'Contains', 'Saga', control('.rule-collections-depth-input', '12'));
    assert.deepEqual(expressions([row], ['Collection']), [
        rule('Name', 'Contains', 'Saga', { CollectionSearchDepth: 10 })
    ]);
    assert.deepEqual(expressions([row], ['Movie']), [rule('Name', 'Contains', 'Saga')]);
});

test('collectRulesFromForm: Tags, Studios and IsFavorite parent options', function () {
    assert.deepEqual(expressions([
        ruleRow('Tags', 'Contains', 'a', control('.rule-tags-select', 'only')),
        ruleRow('Tags', 'Contains', 'a', control('.rule-tags-select', 'true')),
        ruleRow('Tags', 'Contains', 'a', control('.rule-tags-select', 'false')),
        ruleRow('Studios', 'Contains', 'b', control('.rule-studios-select', 'only')),
        ruleRow('Studios', 'Contains', 'b', control('.rule-studios-select', 'true')),
        ruleRow('Studios', 'Contains', 'b', control('.rule-studios-select', 'false')),
        ruleRow('IsFavorite', 'Equal', 'true', control('.rule-isfavorite-select', 'only')),
        ruleRow('IsFavorite', 'Equal', 'true', control('.rule-isfavorite-select', 'true')),
        ruleRow('IsFavorite', 'Equal', 'true', control('.rule-isfavorite-select', 'false'))
    ]), [
        rule('Tags', 'Contains', 'a', { OnlyParentTags: true, IncludeParentTags: true }),
        rule('Tags', 'Contains', 'a', { IncludeParentTags: true }),
        rule('Tags', 'Contains', 'a'),
        rule('Studios', 'Contains', 'b', { OnlyParentStudios: true, IncludeParentStudios: true }),
        rule('Studios', 'Contains', 'b', { IncludeParentStudios: true }),
        rule('Studios', 'Contains', 'b'),
        rule('IsFavorite', 'Equal', 'true', { OnlyParentFavorite: true, IncludeParentFavorite: true }),
        rule('IsFavorite', 'Equal', 'true', { IncludeParentFavorite: true }),
        rule('IsFavorite', 'Equal', 'true')
    ]);
});

test('collectRulesFromForm: Genres parent options, including album genres only', function () {
    assert.deepEqual(expressions([
        ruleRow('Genres', 'Contains', 'Rock', control('.rule-genres-select', 'only')),
        ruleRow('Genres', 'Contains', 'Rock', control('.rule-genres-select', 'album')),
        ruleRow('Genres', 'Contains', 'Rock', control('.rule-genres-select', 'true')),
        ruleRow('Genres', 'Contains', 'Rock', control('.rule-genres-select', 'false'))
    ]), [
        rule('Genres', 'Contains', 'Rock', { OnlyParentGenres: true, IncludeParentGenres: true }),
        rule('Genres', 'Contains', 'Rock', { OnlyAlbumGenres: true }),
        rule('Genres', 'Contains', 'Rock', { IncludeParentGenres: true }),
        rule('Genres', 'Contains', 'Rock')
    ]);
});

test('collectRulesFromForm: an option control belonging to another field is ignored', function () {
    assert.deepEqual(expressions([
        ruleRow('Genres', 'Contains', 'Rock', control('.rule-tags-select', 'only')),
        ruleRow('Tags', 'Contains', 'x', control('.rule-genres-select', 'album')),
        ruleRow('Name', 'Contains', 'y', control('.rule-isfavorite-select', 'true'))
    ]), [rule('Genres', 'Contains', 'Rock'), rule('Tags', 'Contains', 'x'), rule('Name', 'Contains', 'y')]);
});

test('collectRulesFromForm: OnlyDefaultAudioLanguage needs an audio-capable media type', function () {
    const row = ruleRow('AudioLanguages', 'Contains', 'eng', control('.rule-audiolanguages-select', 'true'));
    ['Movie', 'Episode', 'Audio', 'AudioBook', 'MusicVideo', 'Video'].forEach(function (mediaType) {
        assert.deepEqual(expressions([row], [mediaType]), [
            rule('AudioLanguages', 'Contains', 'eng', { OnlyDefaultAudioLanguage: true })
        ], mediaType);
    });
    assert.deepEqual(expressions([row], ['Book', 'Photo']), [rule('AudioLanguages', 'Contains', 'eng')]);
    assert.deepEqual(expressions([
        ruleRow('AudioLanguages', 'Contains', 'eng', control('.rule-audiolanguages-select', 'false'))
    ], ['Movie']), [rule('AudioLanguages', 'Contains', 'eng')]);
});

test('collectRulesFromForm: group MaxItems is a positive whole number or left out', function () {
    function maxItems(value) {
        return collectRules([group([ruleRow('Name', 'Contains', 'a')], value)])[0].MaxItems;
    }
    assert.equal(maxItems('25'), 25);
    assert.equal(maxItems('7.9'), 7);
    assert.equal(maxItems('0'), undefined);
    assert.equal(maxItems('-5'), undefined);
    assert.equal(maxItems(''), undefined);
    assert.equal(maxItems('abc'), undefined);
    assert.equal(maxItems(undefined), undefined);
});

test('collectRulesFromForm: groups keep their order, each with its own MaxItems', function () {
    assert.deepEqual(collectRules([
        group([ruleRow('Genres', 'Contains', 'Drama'), ruleRow('ProductionYear', 'GreaterThan', '2000')], '10'),
        group([ruleRow('Genres', 'Contains', 'Comedy')]),
        group([ruleRow('Name', 'MatchRegex', '^The')], '3')
    ], ['Movie']), [
        { Expressions: [rule('Genres', 'Contains', 'Drama'), rule('ProductionYear', 'GreaterThan', '2000')], MaxItems: 10 },
        { Expressions: [rule('Genres', 'Contains', 'Comedy')] },
        { Expressions: [rule('Name', 'MatchRegex', '^The')], MaxItems: 3 }
    ]);
});

test('collectRulesFromForm: the bumper scope reads the bumper rules and the bumper media type', function () {
    const page = el({}, {
        '#rules-container': el({}, { '.logic-group': [group([ruleRow('Name', 'Contains', 'main')])] }),
        '#mediaTypesMultiSelectOptions': el({}, { '.media-type-multi-select-checkbox:checked': [el({ value: 'Movie' })] }),
        '#bumper-rules-container': el({}, { '.logic-group': [group([
            ruleRow('NextUnwatched', 'Equal', 'true', control('.rule-nextunwatched-select', 'false'))
        ])] }),
        '#bumperMediaType': el({ value: 'Episode' })
    });
    // Episode is the bumper's media type, not the list's, and it decides the option
    assert.deepEqual(asJson(SL.collectRulesFromForm(page, 'bumper')), [
        { Expressions: [rule('NextUnwatched', 'Equal', 'true', { IncludeUnwatchedSeries: false })] }
    ]);
    assert.deepEqual(asJson(SL.collectRulesFromForm(page)), [{ Expressions: [rule('Name', 'Contains', 'main')] }]);
});

// ===== Bumpers =====

// The bumper part of the edit page: { mediaType, interval, breakSize, order, alternate }, absent
// keys have no control. rules replaces the one-rule bumper container; null leaves it out.
function bumperPage(fields) {
    const children = {};
    const rules = fields.rules !== undefined
        ? fields.rules
        : el({}, { '.logic-group': [group([ruleRow('Name', 'Contains', 'ident')])] });
    if (rules !== null) children['#bumper-rules-container'] = rules;
    if (fields.mediaType !== undefined) children['#bumperMediaType'] = el({ value: fields.mediaType });
    if (fields.interval !== undefined) children['#bumperInterval'] = el({ value: fields.interval });
    if (fields.breakSize !== undefined) children['#bumperBreakSize'] = el({ value: fields.breakSize });
    if (fields.order !== undefined) children['#bumperOrder'] = el({ value: fields.order });
    if (fields.alternate !== undefined) children['#bumperAlternateRuleGroups'] = el({ checked: fields.alternate });
    return el({}, children);
}

const IDENT_RULES = [{ Expressions: [rule('Name', 'Contains', 'ident')] }];

test('collectBumperConfigFromForm: no bumper media type means bumpers are off', function () {
    assert.deepEqual(asJson(SL.collectBumperConfigFromForm(el())), { valid: true, config: null });
    assert.deepEqual(asJson(SL.collectBumperConfigFromForm(bumperPage({ mediaType: '' }))), { valid: true, config: null });
});

test('collectBumperConfigFromForm: a media type without a complete bumper rule blocks the save', function () {
    const incomplete = el({}, { '.logic-group': [group([ruleRow('Name', 'Contains', '')])] });
    assert.deepEqual(asJson(SL.collectBumperConfigFromForm(bumperPage({ mediaType: 'Video', rules: incomplete }))),
        { valid: false, config: null });
    assert.deepEqual(asJson(SL.collectBumperConfigFromForm(bumperPage({ mediaType: 'Video', rules: null }))),
        { valid: false, config: null });
});

test('collectBumperConfigFromForm: a complete bumper section', function () {
    assert.deepEqual(asJson(SL.collectBumperConfigFromForm(bumperPage({
        mediaType: 'Video', interval: '3', breakSize: '2', order: 'ReleaseDate', alternate: true
    }))), {
        valid: true,
        config: {
            ExpressionSets: IDENT_RULES,
            MediaTypes: ['Video'],
            BumperOrder: 'ReleaseDate',
            Interval: 3,
            BreakSize: 2,
            AlternateRuleGroups: true
        }
    });
});

test('collectBumperConfigFromForm: missing or invalid numbers fall back to 1, a missing order to Random', function () {
    const defaults = { ExpressionSets: IDENT_RULES, MediaTypes: ['Audio'], BumperOrder: 'Random', Interval: 1, BreakSize: 1, AlternateRuleGroups: false };
    assert.deepEqual(asJson(SL.collectBumperConfigFromForm(bumperPage({ mediaType: 'Audio' }))).config, defaults);
    [['0', '0'], ['-3', '-1'], ['', ''], ['abc', 'x']].forEach(function (pair) {
        assert.deepEqual(asJson(SL.collectBumperConfigFromForm(bumperPage({
            mediaType: 'Audio', interval: pair[0], breakSize: pair[1], order: '', alternate: false
        }))).config, defaults, pair.join(','));
    });
    const fractions = SL.collectBumperConfigFromForm(bumperPage({ mediaType: 'Audio', interval: '2.5', breakSize: '4.9' })).config;
    assert.equal(fractions.Interval, 2);
    assert.equal(fractions.BreakSize, 4);
});

// ===== Sorts =====

// A sort box: { by, order, ignoreArticles, groupBy, withinGroup, airWindow }; absent keys have no control
function sortBox(fields) {
    const children = {};
    if (fields.by !== undefined) children['[id^="sort-by-"]'] = el({ value: fields.by });
    if (fields.order !== undefined) children['[id^="sort-order-"]'] = el({ value: fields.order });
    if (fields.ignoreArticles !== undefined) children['[id^="sort-ignore-articles-"]'] = el({ checked: fields.ignoreArticles });
    if (fields.groupBy !== undefined) children['[id^="sort-groupby-"]'] = el({ value: fields.groupBy });
    if (fields.withinGroup !== undefined) children['[id^="sort-withingroup-"]'] = el({ value: fields.withinGroup });
    if (fields.airWindow !== undefined) children['[id^="sort-airwindow-"]'] = el({ value: fields.airWindow });
    return el({}, children);
}

function collectSorts(boxes) {
    return asJson(SL.collectSortsFromForm(el({}, { '#sorts-container': el({}, { '.sort-box': boxes }) })));
}

test('collectSortsFromForm: a page without a sorts container yields no sorts', function () {
    assert.deepEqual(asJson(SL.collectSortsFromForm(el())), []);
});

test('collectSortsFromForm: boxes without a Sort By value are skipped; order is kept', function () {
    assert.deepEqual(collectSorts([
        sortBox({ by: 'ProductionYear', order: 'Descending' }),
        sortBox({ by: '', order: 'Descending' }),
        sortBox({ order: 'Ascending' }),
        sortBox({ by: 'Name', order: 'Ascending' })
    ]), [
        { SortBy: 'ProductionYear', SortOrder: 'Descending' },
        { SortBy: 'Name', SortOrder: 'Ascending' }
    ]);
});

test('collectSortsFromForm: Ignore Articles renames Name and SeriesName only', function () {
    assert.deepEqual(collectSorts([
        sortBox({ by: 'Name', order: 'Ascending', ignoreArticles: true }),
        sortBox({ by: 'SeriesName', order: 'Descending', ignoreArticles: true }),
        sortBox({ by: 'Name', order: 'Ascending', ignoreArticles: false }),
        sortBox({ by: 'DateCreated', order: 'Descending', ignoreArticles: true })
    ]), [
        { SortBy: 'Name (Ignore Articles)', SortOrder: 'Ascending' },
        { SortBy: 'SeriesName (Ignore Articles)', SortOrder: 'Descending' },
        { SortBy: 'Name', SortOrder: 'Ascending' },
        { SortBy: 'DateCreated', SortOrder: 'Descending' }
    ]);
});

test('collectSortsFromForm: sorts without a direction are always saved Ascending', function () {
    const orderless = ['Random', 'NoOrder', 'Random Round Robin', 'Shuffled Round Robin', 'Least Recently Watched Round Robin'];
    assert.deepEqual(collectSorts(orderless.map(function (by) { return sortBox({ by: by, order: 'Descending' }); })),
        orderless.map(function (by) { return { SortBy: by, SortOrder: 'Ascending' }; }));
    // a sort with a direction but no order select also defaults to Ascending
    assert.deepEqual(collectSorts([sortBox({ by: 'CommunityRating' })]), [{ SortBy: 'CommunityRating', SortOrder: 'Ascending' }]);
});

test('collectSortsFromForm: round robin sorts save GroupByField and, except Shuffled, WithinGroupOrder', function () {
    assert.deepEqual(collectSorts([
        sortBox({ by: 'Round Robin', order: 'Descending', groupBy: 'SeriesName', withinGroup: 'AirDate' }),
        sortBox({ by: 'Random Round Robin', groupBy: 'Genres', withinGroup: 'AirDate' }),
        sortBox({ by: 'Least Recently Watched Round Robin', groupBy: 'SeriesName', withinGroup: 'AirDate' }),
        sortBox({ by: 'Shuffled Round Robin', groupBy: 'Studios', withinGroup: 'AirDate' }),
        sortBox({ by: 'Round Robin', order: 'Ascending', groupBy: '', withinGroup: 'Default' })
    ]), [
        { SortBy: 'Round Robin', SortOrder: 'Descending', GroupByField: 'SeriesName', WithinGroupOrder: 'AirDate' },
        { SortBy: 'Random Round Robin', SortOrder: 'Ascending', GroupByField: 'Genres', WithinGroupOrder: 'AirDate' },
        { SortBy: 'Least Recently Watched Round Robin', SortOrder: 'Ascending', GroupByField: 'SeriesName', WithinGroupOrder: 'AirDate' },
        { SortBy: 'Shuffled Round Robin', SortOrder: 'Ascending', GroupByField: 'Studios' },
        { SortBy: 'Round Robin', SortOrder: 'Ascending' }
    ]);
});

test('collectSortsFromForm: group controls on a non round robin sort are ignored', function () {
    assert.deepEqual(collectSorts([
        sortBox({ by: 'Name', order: 'Ascending', groupBy: 'Collections', withinGroup: 'AirDate', airWindow: '5' })
    ]), [{ SortBy: 'Name', SortOrder: 'Ascending' }]);
});

test('collectSortsFromForm: the air window is rounded and clamped to 0-30 days, Collections + AirDate only', function () {
    function airWindow(value, groupBy, withinGroup) {
        return collectSorts([sortBox({
            by: 'Round Robin', order: 'Ascending', groupBy: groupBy || 'Collections', withinGroup: withinGroup || 'AirDate', airWindow: value
        })])[0].AirBlockWindowDays;
    }
    assert.equal(airWindow('7'), 7);
    assert.equal(airWindow('7.6'), 8);
    assert.equal(airWindow('1e2'), 30); // exponent notation is read as 100, not 1
    assert.equal(airWindow('31'), 30);
    assert.equal(airWindow('-4'), 0);
    assert.equal(airWindow('0'), 0);
    assert.equal(airWindow(''), undefined);
    assert.equal(airWindow('abc'), undefined);
    assert.equal(airWindow('7', 'SeriesName'), undefined);
    assert.equal(airWindow('7', 'Collections', 'Default'), undefined);
});

// ===== Schedules =====

// A schedule box; prefix is 'schedule' (refresh) or 'visibility', fields maps a control name to its value
function scheduleBox(prefix, fields) {
    const children = {};
    Object.keys(fields).forEach(function (name) {
        children['[id^="' + prefix + '-' + name + '-"]'] = el({ value: fields[name] });
    });
    return el({}, children);
}

function schedulePage(refreshBoxes, visibilityBoxes) {
    return el({}, {
        '#schedules-container': el({}, { '.schedule-box': refreshBoxes }),
        '#visibility-schedules-container': el({}, { '.schedule-box': visibilityBoxes })
    });
}

test('collectSchedulesFromForm: a page without a schedules container yields no schedules', function () {
    assert.deepEqual(asJson(SL.collectSchedulesFromForm(el())), []);
    assert.deepEqual(asJson(SL.collectVisibilitySchedulesFromForm(el())), []);
});

test('collectSchedulesFromForm: each trigger saves its own fields, times with seconds', function () {
    const s = function (fields) { return scheduleBox('schedule', fields); };
    assert.deepEqual(asJson(SL.collectSchedulesFromForm(schedulePage([
        s({ trigger: 'Daily', time: '03:15' }),
        s({ trigger: 'Weekly', dayofweek: '6', time: '22:00' }),
        s({ trigger: 'Weekly', dayofweek: '0', time: '07:45' }),
        s({ trigger: 'Monthly', dayofmonth: '15', time: '00:00' }),
        s({ trigger: 'Yearly', month: '12', dayofmonth: '31', time: '23:45' }),
        s({ trigger: 'Interval', interval: '02:00:00' })
    ], []))), [
        { Trigger: 'Daily', Time: '03:15:00' },
        { Trigger: 'Weekly', DayOfWeek: 6, Time: '22:00:00' },
        { Trigger: 'Weekly', DayOfWeek: 0, Time: '07:45:00' }, // Sunday is 0 and is kept
        { Trigger: 'Monthly', DayOfMonth: 15, Time: '00:00:00' },
        { Trigger: 'Yearly', Month: 12, DayOfMonth: 31, Time: '23:45:00' },
        { Trigger: 'Interval', Interval: '02:00:00' }
    ]);
});

test('collectSchedulesFromForm: empty fields are left out; boxes with no trigger are skipped', function () {
    const s = function (fields) { return scheduleBox('schedule', fields); };
    assert.deepEqual(asJson(SL.collectSchedulesFromForm(schedulePage([
        s({ trigger: '' }),
        s({ time: '03:00' }),
        s({ trigger: 'Daily', time: '' }),
        s({ trigger: 'Weekly', dayofweek: '', time: '' }),
        s({ trigger: 'Monthly', dayofmonth: '' }),
        s({ trigger: 'Yearly', month: '', dayofmonth: '' }),
        s({ trigger: 'Interval', interval: '' })
    ], []))), [
        { Trigger: 'Daily' },
        { Trigger: 'Weekly' },
        { Trigger: 'Monthly' },
        { Trigger: 'Yearly' },
        { Trigger: 'Interval' }
    ]);
});

test('collectSchedulesFromForm: only the fields of the chosen trigger are read', function () {
    const all = { dayofweek: '3', dayofmonth: '9', month: '4', time: '05:30', interval: '01:00:00' };
    function collectWith(trigger) {
        return asJson(SL.collectSchedulesFromForm(schedulePage([
            scheduleBox('schedule', Object.assign({ trigger: trigger }, all))
        ], [])))[0];
    }
    assert.deepEqual(collectWith('Daily'), { Trigger: 'Daily', Time: '05:30:00' });
    assert.deepEqual(collectWith('Weekly'), { Trigger: 'Weekly', DayOfWeek: 3, Time: '05:30:00' });
    assert.deepEqual(collectWith('Monthly'), { Trigger: 'Monthly', DayOfMonth: 9, Time: '05:30:00' });
    assert.deepEqual(collectWith('Yearly'), { Trigger: 'Yearly', Month: 4, DayOfMonth: 9, Time: '05:30:00' });
    assert.deepEqual(collectWith('Interval'), { Trigger: 'Interval', Interval: '01:00:00' });
    // a trigger with no fields of its own (the server's explicit "no schedule")
    assert.deepEqual(collectWith('None'), { Trigger: 'None' });
});

test('collectVisibilitySchedulesFromForm: each trigger saves its own fields with the action', function () {
    const v = function (fields) { return scheduleBox('visibility', fields); };
    assert.deepEqual(asJson(SL.collectVisibilitySchedulesFromForm(schedulePage([], [
        v({ action: 'Enable', trigger: 'Daily', time: '08:00' }),
        v({ action: 'Disable', trigger: 'Weekly', dayofweek: '0', time: '20:30' }),
        v({ action: 'Enable', trigger: 'Monthly', dayofmonth: '1', time: '00:15' }),
        v({ action: 'Disable', trigger: 'Yearly', month: '1', dayofmonth: '6', time: '12:00' }),
        v({ action: 'Enable', trigger: 'Interval', interval: '12:00:00' })
    ]))), [
        { Action: 'Enable', Trigger: 'Daily', Time: '08:00:00' },
        { Action: 'Disable', Trigger: 'Weekly', DayOfWeek: 0, Time: '20:30:00' },
        { Action: 'Enable', Trigger: 'Monthly', DayOfMonth: 1, Time: '00:15:00' },
        { Action: 'Disable', Trigger: 'Yearly', Month: 1, DayOfMonth: 6, Time: '12:00:00' },
        { Action: 'Enable', Trigger: 'Interval', Interval: '12:00:00' }
    ]);
});

test('collectVisibilitySchedulesFromForm: boxes missing the action or the trigger are skipped', function () {
    const v = function (fields) { return scheduleBox('visibility', fields); };
    assert.deepEqual(asJson(SL.collectVisibilitySchedulesFromForm(schedulePage([], [
        v({ action: '', trigger: 'Daily', time: '08:00' }),
        v({ action: 'Enable', trigger: '', time: '08:00' }),
        v({ trigger: 'Daily', time: '08:00' }),
        v({ action: 'Enable', time: '08:00' }),
        v({ action: 'Disable', trigger: 'Daily', time: '' })
    ]))), [{ Action: 'Disable', Trigger: 'Daily' }]);
});

test('refresh and visibility schedules are collected from their own containers', function () {
    const page = schedulePage(
        [scheduleBox('schedule', { trigger: 'Daily', time: '01:00' })],
        [scheduleBox('visibility', { action: 'Enable', trigger: 'Daily', time: '02:00' })]
    );
    assert.deepEqual(asJson(SL.collectSchedulesFromForm(page)), [{ Trigger: 'Daily', Time: '01:00:00' }]);
    assert.deepEqual(asJson(SL.collectVisibilitySchedulesFromForm(page)), [{ Action: 'Enable', Trigger: 'Daily', Time: '02:00:00' }]);
});
