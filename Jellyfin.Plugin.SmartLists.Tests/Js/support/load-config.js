'use strict';
// Loads the shipped config-*.js page scripts into a fresh vm context, in the order and the
// page mode config.html or user-playlists.html loads them, and returns window.SmartLists.
//
// The stub below is all the browser the scripts touch while loading. document.readyState
// is 'loading', so config-init.js and config-status.js only register listeners on the stub
// and never start the page. Timers are inert (nothing under test needs one, and a real one
// could fire after its test ended), and the console is silent, since several code paths
// log expected errors; pass { globals: { console } } to see them while debugging.
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const CONFIG_DIR = path.resolve(__dirname, '..', '..', '..', 'Jellyfin.Plugin.SmartLists', 'Configuration');
const PAGE_FILES = { admin: 'config.html', user: 'user-playlists.html' };

// The config-*.js files a page loads, in load order, read from the page's module loader
function pageModules(page) {
    const html = fs.readFileSync(path.join(CONFIG_DIR, PAGE_FILES[page]), 'utf8');
    const list = /var modules = \[([\s\S]*?)\];/.exec(html);
    if (!list) {
        throw new Error('module list not found in ' + PAGE_FILES[page]);
    }
    return Array.from(list[1].matchAll(/'(config-[\w-]+\.js)'/g), function (m) { return m[1]; });
}

function noop() {}

function createContext(page) {
    // The page root element: user-playlists.html marks it SmartListsUserPage as well
    const rootClasses = page === 'user'
        ? ['SmartListsConfigurationPage', 'SmartListsUserPage']
        : ['SmartListsConfigurationPage'];
    const root = { classList: { contains: function (c) { return rootClasses.indexOf(c) !== -1; } } };
    const sandbox = {
        console: { log: noop, info: noop, debug: noop, warn: noop, error: noop },
        setTimeout: noop,
        clearTimeout: noop,
        setInterval: noop,
        clearInterval: noop,
        navigator: { language: 'en-US' },
        document: {
            readyState: 'loading',
            querySelector: function (selector) {
                return rootClasses.indexOf(selector.replace(/^\./, '')) !== -1 ? root : null;
            },
            addEventListener: noop
        }
    };
    sandbox.window = sandbox;
    if (page === 'user') {
        // user-playlists.html sets this inline before loading config-core.js
        sandbox.SmartLists = { IS_USER_PAGE: true };
    }
    return vm.createContext(sandbox);
}

// options.page: 'admin' (default) or 'user'.
// options.globals: extra window globals (an ApiClient, say), set before the scripts load.
function loadSmartLists(options) {
    const opts = options || {};
    const page = opts.page || 'admin';
    if (!PAGE_FILES[page]) {
        throw new Error('unknown page ' + page);
    }
    const context = createContext(page);
    Object.assign(context, opts.globals);
    pageModules(page).forEach(function (file) {
        vm.runInContext(fs.readFileSync(path.join(CONFIG_DIR, file), 'utf8'), context, { filename: file });
    });
    return context.SmartLists;
}

module.exports = { loadSmartLists, pageModules, CONFIG_DIR };
