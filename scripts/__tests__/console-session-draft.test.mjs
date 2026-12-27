import assert from 'node:assert/strict';
import { test } from 'node:test';
import { createSessionDraftKeeper, openStorage } from '../../src/Honua.Console.Web/wwwroot/js/console-session-draft.mjs';

function field(tag, attributes = {}, value = '') {
    const attrs = Object.entries(attributes).map(([name, attrValue]) => ({ name, value: attrValue }));
    return {
        tagName: tag.toUpperCase(),
        id: attributes.id ?? '',
        value,
        checked: false,
        readOnly: 'readonly' in attributes,
        attributes: attrs,
        getAttribute: name => attributes[name] ?? null,
        closest: selector => (selector === '[data-draft-exclude]' && attributes['data-in-excluded']) ? {} : null,
    };
}

function harness() {
    const page = { fields: [] };
    const storage = new Map();
    const queue = [];
    const dispatched = [];
    let route = '/console/operate/connections/new';
    let clock = 1_000;
    const keeper = createSessionDraftKeeper({
        root: () => ({ querySelectorAll: () => page.fields }),
        storage: { getItem: key => storage.get(key) ?? null, setItem: (key, value) => storage.set(key, value), removeItem: key => storage.delete(key) },
        currentRoute: () => route,
        now: () => clock,
        schedule: callback => { queue.push(callback); return queue.length; },
        dispatch: (element, type) => dispatched.push([element, type]),
    });
    const flush = () => { while (queue.length) queue.shift()(); };
    const step = () => { for (const callback of queue.splice(0)) callback(); };
    return {
        keeper, page, storage, dispatched, flush, step,
        navigate: next => { route = next; },
        advance: ms => { clock += ms; },
    };
}

const signedIn = { authenticated: true, principalId: 'operator-a' };
const signedOut = { authenticated: false, principalId: '' };

function connectionForm() {
    return [
        field('input', { 'aria-label': 'Name' }),
        field('input', { 'aria-label': 'Password', type: 'password' }),
        field('input', { type: 'file', 'data-import-file': '' }),
        field('input', { id: 'api-key-secret', readonly: '' }, 'hk_live_secret'),
        field('select', { 'data-editing-service': '' }),
    ];
}

test('the draft never holds passwords or read-only values and is dropped when the operator does not return', () => {
    const { keeper, page, storage, flush, navigate, advance } = harness();
    keeper.noteSession(signedIn);
    page.fields = connectionForm();
    page.fields[0].value = 'County parcels';
    page.fields[1].value = 'hunter2';
    page.fields[4].value = 'zoning';
    keeper.noteEdit();
    flush();

    keeper.noteSession(signedOut);
    const saved = JSON.parse([...storage.values()][0]);
    assert.equal(saved.pending, true);
    assert.doesNotMatch(JSON.stringify(saved), /hunter2|hk_live_secret/);

    navigate('/console/auth/signin');
    page.fields = [];
    keeper.noteSession(signedIn);
    advance(21_000);
    flush();
    assert.equal(storage.size, 0);
});

test('the draft waits for the return to its page and refills its fields once they exist', () => {
    const { keeper, page, storage, dispatched, flush, navigate } = harness();
    keeper.noteSession(signedIn);
    page.fields = connectionForm();
    page.fields[0].value = 'County parcels';
    page.fields[4].value = 'zoning';
    keeper.noteEdit();
    flush();
    keeper.noteSession(signedOut);

    navigate('/console/auth/signin');
    page.fields = [];
    keeper.noteSession(signedIn);
    assert.equal(storage.size, 1);
    navigate('/console/operate/connections/new');
    page.fields = connectionForm();
    flush();

    assert.equal(page.fields[0].value, 'County parcels');
    assert.equal(page.fields[4].value, 'zoning');
    assert.equal(page.fields[1].value, '', 'passwords are never restored');
    assert.deepEqual(dispatched.map(([element, type]) => [element.getAttribute('aria-label') ?? 'select', type]),
        [['Name', 'input'], ['Name', 'change'], ['select', 'input'], ['select', 'change']]);
    assert.equal(storage.size, 0);
});

