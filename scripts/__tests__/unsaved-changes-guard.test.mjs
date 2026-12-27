import assert from 'node:assert/strict';
import test from 'node:test';
import { enable, disable } from '../../src/Honua.Console.Shell/wwwroot/unsaved-changes-guard.js';

function installFakeWindow() {
    const listeners = new Map();
    const prev = globalThis.window;
    globalThis.window = {
        addEventListener(name, fn) {
            const set = listeners.get(name) ?? new Set();
            set.add(fn);
            listeners.set(name, set);
        },
        removeEventListener(name, fn) {
            listeners.get(name)?.delete(fn);
        },
    };
    return {
        count: () => listeners.get('beforeunload')?.size ?? 0,
        restore: () => { globalThis.window = prev; },
    };
}

test('disabling one guard token keeps another dirty guard armed', () => {
    const win = installFakeWindow();
    try {
        enable('guard-a');
        enable('guard-b');
        assert.equal(win.count(), 1);
        disable('guard-a');
        assert.equal(win.count(), 1);
        disable('guard-b');
        assert.equal(win.count(), 0);
    } finally {
        disable('guard-a');
        disable('guard-b');
        win.restore();
    }
});
