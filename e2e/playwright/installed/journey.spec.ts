import { expect, test, type APIRequestContext, type Page } from '@playwright/test';
import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createRecipe, identity, paintedFeatures, sourceFor } from '../live/studio-customer';
import { installedOperator, signIn, signOut } from './operator';
import { gateConsoleUrl } from './stack-url.mjs';

// journey-installed: one operator's first day on a real installed stack. Everything it creates is named
// gate_<run> or gate-<run> and is deleted before sign-out, or swept up after a failure.
const consoleUrl = gateConsoleUrl(process.env.HONUA_GATE_STACK_URL);
const stackOrigin = new URL(consoleUrl).origin;
const receiptPath = path.resolve(process.env.HONUA_GATE_RECEIPT_PATH ?? 'journey-installed.json');
const run = Date.now().toString(36);
const fixtures = fileURLToPath(new URL('./fixtures/', import.meta.url));

const imports = [
  { file: 'gate-sites.geojson', table: `gate_${run}_sites`, rows: 3 },
  { file: 'gate-parcels.zip', table: `gate_${run}_parcels`, rows: 2 },
  { file: 'gate-roads.gpkg', table: `gate_${run}_roads`, rows: 2 },
];
const serviceName = `gate-${run}`;
const layerTitle = `Gate sites ${run}`;
const agentDataset = `gate_${run}_agent`;
const apiKeyName = `gate-${run}-agent`;
const packageKey = `gate-${run}-map`;
const sitesLocation = { longitude: -157.858, latitude: 21.315 };

const steps = {
  signIn: 'sign in with an authenticator code',
  addData: 'add GeoJSON, shapefile and GeoPackage data',
  readReports: 'read each import report',
  publish: 'publish the GeoJSON table as a layer',
  studio: 'build, style in Maputnik, save and reopen a Studio map',
  mintKey: 'mint an agent API key',
  tiles: 'fetch a vector tile and a raster tile',
  ogcFeatures: 'query the layer through OGC API Features',
  wfs: 'read WFS capabilities and GetFeature',
  wms: 'read WMS capabilities and GetMap',
  mcp: 'list MCP tools and call a read tool with the API key',
  approve: 'approve the agent proposal in the Console',
  cleanUp: 'delete everything the journey made',
  signOut: 'sign out',
  healthy: 'zero console errors and failed network calls',
} as const;
const passedChecks: string[] = [];
let consoleVersion: string | null = null;

function importedTable(table: string) {
  return `imported_${table}`;
}

function storedTable(table: string) {
  return `honua_data.${importedTable(table)}`;
}

function consolePath(route: string) {
  return new URL(route, consoleUrl).href;
}

function stackPath(route: string) {
  return new URL(route, stackOrigin).href;
}

function tileAt(zoom: number, { longitude, latitude }: typeof sitesLocation) {
  const scale = 2 ** zoom;
  const radians = latitude * Math.PI / 180;
  return {
    x: Math.floor((longitude + 180) / 360 * scale),
    y: Math.floor((1 - Math.log(Math.tan(radians) + 1 / Math.cos(radians)) / Math.PI) / 2 * scale),
  };
}

function xmlBlocks(xml: string, element: string) {
  return [...xml.matchAll(new RegExp(`<(?:\\w+:)?${element}[\\s>][\\s\\S]*?</(?:\\w+:)?${element}>`, 'g'))].map(match => match[0]);
}

function xmlText(xml: string, element: string) {
  return new RegExp(`<(?:\\w+:)?${element}>([^<]*)</(?:\\w+:)?${element}>`).exec(xml)?.[1] ?? null;
}

// Desktop GIS clients pick layers by name, so a name must be the one the operator chose, not an index or storage id.
function expectReadableLayerName(label: string, name: string) {
  expect(name, `${label} is not a storage id`).not.toMatch(/^\d+$|[0-9a-f]{8}-[0-9a-f]{4}-/i);
  expect(name.toLowerCase(), `${label} names the published layer or service`).toContain(run);
}

function isStack(url: string) {
  return url.startsWith(stackOrigin);
}

