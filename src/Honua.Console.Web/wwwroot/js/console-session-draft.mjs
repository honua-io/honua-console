// Keeps what an operator has typed on the current page when the session ends, and puts it back after
// they sign in again and return to the same page. The draft stays in this tab's sessionStorage, is bound
// to the signed-in principal, and never holds passwords, selected files, read-only values or values that
// look like credentials; a field can also opt out with data-draft-exclude. Only a field with its own
// identity is kept: a control repeated for several resources (a checkbox per row) could otherwise be
// restored onto a different resource. A save the server accepts, or signing out, drops the draft.
const STORAGE_KEY = 'honua.console.sessionDraft';
const MAX_AGE_MS = 12 * 60 * 60 * 1000;
const CAPTURE_DELAY_MS = 300;
const RESTORE_POLL_MS = 250;
const RESTORE_GIVE_UP_MS = 20000;
const SKIPPED_INPUT_TYPES = new Set(['password', 'file', 'hidden', 'submit', 'button', 'reset', 'image']);
const SECRET_AUTOCOMPLETE = new Set(['current-password', 'new-password', 'one-time-code']);
const SECRET_FIELD_NAME = /secret|token|api[-_ ]?key|password|passphrase|credential|connection[-_ ]?string|dsn/i;
const SECRET_IN_VALUE = /\/\/[^/\s@]+@|[?&#;](?:[^=&#\s]*(?:token|key|secret|sig|signature|password|code|auth)[^=&#\s]*)=/i;

export function draftableFields(root) {
    const byKey = new Map();
    for (const element of root.querySelectorAll('input, textarea, select')) {
        const name = isDraftable(element) ? fieldName(element) : '';
        if (!name) continue;
        const key = `${element.tagName.toLowerCase()}|${name}`;
        byKey.set(key, byKey.has(key) ? null : element);
    }
    return [...byKey].filter(([, element]) => element !== null).map(([key, element]) => ({ key, element }));
}

function isDraftable(element) {
    if (element.readOnly || element.closest?.('[data-draft-exclude]')) return false;
    const type = (element.getAttribute('type') ?? '').toLowerCase();
    const autocomplete = (element.getAttribute('autocomplete') ?? '').toLowerCase();
    return !SKIPPED_INPUT_TYPES.has(type) && !SECRET_AUTOCOMPLETE.has(autocomplete) && !SECRET_FIELD_NAME.test(fieldName(element));
}

function holdsCredential(element) {
    if (isToggle(element)) return false;
    const value = element.value ?? '';
    return SECRET_IN_VALUE.test(value) || SECRET_IN_VALUE.test(decoded(value));
}

function decoded(value) {
    try {
        return decodeURIComponent(value.replaceAll('+', ' '));
    } catch {
        return value;
    }
}

function fieldName(element) {
    const data = [...(element.attributes ?? [])].find(attribute => attribute.name.startsWith('data-'));
    const dataName = data ? `${data.name}=${data.value ?? ''}` : '';
    return element.getAttribute('name') || element.id || element.getAttribute('aria-label') || dataName || labelText(element);
}

function labelText(element) {
    const label = element.closest?.('label');
    return (label?.querySelector?.(':scope > span')?.textContent ?? label?.textContent ?? '').trim();
}

function isToggle(element) {
    const type = (element.getAttribute('type') ?? '').toLowerCase();
    return type === 'checkbox' || type === 'radio';
}

export function captureDraft(root, { principalId, route, now }) {
    const values = {};
    for (const { key, element } of draftableFields(root)) {
        if (holdsCredential(element)) continue;
        values[key] = isToggle(element) ? { checked: element.checked } : { value: element.value };
    }
    return { principalId, route, savedAt: now, pending: false, values };
}

// Fills the saved fields that are on the page now and returns the ones still waiting: a field that appears
// only after an earlier restored choice re-renders the form, or a select whose options are still loading.
export function applyDraft(root, values, dispatch) {
    const byKey = new Map(draftableFields(root).map(field => [field.key, field.element]));
    const waiting = {};
    for (const [key, saved] of Object.entries(values)) {
        const element = byKey.get(key);
        if (!element) {
            waiting[key] = saved;
            continue;
        }
        const property = isToggle(element) ? 'checked' : 'value';
        if (element[property] === saved[property]) continue;
        element[property] = saved[property];
        if (element[property] !== saved[property]) {
            waiting[key] = saved;
            continue;
        }
        dispatch(element, 'input');
        dispatch(element, 'change');
    }
    return waiting;
}

export function readDraft(storage, now) {
    try {
        const draft = JSON.parse(storage.getItem(STORAGE_KEY) ?? 'null');
        if (!draft || !draft.values || typeof draft.values !== 'object' || Array.isArray(draft.values)
            || !Number.isFinite(draft.savedAt) || now - draft.savedAt > MAX_AGE_MS) return null;
        return draft;
    } catch {
        return null;
    }
}

// A blocked or full sessionStorage turns the draft off; it never stops the Console.
export function openStorage(read) {
    try {
        return read();
    } catch {
        return null;
    }
}

function writeDraft(storage, draft) {
    try {
        if (draft) storage.setItem(STORAGE_KEY, JSON.stringify(draft));
        else storage.removeItem(STORAGE_KEY);
    } catch {
        // Losing the draft is acceptable; failing the operator's edit is not.
    }
}

// Sign-in usually lands on its own page first; the draft waits for the operator's return to its page.
function restoreWhenBack(draft, { root, currentRoute, now, schedule, dispatch, isStillSignedIn, write }) {
    const started = now();
    let waiting = draft.values;
    const attempt = () => {
        if (!isStillSignedIn()) return;
        if (currentRoute() === draft.route) waiting = applyDraft(root(), waiting, dispatch);
        if (!Object.keys(waiting).length || now() - started > RESTORE_GIVE_UP_MS) {
            write(null);
            return;
        }
        schedule(attempt, RESTORE_POLL_MS);
    };
    schedule(attempt, RESTORE_POLL_MS);
}

function capture(keeper, principalId) {
    const draft = captureDraft(keeper.root(), { principalId, route: keeper.currentRoute(), now: keeper.now() });
    keeper.write(Object.keys(draft.values).length ? draft : null);
}

function markPending(keeper, principalId) {
    if (keeper.captureTimer !== null) capture(keeper, principalId);
    const draft = readDraft(keeper.storage, keeper.now());
    const stillHere = draft && draft.principalId === principalId && draft.route === keeper.currentRoute();
    keeper.write(stillHere ? { ...draft, pending: true } : null);
}

function restore(keeper, principalId) {
    const draft = readDraft(keeper.storage, keeper.now());
    if (!draft?.pending || draft.principalId !== principalId) return;
    const generation = keeper.generation;
    const isStillSignedIn = () => keeper.generation === generation
        && keeper.session?.authenticated === true && keeper.session.principalId === principalId;
    restoreWhenBack(draft, { ...keeper, isStillSignedIn });
}

export function createSessionDraftKeeper({ root, storage, currentRoute, now = () => Date.now(), schedule = setTimeout, dispatch }) {
    const keeper = { root, storage, currentRoute, now, schedule, dispatch, session: null, captureTimer: null, generation: 0 };
    keeper.write = (draft) => writeDraft(storage, draft);
    return Object.freeze({
        noteEdit() {
            if (!keeper.session?.authenticated || keeper.captureTimer !== null) return;
            const principalId = keeper.session.principalId;
            const ticket = (keeper.captureTimer = {});
            schedule(() => {
                if (keeper.captureTimer !== ticket) return;
                keeper.captureTimer = null;
                capture(keeper, principalId);
            }, CAPTURE_DELAY_MS);
        },
        noteSession(next) {
            const previous = keeper.session;
            keeper.session = next;
            if (previous?.authenticated && !next?.authenticated) {
                markPending(keeper, previous.principalId);
                keeper.captureTimer = null;
                keeper.generation++;
            } else if (previous?.authenticated && next?.authenticated && previous.principalId !== next.principalId) {
                keeper.captureTimer = null;
                keeper.generation++;
                keeper.write(null);
            } else if (next?.authenticated && !previous?.authenticated) restore(keeper, next.principalId);
        },
        forget() {
            keeper.captureTimer = null;
            keeper.generation++;
            keeper.write(null);
        },
    });
}

let installed = null;

export function forget() {
    installed?.forget();
}

export function install() {
    const storage = openStorage(() => globalThis.sessionStorage);
    if (!storage) return;
    const keeper = installed = createSessionDraftKeeper({
        root: () => document.getElementById('console-main') ?? document.body,
        storage,
        currentRoute: () => location.pathname + location.search,
        dispatch: (element, type) => element.dispatchEvent(new Event(type, { bubbles: true })),
    });
    document.addEventListener('input', () => keeper.noteEdit(), true);
    document.addEventListener('change', () => keeper.noteEdit(), true);
    globalThis.honuaConsoleSubscribeSession?.((snapshot) => keeper.noteSession(snapshot));
}
