// Minimal CesiumJS interop for the shared SceneViewer (3D Tiles) component.
//
// Cesium is served from THIS origin, never a CDN (honua-console#334). Its
// Build/Cesium tree is ~69 MB across Workers/, Assets/, ThirdParty/, and
// Widgets/, resolved dynamically through window.CESIUM_BASE_URL, so committing
// it would put that weight in every clone and CI checkout forever. Instead it is
// fetched at deploy/build time by scripts/fetch-cesium.mjs into this Razor class
// library's wwwroot/vendor/cesium tree (gitignored), which publishes under the
// standard _content/Honua.Console.Shell static-asset prefix.
//
// When those bytes are absent — a checkout that never ran the fetch, or a
// deployment that deliberately ships without 3D — init returns false, the .NET
// component says that the viewer library could not be loaded, and nothing throws.
//
// Same-origin assets need no Subresource Integrity: SRI defends against a
// third-party CDN serving tampered bytes, and there is no third party left in
// this path.

const CESIUM_BASE_URL = new URL('./vendor/cesium/', import.meta.url).href;
const CESIUM_JS = `${CESIUM_BASE_URL}Cesium.js`;
// Viewer.zoomTo's default view of a tileset: this pitch (radians below the horizon), one radius out.
const ZOOM_TO_PITCH = -0.5;
const CESIUM_CSS = `${CESIUM_BASE_URL}Widgets/widgets.css`;

const instances = new Map();
const lastErrors = new WeakMap();
let cesiumPromise = null;

function loadCesium() {
    if (typeof window === 'undefined' || typeof document === 'undefined') {
        return Promise.resolve(null);
    }
    if (window.Cesium) {
        return Promise.resolve(window.Cesium);
    }
    if (cesiumPromise) {
        return cesiumPromise;
    }

    window.CESIUM_BASE_URL = CESIUM_BASE_URL;

    cesiumPromise = new Promise((resolve) => {
        try {
            if (!document.querySelector(`link[data-cesium-css]`)) {
                const link = document.createElement('link');
                link.rel = 'stylesheet';
                link.href = CESIUM_CSS;
                link.setAttribute('data-cesium-css', 'true');
                document.head.appendChild(link);
            }

            const script = document.createElement('script');
            script.src = CESIUM_JS;
            script.async = true;
            script.onload = () => resolve(window.Cesium ?? null);
            script.onerror = () => resolve(null);
            document.head.appendChild(script);
        } catch {
            resolve(null);
        }
    }).then((runtime) => {
        if (!runtime) cesiumPromise = null;
        return runtime;
    });

    return cesiumPromise;
}

export function hasViewerLibrary() {
    return Boolean(globalThis.window?.Cesium);
}

export function getLastError(element) {
    if (!element || (typeof element !== 'object' && typeof element !== 'function')) {
        return null;
    }
    return lastErrors.get(element) ?? null;
}

const HTTP_UNAUTHORIZED = 401;
const HTTP_PAYMENT_REQUIRED = 402;
const HTTP_FORBIDDEN = 403;
const HTTP_NOT_FOUND = 404;
const HTTP_CONFLICT = 409;
const HTTP_TOO_MANY_REQUESTS = 429;
const HTTP_SERVER_ERROR_MIN = 500;
const HTTP_SERVER_ERROR_MAX = 599;

const HTTP_STATUS_MESSAGES = new Map([
    [HTTP_UNAUTHORIZED, 'Access denied (HTTP 401). Check that you are signed in and permitted to view this scene.'],
    [HTTP_FORBIDDEN, 'Access denied (HTTP 403). Check that you are signed in and permitted to view this scene.'],
    [HTTP_PAYMENT_REQUIRED, 'Enterprise license required (HTTP 402) to view this scene.'],
    [HTTP_NOT_FOUND, 'Scene tileset not found (HTTP 404). Verify the scene is still active.'],
    [HTTP_CONFLICT, 'Active environment changed (HTTP 409). Reload this page to view the scene.'],
    [HTTP_TOO_MANY_REQUESTS, 'Rate limited (HTTP 429). Wait briefly and retry.'],
]);

