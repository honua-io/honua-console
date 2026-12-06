import test from 'node:test';
import assert from 'node:assert/strict';
import * as viewerModule from '../../src/Honua.Console.Web/wwwroot/js/published-map-viewer.mjs';

const {audienceCatalog, createPublishedMapViewer, legacyViewerConnection, mountPublishedMap, nativeViewerConnection, publishedMapPath} = viewerModule;
const origin = 'https://console.test';
const partition = 'a'.repeat(64);
const publicationUrl = `${origin}/api/studio/viewer/published/map/map-1`;
const dataUrl = `${origin}/api/studio/viewer/data/rest/services/actual-folder/actual-service/FeatureServer/7/query?f=geojson`;

function artifact(version = 'first') {
    const body = {title: `Body ${version}`, layers: [{sourceId: 'opaque-source-id'}], version};
    return {family: 'map', envelope: {family: 'map', title: `Map ${version}`, body}, sourceCatalog: [{
        id: 'opaque-source-id', protocol: 'geoservices-feature-service',
        locator: {url: 'https://server.test/rest/services/actual-folder/actual-service/FeatureServer', layerId: 7},
    }]};
}

function publishedResponse(value = artifact(), status = 200, header = partition) {
    return new Response(JSON.stringify({success: true, data: value}),
        {status, headers: {'Content-Type': 'application/json', 'X-Honua-Viewer-Partition': header}});
}

function deferred() {
    let resolve;
    const promise = new Promise(done => { resolve = done; });
    return {promise, resolve};
}

function harness(responder = () => publishedResponse()) {
    const calls = [];
    const renders = [];
    const container = {dataset: {}};
    const widgetContainer = {};
    const status = {textContent: ''};
    const title = {textContent: ''};
    let disposed = 0;
    const fetchImpl = async (url, init) => {
        calls.push({url, init});
        return responder(url, init, calls.length);
    };
    const runtime = {AudienceStyleProvider: class { constructor(options) { Object.assign(this, options); } },
        createReadOnlyCompositionView: options => {
        renders.push(options);
        return {status: 'ready', statusDetail: '', renderedFeatureCount: 3,
            settled: async () => {}, dispose() { disposed++; }};
    }};
    const viewer = createPublishedMapViewer({route: 'map/map-1', container, widgetContainer, status, title,
        connect: legacyViewerConnection({origin, fetchImpl}), documentUrl: `${origin}/maps/published/map/map-1`,
        loadRenderer: async () => runtime});
    return {viewer, calls, renders, container, widgetContainer, status, title, runtime, get disposed() { return disposed; }};
}

test('exports only current reader viewer helpers and validates publication routes', () => {
    assert.deepEqual(Object.keys(viewerModule).sort(), ['audienceCatalog', 'createPublishedMapViewer', 'legacyViewerConnection',
        'mountPublishedMap', 'nativeViewerConnection', 'publishedMapPath']);
    assert.equal(publishedMapPath('/map/map-1'), '/maps/published/map/map-1');
    assert.equal(publishedMapPath('/maps/2026.1'), '/maps/published/maps/2026.1');
    assert.equal(publishedMapPath('/maps/Hawaiʻi #1'), '/maps/published/maps/Hawai%CA%BBi%20%231');
    assert.throws(() => publishedMapPath('map/../writer'));
    assert.throws(() => publishedMapPath('map/%2fadmin'));
});

test('current-reader descriptors rebind their actual service path without deriving one from source ID', () => {
    const source = artifact().sourceCatalog[0];
    const catalog = audienceCatalog([source], `${origin}/api/studio/viewer/data`);
    assert.equal(catalog[0].id, 'opaque-source-id');
    assert.equal(catalog[0].locator.url,
        `${origin}/api/studio/viewer/data/rest/services/actual-folder/actual-service/FeatureServer`);
    assert.equal(source.locator.url, 'https://server.test/rest/services/actual-folder/actual-service/FeatureServer');
});

