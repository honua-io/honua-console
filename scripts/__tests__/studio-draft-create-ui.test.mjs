import test from 'node:test';
import assert from 'node:assert/strict';
import { mountStudioDraftCreate } from '../../src/Honua.Console.Web/wwwroot/js/studio-draft-create.mjs';

function element(tagName) {
    return { tagName, children: [], value: '', isConnected: true, listeners: {},
        append(...children) { this.children.push(...children); },
        setAttribute() {}, addEventListener(name, listener) { this.listeners[name] = listener; }, remove() {} };
}

test('unreadable-handoff recovery is offered only for a corrupt stored record', () => {
    const original = globalThis.document;
    globalThis.document = { createElement: element };
    try {
        for (const [binding, stored, mayForget] of [
            [undefined, null, false],
            [{ principalId: 'human', environmentId: 'local' }, '{broken', true],
        ]) {
            let form;
            const host = { isConnected: true, querySelector: () => ({ before: value => { form = value; } }) };
            const app = { isConnected: true, workspaceCookieBinding: binding,
                workspace: { workspaceId: 'workspace', storage: { getItem: () => stored } } };
            const mounted = mountStudioDraftCreate({ app, host });
            const reset = form.children.find(child => child.textContent === 'Forget unreadable local handoff');
            assert.equal(reset.hidden, !mayForget);
            assert.equal(form.children.find(child => child.type === 'submit').disabled, true);
            mounted.dispose();
        }
    } finally { globalThis.document = original; }
});

test('editing a completed map key labels the next action as creation', () => {
    const original = globalThis.document;
    globalThis.document = { createElement: element };
    try {
        let form;
        const host = { isConnected: true, querySelector: () => ({ before: value => { form = value; } }) };
        const app = { isConnected: true, workspaceCookieBinding: { principalId: 'human', environmentId: 'local' },
            workspace: { workspaceId: 'workspace', storage: { getItem: () => JSON.stringify({
                packageKey: 'map', commandId: 'command', status: 'completed', draftId: 'draft',
            }) } } };
        const mounted = mountStudioDraftCreate({ app, host });
        const key = form.children.find(child => child.tagName === 'input');
        const submit = form.children.find(child => child.type === 'submit');
        assert.equal(submit.textContent, 'Open map');
        key.value = '';
        key.listeners.input?.();
        assert.equal(key.value, '');
        assert.equal(submit.textContent, 'New map');
        key.value = 'another-map';
        key.listeners.input?.();
        assert.equal(submit.textContent, 'New map');
        key.value = ' map ';
        key.listeners.input?.();
        assert.equal(submit.textContent, 'Open map');
        mounted.dispose();
    } finally { globalThis.document = original; }
});

test('creating a map does not require starting the assistant conversation', () => {
    const original = globalThis.document;
    globalThis.document = { createElement: element };
    try {
        let form;
        const host = { isConnected: true, querySelector: () => ({ before: value => { form = value; } }) };
        const app = { isConnected: true, workspaceCookieBinding: { principalId: 'human', environmentId: 'local' },
            workspace: { storage: { getItem: () => null } } };
        const mounted = mountStudioDraftCreate({ app, host });
        assert.equal(form.children.find(child => child.type === 'submit').disabled, false);
        mounted.dispose();
    } finally { globalThis.document = original; }
});

test('the approval handoff link stays inside the static Console base', () => {
    const original = globalThis.document;
    const ownerDocument = { baseURI: 'https://ops.example/console/' };
    globalThis.document = { createElement: tag => ({ ...element(tag), ownerDocument }) };
    try {
        let form;
        const host = { isConnected: true, querySelector: () => ({ before: value => { form = value; } }) };
        const app = { isConnected: true, workspaceCookieBinding: { principalId: 'human', environmentId: 'local' },
            workspace: { workspaceId: 'workspace', storage: { getItem: () => JSON.stringify({
                packageKey: 'map', commandId: 'command', status: 'awaiting-approval',
                receipt: { operationInstanceId: 'operation-1', proposalId: 'proposal_1' },
            }) } } };
        const mounted = mountStudioDraftCreate({ app, host });
        const inbox = form.children.find(child => child.textContent === 'Review approval in Inbox');
        assert.equal(inbox.hidden, false);
        assert.equal(inbox.href, '/console/inbox?proposalId=proposal_1');
        mounted.dispose();
    } finally { globalThis.document = original; }
});

test('the New map controls use the Console input and button styles', () => {
    const original = globalThis.document;
    globalThis.document = { createElement: element };
    try {
        let form;
        const host = { isConnected: true, querySelector: () => ({ before: value => { form = value; } }) };
        const app = { isConnected: true, workspaceCookieBinding: undefined,
            workspace: { workspaceId: 'workspace', storage: { getItem: () => null } } };
        const mounted = mountStudioDraftCreate({ app, host });
        assert.equal(form.className, 'console-action-row');
        assert.equal(form.children.find(child => child.tagName === 'input').className, 'console-input');
        assert.equal(form.children.find(child => child.type === 'submit').className, 'console-button');
        for (const child of form.children.filter(child => child.tagName === 'button' && child.type === 'button')) {
            assert.equal(child.className, 'console-button console-button-secondary');
        }
        mounted.dispose();
    } finally { globalThis.document = original; }
});