const ERROR_PATTERNS = [
    [/session changed/i, 'auth', 'The Console session changed. Reopen this view before continuing.'],
    [/redirect/i, 'redirect', 'The scene request was blocked because it attempted to redirect.'],
    [/Honua scene route/i, 'invalid-url', 'The tileset URL is not a permitted Honua scene route.'],
    [/active environment/i, 'environment', 'Select an active environment before opening this scene.'],
    [/credentials or a fragment/i, 'invalid-url', 'The tileset URL must not contain credentials or a fragment.'],
    [/abort/i, 'aborted', 'The scene request was cancelled.'],
];

function extractHttpStatus(error) {
    if (Number.isInteger(error?.sceneStatus)) return error.sceneStatus;
    return Number.isInteger(error?.statusCode) ? error.statusCode : null;
}

export function describeSceneError(error) {
    const status = extractHttpStatus(error);
    if (status !== null) return describeHttpStatus(status);
    const raw = typeof error?.message === 'string' ? error.message : String(error ?? '');
    const match = ERROR_PATTERNS.find(([pattern]) => pattern.test(raw));
    return match
        ? { kind: match[1], status: null, message: match[2] }
        : { kind: 'failed', status: null, message: 'The scene could not be loaded.' };
}

function describeHttpStatus(status) {
    const known = HTTP_STATUS_MESSAGES.get(status);
    if (known) return { kind: 'http', status, message: known };
    if (status >= HTTP_SERVER_ERROR_MIN && status <= HTTP_SERVER_ERROR_MAX) {
        return { kind: 'http', status, message: `Server error (HTTP ${status}) while loading the scene tileset.` };
    }
    return { kind: 'http', status, message: `Scene request failed (HTTP ${status}).` };
}

function recordLastError(element, instance, info) {
    if (instances.get(element) === instance) lastErrors.set(element, info);
}

export async function init(element, tilesetUrl, environmentId) {
    if (!element || !tilesetUrl) {
        return false;
    }

    dispose(element);
    lastErrors.delete(element);
    const instance = { element, viewer: null, tileset: null, ready: false, releaseSceneGate: null };
    instances.set(element, instance);
    try {
        const Cesium = await loadCesium();
        if (!Cesium) {
            recordLastError(element, instance, { kind: 'library-missing', status: null, message: 'The 3D viewer library could not be loaded, so this scene cannot be shown here.' });
            return false;
        }
        if (instances.get(element) !== instance) return false;
        instance.tilesetUrl = sameOriginTilesetUrl(tilesetUrl, environmentId);
        await initializeScene(Cesium, instance);
        instance.ready = instances.get(element) === instance;
        return instance.ready;
    } catch (error) {
        recordLastError(element, instance, describeSceneError(error));
        return false;
    } finally {
        if (!instance.ready) {
            if (instances.get(element) === instance) instances.delete(element);
            destroyScene(instance);
        }
    }
}

async function initializeScene(Cesium, instance) {
    const authorize = typeof globalThis.honuaConsoleCaptureResourceAuthorization === 'function'
        ? await globalThis.honuaConsoleCaptureResourceAuthorization()
        : null;
    if (instances.get(instance.element) !== instance) return;
    const loaded = sceneTilesetSource(Cesium, instance.tilesetUrl, authorize);
    instance.releaseSceneGate = loaded.release;
    // CesiumWidget, not Viewer: Viewer's toolbar widgets bind through Knockout, which compiles its
    // bindings with Function() and fails under the Console policy (no 'unsafe-eval'). Only the
    // supplied tileset renders, without Cesium's default Ion layer.
    const viewer = instance.viewer = new Cesium.CesiumWidget(instance.element, { baseLayer: false });
    const tileset = await Cesium.Cesium3DTileset.fromUrl(loaded.source);
    if (instances.get(instance.element) !== instance) {
        tileset.destroy();
        return;
    }
    instance.tileset = tileset;
    viewer.scene.primitives.add(tileset);
    // Viewer.zoomTo's default view of a tileset, then release the camera from the sphere's frame.
    viewer.camera.viewBoundingSphere(tileset.boundingSphere, new Cesium.HeadingPitchRange(0, ZOOM_TO_PITCH, tileset.boundingSphere.radius));
    viewer.camera.lookAtTransform(Cesium.Matrix4.IDENTITY);
}

