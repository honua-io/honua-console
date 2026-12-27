import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import { fileURLToPath } from 'node:url';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const scriptPath = path.join(repoRoot, 'src', 'Honua.Console.Web', 'wwwroot', 'js', 'fragment-navigation.js');
const scriptSource = fs.readFileSync(scriptPath, 'utf8');

function mountFragmentScript(location, target) {
    const state = { clickHandler: undefined, captureFlag: undefined, replacedUrl: undefined };
    const context = {
        window: { location },
        history: { replaceState(_state, _title, url) { state.replacedUrl = url; } },
        document: {
            addEventListener(event, handler, capture) {
                if (event !== 'click') { return; }
                state.clickHandler = handler;
                state.captureFlag = capture;
            },
            getElementById(id) { return target && id === target.id ? target : null; }
        }
    };
    vm.runInNewContext(scriptSource, context);
    return state;
}

test('fragment-navigation preserves pathname and query string and focuses the target element', () => {
    const calls = { prevented: false, stopped: false, scrolled: false, focusedOptions: undefined };
    const target = {
        id: 'console-main',
        scrollIntoView() { calls.scrolled = true; },
        focus(options) { calls.focusedOptions = options; }
    };
    const anchor = { getAttribute(name) { return name === 'href' ? '#console-main' : null; } };
    const state = mountFragmentScript({ pathname: '/console/operate/releases', search: '?tab=diff' }, target);

    assert.equal(state.captureFlag, true);
    state.clickHandler({
        target: { closest(selector) { return selector === 'a[href^="#"]' ? anchor : null; } },
        preventDefault() { calls.prevented = true; },
        stopPropagation() { calls.stopped = true; }
    });

    assert.equal(calls.prevented, true);
    assert.equal(calls.stopped, true);
    assert.equal(calls.scrolled, true);
    assert.equal(calls.focusedOptions?.preventScroll, true);
    assert.equal(state.replacedUrl, '/console/operate/releases?tab=diff#console-main');
});

test('fragment-navigation ignores text-node click targets without closest', () => {
    const state = mountFragmentScript({ pathname: '/console/operate/health', search: '' }, null);
    assert.doesNotThrow(() => state.clickHandler({ target: {} }));
});
