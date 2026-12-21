import { expect, type APIRequestContext, type Page } from '@playwright/test';
import path from 'node:path';
import { deleteCreatedTables, deleteService, revokeApiKey } from './cleanup';
import { installedOperator, signIn } from './operator';
import {
  agentDataset, apiKeyName, consolePath, consoleUrl, fixtures, importedTable, imports, layerTitle, mapRoute, mapTitle, serviceName, sites,
  sitesLocation, stackPath, storedTable,
} from './run';
import { expectReadableLayerName, getOk, mcpClient, opaquePixels, tileAt, xmlBlocks, xmlText } from './stack-checks';
import { readConsoleVersion } from './console-version.mjs';

// What earlier steps learned; each step returns its additions and the runner carries them forward.
export interface JourneyFindings {
  readonly reportLinks: ReadonlyMap<string, string>;
  readonly layerId: string;
  readonly apiKey: string;
  readonly proposalId: string;
  readonly consoleVersion: string | null;
}

export interface Journey extends JourneyFindings {
  readonly page: Page;
  readonly api: APIRequestContext;
}

export type JourneyStep = (journey: Journey) => Promise<Partial<JourneyFindings> | void>;

export async function signInAndReadVersion({ page, api }: Journey) {
  await signIn(page, consoleUrl, installedOperator());
  const consoleVersion = await readConsoleVersion(api, consoleUrl, async () => {
    await page.goto(consolePath('support'));
    const version = page.locator('.support-context-row').filter({ has: page.getByText('Console version', { exact: true }) }).locator('dd');
    await expect(version, 'the support page reports the Console version').toHaveText(/\S/);
    return (await version.innerText()).trim();
  });
  return { consoleVersion };
}

export async function importFixtures({ page }: Journey) {
  const reportLinks = new Map<string, string>();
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
  return { reportLinks };
}

export async function readImportReports({ page, reportLinks }: Journey) {
  for (const item of imports) {
    await page.goto(stackPath(reportLinks.get(item.table)!));
    const counts = page.locator('[data-import-counts]');
    await expect(counts).toBeVisible();
    const values = await counts.locator('dt').evaluateAll(terms =>
      Object.fromEntries(terms.map(term => [term.textContent!.trim(), term.nextElementSibling!.textContent!.trim()])));
    expect(values, item.file).toMatchObject({ 'Rows read': String(item.rows), 'Rows stored': String(item.rows), 'Rows rejected': '0' });
  }
}

