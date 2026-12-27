import assert from 'node:assert/strict';
import test from 'node:test';
import { attach, detach } from '../../src/Honua.Console.Shell/wwwroot/console-tabs.js';

function tabList() {
    let listener;
    const visits = [];
    const tabs = ['layers', 'protocols', 'access'].map(id => ({
        focus: () => visits.push(`focus:${id}`),
        // Narrow screens scroll the tab strip; the selected tab must end up in view.
        scrollIntoView: options => {
            assert.deepEqual(options, { block: 'nearest', inline: 'nearest' });
            visits.push(`reveal:${id}`);
        },
        click: () => visits.push(`select:${id}`)
    }));
    const element = {
        querySelectorAll: () => tabs,
        addEventListener: (name, callback) => { assert.equal(name, 'keydown'); listener = callback; },
        removeEventListener: (name, callback) => { assert.equal(name, 'keydown'); if (listener === callback) listener = undefined; }
    };
    function press(key, index) {
        let prevented = false;
        listener?.({ key, target: tabs[index], preventDefault: () => { prevented = true; } });
        return prevented;
    }
    return { element, visits, press };
}

test('tabs wrap arrow navigation and support Home and End without trapping Tab', () => {
    const list = tabList();
    attach(list.element);
    assert.equal(list.press('ArrowLeft', 0), true);
    assert.deepEqual(list.visits.splice(0), ['focus:access', 'select:access', 'reveal:access']);
    assert.equal(list.press('ArrowRight', 2), true);
    assert.deepEqual(list.visits.splice(0), ['focus:layers', 'select:layers', 'reveal:layers']);
    list.press('End', 0);
    assert.deepEqual(list.visits.splice(0), ['focus:access', 'select:access', 'reveal:access']);
    list.press('Home', 2);
    assert.deepEqual(list.visits.splice(0), ['focus:layers', 'select:layers', 'reveal:layers']);
    assert.equal(list.press('Tab', 0), false);
    assert.deepEqual(list.visits, []);
});

test('tabs detach their listener on disposal', () => {
    const list = tabList();
    attach(list.element);
    detach(list.element);
    assert.equal(list.press('ArrowRight', 0), false);
    assert.deepEqual(list.visits, []);
});

test('tabs skip disabled tabs during keyboard navigation', () => {
    let listener;
    const visits = [];
    const tabs = [
        { id: 'layers', disabled: false, getAttribute: () => null },
        { id: 'protocols', disabled: true, getAttribute: () => null },
        { id: 'access', disabled: false, getAttribute: name => name === 'aria-disabled' ? 'true' : null },
        { id: 'settings', disabled: false, getAttribute: () => null },
    ].map(tab => ({
        ...tab,
        focus: () => visits.push(`focus:${tab.id}`),
        scrollIntoView: () => visits.push(`reveal:${tab.id}`),
        click: () => visits.push(`select:${tab.id}`),
    }));
    const element = {
        querySelectorAll: () => tabs,
        addEventListener: (_name, cb) => { listener = cb; },
        removeEventListener: () => {},
    };
    attach(element);
    listener({ key: 'ArrowRight', target: tabs[0], preventDefault: () => {} });
    assert.deepEqual(visits.splice(0), ['focus:settings', 'select:settings', 'reveal:settings']);
    listener({ key: 'ArrowLeft', target: tabs[3], preventDefault: () => {} });
    assert.deepEqual(visits.splice(0), ['focus:layers', 'select:layers', 'reveal:layers']);
    listener({ key: 'End', target: tabs[0], preventDefault: () => {} });
    assert.deepEqual(visits.splice(0), ['focus:settings', 'select:settings', 'reveal:settings']);
});