test('another operator signing in does not receive the draft', () => {
    const { keeper, page, storage, flush } = harness();
    keeper.noteSession(signedIn);
    page.fields = connectionForm();
    page.fields[0].value = 'County parcels';
    keeper.noteEdit();
    flush();
    keeper.noteSession(signedOut);

    page.fields = connectionForm();
    keeper.noteSession({ authenticated: true, principalId: 'operator-b' });
    flush();

    assert.equal(page.fields[0].value, '');
    assert.equal(JSON.parse([...storage.values()][0]).principalId, 'operator-a');
});

test('a draft from a page the operator already left is not kept when the session ends', () => {
    const { keeper, page, storage, flush, navigate } = harness();
    keeper.noteSession(signedIn);
    page.fields = connectionForm();
    page.fields[0].value = 'abandoned';
    keeper.noteEdit();
    flush();

    navigate('/console/operate/services');
    keeper.noteSession(signedOut);

    assert.equal(storage.size, 0);
});

test('a restore already waiting for its page stops when a different operator signs in on the tab', () => {
    const { keeper, page, flush, navigate } = harness();
    keeper.noteSession(signedIn);
    page.fields = connectionForm();
    page.fields[0].value = 'operator-a notes';
    keeper.noteEdit();
    flush();
    keeper.noteSession(signedOut);

    navigate('/console/auth/signin');
    page.fields = [];
    keeper.noteSession(signedIn);
    keeper.noteSession(signedOut);
    keeper.noteSession({ authenticated: true, principalId: 'operator-b' });
    navigate('/console/operate/connections/new');
    page.fields = connectionForm();
    flush();

    assert.equal(page.fields[0].value, '');
});

test('values that carry credentials are not kept', () => {
    const { keeper, page, storage, flush } = harness();
    keeper.noteSession(signedIn);
    page.fields = [
        field('input', { 'aria-label': 'Service URL' }, 'https://gis.example/arcgis/rest/services/Parcels/FeatureServer?token=abc123'),
        field('input', { 'aria-label': 'Mirror URL' }, 'https://user:hunter2@gis.example/data'),
        field('input', { 'aria-label': 'Client secret' }, 'plain-looking'),
        field('input', { 'aria-label': 'Title' }, 'Parcels'),
    ];
    keeper.noteEdit();
    flush();
    keeper.noteSession(signedOut);

    const saved = JSON.stringify(JSON.parse([...storage.values()][0]).values);
    assert.doesNotMatch(saved, /abc123|hunter2|plain-looking/);
    assert.match(saved, /Parcels/);
});

test('fields that appear only after a restored choice are filled on a later pass', () => {
    const { keeper, page, storage, flush, step, navigate } = harness();
    keeper.noteSession(signedIn);
    page.fields = [field('select', { 'aria-label': 'Authentication' }, 'basic'), field('input', { 'aria-label': 'Username' }, 'gis-reader')];
    keeper.noteEdit();
    flush();
    keeper.noteSession(signedOut);

    navigate('/console/auth/signin');
    keeper.noteSession(signedIn);
    navigate('/console/operate/connections/new');
    const authMode = field('select', { 'aria-label': 'Authentication' }, 'anonymous');
    const username = field('input', { 'aria-label': 'Username' });
    page.fields = [authMode];
    step();
    assert.equal(authMode.value, 'basic');
    assert.equal(storage.size, 1, 'the username is still waiting for its field');

    page.fields = [authMode, username];
    step();
    assert.equal(username.value, 'gis-reader');
    assert.equal(storage.size, 0);
});

test('an edit still waiting for its capture is kept when the session ends', () => {
    const { keeper, page, storage } = harness();
    keeper.noteSession(signedIn);
    page.fields = connectionForm();
    page.fields[0].value = 'typed just before expiry';
    keeper.noteEdit();

    keeper.noteSession(signedOut);

    const saved = JSON.parse([...storage.values()][0]);
    assert.equal(saved.pending, true);
    assert.match(JSON.stringify(saved.values), /typed just before expiry/);
});