function destroyScene(instance) {
    const viewer = instance.viewer;
    const release = instance.releaseSceneGate;
    instance.viewer = null;
    instance.releaseSceneGate = null;
    try {
        if (viewer && !viewer.isDestroyed()) viewer.destroy();
    } catch {
        // Continue releasing the request gate when viewer teardown fails.
    } finally {
        release?.();
    }
}

export function inspect(element) {
    const instance = instances.get(element);
    if (!instance?.ready) {
        return null;
    }
    return {
        imageryLayerCount: instance.viewer.imageryLayers.length,
        tilesetUrl: instance.tilesetUrl,
        tilesLoaded: instance.tileset.tilesLoaded,
        pointsLength: instance.tileset.root.content?.pointsLength ?? 0,
    };
}

export function dispose(element) {
    if (element && (typeof element === 'object' || typeof element === 'function')) {
        lastErrors.delete(element);
    }
    const instance = instances.get(element);
    if (instance) {
        instances.delete(element);
        destroyScene(instance);
    }
}

// Same-origin scene BFF route pinned to one environment profile: /scene-proxy/{environmentId}/scenes/...
const PINNED_SCENE_PROXY = /^\/scene-proxy\/[^/]+\/scenes\//;

export function sameOriginTilesetUrl(value, environmentId) {
    const page = globalThis.window?.location;
    if (!page?.href || !page.origin) {
        throw new Error('tileset URL needs the Console page location');
    }
    const source = new URL(value, page.href);
    if (source.username || source.password || source.hash) {
        throw new Error('tileset URL must not contain credentials or a fragment');
    }

    const apiBase = globalThis.honuaConsoleApiBase;
    if (apiBase) {
        const api = new URL(apiBase);
        if (source.origin === api.origin && source.pathname.startsWith(api.pathname)) {
            const rest = source.pathname.slice(api.pathname.length);
            if (rest === 'scenes' || rest.startsWith('scenes/')) return source.href;
            throw new Error('tileset URL must be a Honua scene route');
        }
        if (source.origin === page.origin && source.pathname.startsWith('/scenes/')) {
            return new URL(`scenes${source.pathname.slice('/scenes'.length)}${source.search}`, api).href;
        }
        throw new Error('tileset URL must be a Honua scene route');
    }

    // A server-bound Console commonly has a different origin from honua-server.
    // Derive the upstream from the active environment inside the same-origin BFF.
    // The route carries the environment that produced the URL, so descendant tiles
    // Cesium resolves relative to it fail closed (409) once another environment is
    // activated instead of loading that environment's assets into this scene.
    if (source.pathname.startsWith('/scenes/')) {
        if (!environmentId) {
            throw new Error('tileset URL needs an active environment to pin the scene proxy');
        }
        return new URL(
            `/scene-proxy/${encodeURIComponent(environmentId)}${source.pathname}${source.search}`,
            page.origin).href;
    }
    if (source.origin !== page.origin || !PINNED_SCENE_PROXY.test(source.pathname)) {
        throw new Error('tileset URL must be a Honua scene route');
    }
    return source.href;
}

export const sceneViewHeader = 'X-Honua-Scene-View';

const sceneViews = new Map();
let nextSceneView = 1;
let sceneGateUsers = 0;
let restoreSceneGate = null;

function sceneViewId(headers) {
    if (!headers) return null;
    return headers[sceneViewHeader] ?? headers[sceneViewHeader.toLowerCase()] ?? null;
}

export function guardSceneLoad(original, lookup, owner) {
    return (...request) => loadGuardedScene(original, lookup, owner, request);
}