test('after a reload the completed map is reported open only once Studio attaches its draft', () => {
    const original = globalThis.document;
    globalThis.document = { createElement: element };
    try {
        let form;
        const host = { isConnected: true, querySelector: () => ({ before: value => { form = value; } }) };
        const app = { ...element('honua-studio-app'), removeEventListener(name, listener) { if (this.listeners[name] === listener) delete this.listeners[name]; },
            workspaceCookieBinding: { principalId: 'human', environmentId: 'local' },
            workspace: { workspaceId: 'workspace', storage: { getItem: () => JSON.stringify({
                packageKey: 'map', commandId: 'command', status: 'completed', draftId: 'draft',
            }) } } };
        const mounted = mountStudioDraftCreate({ app, host });
        const notice = form.children.find(child => child.tagName === 'p');
        assert.equal(notice.textContent, 'Open map to continue editing map.');
        app.workspaceDraftIdentity = { draftId: 'draft', generation: 1 };
        app.listeners['honua-workspace-draft-change']();
        assert.equal(notice.textContent, 'Shared server draft opened.');
        app.workspaceDraftIdentity = { draftId: 'other', generation: 1 };
        app.listeners['honua-workspace-draft-change']();
        assert.equal(notice.textContent, 'Open map to continue editing map.');
        mounted.dispose();
        assert.equal(app.listeners['honua-workspace-draft-change'], undefined);
    } finally { globalThis.document = original; }
});

test('an approved New map proposal is no longer linked once the map is open', () => {
    const original = globalThis.document;
    globalThis.document = { createElement: element };
    try {
        let form;
        const host = { isConnected: true, querySelector: () => ({ before: value => { form = value; } }) };
        const app = { isConnected: true, workspaceCookieBinding: { principalId: 'human', environmentId: 'local' },
            workspaceDraftIdentity: { draftId: 'draft', generation: 1 },
            workspace: { workspaceId: 'workspace', storage: { getItem: () => JSON.stringify({
                packageKey: 'map', commandId: 'command', status: 'completed', draftId: 'draft',
                receipt: { operationInstanceId: 'operation-1', proposalId: 'proposal_1' },
            }) } } };
        const mounted = mountStudioDraftCreate({ app, host });
        assert.equal(form.children.find(child => child.tagName === 'p').textContent, 'Shared server draft opened.');
        assert.equal(form.children.find(child => child.textContent === 'Review approval in Inbox').hidden, true);
        assert.equal(form.children.find(child => child.textContent === 'Check approval and open map').hidden, true);
        mounted.dispose();
    } finally { globalThis.document = original; }
});

test('a failed New map keeps its proposal link for review but offers no approval check', () => {
    const original = globalThis.document;
    globalThis.document = { createElement: element };
    try {
        let form;
        const host = { isConnected: true, querySelector: () => ({ before: value => { form = value; } }) };
        const app = { isConnected: true, workspaceCookieBinding: { principalId: 'human', environmentId: 'local' },
            workspace: { workspaceId: 'workspace', storage: { getItem: () => JSON.stringify({
                packageKey: 'map', commandId: 'command', status: 'failed',
                receipt: { operationInstanceId: 'operation-1', proposalId: 'proposal_1' },
            }) } } };
        const mounted = mountStudioDraftCreate({ app, host });
        assert.equal(form.children.find(child => child.textContent === 'Review approval in Inbox').hidden, false);
        assert.equal(form.children.find(child => child.textContent === 'Check approval and open map').hidden, true);
        mounted.dispose();
    } finally { globalThis.document = original; }
});

test('map key conflict keeps the key input editable and the New map button enabled', async () => {
    const original = globalThis.document;
    globalThis.document = { createElement: element };
    try {
        const records = new Map();
        const storage = { getItem: key => records.get(key) ?? null, setItem: (key, value) => records.set(key, value), removeItem: key => records.delete(key) };
        let form;
        const host = { isConnected: true, querySelector: () => ({ before: value => { form = value; } }) };
        const app = {
            isConnected: true,
            workspaceCookieBinding: { principalId: 'human', environmentId: 'local' },
            workspace: { workspaceId: 'workspace', storage },
            createWorkspaceDraft: async () => {
                throw Object.assign(new Error('Studio package key conflicts with an existing map.'), { status: 409 });
            },
        };
        const mounted = mountStudioDraftCreate({ app, host });
        form.reportValidity = () => true;
        const key = form.children.find(child => child.tagName === 'input');
        const submit = form.children.find(child => child.type === 'submit');
        const notice = form.children.find(child => child.tagName === 'p');
        key.value = 'existing-map';
        form.listeners.submit({ preventDefault() {} });
        await new Promise(resolve => setImmediate(resolve));
        assert.equal(key.disabled, false);
        assert.equal(key.value, 'existing-map');
        assert.equal(submit.disabled, false);
        assert.equal(submit.textContent, 'New map');
        assert.equal(notice.textContent, 'Studio package key conflicts with an existing map.');
        mounted.dispose();
    } finally { globalThis.document = original; }
});