test('a map-service source is left out so the feature layers still render and the rest is reported unavailable', async () => {
    const mixed = artifact();
    mixed.envelope.body.layers.push({sourceId: 'parcels-map-service'});
    mixed.sourceCatalog.push({id: 'parcels-map-service', protocol: 'geoservices-map-service',
        locator: {url: 'https://server.test/rest/services/actual-folder/parcels/MapServer', layerId: 0}});
    const h = harness(() => publishedResponse(mixed));
    h.runtime.createReadOnlyCompositionView = options => {
        h.renders.push(options);
        const missing = options.body.layers.filter(layer => !options.projection.catalog.some(entry => entry.id === layer.sourceId));
        return {status: 'ready', statusDetail: `${missing.length} map layer unavailable to this reader: ${missing[0].sourceId}.`,
            renderedFeatureCount: 3, settled: async () => {}, dispose() {}};
    };
    await h.viewer.reload();
    assert.equal(h.renders.length, 1);
    assert.deepEqual(h.renders[0].projection.catalog.map(entry => entry.id), ['opaque-source-id']);
    assert.equal(h.container.dataset.renderedFeatureCount, '3');
    assert.match(h.status.textContent, /Some map content is unavailable\. 1 map layer unavailable to this reader: parcels-map-service/);
    h.viewer.dispose();
});

test('a malformed or duplicate source still stops the map', () => {
    const base = `${origin}/api/studio/viewer/data`;
    const source = artifact().sourceCatalog[0];
    assert.throws(() => audienceCatalog([source, {...source, protocol: 'geoservices-map-service'}], base), /incompatible source metadata/);
    assert.throws(() => audienceCatalog([{...source, locator: {url: source.locator.url, layerId: -1}}], base), /incompatible source metadata/);
    assert.throws(() => audienceCatalog([{protocol: 'geoservices-map-service'}], base), /incompatible source metadata/);
});

test('loads canonical envelope body untouched into the read-only canvas with current projection', async () => {
    const current = artifact();
    const h = harness(() => publishedResponse(current));
    await h.viewer.reload();
    assert.equal(h.calls[0].url, publicationUrl);
    assert.deepEqual({method: h.calls[0].init.method, credentials: h.calls[0].init.credentials,
        redirect: h.calls[0].init.redirect, cache: h.calls[0].init.cache},
    {method: 'GET', credentials: 'same-origin', redirect: 'error', cache: 'no-store'});
    assert.equal(h.renders.length, 1);
    const options = h.renders[0];
    assert.equal(options.container, h.container);
    assert.equal(options.widgetContainer, h.widgetContainer);
    assert.deepEqual(options.body, current.envelope.body);
    assert.equal(options.projection.baseUrl, `${origin}/api/studio/viewer/data`);
    assert.equal(options.projection.catalog[0].locator.url,
        `${origin}/api/studio/viewer/data/rest/services/actual-folder/actual-service/FeatureServer`);
    assert.equal(options.sourceAuthBaseUrl, `${origin}/api/studio/viewer/data`);
    assert.equal(options.getAudienceTransport().fetchRequest instanceof Function, true);
    assert.equal(options.styleProvider.getTransport(), options.getAudienceTransport());
    assert.equal(h.title.textContent, 'Map first');
    assert.equal(h.status.textContent, 'Map ready.');
    assert.equal(h.container.dataset.renderedFeatureCount, '3');
    h.viewer.dispose();
    assert.equal(h.container.dataset.renderedFeatureCount, '0');
});

test('only a current ready SDK view exposes a safe rendered count; reload and failure clear it', async () => {
    const h = harness();
    await h.viewer.reload();
    assert.equal(h.container.dataset.renderedFeatureCount, '3');
    h.renders[0].onChange({status: 'loading', renderedFeatureCount: 9});
    assert.equal(h.container.dataset.renderedFeatureCount, '0');
    h.renders[0].onChange({status: 'ready', renderedFeatureCount: Number.MAX_SAFE_INTEGER + 1});
    assert.equal(h.container.dataset.renderedFeatureCount, '0');
    h.renders[0].onChange({status: 'ready', renderedFeatureCount: 2});
    assert.equal(h.container.dataset.renderedFeatureCount, '2');
    h.viewer.reload();
    assert.equal(h.container.dataset.renderedFeatureCount, '0');
    h.renders[0].onChange({status: 'ready', renderedFeatureCount: 99});
    assert.equal(h.container.dataset.renderedFeatureCount, '0');
    h.viewer.dispose();
});