// Every browser error on the stack and every failed call to it fails the journey; nothing is allow-listed.
// The hosted sign-in page belongs to the identity provider, not the stack.
function watchStackHealth(page: Page) {
  const failures: string[] = [];
  page.on('console', message => {
    if (message.type() === 'error' && isStack(message.location().url || page.url())) failures.push(`console: ${message.text()}`);
  });
  page.on('pageerror', error => { if (isStack(page.url())) failures.push(`pageerror: ${error.message}`); });
  page.on('response', response => {
    if (isStack(response.url()) && response.status() >= 400)
      failures.push(`${response.status()} ${response.request().method()} ${new URL(response.url()).pathname}`);
  });
  page.on('requestfailed', request => {
    if (isStack(request.url()) && request.failure()?.errorText !== 'net::ERR_ABORTED')
      failures.push(`request failed ${request.method()} ${new URL(request.url()).pathname}: ${request.failure()?.errorText}`);
  });
  return failures;
}

async function check(name: string, body: () => Promise<void>) {
  await test.step(name, body);
  passedChecks.push(name);
}

async function getOk(api: APIRequestContext, route: string, apiKey: string) {
  const response = await api.get(stackPath(route), { headers: { 'X-API-Key': apiKey } });
  expect(response.status(), `GET ${route.split('?')[0]}`).toBe(200);
  return response;
}

async function opaquePixels(page: Page, png: Buffer) {
  return page.evaluate(async base64 => {
    const image = new Image();
    image.src = `data:image/png;base64,${base64}`;
    await image.decode();
    const canvas = document.createElement('canvas');
    canvas.width = image.width;
    canvas.height = image.height;
    const context = canvas.getContext('2d')!;
    context.drawImage(image, 0, 0);
    const { data } = context.getImageData(0, 0, image.width, image.height);
    let opaque = 0;
    for (let alpha = 3; alpha < data.length; alpha += 4) if (data[alpha] > 0) opaque++;
    return opaque;
  }, png.toString('base64'));
}

function mcpClient(api: APIRequestContext, apiKey: string) {
  let session: string | undefined;
  let id = 0;
  const post = (data: object) => api.post(stackPath('/mcp'), {
    headers: { 'X-API-Key': apiKey, Accept: 'application/json, text/event-stream', ...(session ? { 'Mcp-Session-Id': session } : {}) },
    data,
  });
  const request = async (method: string, params: object) => {
    const requestId = ++id;
    const response = await post({ jsonrpc: '2.0', id: requestId, method, params });
    expect(response.status(), `MCP ${method}`).toBe(200);
    session ??= response.headers()['mcp-session-id'];
    const text = await response.text();
    const messages = (response.headers()['content-type'] ?? '').includes('event-stream')
      ? text.split(/\r?\n\r?\n/).map(event => event.split(/\r?\n/).filter(line => line.startsWith('data:'))
        .map(line => line.slice(5).trim()).join('')).filter(Boolean).map(data => JSON.parse(data))
      : [JSON.parse(text)];
    const message = messages.find(candidate => candidate.id === requestId);
    expect(message, `MCP ${method} answers its request`).toBeTruthy();
    expect(message.error, `MCP ${method} error`).toBeUndefined();
    return message.result;
  };
  return {
    request,
    async initialize() {
      await request('initialize', { protocolVersion: '2025-03-26', capabilities: {}, clientInfo: { name: 'journey-installed', version: '1' } });
      expect((await post({ jsonrpc: '2.0', method: 'notifications/initialized' })).ok(), 'MCP accepts initialized').toBe(true);
    },
  };
}

