'use strict';
// A stand-in for the few elements the form collectors read: nothing is parsed or matched.
//
// el(props, children): props become the element's own properties (value, checked, ...).
// children maps a selector string, exactly as the code under test spells it, to an element
// or an array of elements; querySelector and querySelectorAll answer from that map. Any
// other selector finds nothing, as on a page without that element.
function el(props, children) {
    const map = children || {};
    const node = Object.assign({ value: '', checked: false }, props);
    function lookup(selector) {
        const found = Object.prototype.hasOwnProperty.call(map, selector) ? map[selector] : null;
        return found === undefined ? null : found;
    }
    node.querySelector = function (selector) {
        const found = lookup(selector);
        return (Array.isArray(found) ? found[0] : found) || null;
    };
    node.querySelectorAll = function (selector) {
        const found = lookup(selector);
        return found === null ? [] : [].concat(found);
    };
    return node;
}

// What the page would send: JSON.stringify of the collected value. Comparing that also
// gets past assert.deepStrictEqual rejecting objects built inside the vm context, whose
// prototypes come from another realm.
function asJson(value) {
    return JSON.parse(JSON.stringify(value));
}

module.exports = { el, asJson };