test('an unavailable renderer never announces a ready map', async () => {
    const h = harness();
    h.runtime.createReadOnlyCompositionView = () => ({status: 'unavailable', settled: async () => {}, dispose() {}});
    await h.viewer.reload();
    assert.equal(h.status.textContent, 'The map is unavailable.');
    h.viewer.dispose();
});

test('canonical dashboard and app compositions open in the same read-only map and widget view', async () => {
    const body = {layers: [], widgets: [{id: 'layer-list', kind: 'toc'}], view: {zoom: 4}};
    for (const family of ['dashboard', 'app']) {
        const value = {...artifact(), family, envelope: {family, body}, sourceCatalog: []};
        const h = harness(() => publishedResponse(value));
        await h.viewer.reload();
        assert.equal(h.renders.length, 1);
        assert.deepEqual(h.renders[0].body, body);
        assert.equal(h.renders[0].widgetContainer, h.widgetContainer);
        assert.equal(h.status.textContent, 'Map ready.');
        h.viewer.dispose();
    }
});

test('data reads use only same-origin cookie and viewer partition, dropping injected credentials', async () => {
    const h = harness((url) => url === publicationUrl ? publishedResponse() :
        new Response('{}', {status: 200, headers: {'X-Honua-Viewer-Partition': partition}}));
    await h.viewer.reload();
    const auth = h.renders[0].getAudienceTransport();
    const response = await auth.fetchRequest(dataUrl, {headers: {
        Authorization: 'Bearer stolen', 'X-API-Key': 'admin', Cookie: 'bad=secret',
    }});
    assert.equal(response.status, 200);
    assert.equal(h.calls.length, 2);
    assert.equal(h.calls[1].url, dataUrl);
    assert.deepEqual(h.calls[1].init.headers,
        {Accept: 'application/json', 'X-Honua-Viewer-Partition': partition});
    assert.equal(h.calls[1].init.credentials, 'same-origin');
    assert.equal(h.calls[1].init.method, 'GET');
    assert.equal(h.calls[1].init.redirect, 'error');
    assert.equal(h.calls[1].init.cache, 'no-store');
    h.viewer.dispose();
});

test('styles and layer metadata use the same current-reader transport with fixed GET headers', async () => {
    const h = harness((url) => url === publicationUrl ? publishedResponse() :
        new Response('{}', {headers: {'X-Honua-Viewer-Partition': partition}}));
    await h.viewer.reload();
    const transport = h.renders[0].getAudienceTransport();
    const style = `${origin}/api/studio/viewer/styles/audience-style`;
    const metadata = `${origin}/api/studio/viewer/data/rest/services/actual-folder/actual-service/FeatureServer/7`;
    await transport.fetchRequest(style, {headers: {Authorization: 'Bearer forbidden'}, credentials: 'include'});
    await transport.fetchRequest(metadata);
    assert.deepEqual(h.calls.slice(1).map(call => [call.url, call.init.headers.Accept]),
        [[style, 'application/vnd.mapbox.style+json'], [metadata, 'application/json']]);
    for (const call of h.calls.slice(1)) {
        assert.equal(call.init.headers['X-Honua-Viewer-Partition'], partition);
        assert.equal(call.init.credentials, 'same-origin');
        assert.equal(call.init.method, 'GET');
    }
    await assert.rejects(transport.fetchRequest(`${style}?draft=true`), /unsupported data route/);
    assert.equal((await transport.fetchRequest(`${metadata}?f=json`)).status, 200);
    for (const query of ['f=geojson', 'f=json&extra=1', 'f=json&f=json'])
        await assert.rejects(transport.fetchRequest(`${metadata}?${query}`), /unsupported data route/);
    assert.equal(h.calls.length, 4);
    h.viewer.dispose();
});