test('a capture scheduled before the session ended never saves the next operator\'s form', () => {
    const { keeper, page, storage, step } = harness();
    keeper.noteSession(signedIn);
    page.fields = connectionForm();
    page.fields[0].value = 'operator-a';
    keeper.noteEdit();
    keeper.noteSession(signedOut);

    keeper.noteSession({ authenticated: true, principalId: 'operator-b' });
    page.fields[0].value = 'operator-b private';
    keeper.noteEdit();
    step();

    const saved = JSON.parse([...storage.values()][0]);
    assert.ok(!(saved.principalId === 'operator-a' && JSON.stringify(saved.values).includes('operator-b private')));
});

test('a percent-encoded credential parameter is not kept', () => {
    const { keeper, page, storage, flush } = harness();
    keeper.noteSession(signedIn);
    page.fields = [field('input', { 'aria-label': 'Service URL' }, 'https://gis.example/FeatureServer?%74oken=abc123'), field('input', { 'aria-label': 'Title' }, 'Parcels')];
    keeper.noteEdit();
    flush();
    keeper.noteSession(signedOut);

    assert.doesNotMatch([...storage.values()][0], /abc123/);
});

test('a select whose options are still loading keeps its saved value for a later pass', () => {
    const { keeper, page, storage, step, flush, navigate } = harness();
    keeper.noteSession(signedIn);
    page.fields = [field('select', { 'aria-label': 'Table' }, 'public.parcels')];
    keeper.noteEdit();
    flush();
    keeper.noteSession(signedOut);
    navigate('/console/auth/signin');
    keeper.noteSession(signedIn);
    navigate('/console/operate/connections/new');

    const options = new Set();
    const table = field('select', { 'aria-label': 'Table' });
    let current = '';
    Object.defineProperty(table, 'value', { get: () => current, set: next => { current = options.has(next) ? next : ''; } });
    page.fields = [table];
    step();
    assert.equal(table.value, '');
    assert.equal(storage.size, 1);

    options.add('public.parcels');
    step();
    assert.equal(table.value, 'public.parcels');
    assert.equal(storage.size, 0);
});

test('a control repeated for several resources is never restored onto a different resource', () => {
    const { keeper, page, storage, flush, step, navigate, advance } = harness();
    const conflicts = () => [field('input', { type: 'checkbox' }), field('input', { type: 'checkbox' })];
    keeper.noteSession(signedIn);
    page.fields = [...conflicts(), field('input', { 'aria-label': 'Note' })];
    page.fields[0].checked = true;
    page.fields[2].value = 'keep theirs';
    keeper.noteEdit();
    flush();
    keeper.noteSession(signedOut);

    navigate('/console/auth/signin');
    page.fields = [];
    keeper.noteSession(signedIn);
    navigate('/console/operate/connections/new');
    page.fields = [field('input', { type: 'checkbox' }), field('input', { 'aria-label': 'Note' })];
    step();
    advance(60_000);
    step();

    assert.equal(page.fields[0].checked, false, 'the remaining conflict was never selected');
    assert.equal(page.fields[1].value, 'keep theirs');
    assert.equal(storage.size, 0);
});

test('a browser that blocks or fills session storage does not stop the Console', () => {
    assert.equal(openStorage(() => { throw new Error('SecurityError'); }), null);
    const keeper = createSessionDraftKeeper({
        root: () => ({ querySelectorAll: () => [field('input', { 'aria-label': 'Name' }, 'Parcels')] }),
        storage: { getItem: () => null, setItem: () => { throw new Error('QuotaExceededError'); }, removeItem: () => {} },
        currentRoute: () => '/console/x',
        schedule: callback => callback(),
        dispatch: () => {},
    });
    keeper.noteSession(signedIn);
    assert.doesNotThrow(() => keeper.noteEdit());
});

// An input inside a <label> whose first <span> names it, as on the add-connection page.
function labelled(tag, label, attributes = {}) {
    const element = field(tag, attributes);
    const enclosing = { querySelector: () => ({ textContent: ` ${label} ` }), textContent: label };
    const ownClosest = element.closest;
    return { ...element, closest: selector => selector === 'label' ? enclosing : ownClosest(selector) };
}