// The embedded Studio release has no Delete action for a saved map, so the journey uses the server's Studio route
// with the operator's own browser session.
async function deleteStudioMap(page: Page, key: string) {
  return page.evaluate(async mapKey => {
    const read = async (route: string) => {
      const response = await fetch(route, { credentials: 'same-origin' });
      if (!response.ok) throw new Error(`GET ${route} returned ${response.status}`);
      return response.json();
    };
    const { requestToken } = await read('/api/v1/admin/auth/csrf');
    const { data } = await read('/api/v1/studio/content-items');
    const map = data.items.find((item: { packageKey: string }) => item.packageKey === mapKey);
    if (!map) throw new Error(`Studio does not list the map ${mapKey}`);
    const response = await fetch(`/api/v1/studio/map/${map.itemId}`,
      { method: 'DELETE', credentials: 'same-origin', headers: { 'X-Honua-CSRF': requestToken } });
    return response.status;
  }, key);
}

// Confirms a catalog delete. Success leaves the deleted item's page; a refusal stays on it and says why.
async function confirmDelete(page: Page, scope = page.locator('[data-catalog-delete]').filter({ visible: true })) {
  await scope.locator('[data-catalog-delete-toggle]').click();
  await scope.locator('[data-catalog-delete-accept]').click();
}

async function deleteServiceFromSettings(page: Page) {
  await page.goto(consolePath(`operate/services/${encodeURIComponent(serviceName)}/settings`));
  await page.getByRole('tab', { name: 'General & Metadata', exact: true }).click();
  await confirmDelete(page);
  const refusal = page.locator('[data-catalog-delete-error]').filter({ visible: true });
  await expect(page.getByRole('heading', { level: 1, name: 'Services', exact: true }).or(refusal)).toBeVisible({ timeout: 60_000 });
  if (await refusal.count()) throw new Error(`The service was not deleted: ${(await refusal.innerText()).replace(/\s+/g, ' ')}`);
}

async function deleteUnpublishedTable(page: Page, table: string) {
  const row = page.locator(`[data-unpublished-table="${table}"]`);
  await expect(row, `${table} is listed as unpublished`).toHaveCount(1, { timeout: 60_000 });
  await confirmDelete(page, row);
  await expect(row).toHaveCount(0).catch(async (error: Error) => {
    throw new Error(`${table} was not deleted: ${(await row.innerText()).replace(/\s+/g, ' ')}`, { cause: error });
  });
}

async function revokeApiKey(page: Page) {
  await page.goto(consolePath('operate/settings/api-keys'));
  const revoke = page.getByRole('button', { name: `Revoke ${apiKeyName}`, exact: true });
  await revoke.click();
  await page.locator('[data-console-confirm-accept]').click();
  await expect(revoke).toHaveCount(0);
}

// After a failed step, remove whatever the journey made so a release gate never leaves a live key or data behind.
async function sweepLeftovers(page: Page) {
  const attempts = [
    () => revokeApiKey(page),
    () => deleteStudioMap(page, packageKey),
    () => deleteServiceFromSettings(page),
    async () => {
      await page.goto(consolePath('operate/data'));
      for (const table of [...imports.map(item => item.table), agentDataset])
        await deleteUnpublishedTable(page, storedTable(table)).catch(() => undefined);
    },
  ];
  for (const attempt of attempts) await attempt().catch(() => undefined);
}

test.afterAll(() => {
  mkdirSync(path.dirname(receiptPath), { recursive: true });
  const expectedChecks = Object.values(steps);
  writeFileSync(receiptPath, JSON.stringify({
    row: 'journey-installed',
    executed: passedChecks.includes(steps.signIn),
    passed: expectedChecks.every(name => passedChecks.includes(name)),
    checkCount: passedChecks.length,
    expectedCheckCount: expectedChecks.length,
    checks: passedChecks,
    consoleVersion,
    finishedAt: new Date().toISOString(),
  }, null, 2) + '\n');
});

