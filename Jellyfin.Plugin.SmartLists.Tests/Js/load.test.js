'use strict';
// The other tests load the page scripts through support/load-config.js; this checks that
// loader against the pages, and that every script loads on each page without throwing.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { loadSmartLists, pageModules, modulesIn, CONFIG_DIR } = require('./support/load-config');

test('the admin page loads every config-*.js script, core first and init last', function () {
    const modules = pageModules('admin');
    const onDisk = fs.readdirSync(CONFIG_DIR).filter(function (f) { return /^config-.*\.js$/.test(f); });
    assert.deepEqual(modules.slice().sort(), onDisk.sort());
    assert.equal(modules[0], 'config-core.js');
    assert.equal(modules[modules.length - 1], 'config-init.js');
});

test('the user page loads the admin page scripts minus user-select and status, in the same order', function () {
    const admin = pageModules('admin');
    const expected = admin.filter(function (f) { return f !== 'config-user-select.js' && f !== 'config-status.js'; });
    assert.deepEqual(pageModules('user'), expected);
});

test('both pages load without throwing, each in its own context', function () {
    const admin = loadSmartLists();
    const user = loadSmartLists({ page: 'user' });
    assert.notEqual(admin, user);
    assert.equal(admin.IS_USER_PAGE, false);
    assert.equal(user.IS_USER_PAGE, true);
    assert.equal(typeof admin.collectRulesFromForm, 'function');
    assert.equal(typeof user.collectRulesFromForm, 'function');
    // config-status.js only ships on the admin page
    assert.equal(typeof admin.Status, 'object');
    assert.equal(user.Status, undefined);
});

test('a module commented out of a page\'s list does not count as loaded', function () {
    const html = "var modules = [\n    'config-core.js',\n    // 'config-images.js',\n    'config-init.js' /* 'config-old.js' */\n];";
    assert.deepEqual(modulesIn(html), ['config-core.js', 'config-init.js']);
});

// The filter's options are written out in each page, so a new media type has to be added there by hand
test('the media type filter on both pages offers every media type a list can have, in the same order', function () {
    const expected = ['all'].concat(Array.from(loadSmartLists().mediaTypes, function (t) { return t.Value; }));
    ['config.html', 'user-playlists.html'].forEach(function (file) {
        // Without HTML comments: an option inside one is not offered by the page
        const html = fs.readFileSync(path.join(CONFIG_DIR, file), 'utf8').replace(/<!--[\s\S]*?-->/g, '');
        const select = /<select id="mediaTypeFilter"[\s\S]*?<\/select>/.exec(html);
        assert.ok(select, file + ' has no #mediaTypeFilter');
        const values = Array.from(select[0].matchAll(/<option value="([^"]+)"/g), function (m) { return m[1]; });
        assert.deepEqual(values, expected, file);
    });
});