test('data transport refuses foreign origins and mutation routes before fetch', async () => {
    const h = harness();
    await h.viewer.reload();
    const auth = h.renders[0].getAudienceTransport();
    await assert.rejects(auth.fetchRequest('https://elsewhere.test/rest/services/a/FeatureServer/0/query'));
    await assert.rejects(auth.fetchRequest(dataUrl, {method: 'POST'}));
    await assert.rejects(auth.fetchRequest(
        `${origin}/api/studio/viewer/data/rest/services/actual-folder/actual-service/FeatureServer/7/deleteFeatures`));
    assert.equal(h.calls.length, 1);
    h.viewer.dispose();
});

test('data response from a changed partition is refused', async () => {
    const h = harness(url => url === publicationUrl ? publishedResponse() :
        new Response('{}', {status: 200, headers: {'X-Honua-Viewer-Partition': 'b'.repeat(64)}}));
    await h.viewer.reload();
    await assert.rejects(h.renders[0].getAudienceTransport().fetchRequest(dataUrl), /viewer connection changed/);
    h.viewer.dispose();
});

test('denied, missing, changed and incompatible publications show honest states', async () => {
    for (const [code, expected] of [[401, 'Sign in'], [403, 'cannot view'], [404, 'no longer available'],
        [409, 'changed']]) {
        const h = harness(() => new Response('{}', {status: code}));
        await h.viewer.reload();
        assert.match(h.status.textContent, new RegExp(expected));
        assert.equal(h.renders.length, 0);
    }
    const wrongFamily = harness(() => publishedResponse({...artifact(), family: 'dashboard'}));
    await wrongFamily.viewer.reload();
    assert.match(wrongFamily.status.textContent, /different viewer/);
    assert.equal(wrongFamily.renders.length, 0);

    for (const value of [
        {family: 'map'},
        {...artifact(), envelope: null},
        {...artifact(), family: 'query', envelope: {family: 'query', body: {layers: []}}},
        {...artifact(), envelope: {family: 'map', body: {format: 'honua_map_package.v1', mapSpec: {}}}},
        {...artifact(), family: 'dashboard', envelope: {family: 'dashboard', body: {dashboard: {widgets: []}}}},
        {...artifact(), family: 'app', envelope: {family: 'app', body: {layers: {}}}},
    ]) {
        const h = harness(() => publishedResponse(value));
        await h.viewer.reload();
        assert.match(h.status.textContent, /different viewer/);
        assert.equal(h.renders.length, 0);
    }
});

test('a missing source projection and missing partition stop before the renderer', async () => {
    const noCatalog = harness(() => publishedResponse({...artifact(), sourceCatalog: undefined}));
    await noCatalog.viewer.reload();
    assert.match(noCatalog.status.textContent, /source metadata is unavailable/);
    assert.equal(noCatalog.renders.length, 0);

    const noPartition = harness(() => publishedResponse(artifact(), 200, 'invalid'));
    await noPartition.viewer.reload();
    assert.match(noPartition.status.textContent, /viewer connection is unavailable/);
    assert.equal(noPartition.renders.length, 0);
});

test('reload reads a new version from the same publication URL and disposes the old canvas', async () => {
    let version = 0;
    const h = harness(() => publishedResponse(artifact(++version === 1 ? 'first' : 'second')));
    await h.viewer.reload();
    const first = h.renders[0].body;
    await h.viewer.reload();
    assert.deepEqual(h.calls.map(call => call.url), [publicationUrl, publicationUrl]);
    assert.equal(h.disposed, 1);
    assert.notEqual(h.renders[1].body, first);
    assert.equal(h.renders[1].body.version, 'second');
    assert.equal(h.title.textContent, 'Map second');
    h.viewer.dispose();
});

test('network failure on reload disposes the old map and shows an unavailable state', async () => {
    let fail = false;
    const h = harness(() => {
        if (fail) throw new Error('Network unavailable');
        return publishedResponse();
    });
    await h.viewer.reload();
    fail = true;
    await h.viewer.reload();
    assert.equal(h.disposed, 1);
    assert.equal(h.renders.length, 1);
    assert.match(h.status.textContent, /Network unavailable/);
    h.viewer.dispose();
});

