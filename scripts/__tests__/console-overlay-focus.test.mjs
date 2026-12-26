import assert from 'node:assert/strict';
import test from 'node:test';
import { activate, deactivate } from '../../src/Honua.Console.Shell/wwwroot/console-overlay-focus.js';

test('deactivating a background overlay does not steal focus from the active top overlay', () => {
    const focused = [];
    const makeTrigger = id => ({
        isConnected: true,
        hasAttribute: () => false,
        getAttribute: () => null,
        focus: () => focused.push(id),
    });
    const makeContainer = () => ({
        isConnected: true,
        contains: () => false,
        querySelector: () => null,
        querySelectorAll: () => [],
        focus: () => {},
    });
    const prevDoc = globalThis.document;
    const prevHTMLElement = globalThis.HTMLElement;
    class FakeHTMLElement {}
    const triggerA = Object.assign(new FakeHTMLElement(), makeTrigger('trigger-a'));
    const triggerB = Object.assign(new FakeHTMLElement(), makeTrigger('trigger-b'));
    let active = triggerA;
    globalThis.HTMLElement = FakeHTMLElement;
    globalThis.document = {
        get activeElement() { return active; },
        addEventListener() {},
        removeEventListener() {},
    };
    try {
        activate(makeContainer(), 'overlay-a', null);
        active = triggerB;
        activate(makeContainer(), 'overlay-b', null);
        focused.length = 0;

        deactivate('overlay-a');
        assert.deepEqual(focused, []);

        deactivate('overlay-b');
        assert.deepEqual(focused, ['trigger-b']);
    } finally {
        deactivate('overlay-a');
        deactivate('overlay-b');
        globalThis.document = prevDoc;
        globalThis.HTMLElement = prevHTMLElement;
    }
});
