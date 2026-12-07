import test from 'node:test';
import assert from 'node:assert/strict';
import { mountStudioVersionControls } from '../../src/Honua.Console.Web/wwwroot/js/studio-version-controls.mjs';

function element(tagName) {
    return {
        tagName,
        children: [],
        attributes: new Map(),
        dataset: {},
        listeners: {},
        isConnected: true,
        append(...children) { this.children.push(...children); },
        replaceChildren(...children) { this.children = [...children]; },
        before() {},
        contains(target) { return this === target || this.children.some(child => child.contains?.(target)); },
        querySelectorAll(selector) {
            const matches = [];
            for (const child of this.children) {
                if (child.tagName === selector) matches.push(child);
                if (child.querySelectorAll) matches.push(...child.querySelectorAll(selector));
            }
            return matches;
        },
        setAttribute(name, value) { this.attributes.set(name, String(value)); },
        removeAttribute(name) { this.attributes.delete(name); },
        getAttribute(name) { return this.attributes.get(name); },
        addEventListener(name, listener) { this.listeners[name] = listener; },
        removeEventListener(name, listener) { if (this.listeners[name] === listener) delete this.listeners[name]; },
        remove() {},
    };
}

test('saved version rows label reopen as Start over from version N', async () => {
    const original = globalThis.document;
    globalThis.document = { createElement: element };
    try {
        const reopened = [];
        let inserted;
        const canvas = { before: value => { inserted = value; } };
        const host = { isConnected: true, querySelector: () => canvas, append: value => { inserted = value; } };
        const status = { textContent: '' };
        const app = {
            ...element('honua-studio-app'),
            workspaceCookieBinding: { principalId: 'human', environmentId: 'local' },
            workspaceDraftIdentity: { draftId: 'draft-1' },
            listWorkspaceVersions: async () => [{ versionId: 'ver-3', versionNumber: 3 }],
            reopenWorkspaceVersion: async versionId => { reopened.push(versionId); },
        };
        const mounted = mountStudioVersionControls({ app, host, status });
        const buttons = inserted.querySelectorAll('button');
        const browse = buttons.find(button => button.textContent === 'Saved versions');
        browse.listeners.click();
        await new Promise(resolve => setImmediate(resolve));
        const list = inserted.children.find(child => child.tagName === 'ul');
        const reopen = list.querySelectorAll('button')[0];
        assert.equal(reopen.textContent, 'Start over from version 3');
        assert.equal(reopen.getAttribute('aria-label'), 'Start over from version 3');
        reopen.listeners.click();
        await new Promise(resolve => setImmediate(resolve));
        assert.deepEqual(reopened, ['ver-3']);
        mounted.dispose();
    } finally { globalThis.document = original; }
});
