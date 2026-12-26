import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import { fileURLToPath } from 'node:url';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const scriptPath = path.join(repoRoot, 'src', 'Honua.Console.Web', 'wwwroot', 'js', 'fragment-navigation.js');

test('fragment-navigation preserves pathname and query string and focuses the target element', () => {
    const source = fs.readFileSync(scriptPath, 'utf8');
    let clickHandler;
    let captureFlag;
    let prevented = false;
    let stopped = false;
    let scrolled = false;
    let focusedOptions;
    let replacedUrl;

    const target = {
        scrollIntoView() { scrolled = true; },
        focus(options) { focusedOptions = options; }
    };
    const anchor = {
        getAttribute(name) { return name === 'href' ? '#console-main' : null; }
    };
    const context = {
        window: { location: { pathname: '/console/operate/releases', search: '?tab=diff' } },
        history: { replaceState(_state, _title, url) { replacedUrl = url; } },
        document: {
            addEventListener(event, handler, capture) {
                if (event === 'click') {
                    clickHandler = handler;
                    captureFlag = capture;
                }
            },
            getElementById(id) { return id === 'console-main' ? target : null; }
        }
    };

    vm.runInNewContext(source, context);
    assert.equal(captureFlag, true);
    clickHandler({
        target: { closest(selector) { return selector === 'a[href^="#"]' ? anchor : null; } },
        preventDefault() { prevented = true; },
        stopPropagation() { stopped = true; }
    });

    assert.equal(prevented, true);
    assert.equal(stopped, true);
    assert.equal(scrolled, true);
    assert.equal(focusedOptions?.preventScroll, true);
    assert.equal(replacedUrl, '/console/operate/releases?tab=diff#console-main');
});

test('fragment-navigation ignores text-node click targets without closest', () => {
    const source = fs.readFileSync(scriptPath, 'utf8');
    let clickHandler;
    vm.runInNewContext(source, {
        window: { location: { pathname: '/console/operate/health', search: '' } },
        history: { replaceState() { throw new Error('should not be called'); } },
        document: {
            addEventListener(event, handler) { if (event === 'click') { clickHandler = handler; } },
            getElementById() { return null; }
        }
    });

    assert.doesNotThrow(() => clickHandler({ target: {} }));
});