function addConnectionForm() {
    return [
        labelled('input', 'Connection name'),
        field('select', { 'aria-label': 'Credential source', 'data-credential-source': '' }, 'inline'),
        labelled('input', 'Host'),
        labelled('input', 'Username'),
        labelled('input', 'Password', { type: 'password' }),
        labelled('input', 'Secret reference', { 'data-secret-reference': '' }),
        labelled('input', 'Connection string'),
        labelled('input', 'Signing key note', { 'data-in-excluded': 'true' }),
        labelled('select', 'SSL mode'),
    ];
}

test('the add-connection form keeps its plain fields and never stores a secret', () => {
    const { keeper, page, storage, flush } = harness();
    keeper.noteSession(signedIn);
    page.fields = addConnectionForm();
    const typed = ['prod-postgis', 'inline', 'db.example', 'reader', 'hunter2-password', 'env:PROD_DB_DSN',
        'Host=db;Username=reader', 'opted-out-value', 'VerifyFull'];
    page.fields = page.fields.map((element, index) => ({ ...element, value: typed[index] }));
    keeper.noteEdit();
    flush();

    const stored = JSON.stringify([...storage.values()]);
    for (const kept of ['prod-postgis', 'db.example', 'reader', 'VerifyFull']) assert.ok(stored.includes(kept), kept);
    for (const secret of ['hunter2-password', 'env:PROD_DB_DSN', 'Host=db;Username=reader', 'opted-out-value', 'inline']) {
        assert.ok(!stored.includes(secret), `${secret} must not be stored`);
    }
});

test('a draft is dropped after a save the server accepted or an explicit sign-out', () => {
    for (const settle of ['save', 'sign-out']) {
        const { keeper, page, storage, flush, navigate } = harness();
        keeper.noteSession(signedIn);
        page.fields = addConnectionForm();
        page.fields[0].value = 'prod-postgis';
        keeper.noteEdit();
        flush();
        if (settle === 'save') {
            keeper.forget();
            page.fields[2].value = 'not-captured-yet';
            keeper.noteEdit();
            keeper.forget();
            flush();
        } else {
            keeper.forget();
        }
        keeper.noteSession(signedOut);

        navigate('/console/auth/signin');
        page.fields = [];
        keeper.noteSession(signedIn);
        navigate('/console/operate/connections/new');
        page.fields = addConnectionForm();
        flush();

        assert.equal(storage.size, 0, settle);
        assert.equal(page.fields[0].value, '', `${settle}: nothing is restored`);
    }
});

test('corrupted drafts with null values or missing savedAt are ignored', () => {
    const { keeper, page, storage, flush } = harness();
    storage.set('honua.console.sessionDraft', JSON.stringify({ principalId: 'operator-a', route: '/console/operate/connections/new', savedAt: 1000, pending: true, values: null }));
    page.fields = connectionForm();
    assert.doesNotThrow(() => {
        keeper.noteSession(signedIn);
        flush();
    });

    const stale = harness();
    stale.storage.set('honua.console.sessionDraft', JSON.stringify({ principalId: 'operator-a', route: '/console/operate/connections/new', pending: true, values: { 'input|Name': { value: 'old' } } }));
    stale.page.fields = connectionForm();
    stale.keeper.noteSession(signedIn);
    stale.flush();
    assert.equal(stale.page.fields[0].value, '');
});

test('direct principal switch cancels pending capture and restore timers', () => {
    const { keeper, page, storage, step, navigate } = harness();
    keeper.noteSession(signedIn);
    page.fields = connectionForm();
    page.fields[0].value = 'operator-a';
    keeper.noteEdit();

    keeper.noteSession({ authenticated: true, principalId: 'operator-b' });
    page.fields[0].value = 'operator-b secret';
    step();

    assert.equal(storage.size, 0);

    keeper.noteSession(signedOut);
    navigate('/console/operate/connections/new');
    assert.equal(storage.size, 0);
});
