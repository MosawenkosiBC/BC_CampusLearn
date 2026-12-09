const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

function setup(userRole, userRank) {
    const element = () => ({
        listeners: {}, dataset: {}, hidden: false, disabled: false,
        addEventListener(name, callback) { this.listeners[name] = callback; },
        fire(name, event = {}) { this.listeners[name]?.(event); },
        focus() {}, reset() {}
    });
    const modal = element(), form = element(), promote = element(), demote = element();
    promote.dataset.accessChoose = 'promote';
    demote.dataset.accessChoose = 'demote';
    form.dataset = { promoteUrl: '/promote', demoteUrl: '/demote' };
    const select = element();
    select.options = [
        { value: 'Counsellor', dataset: { rank: '4' } },
        { value: 'Admin', dataset: { rank: '5' } },
        { value: 'SuperAdmin', dataset: { rank: '6' } }
    ];
    const fields = {
        '[data-access-role-form]': form,
        '[data-access-role-choices]': element(),
        '[data-access-role-back]': element(),
        '[data-access-role-name]': element(),
        '[data-access-role-description]': element(),
        '#access-role-title': element(),
        '[data-access-role-user]': element(),
        '[data-access-promotion-field]': element(),
        '[data-access-role-submit]': element(),
        '#access-promotion-role': select,
        '[data-access-choose="promote"]': promote,
        '[data-access-choose="demote"]': demote
    };
    modal.querySelector = form.querySelector = selector => fields[selector];
    modal.querySelectorAll = () => [promote, demote];
    vm.runInNewContext(fs.readFileSync(path.join(__dirname,
        '../../BC_CampusLearn/wwwroot/js/admin-users-access.js'), 'utf8'), {
        document: { getElementById: id => id === 'access-role-modal' ? modal : null }
    });
    modal.fire('show.bs.modal', { relatedTarget: { dataset: {
        userRole: String(userRole), userRank: String(userRank), userName: 'Staff', userId: '2'
    } } });
    return { form, promote, select };
}

test('Counsellor can promote to Admin despite having a larger persisted role ID', () => {
    const ui = setup(8, 4);
    assert.equal(ui.promote.disabled, false);
    ui.promote.fire('click');
    assert.equal(ui.form.hidden, false);
    assert.equal(ui.select.value, 'Admin');
    assert.deepEqual(ui.select.options.filter(option => !option.disabled).map(option => option.value), ['Admin', 'SuperAdmin']);
});

test('Admin promotion choices contain Super Admin only', () => {
    const ui = setup(4, 5);
    ui.promote.fire('click');
    assert.equal(ui.select.value, 'SuperAdmin');
    assert.deepEqual(ui.select.options.filter(option => !option.disabled).map(option => option.value), ['SuperAdmin']);
});

test('Super Admin cannot open promotion form', () => {
    const ui = setup(5, 6);
    assert.equal(ui.promote.disabled, true);
    ui.promote.fire('click');
    assert.equal(ui.form.hidden, true);
});