test('an operator runs a first day on the installed stack', async ({ page, playwright }) => {
  const failures = watchStackHealth(page);
  const api = await playwright.request.newContext({ userAgent: await page.evaluate(() => navigator.userAgent) });
  const reportLinks = new Map<string, string>();
  let apiKey = '';
  let proposalId = '';

  try {
    await check(steps.signIn, async () => {
      await signIn(page, consoleUrl, installedOperator());
      await page.goto(consolePath('support'));
      const version = page.locator('.support-context-row').filter({ has: page.getByText('Console version', { exact: true }) }).locator('dd');
      await expect(version, 'the support page reports the Console version').toHaveText(/\S/);
      consoleVersion = (await version.innerText()).trim();
    });

    await check(steps.addData, async () => {
      for (const item of imports) {
        await page.goto(consolePath('operate/resources/import'));
        const picker = page.locator('input[type=file]');
        // Blazor attaches its file reader to the input once the page is interactive.
        await expect.poll(() => picker.evaluate(element => '_blazorInputFileNextFileId' in element)).toBe(true);
        await picker.setInputFiles(path.join(fixtures, item.file));
        await page.locator('[data-import-table-name]').fill(item.table);
        await page.getByRole('button', { name: 'Import file', exact: true }).click();
        await expect(page.getByRole('heading', { name: 'File imported' })).toBeVisible({ timeout: 120_000 });
        await expect(page.locator('[data-imported-stored-table]')).toHaveText(storedTable(item.table));
        reportLinks.set(item.table, (await page.locator('[data-import-report-link]').getAttribute('href'))!);
      }
    });

    await check(steps.readReports, async () => {
      for (const item of imports) {
        await page.goto(stackPath(reportLinks.get(item.table)!));
        const counts = page.locator('[data-import-counts]');
        await expect(counts).toBeVisible();
        const values = await counts.locator('dt').evaluateAll(terms =>
          Object.fromEntries(terms.map(term => [term.textContent!.trim(), term.nextElementSibling!.textContent!.trim()])));
        expect(values, item.file).toMatchObject({ 'Rows read': String(item.rows), 'Rows stored': String(item.rows), 'Rows rejected': '0' });
      }
    });

    await check(steps.publish, async () => {
      await page.goto(consolePath(`operate/publishing/quick?schema=honua_data&table=${importedTable(imports[0].table)}`));
      await page.locator('[data-workspace-field=serviceName]').fill(serviceName);
      await page.locator('[data-workspace-field=layerName]').fill(layerTitle);
      await page.getByRole('button', { name: 'Publish layer', exact: true }).click();
      await expect(page.getByRole('heading', { name: 'Layer published' })).toBeVisible({ timeout: 120_000 });
      await expect(page.locator('[data-published-service]')).toHaveText(serviceName);
      await expect(page.locator('[data-published-layer-id]')).toHaveText(/\S/);
    });

    await check(steps.studio, async () => {
      await page.goto(consolePath('studio'));
      await expect(page.locator('[data-studio-status]')).toContainText('Connected to');
      const source = await sourceFor(page, serviceName, 0);
      await createRecipe(page, source.id, packageKey);
      const draft = await identity(page);
      await page.getByRole('button', { name: 'Edit map style', exact: true }).click();
      const editor = page.getByRole('region', { name: 'Map style editor', exact: true });
      await expect(editor.locator('iframe')).toBeVisible();
      await editor.getByText('Color by field', { exact: true }).click();
      await editor.getByRole('combobox', { name: 'Actual source field', exact: true }).selectOption('category');
      await editor.getByRole('combobox', { name: 'Thematic method', exact: true }).selectOption('categories');
      await editor.getByRole('textbox', { name: 'Explicit thematic values, one per line', exact: true }).fill('water\nfuel');
      await editor.getByRole('button', { name: 'Preview thematic colors', exact: true }).click();
      await editor.getByRole('button', { name: 'Save map style', exact: true }).click();
      await expect(editor.getByRole('status')).toHaveText('Map style saved to the authorized draft.');
      await page.getByRole('button', { name: 'Return to map', exact: true }).click();
      await page.getByRole('button', { name: 'Save version', exact: true }).click();
      await expect(page.locator('[data-studio-status]')).toHaveText('Saved version 1.');

      await page.reload();
      await expect(page.locator('[data-studio-status]')).toContainText('Connected to');
      await page.getByRole('button', { name: 'Open saved maps', exact: true }).click();
      const savedMap = page.locator(`[data-testid="draft-row"][data-draft-id="${draft!.draftId}"]`);
      await expect(savedMap).toContainText(packageKey);
      await savedMap.getByTestId('draft-open').click();
      await expect.poll(() => identity(page).then(value => value?.draftId), { timeout: 30_000 }).toBe(draft!.draftId);
      const styledLayer = () => page.locator('honua-studio-canvas').evaluate(canvas => {
        const style = (canvas as any).mapView?.map?.getStyle();
        const layer = style?.layers.find((candidate: any) =>
          JSON.stringify(candidate.paint ?? {}).includes('["match",["get","category"],"water"'));
        return layer?.id ?? null;
      });
      await expect.poll(styledLayer, { message: 'the saved category colours survive a reload', timeout: 45_000 }).not.toBeNull();
      await expect.poll(async () => paintedFeatures(page, (await styledLayer())!), { timeout: 45_000 }).toBeGreaterThan(0);
    });

    await check(steps.mintKey, async () => {
      await page.goto(consolePath('operate/settings/api-keys'));
      await page.locator('#api-key-name').fill(apiKeyName);
      await page.locator('[data-apikey-preset="ai-agent"]').click();
      for (const grant of ['admin:read', 'admin:write'])
        await page.locator(`[data-apikey-grant="${grant}"]`).check();
      await page.locator('#api-key-expiry-preset').selectOption('30d');
      await page.getByRole('button', { name: 'Create key', exact: true }).click();
      apiKey = await page.locator('#api-key-secret').inputValue();
      expect(apiKey.length).toBeGreaterThan(20);
      // A failed request prints its headers; keep the minted key out of the job log.
      if (process.env.GITHUB_ACTIONS) console.log(`::add-mask::${apiKey}`);
      await page.getByRole('button', { name: 'I saved the key', exact: true }).click();
    });

    await check(steps.tiles, async () => {
      const { x, y } = tileAt(12, sitesLocation);
      const vector = await getOk(api, `/rest/services/${serviceName}/VectorTileServer/tile/12/${y}/${x}.pbf`, apiKey);
      expect(vector.headers()['content-type']).toContain('vnd.mapbox-vector-tile');
      expect((await vector.body()).length).toBeGreaterThan(0);
      const raster = await getOk(api, `/rest/services/${serviceName}/MapServer/tile/12/${y}/${x}`, apiKey);
      expect(raster.headers()['content-type']).toContain('image/png');
      expect(await opaquePixels(page, await raster.body()), 'the raster tile draws the sites').toBeGreaterThan(0);
    });

    await check(steps.ogcFeatures, async () => {
      const collections = await (await getOk(api, '/ogc/features/collections?f=json', apiKey)).json();
      const collection = collections.collections.find((candidate: { title: string }) => candidate.title === layerTitle);
      expect(collection, 'the collection carries the layer title').toBeTruthy();
      const items = await (await getOk(api, `/ogc/features/collections/${encodeURIComponent(collection.id)}/items?f=json&limit=10`, apiKey)).json();
      expect(items.features).toHaveLength(imports[0].rows);
    });

    await check(steps.wfs, async () => {
      const capabilities = await (await getOk(api, '/wfs?service=WFS&request=GetCapabilities&version=2.0.0', apiKey)).text();
      const featureType = xmlBlocks(capabilities, 'FeatureType').find(block => xmlText(block, 'Title') === layerTitle);
      expect(featureType, 'WFS capabilities list the layer by its title').toBeTruthy();
      const typeName = xmlText(featureType!, 'Name')!;
      expectReadableLayerName('WFS typeName', typeName);
      const features = await (await getOk(api,
        `/wfs?service=WFS&request=GetFeature&version=2.0.0&typeNames=${encodeURIComponent(typeName)}&count=10`, apiKey)).text();
      expect(xmlBlocks(features, 'member')).toHaveLength(imports[0].rows);
    });

    await check(steps.wms, async () => {
      const base = `/rest/services/${serviceName}/MapServer/WMS?service=WMS&version=1.3.0`;
      const capabilities = await (await getOk(api, `${base}&request=GetCapabilities`, apiKey)).text();
      // Named layers nest inside the service's root layer, so pair each Name with the Title that follows it.
      const namedLayers = [...capabilities.matchAll(/<Layer[^>]*>\s*<Name>([^<]*)<\/Name>\s*<Title>([^<]*)<\/Title>/g)];
      const layerName = namedLayers.find(([, , title]) => title === layerTitle)?.[1];
      expect(layerName, 'WMS capabilities list the layer by its title').toBeTruthy();
      expectReadableLayerName('WMS layer name', layerName!);
      const { longitude, latitude } = sitesLocation;
      const image = await getOk(api, `${base}&request=GetMap&layers=${encodeURIComponent(layerName!)}&styles=&crs=EPSG:4326` +
        `&bbox=${latitude - 0.05},${longitude - 0.05},${latitude + 0.05},${longitude + 0.05}&width=256&height=256&format=image/png&transparent=true`, apiKey);
      expect(image.headers()['content-type']).toContain('image/png');
      expect(await opaquePixels(page, await image.body()), 'GetMap draws the sites').toBeGreaterThan(0);
    });

    await check(steps.mcp, async () => {
      const mcp = mcpClient(api, apiKey);
      await mcp.initialize();
      const tools = await mcp.request('tools/list', {});
      expect(tools.tools.map((tool: { name: string }) => tool.name)).toContain('honua_list_layers');
      const layers = await mcp.request('tools/call', { name: 'honua_list_layers', arguments: {} });
      expect(layers.isError ?? false).toBe(false);
      expect(JSON.stringify(layers.content)).toContain(layerTitle);
      const ingest = await mcp.request('tools/call', { name: 'honua_ingest_dataset', arguments: {
        format: 'geojson', datasetName: agentDataset,
        data: JSON.stringify({ type: 'FeatureCollection', features: [{ type: 'Feature', properties: { name: 'agent point' },
          geometry: { type: 'Point', coordinates: [sitesLocation.longitude, sitesLocation.latitude] } }] }),
      } });
      expect(ingest.structuredContent?.status).toBe('AwaitingApproval');
      proposalId = ingest.structuredContent.proposalId;
    });

    await check(steps.approve, async () => {
      await page.goto(consolePath('inbox'));
      await page.locator(`[data-proposal-id="${proposalId}"]`).click();
      await page.locator('[data-proposal-reason]').fill('Installed journey approval');
      await page.locator('[data-proposal-approve]').click();
      await expect(page.locator('[data-proposal-action-message]')).toBeVisible({ timeout: 60_000 });
      await page.goto(consolePath('operate/data'));
      await expect(page.locator(`[data-unpublished-table="${storedTable(agentDataset)}"]`), 'the approved import ran')
        .toHaveCount(1, { timeout: 120_000 });
    });

    await check(steps.cleanUp, async () => {
      expect(await deleteStudioMap(page, packageKey), 'the saved Studio map is deleted').toBe(200);
      await deleteServiceFromSettings(page);
      const collections = await (await getOk(api, '/ogc/features/collections?f=json', apiKey)).json();
      expect(collections.collections.map((collection: { title: string }) => collection.title), 'the layer went with its service')
        .not.toContain(layerTitle);
      await page.goto(consolePath('operate/data'));
      for (const table of [...imports.map(item => item.table), agentDataset])
        await deleteUnpublishedTable(page, storedTable(table));
      await revokeApiKey(page);
      const revoked = await api.post(stackPath('/mcp'), { headers: { 'X-API-Key': apiKey, Accept: 'application/json, text/event-stream' },
        data: { jsonrpc: '2.0', id: 1, method: 'tools/list', params: {} } });
      expect(revoked.status(), 'a revoked key no longer reaches MCP').toBe(401);
    });

    await check(steps.signOut, () => signOut(page));

    expect(failures, 'no browser errors and no failed calls to the stack').toEqual([]);
    passedChecks.push(steps.healthy);
  } finally {
    if (passedChecks.includes(steps.signIn) && !passedChecks.includes(steps.cleanUp)) await sweepLeftovers(page);
    await api.dispose();
  }
});