test('late publication and renderer replies cannot replace a newer view', async () => {
    const slowPublication = deferred();
    let calls = 0;
    const h = harness(() => ++calls === 1 ? slowPublication.promise : publishedResponse(artifact('new')));
    const first = h.viewer.reload();
    await h.viewer.reload();
    slowPublication.resolve(publishedResponse(artifact('old')));
    await first;
    assert.equal(h.renders.length, 1);
    assert.equal(h.renders[0].body.version, 'new');
    assert.equal(h.title.textContent, 'Map new');
    h.viewer.dispose();

    const oldCanvas = deferred();
    const renderStarted = deferred();
    let version = 0;
    const q = harness(() => publishedResponse(artifact(++version === 1 ? 'old' : 'new')));
    let renderCount = 0;
    let disposedLate = 0;
    q.runtime.createReadOnlyCompositionView = options => {
        q.renders.push(options);
        if (++renderCount === 1) {
            renderStarted.resolve();
            return {dispose() { disposedLate++; }, settled: () => oldCanvas.promise, statusDetail: ''};
        }
        return {dispose() {}, settled: async () => {}, statusDetail: ''};
    };
    const pending = q.viewer.reload();
    await renderStarted.promise;
    await q.viewer.reload();
    oldCanvas.resolve();
    await pending;
    assert.equal(disposedLate, 1);
    assert.equal(q.title.textContent, 'Map new');
    q.viewer.dispose();
});

test('dispose aborts the active view and discards late canvas creation', async () => {
    const lateCanvas = deferred();
    const renderStarted = deferred();
    const h = harness();
    let disposedLate = 0;
    h.runtime.createReadOnlyCompositionView = () => {
        renderStarted.resolve();
        return {dispose() { disposedLate++; }, settled: () => lateCanvas.promise, statusDetail: ''};
    };
    const pending = h.viewer.reload();
    await renderStarted.promise;
    h.viewer.dispose();
    lateCanvas.resolve();
    await pending;
    assert.equal(disposedLate, 1);
    assert.equal(h.title.textContent, '');
    assert.equal(h.calls.length, 1);
    await h.viewer.reload();
    assert.equal(h.calls.length, 1);
});

const apiBase = 'https://api.test/honua/';
const nativePublication = `${apiBase}api/v1/studio/published/map/map-1?includeSources=true`;

function nativeHarness(responder = () => publishedResponse(artifact(), 200, null), {headers = {Authorization: 'Bearer viewer'}, credentials = 'omit'} = {}) {
    const calls = [];
    const renders = [];
    const decisions = [];
    let live = true;
    const authorize = async () => {
        const authorization = url => {
            if (!live) throw new Error('The Console session changed. Reopen this view before continuing.');
            const target = new URL(url);
            const api = target.origin === 'https://api.test' && /^\/honua\/(api|rest|ogc)\//.test(target.pathname);
            decisions.push(target.href);
            return {url: target.href, api, credentials, headers};
        };
        authorization.current = () => live;
        return authorization;
    };
    const fetchImpl = async (url, init) => { calls.push({url, init}); return responder(url, init, calls.length); };
    const listeners = new Set();
    const subscribe = listener => { listeners.add(listener); return () => listeners.delete(listener); };
    let disposedCanvases = 0;
    let settle = async () => {};
    const container = {dataset: {}};
    const status = {textContent: ''};
    const title = {textContent: ''};
    const runtime = {AudienceStyleProvider: class { constructor(options) { Object.assign(this, options); } },
        createReadOnlyCompositionView: options => {
            renders.push(options);
            return {status: 'ready', statusDetail: '', renderedFeatureCount: 1, settled: () => settle(),
                dispose() { disposedCanvases++; }};
        }};
    const viewer = createPublishedMapViewer({route: 'map/map-1', container, widgetContainer: {}, status, title,
        connect: nativeViewerConnection({apiBase, authorize, fetchImpl, subscribe}),
        documentUrl: 'https://console.test/console/maps/published/map/map-1', loadRenderer: async () => runtime});
    return {viewer, calls, renders, decisions, status, title, listeners, container,
        get disposedCanvases() { return disposedCanvases; }, holdSettle(promise) { settle = () => promise; },
        endSession() { live = false; for (const listener of [...listeners]) listener(); }};
}