export async function publishSites({ page }: Journey) {
  await page.goto(consolePath(`operate/publishing/quick?schema=honua_data&table=${importedTable(sites.table)}`));
  // File imports land in the server's built-in imported-data connection; pick it when the install has several.
  const connection = page.locator('[data-workspace-field=connectionId]');
  await expect(connection).toBeEnabled();
  if (!await connection.inputValue()) await connection.selectOption({ label: 'Imported data' });
  await expect(page.locator('[data-workspace-field=table] option:checked')).toContainText(importedTable(sites.table));
  await page.locator('[data-workspace-field=serviceName]').fill(serviceName);
  await page.locator('[data-workspace-field=layerName]').fill(layerTitle);
  await page.getByRole('button', { name: 'Publish layer', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Layer published' })).toBeVisible({ timeout: 120_000 });
  await expect(page.locator('[data-published-service]')).toHaveText(serviceName);
  const layerId = page.locator('[data-published-layer-id]');
  await expect(layerId).toHaveText(/\S/);
  return { layerId: (await layerId.innerText()).trim() };
}

const categoryColours = [{ value: 'water', colour: '#1f6feb' }, { value: 'fuel', colour: '#d9480f' }];

async function openSitesStyle(page: Page, layerId: string) {
  await page.goto(consolePath(`operate/layers/${layerId}/style`));
  const renderer = page.locator('[data-style-renderer-builder]');
  await expect(renderer, 'the layer style page loads the published layer').toHaveCount(1, { timeout: 60_000 });
  return renderer;
}

export async function styleSites({ page, layerId }: Journey) {
  const editor = await openSitesStyle(page, layerId);
  await editor.locator('[data-style-renderer-type="uniqueValue"]').click();
  await editor.locator('select[data-style-unique-field]').selectOption('category');
  for (const [index, { value, colour }] of categoryColours.entries()) {
    // Choosing unique values starts the table with one empty row.
    if (index > 0) await editor.locator('[data-style-add-unique]').click();
    const category = editor.getByLabel(`Category value ${index + 1}`, { exact: true });
    await category.fill(value);
    await category.blur();
    await editor.getByLabel(`Color for value ${index + 1}`, { exact: true }).fill(colour);
  }
  await page.locator('[data-layer-style-save]').click();
  await expect(page.locator('[data-layer-style-saved]')).toBeVisible({ timeout: 60_000 });
  await expect(page.locator('[data-layer-style-warning]'), 'the server can draw the saved style').toHaveCount(0);

  const reopened = await openSitesStyle(page, layerId);
  await expect(reopened.locator('[data-style-unique-row]')).toHaveCount(categoryColours.length);
  await expect(reopened.locator('select[data-style-unique-field]')).toHaveValue('category');
  for (const [index, { value, colour }] of categoryColours.entries()) {
    await expect(reopened.getByLabel(`Category value ${index + 1}`, { exact: true })).toHaveValue(value);
    await expect(reopened.getByLabel(`Color for value ${index + 1}`, { exact: true })).toHaveValue(colour);
  }
}

export async function mintAgentKey({ page }: Journey) {
  await page.goto(consolePath('operate/settings/api-keys'));
  await page.locator('#api-key-name').fill(apiKeyName);
  await page.locator('[data-apikey-preset="ai-agent"]').click();
  await page.locator('#api-key-expiry-preset').selectOption('30d');
  await page.getByRole('button', { name: 'Create key', exact: true }).click();
  const apiKey = await page.locator('#api-key-secret').inputValue();
  expect(apiKey.length).toBeGreaterThan(20);
  // A failed request prints its headers; keep the minted key out of the job log.
  if (process.env.GITHUB_ACTIONS) console.log(`::add-mask::${apiKey}`);
  await page.getByRole('button', { name: 'I saved the key', exact: true }).click();
  return { apiKey };
}

export async function fetchTiles({ page, api, apiKey }: Journey) {
  const { x, y } = tileAt(12);
  const vector = await getOk(api, `/rest/services/${serviceName}/VectorTileServer/tile/12/${y}/${x}.pbf`, apiKey);
  expect(vector.headers()['content-type']).toContain('vnd.mapbox-vector-tile');
  expect((await vector.body()).length).toBeGreaterThan(0);
  const raster = await getOk(api, `/rest/services/${serviceName}/MapServer/tile/12/${y}/${x}`, apiKey);
  expect(raster.headers()['content-type']).toContain('image/png');
  expect(await opaquePixels(page, await raster.body()), 'the raster tile draws the sites').toBeGreaterThan(0);
}

async function collectionTitles({ api, apiKey }: Journey) {
  const { collections } = await (await getOk(api, '/ogc/features/collections?f=json', apiKey)).json();
  return collections as Array<{ id: string; title: string }>;
}

export async function queryOgcFeatures(journey: Journey) {
  const collection = (await collectionTitles(journey)).find(candidate => candidate.title === layerTitle);
  expect(collection, 'the collection carries the layer title').toBeTruthy();
  const route = `/ogc/features/collections/${encodeURIComponent(collection!.id)}/items?f=json&limit=10`;
  const items = await (await getOk(journey.api, route, journey.apiKey)).json();
  expect(items.features).toHaveLength(sites.rows);
}

export async function readWfs({ api, apiKey }: Journey) {
  const capabilities = await (await getOk(api, '/wfs?service=WFS&request=GetCapabilities&version=2.0.0', apiKey)).text();
  const featureType = xmlBlocks(capabilities, 'FeatureType').find(block => xmlText(block, 'Title') === layerTitle);
  expect(featureType, 'WFS capabilities list the layer by its title').toBeTruthy();
  const typeName = xmlText(featureType!, 'Name')!;
  expectReadableLayerName('WFS typeName', typeName);
  const route = `/wfs?service=WFS&request=GetFeature&version=2.0.0&typeNames=${encodeURIComponent(typeName)}&count=10`;
  expect(xmlBlocks(await (await getOk(api, route, apiKey)).text(), 'member')).toHaveLength(sites.rows);
}

export async function readWms({ page, api, apiKey }: Journey) {
  const base = `/rest/services/${serviceName}/MapServer/WMS?service=WMS&version=1.3.0`;
  const capabilities = await (await getOk(api, `${base}&request=GetCapabilities`, apiKey)).text();
  // Named layers nest inside the service's root layer, so pair each Name with the Title that follows it.
  const namedLayers = [...capabilities.matchAll(/<Layer[^>]*>\s*<Name>([^<]*)<\/Name>\s*<Title>([^<]*)<\/Title>/g)];
  const layerName = namedLayers.find(([, , title]) => title === layerTitle)?.[1];
  expect(layerName, 'WMS capabilities list the layer by its title').toBeTruthy();
  expectReadableLayerName('WMS layer name', layerName!);
  const { longitude, latitude } = sitesLocation;
  const bbox = [latitude - 0.05, longitude - 0.05, latitude + 0.05, longitude + 0.05].join(',');
  const image = await getOk(api, `${base}&request=GetMap&layers=${encodeURIComponent(layerName!)}&styles=&crs=EPSG:4326` +
    `&bbox=${bbox}&width=256&height=256&format=image/png&transparent=true`, apiKey);
  expect(image.headers()['content-type']).toContain('image/png');
  expect(await opaquePixels(page, await image.body()), 'GetMap draws the sites').toBeGreaterThan(0);
}

async function proposeThroughMcp(mcp: ReturnType<typeof mcpClient>, name: string, proposed: object) {
  const proposal = await mcp.request('tools/call', { name, arguments: proposed });
  expect(proposal.structuredContent?.status, `${name} waits for one person's approval`).toBe('AwaitingApproval');
  return proposal.structuredContent.proposalId as string;
}

export async function useMcp(journey: Journey) {
  const mcp = mcpClient(journey.api, journey.apiKey);
  await mcp.initialize();
  const tools = await mcp.request('tools/list', {});
  expect(tools.tools.map((tool: { name: string }) => tool.name)).toContain('honua_list_layers');
  const layers = await mcp.request('tools/call', { name: 'honua_list_layers', arguments: {} });
  expect(layers.isError ?? false).toBe(false);
  expect(JSON.stringify(layers.content)).toContain(layerTitle);
  const point = { type: 'Feature', properties: { name: 'agent point' },
    geometry: { type: 'Point', coordinates: [sitesLocation.longitude, sitesLocation.latitude] } };
  return { proposalId: await proposeThroughMcp(mcp, 'honua_ingest_dataset', {
    format: 'geojson', datasetName: agentDataset, data: JSON.stringify({ type: 'FeatureCollection', features: [point] }),
  }) };
}

async function approveInConsole(page: Page, proposalId: string) {
  await page.goto(consolePath('inbox'));
  await page.locator(`[data-proposal-id="${proposalId}"]`).click();
  await page.locator('[data-proposal-reason]').fill('Installed journey approval');
  await page.locator('[data-proposal-approve]').click();
  await expect(page.locator('[data-proposal-action-message]')).toBeVisible({ timeout: 60_000 });
}

export async function approveProposal({ page, proposalId }: Journey) {
  await approveInConsole(page, proposalId);
  await page.goto(consolePath('operate/data'));
  await expect(page.locator(`[data-unpublished-table="${storedTable(agentDataset)}"]`), 'the approved import ran')
    .toHaveCount(1, { timeout: 120_000 });
}

export async function publishMapRoute({ page, api, apiKey }: Journey) {
  const mcp = mcpClient(api, apiKey);
  await mcp.initialize();
  const sitesSource = { type: 'vector', url: stackPath(`/rest/services/${serviceName}/VectorTileServer`) };
  await approveInConsole(page, await proposeThroughMcp(mcp, 'honua_publish_map', {
    title: mapTitle, routeSlug: mapRoute, visibility: 'organization',
    contentPayload: { version: 8, sources: { sites: sitesSource }, layers: [] },
  }));

  const route = `/api/v1/published/${mapRoute}`;
  await expect(() => getOk(api, route, apiKey), 'the approved map route opens').toPass({ timeout: 120_000 });
  const published = await (await getOk(api, route, apiKey)).json();
  expect(published).toMatchObject({ kind: 'map', title: mapTitle, routeSlug: mapRoute });
  await page.goto(consolePath(`operate/publishing?publicationId=${published.publicationId}`));
  await expect(page.locator(`[data-publication-lookup] [data-publication-id="${published.publicationId}"]`)).toContainText(mapRoute);
}

export async function deleteEverything(journey: Journey) {
  const { page, api, apiKey } = journey;
  await deleteService(page);
  expect((await collectionTitles(journey)).map(collection => collection.title), 'the layer went with its service')
    .not.toContain(layerTitle);
  await deleteCreatedTables(page);
  await revokeApiKey(page);
  const revoked = await api.post(stackPath('/mcp'), { headers: { 'X-API-Key': apiKey, Accept: 'application/json, text/event-stream' },
    data: { jsonrpc: '2.0', id: 1, method: 'tools/list', params: {} } });
  expect(revoked.status(), 'a revoked key no longer reaches MCP').toBe(401);
}