function loadGuardedScene(original, lookup, owner, request) {
    const [url, responseType, method, data, headers, deferred, ...rest] = request;
    const viewId = sceneViewId(headers);
    if (!viewId) return original.call(owner, url, responseType, method, data, headers, deferred, ...rest);
    const authorize = lookup(viewId);
    if (!authorize) {
        deferred.reject(new Error('The Console session changed. Reopen this view before continuing.'));
        return undefined;
    }
    let approved;
    try {
        approved = approveSceneRequest(authorize, String(url), headers);
    } catch (error) {
        deferred.reject(error);
        return undefined;
    }
    const guarded = guardSceneResult(deferred, () => authorize(String(url)));
    if (approved.api) {
        return loadAuthorizedScene({
            url: String(url),
            responseType,
            method,
            data,
            headers: approved.headers,
            credentials: approved.credentials,
            deferred: guarded,
        });
    }
    return original.call(owner, url, responseType, method, data, approved.headers, guarded, ...rest);
}

function guardSceneResult(deferred, confirm) {
    let settled = false;
    const guarded = Object.create(deferred);
    guarded.reject = (error) => {
        if (settled) return;
        settled = true;
        deferred.reject(error);
    };
    guarded.resolve = (value) => {
        if (settled) return;
        try {
            confirm();
            settled = true;
            deferred.resolve(value);
        } catch (error) {
            settled = true;
            deferred.reject(error);
        }
    };
    return guarded;
}

function loadAuthorizedScene(request) {
    const send = globalThis.fetch;
    const controller = new AbortController();
    if (typeof send !== 'function') {
        request.deferred.reject(new Error('Scene requests need fetch'));
        return undefined;
    }
    const init = {
        method: request.method || 'GET',
        headers: request.headers,
        credentials: request.credentials,
        redirect: 'error',
        cache: 'no-store',
        signal: controller.signal,
    };
    if (request.data != null) init.body = request.data;
    send(request.url, init).then(
        (response) => finishAuthorizedScene(response, request),
        (error) => request.deferred.reject(error),
    );
    return { abort() { controller.abort(); } };
}

function finishAuthorizedScene(response, request) {
    if (!response.ok) {
        const error = new Error(`Scene request failed (${response.status})`);
        error.sceneStatus = response.status;
        request.deferred.reject(error);
        return;
    }
    readSceneBody(response, request.responseType).then(
        (body) => request.deferred.resolve(body),
        (error) => request.deferred.reject(error),
    );
}

function readSceneBody(response, responseType) {
    if (responseType === 'arraybuffer') return response.arrayBuffer();
    if (responseType === 'blob') return response.blob();
    if (responseType === 'json') return response.json();
    return response.text();
}

export function approveSceneRequest(authorize, url, headers) {
    const approved = authorize(url);
    const next = { ...(headers ?? {}) };
    delete next.Authorization;
    delete next.authorization;
    delete next[sceneViewHeader];
    delete next[sceneViewHeader.toLowerCase()];
    if (!approved.api) return { api: false, headers: next, credentials: 'omit' };
    if (approved.headers.Authorization) next.Authorization = approved.headers.Authorization;
    return { api: true, headers: next, credentials: approved.credentials };
}

function sceneTilesetSource(Cesium, url, authorize) {
    if (!authorize || !Cesium.Resource) return { source: url, release: null };
    const approved = authorize(url);
    if (!approved.api) throw new Error('tileset URL must be a Honua scene route');
    const viewId = String(nextSceneView++);
    sceneViews.set(viewId, authorize);
    const releaseGate = installSceneRequestGate(Cesium);
    return {
        source: new Cesium.Resource({
            url: approved.url,
            headers: { [sceneViewHeader]: viewId },
        }),
        release: () => {
            sceneViews.delete(viewId);
            releaseGate();
        },
    };
}

function installSceneRequestGate(Cesium) {
    const implementations = Cesium.Resource?._Implementations;
    const original = implementations?.loadWithXhr;
    if (!original) throw new Error('Cesium scene requests have no request hook');
    if (sceneGateUsers === 0) {
        implementations.loadWithXhr = guardSceneLoad(original, (id) => sceneViews.get(id), implementations);
        restoreSceneGate = () => {
            implementations.loadWithXhr = original;
            restoreSceneGate = null;
        };
    }
    sceneGateUsers += 1;
    return () => {
        sceneGateUsers -= 1;
        if (sceneGateUsers === 0) restoreSceneGate?.();
    };
}
