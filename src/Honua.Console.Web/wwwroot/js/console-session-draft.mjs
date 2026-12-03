// Keeps what an operator has typed on the current page when the session ends, and puts it back after
// they sign in again and return to the same page. The draft stays in this tab's sessionStorage, is bound
// to the signed-in principal, and never holds passwords, selected files, read-only values or values that
// look like credentials.
const STORAGE_KEY = 'honua.console.sessionDraft';
const MAX_AGE_MS = 12 * 60 * 60 * 1000;
const CAPTURE_DELAY_MS = 300;
const RESTORE_POLL_MS = 250;
const RESTORE_GIVE_UP_MS = 20000;
const SKIPPED_INPUT_TYPES = new Set(['password', 'file', 'hidden', 'submit', 'button', 'reset', 'image']);
const SECRET_AUTOCOMPLETE = new Set(['current-password', 'new-password', 'one-time-code']);
const SECRET_FIELD_NAME = /secret|token|api[-_ ]?key|password|passphrase|credential/i;
const SECRET_IN_VALUE = /\/\/[^/\s@]+@|[?&#;](?:[^=&#\s]*(?:token|key|secret|sig|signature|password|code|auth)[^=&#\s]*)=/i;

export function draftableFields(root) {
    const seen = new Map();
    const fields = [];
    for (const element of root.querySelectorAll('input, textarea, select')) {
        if (!isDraftable(element)) continue;
        const base = `${element.tagName.toLowerCase()}|${fieldName(element)}`;
        const ordinal = seen.get(base) ?? 0;
        seen.set(base, ordinal + 1);
        fields.push({ key: `${base}|${ordinal}`, element });
    }
    return fields;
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
    const dataName = [...(element.attributes ?? [])].find(attribute => attribute.name.startsWith('data-'))?.name;
    return element.getAttribute('name') || element.id || element.getAttribute('aria-label') || dataName || '';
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
        if (!draft || typeof draft.values !== 'object' || now - draft.savedAt > MAX_AGE_MS) return null;
        return draft;
    } catch {
        return null;
    }
}

export function createSessionDraftKeeper({ root, storage, currentRoute, now = () => Date.now(), schedule = setTimeout, dispatch }) {
    let session = null;
    let captureTimer = null;

    const write = (draft) => draft ? storage.setItem(STORAGE_KEY, JSON.stringify(draft)) : storage.removeItem(STORAGE_KEY);

    const capture = (principalId) => {
        captureTimer = null;
        const draft = captureDraft(root(), { principalId, route: currentRoute(), now: now() });
        write(Object.keys(draft.values).length ? draft : null);
    };

    const markPending = (principalId) => {
        if (captureTimer !== null) capture(principalId);
        const draft = readDraft(storage, now());
        write(draft && draft.principalId === principalId && draft.route === currentRoute() ? { ...draft, pending: true } : null);
    };

    // Sign-in usually lands on its own page first; the draft waits for the operator's return to its page.
    const restore = (principalId) => {
        const draft = readDraft(storage, now());
        if (!draft?.pending || draft.principalId !== principalId) return;
        const started = now();
        let waiting = draft.values;
        const attempt = () => {
            if (!session?.authenticated || session.principalId !== principalId) return;
            if (currentRoute() === draft.route) waiting = applyDraft(root(), waiting, dispatch);
            if (!Object.keys(waiting).length || now() - started > RESTORE_GIVE_UP_MS) {
                write(null);
                return;
            }
            schedule(attempt, RESTORE_POLL_MS);
        };
        schedule(attempt, RESTORE_POLL_MS);
    };

    return Object.freeze({
        noteEdit() {
            if (!session?.authenticated) return;
            if (captureTimer !== null) return;
            const principalId = session.principalId;
            const ticket = {};
            captureTimer = ticket;
            schedule(() => captureTimer === ticket && capture(principalId), CAPTURE_DELAY_MS);
        },
        noteSession(next) {
            const previous = session;
            session = next;
            if (previous?.authenticated && !next?.authenticated) markPending(previous.principalId);
            else if (next?.authenticated && !previous?.authenticated) restore(next.principalId);
        },
    });
}

export function install() {
    const keeper = createSessionDraftKeeper({
        root: () => document.getElementById('console-main') ?? document.body,
        storage: sessionStorage,
        currentRoute: () => location.pathname + location.search,
        dispatch: (element, type) => element.dispatchEvent(new Event(type, { bubbles: true })),
    });
    document.addEventListener('input', () => keeper.noteEdit(), true);
    document.addEventListener('change', () => keeper.noteEdit(), true);
    globalThis.honuaConsoleSubscribeSession?.((snapshot) => keeper.noteSession(snapshot));
}