test('the static bundle reads the native published resolver with the viewer session only', async () => {
    const h = nativeHarness();
    await h.viewer.reload();
    assert.equal(h.calls[0].url, nativePublication);
    assert.deepEqual(h.calls[0].init.headers, {Authorization: 'Bearer viewer', Accept: 'application/json'});
    assert.deepEqual({method: h.calls[0].init.method, credentials: h.calls[0].init.credentials,
        redirect: h.calls[0].init.redirect, cache: h.calls[0].init.cache},
    {method: 'GET', credentials: 'omit', redirect: 'error', cache: 'no-store'});
    const options = h.renders[0];
    assert.equal(options.projection.baseUrl, 'https://api.test/honua');
    assert.equal(options.sourceAuthBaseUrl, 'https://api.test/honua');
    assert.equal(options.projection.catalog[0].locator.url,
        `${apiBase}rest/services/actual-folder/actual-service/FeatureServer`, 'the source is rebound to the configured API');
    assert.equal(options.styleProvider.styleBaseUrl, `${apiBase}ogc/styles`);
    assert.equal(options.styleProvider.documentUrl, 'https://console.test/console/maps/published/map/map-1');
    assert.equal(h.status.textContent, 'Map ready.');
    h.viewer.dispose();
});

test('native data and style reads carry the session decision and stay on the bound routes', async () => {
    const h = nativeHarness(url => url === nativePublication ? publishedResponse(artifact(), 200, null) : new Response('{}'),
        {headers: {}, credentials: 'same-origin'});
    await h.viewer.reload();
    const transport = h.renders[0].getAudienceTransport();
    const query = `${apiBase}rest/services/actual-folder/actual-service/FeatureServer/7/query?f=geojson`;
    const style = `${apiBase}ogc/styles/audience-style`;
    await transport.fetchRequest(query, {headers: {Authorization: 'Bearer stolen', 'X-API-Key': 'admin'}});
    await transport.fetchRequest(style);
    assert.deepEqual(h.calls.slice(1).map(call => [call.url, call.init.headers, call.init.credentials, call.init.method]), [
        [query, {Accept: 'application/json'}, 'same-origin', 'GET'],
        [style, {Accept: 'application/vnd.mapbox.style+json'}, 'same-origin', 'GET'],
    ]);
    for (const refused of ['https://elsewhere.test/honua/rest/services/actual-folder/actual-service/FeatureServer/7/query',
        `${apiBase}rest/services/actual-folder/actual-service/FeatureServer/8/query`,
        `${apiBase}rest/services/actual-folder/actual-service/FeatureServer/7/deleteFeatures`,
        `${style}?draft=true`])
        await assert.rejects(transport.fetchRequest(refused), /unsupported data route/);
    await assert.rejects(transport.fetchRequest(query, {method: 'POST'}), /unsupported data route/);
    assert.equal(h.calls.length, 3);
    h.viewer.dispose();
});

test('a session change ends the native view and an anonymous reader still gets honest states', async () => {
    const h = nativeHarness();
    await h.viewer.reload();
    const transport = h.renders[0].getAudienceTransport();
    h.endSession();
    assert.equal(h.renders[0].getAudienceTransport(), undefined);
    await assert.rejects(transport.fetchRequest(
        `${apiBase}rest/services/actual-folder/actual-service/FeatureServer/7/query`), /map view changed/);
    assert.equal(h.calls.length, 1);

    const late = nativeHarness(() => publishedResponse(artifact(), 200, null));
    const pending = late.viewer.reload();
    late.endSession();
    await pending;
    assert.equal(late.renders.length, 0, 'a reply for the old session is not rendered');
    assert.match(late.status.textContent, /session changed|view changed/);

    for (const [code, expected] of [[401, 'Sign in'], [403, 'cannot view'], [404, 'no longer available']]) {
        const anonymous = nativeHarness(() => new Response('{}', {status: code}), {headers: {}, credentials: 'omit'});
        await anonymous.viewer.reload();
        assert.deepEqual(anonymous.calls[0].init.headers, {Accept: 'application/json'});
        assert.match(anonymous.status.textContent, new RegExp(expected));
        assert.equal(anonymous.renders.length, 0);
    }
});

