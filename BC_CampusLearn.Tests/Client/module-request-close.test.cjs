const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

function setup() {
    const element = () => ({
        listeners: {},
        addEventListener(name, callback) { this.listeners[name] = callback; },
        fire(name, event = {}) { this.listeners[name]?.(event); }
    });
    const keep = element(), discard = element(), dialog = element(), modal = element();
    const reason = { value: '' }, search = { value: '' };
    const options = [{ selected: false }];
    let resets = 0, hidden = 0, restoredFocus = 0, refreshed = 0;
    dialog.open = false;
    dialog.showModal = () => { dialog.open = true; };
    dialog.close = () => { dialog.open = false; dialog.fire('close'); };
    dialog.querySelector = selector => selector === '[data-module-continue]' ? keep : discard;
    modal.querySelector = selector => ({
        '[data-module-discard-dialog]': dialog,
        form: { reset() { resets++; } },
        "[name='ModuleRequestInput.Reason']": reason
    })[selector];
    const attemptClose = () => {
        let prevented = false;
        modal.fire('hide.bs.modal', { preventDefault() { prevented = true; } });
        return prevented;
    };
    const source = fs.readFileSync(path.join(__dirname,
        '../../BC_CampusLearn/wwwroot/js/tutor-profile.js'), 'utf8');
    const start = source.indexOf('    const discardDialog =');
    const end = source.indexOf('    const closeChangeTypeMenu =', start);
    assert.ok(start >= 0 && end > start);
    vm.runInNewContext(source.slice(start, end), {
        modalElement: modal, moduleSearch: search, sourceOptions: options,
        document: { activeElement: { focus() { restoredFocus++; } } },
        updateSelectedChangeType() {}, refreshModuleOptions() { refreshed++; },
        window: { bootstrap: { Modal: { getOrCreateInstance() {
            return { hide() { assert.equal(attemptClose(), false); hidden++; modal.fire('hidden.bs.modal'); } };
        } } } }
    });
    return { keep, discard, dialog, reason, search, options, attemptClose,
        counts: () => ({ resets, hidden, restoredFocus, refreshed }) };
}

test('empty request closes without confirmation, including a search without selection', () => {
    const ui = setup();
    ui.search.value = 'PRG';
    assert.equal(ui.attemptClose(), false);
    assert.equal(ui.dialog.open, false);
});

test('selected modules block dismissal; continue preserves the draft and restores focus', () => {
    const ui = setup();
    ui.options[0].selected = true;
    ui.reason.value = 'Please add programming';
    assert.equal(ui.attemptClose(), true);
    assert.equal(ui.dialog.open, true);
    ui.keep.fire('click');
    assert.equal(ui.dialog.open, false);
    assert.equal(ui.options[0].selected, true);
    assert.equal(ui.reason.value, 'Please add programming');
    assert.equal(ui.counts().restoredFocus, 1);
    assert.equal(ui.attemptClose(), true);
});

test('a typed reason alone is protected and Escape stays within the confirmation', () => {
    const ui = setup();
    ui.reason.value = 'Need another module';
    assert.equal(ui.attemptClose(), true);
    let stopped = false;
    ui.dialog.fire('keydown', { key: 'Escape', stopPropagation() { stopped = true; } });
    assert.equal(stopped, true);
    ui.dialog.close(); // Native Escape closes only the confirmation dialog.
    assert.equal(ui.reason.value, 'Need another module');
    assert.equal(ui.counts().hidden, 0);
});

test('discard clears the request, closes the modal, and protects the next draft', () => {
    const ui = setup();
    ui.options[0].selected = true;
    ui.reason.value = 'Draft';
    ui.search.value = 'PRG';
    ui.attemptClose();
    ui.discard.fire('click');
    assert.equal(ui.options[0].selected, false);
    assert.equal(ui.reason.value, '');
    assert.equal(ui.search.value, '');
    assert.equal(ui.counts().hidden, 1);
    assert.equal(ui.counts().resets, 1);
    assert.equal(ui.counts().refreshed, 1);
    ui.options[0].selected = true;
    assert.equal(ui.attemptClose(), true);
});
