import test from 'node:test';
import assert from 'node:assert/strict';
import {readConversationMarkup} from '../lib/conversation-markup.mjs';

const modulePath = '../../src/Honua.Console.Web/wwwroot/js/agent-workspace.mjs';

function extractWorkspace(source) {
    const start = source.indexOf('<details id="console-conversation-drawer"');
    if (start < 0) throw new Error('ConsoleConversationDrawer is missing [data-agent-workspace].');
    const re = /<\/?details\b[^>]*>/g;
    re.lastIndex = start;
    let depth = 0, match;
    while ((match = re.exec(source))) {
        depth += match[0].startsWith('</') ? -1 : 1;
        if (depth === 0) return source.slice(start, match.index + match[0].length);
    }
    throw new Error('The shared workspace markup is unbalanced.');
}

function parseAttributes(raw) {
    const attrs = new Map();
    const re = /([^\s=\/>]+)(?:\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s"'=<>`]+)))?/g;
    let match;
    while ((match = re.exec(raw))) attrs.set(match[1], match[2] ?? match[3] ?? match[4] ?? '');
    return attrs;
}

function createDocument() {
    const elements = new WeakSet();
    function createEl(tag) {
        const el = {
            tagName: String(tag).toUpperCase(), nodeType: 1, children: [], parent: null, listeners: [],
            attrs: new Map(), classNames: new Set(), options: [], _text: '', _value: '', title: '', open: false, disabled: false,
            connectedRoot: false
        };
        elements.add(el);
        Object.defineProperty(el, 'ownerDocument', { get: () => document });
        el.dataset = new Proxy({}, {
            get: (_target, prop) => {
                if (typeof prop !== 'string') return undefined;
                const name = 'data-' + prop.replace(/[A-Z]/g, letter => '-' + letter.toLowerCase());
                return el.attrs.has(name) ? el.attrs.get(name) : undefined;
            },
            set: (_target, prop, value) => {
                const name = 'data-' + String(prop).replace(/[A-Z]/g, letter => '-' + letter.toLowerCase());
                el.attrs.set(name, String(value));
                return true;
            }
        });
        el.classList = {
            toggle(name, force) {
                const on = force === undefined ? !el.classNames.has(name) : Boolean(force);
                if (on) el.classNames.add(name); else el.classNames.delete(name);
                return on;
            }
        };
        el.getAttribute = name => el.attrs.has(name) ? el.attrs.get(name) : null;
        el.setAttribute = (name, value) => {
            el.attrs.set(name, String(value));
            if (name === 'class') for (const item of String(value).split(/\s+/)) if (item) el.classNames.add(item);
            if (name === 'value') el._value = String(value);
        };
        Object.defineProperty(el, 'hidden', {
            get: () => el.attrs.has('hidden'),
            set: value => { if (value) el.attrs.set('hidden', ''); else el.attrs.delete('hidden'); }
        });
        Object.defineProperty(el, 'textContent', {
            get: () => el.children.length ? el.children.map(child => child.textContent ?? child.nodeValue ?? '').join('') : el._text,
            set: value => { el._text = String(value ?? ''); el.children = []; }
        });
        Object.defineProperty(el, 'value', {
            get: () => el._value,
            set: value => { el._value = String(value ?? ''); }
        });
        Object.defineProperty(el, 'parentElement', { get: () => el.parent?.tagName ? el.parent : null });
        Object.defineProperty(el, 'isConnected', {
            get: () => { let node = el; while (node) { if (node.connectedRoot) return true; node = node.parent; } return false; }
        });
        el.append = (...nodes) => {
            for (const node of nodes) {
                if (node == null) continue;
                if (node.nodeType === 11) { el.append(...node.children); node.children = []; continue; }
                node.parent = el;
                el.children.push(node);
                if (el.tagName === 'SELECT' && node.tagName === 'OPTION') el.options.push(node);
            }
        };
        el.replaceChildren = (...nodes) => { el.children = []; el._text = ''; el.options = []; el.append(...nodes); };
        el.add = option => el.append(option);
        el.addEventListener = (type, fn, options) => track(el.listeners, type, fn, options);
        el.removeEventListener = (type, fn) => { el.listeners = el.listeners.filter(entry => entry.type !== type || entry.fn !== fn); };
        el.dispatchEvent = event => dispatch(el, event);
        el.focus = () => { document.activeElement = el; };
        el.contains = node => { while (node) { if (node === el) return true; node = node.parent; } return false; };
        el.remove = () => {
            if (el.parent?.children) el.parent.children = el.parent.children.filter(child => child !== el);
            el.parent = null;
        };
        el.closest = selector => { let node = el; while (node?.tagName) { if (matches(node, selector)) return node; node = node.parentElement; } return null; };
        el.querySelector = selector => queryAll(el, selector)[0] || null;
        el.querySelectorAll = selector => queryAll(el, selector);
        if (tag === 'select') el.selectedOptions = [];
        return el;
    }
    function matches(el, selector) {
        if (!el?.attrs || !el.classNames) return false;
        return selector.split(',').some(part => {
            const tokens = part.trim().split(/(?=[.\[#])/);
            return tokens.length > 0 && tokens.every(token => {
                if (!token) return true;
                if (token.startsWith('#')) return el.attrs.get('id') === token.slice(1);
                if (token.startsWith('.')) return el.classNames.has(token.slice(1));
                if (token.startsWith('[')) {
                    const match = token.match(/^\[([^\]=~|^$*]+)(?:([~|^$*]?=)"?([^"\]]*)"?)?\]$/);
                    if (!match) return false;
                    if (match[2] == null) return el.attrs.has(match[1]);
                    return el.attrs.get(match[1]) === match[3];
                }
                return el.tagName === token.toUpperCase();
            });
        });
    }
    function queryAll(root, selector) {
        const found = [];
        const visit = node => {
            for (const child of node.children || []) {
                if (child.nodeType === 3 || !child.attrs) continue;
                if (matches(child, selector)) found.push(child);
                visit(child);
            }
        };
        visit(root);
        return found;
    }
    function track(list, type, fn, options) {
        list.push({ type, fn });
        options?.signal?.addEventListener('abort', () => {
            const index = list.findIndex(entry => entry.type === type && entry.fn === fn);
            if (index >= 0) list.splice(index, 1);
        }, { once: true });
    }
    function dispatch(target, event) {
        if (!event.target) Object.defineProperty(event, 'target', { configurable: true, value: target });
        const chain = [];
        let node = target;
        while (node) { chain.push(node); node = node.parent; }
        for (const current of chain) {
            for (const entry of [...(current.listeners || [])]) if (entry.type === event.type) entry.fn(event);
        }
        return !event.defaultPrevented;
    }
    function parse(html) {
        const root = createEl('div');
        const stack = [root];
        const re = /<!--[\s\S]*?-->|<\/([A-Za-z0-9-]+)>|<([A-Za-z0-9-]+)([^>]*?)(\/)?>|([^<]+)/g;
        let match;
        while ((match = re.exec(html))) {
            if (match[0].startsWith('<!--')) continue;
            if (match[1]) {
                const name = match[1].toUpperCase();
                while (stack.length > 1 && stack.at(-1).tagName !== name) stack.pop();
                if (stack.length > 1) stack.pop();
                continue;
            }
            if (match[2]) {
                const el = createEl(match[2]);
                for (const [name, value] of parseAttributes(match[3] || '')) el.setAttribute(name, value);
                if (el.attrs.has('hidden')) el.hidden = true;
                stack.at(-1).append(el);
                if (!match[4] && !['INPUT', 'BR', 'IMG'].includes(el.tagName)) stack.push(el);
                continue;
            }
            if (match[5] && match[5].trim()) stack.at(-1).append({ nodeType: 3, nodeValue: match[5], textContent: match[5], children: [] });
        }
        return root.children.length === 1 ? root.children[0] : root;
    }
    const body = createEl('body');
    body.connectedRoot = true;
    const document = {
        body, hidden: false, activeElement: null, listeners: [],
        createElement: createEl,
        createDocumentFragment: () => Object.assign(createEl('fragment'), { nodeType: 11 }),
        createTextNode: text => ({ nodeType: 3, nodeValue: String(text ?? ''), textContent: String(text ?? ''), children: [] }),
        querySelector: selector => queryAll(body, selector)[0] || null,
        querySelectorAll: selector => queryAll(body, selector),
        addEventListener: (type, fn, options) => track(document.listeners, type, fn, options),
        removeEventListener(type, fn) { document.listeners = document.listeners.filter(entry => entry.type !== type || entry.fn !== fn); }
    };
    body.parent = document;
    document.documentElement = body;
    return { document, parse, createEl };
}

let browserInstance = 0;
const loadWorkspace = () => import(`${modulePath}?browser-fixture=${browserInstance}`);

function installBrowser(markup) {
    browserInstance += 1;
    const dom = createDocument();
    const store = new Map();
    globalThis.window = globalThis;
    delete globalThis.honuaAgentWorkspace;
    globalThis.document = dom.document;
    globalThis.location = { pathname: '/', href: 'http://localhost/' };
    globalThis.sessionStorage = {
        getItem: key => store.has(key) ? store.get(key) : null,
        setItem: (key, value) => store.set(key, String(value)),
        removeItem: key => store.delete(key)
    };
    globalThis.MutationObserver = class { observe() {} disconnect() {} takeRecords() { return []; } };
    globalThis.Option = class Option { constructor(text, value) { this.tagName = 'OPTION'; this.nodeType = 1; this.textContent = String(text); this.value = value ?? ''; this.children = []; this.parent = null; } };
    globalThis.matchMedia = () => ({ matches: true, addEventListener() {}, removeEventListener() {} });
    const windowListeners = [];
    globalThis.addEventListener = (type, fn, options) => {
        windowListeners.push({ type, fn });
        options?.signal?.addEventListener('abort', () => {
            const index = windowListeners.findIndex(entry => entry.fn === fn);
            if (index >= 0) windowListeners.splice(index, 1);
        }, { once: true });
    };
    globalThis.removeEventListener = (type, fn) => {
        const index = windowListeners.findIndex(entry => entry.type === type && entry.fn === fn);
        if (index >= 0) windowListeners.splice(index, 1);
    };
    globalThis.dispatchEvent = event => {
        for (const entry of [...windowListeners]) if (entry.type === event.type) entry.fn(event);
        return true;
    };
    dom.document.body.append(dom.parse('<span hidden data-console-location="/operate" data-console-authority-revision="0"></span>'));
    dom.document.body.append(dom.parse(markup));
    return dom;
}

function releaseMountedWorkspace() {
    const workspace = globalThis.honuaAgentWorkspace;
    if (workspace?._pollTimer) {
        clearTimeout(workspace._pollTimer);
        workspace._pollTimer = 0;
    }
    const doc = globalThis.document;
    doc?.querySelector?.('[data-agent-workspace]')?.remove?.();
    if (doc?.body) doc.body.connectedRoot = false;
}

function legacyTurnResponse(path, method, body, turns) {
    if (path.endsWith('/turns') && method === 'POST') {
        const turn = { turnId: body.turnId, status: 'accepted' };
        turns.set(body.turnId, turn);
        return turn;
    }
    const match = path.match(/\/turns\/([^/?]+)$/);
    if (method === 'GET' && match) return turns.get(decodeURIComponent(match[1]));
    return null;
}

test('visible selection uses object names, and clear removes them from the next context', { timeout: 15000 }, async () => {
    const markup = extractWorkspace(readConversationMarkup());
    installBrowser(markup);
    const puts = [];
    globalThis.fetch = async (url, init = {}) => {
        const body = init.body ? JSON.parse(init.body) : null;
        if (String(url).includes('/context') && String(init.method).toUpperCase() === 'PUT') {
            puts.push(body);
            return { ok: true, status: 200, headers: { get: () => null }, json: async () => ({ ...body, revision: body.expectedRevision + 1, selectedResources: body.selectedResources }) };
        }
        return { ok: true, status: 200, headers: { get: () => null }, json: async () => ({}) };
    };
    const { mountWorkspace } = await loadWorkspace();
    mountWorkspace();
    const workspace = window.honuaAgentWorkspace;
    try {
        workspace.request = globalThis.fetch;
        workspace.workspaceId = 'workspace';
        workspace.session = { environmentName: 'Production', environmentId: 'environment', principalId: 'person' };
        workspace.context = {
            revision: 3,
            targetId: 'target',
            task: { kind: 'studio-composition', id: 'draft', revision: 4, name: 'Parcels', packageKey: 'parcels-map' },
            selectedResources: [
                { kind: 'layer', id: '10', serviceId: 'svc', name: 'Zoning' },
                { kind: 'layer', id: '11', serviceId: 'svc', name: 'Zoning' },
                { kind: 'feature', id: '12', removed: true, name: 'https://secret.example/token' }
            ]
        };
        workspace.notify(workspace);
        const label = document.querySelector('[data-workspace-selection-label]')?.textContent || '';
        assert.match(label, /Production/);
        assert.match(label, /Map Parcels/);
        assert.equal((label.match(/Layer Zoning/g) || []).length, 2);
        assert.doesNotMatch(label, /https|secret|token/i);
        assert.match(label, /Feature unavailable/);
        const clear = document.querySelector('[data-workspace-clear-selection]');
        assert.equal(clear?.hidden, false);
        document.querySelector('[data-workspace-change-selection]')?.dispatchEvent(new Event('click', { bubbles: true }));
        assert.equal(document.activeElement, document.querySelector('[data-workspace-deploy-target]'));
        clear?.dispatchEvent(new Event('click', { bubbles: true }));
        await workspace.queue;
        assert.deepEqual(puts.at(-1)?.selectedResources, []);
        assert.equal(document.querySelector('[data-workspace-clear-selection]')?.hidden, true);
        assert.match(document.querySelector('[data-workspace-selection-label]')?.textContent || '', /No object selected/);
    } finally {
        releaseMountedWorkspace();
    }
});

test('clear keeps the provider selection out of the next turn until an explicit select', { timeout: 15000 }, async () => {
    const markup = extractWorkspace(readConversationMarkup());
    installBrowser(markup);
    const calls = [];
    const turns = new Map();
    let revision = 3;
    globalThis.fetch = async (url, init = {}) => {
        const body = init.body ? JSON.parse(init.body) : null;
        const method = String(init.method || 'GET').toUpperCase();
        calls.push({ path: String(url), method, body });
        if (String(url).includes('/context') && method === 'PUT') {
            revision += 1;
            return { ok: true, status: 200, headers: { get: () => null }, json: async () => ({ ...body, revision, targetId: 'target', selectedResources: body.selectedResources, task: body.task ?? null }) };
        }
        const turn = legacyTurnResponse(String(url), method, body, turns);
        if (turn) return { ok: true, status: 200, headers: { get: () => null }, json: async () => turn };
        return { ok: true, status: 200, headers: { get: () => null }, json: async () => ({}) };
    };
    const { mountWorkspace } = await loadWorkspace();
    mountWorkspace();
    const workspace = window.honuaAgentWorkspace;
    const providerSelection = [
        { kind: 'layer', id: '10', serviceId: 'svc', name: 'Zoning' },
        { kind: 'layer', id: '11', serviceId: 'svc', name: 'Zoning' }
    ];
    try {
        workspace.request = globalThis.fetch;
        workspace.selectionSourceHold = undefined;
        workspace.queue = Promise.resolve();
        workspace.workspaceId = 'workspace';
        workspace.session = { environmentName: 'Production', environmentId: 'environment', principalId: 'person' };
        workspace.selectionProvider = () => providerSelection.map(item => ({ ...item }));
        workspace.context = { revision, targetId: 'target', tenantId: 'tenant', selectedResources: [], task: { kind: 'studio-composition', id: 'draft', revision: 4, name: 'Parcels' } };
        await workspace.select(providerSelection);
        assert.deepEqual(workspace.context.selectedResources.map(item => item.id), ['10', '11']);
        calls.length = 0;
        document.querySelector('[data-workspace-clear-selection]')?.dispatchEvent(new Event('click', { bubbles: true }));
        await workspace.queue;
        const clearedRevision = workspace.context.revision;
        assert.deepEqual(workspace.context.selectedResources, []);
        assert.deepEqual(workspace.selectionProvider().map(item => item.id), ['10', '11']);
        await workspace.submit('Describe the cleared selection');
        assert.deepEqual(workspace.context.selectedResources, []);
        assert.equal(workspace.context.revision, clearedRevision);
        const clearedTurn = calls.filter(call => call.path.endsWith('/turns')).at(-1);
        assert.equal(clearedTurn.body.contextRevision, clearedRevision);
        assert.equal(calls.some(call => call.body?.selectedResources?.some(item => item.id === '10' || item.id === '11')), false);
        const explicit = [{ kind: 'feature', id: '22', serviceId: 'svc', name: 'Parcel 22' }];
        await workspace.select(explicit);
        calls.length = 0;
        await workspace.submit('Use the explicit selection');
        assert.deepEqual(workspace.context.selectedResources, explicit);
        assert.deepEqual(workspace.selectionProvider().map(item => item.id), ['10', '11']);
        const explicitTurn = calls.filter(call => call.path.endsWith('/turns')).at(-1);
        assert.equal(explicitTurn.body.contextRevision, workspace.context.revision);
        assert.equal(calls.some(call => call.method === 'PUT' && call.body?.selectedResources?.some(item => item.id === '10')), false);
    } finally {
        workspace.selectionSourceHold = undefined;
        workspace.selectionProvider = () => [];
        releaseMountedWorkspace();
    }
});