test('a native viewer without the Console transport or with a non-API route fails closed', async () => {
    const status = {textContent: ''};
    const viewer = createPublishedMapViewer({route: 'map/map-1', container: {dataset: {}}, widgetContainer: {}, status,
        title: {textContent: ''}, documentUrl: 'https://console.test/console/maps/published/map/map-1',
        connect: nativeViewerConnection({apiBase: undefined, authorize: async () => undefined, fetchImpl: async () => assert.fail()}),
        loadRenderer: async () => assert.fail()});
    await viewer.reload();
    assert.match(status.textContent, /viewer connection is unavailable/);
    const noTransport = nativeViewerConnection({apiBase, authorize: async () => undefined, fetchImpl: async () => assert.fail()});
    await assert.rejects(noTransport('map/map-1'), /viewer connection is unavailable/);
    const outside = nativeViewerConnection({apiBase, fetchImpl: async () => assert.fail(), authorize: async () => {
        const authorization = url => ({url, api: false, credentials: 'omit', headers: {}});
        authorization.current = () => true;
        return authorization;
    }});
    await assert.rejects(outside('map/map-1'), /unsupported data route/);
});

test('mountPublishedMap wires reload and releases the view on dispose', async () => {
    const listeners = {};
    const elements = {
        '[data-map-canvas]': {dataset: {}}, '[data-map-widgets]': {}, '[data-map-status]': {textContent: ''},
        '[data-map-title]': {textContent: ''},
        '[data-map-reload]': {addEventListener(name, fn) { listeners[name] = fn; }, removeEventListener(name, fn) {
            if (listeners[name] === fn) delete listeners[name]; }},
    };
    let reads = 0;
    const host = {dataset: {publishedRoute: 'map/map-1'}, querySelector: selector => elements[selector]};
    const mounted = mountPublishedMap(host, {documentUrl: 'https://console.test/console/maps/published/map/map-1',
        connect: async () => { reads++; return {response: new Response('{}', {status: 404}), current: () => true}; }});
    await new Promise(resolve => setTimeout(resolve, 0));
    assert.equal(reads, 1);
    assert.match(elements['[data-map-status]'].textContent, /no longer available/);
    await listeners.click();
    assert.equal(reads, 2);
    mounted.dispose();
    assert.equal(listeners.click, undefined);
});

test('a session change removes a rendered native view and explains why', async () => {
    const h = nativeHarness();
    await h.viewer.reload();
    assert.equal(h.status.textContent, 'Map ready.');
    assert.equal(h.listeners.size, 1);
    h.endSession();
    assert.equal(h.disposedCanvases, 1, 'the protected canvas is not left on screen');
    assert.equal(h.container.dataset.renderedFeatureCount, '0');
    assert.match(h.status.textContent, /session changed/);
    assert.equal(h.title.textContent, 'Published map', 'the protected title is not left on screen');
    assert.equal(h.listeners.size, 0);
});

test('a session change while the map is settling never leaves it loading', async () => {
    const h = nativeHarness();
    let release;
    h.holdSettle(new Promise(resolve => { release = resolve; }));
    const pending = h.viewer.reload();
    await new Promise(resolve => setTimeout(resolve, 0));
    h.endSession();
    release();
    await pending;
    assert.match(h.status.textContent, /session changed/);
    assert.notEqual(h.status.textContent, 'Loading map…');
    h.viewer.dispose();
    assert.equal(h.listeners.size, 0);
});
