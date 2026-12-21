'use strict';
// The other tests load the page scripts through support/load-config.js; this checks that
// loader against the pages, and that every script loads on each page without throwing.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const { loadSmartLists, pageModules, CONFIG_DIR } = require('./support/load-config');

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
