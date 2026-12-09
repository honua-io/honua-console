import { expect, type APIRequestContext, type Page } from '@playwright/test';
import { isStack, run, sitesLocation, stackPath } from './run';

export function tileAt(zoom: number, { longitude, latitude } = sitesLocation) {
  const scale = 2 ** zoom;
  const radians = latitude * Math.PI / 180;
  return {
    x: Math.floor((longitude + 180) / 360 * scale),
    y: Math.floor((1 - Math.log(Math.tan(radians) + 1 / Math.cos(radians)) / Math.PI) / 2 * scale),
  };
}

export function xmlBlocks(xml: string, element: string) {
  return [...xml.matchAll(new RegExp(`<(?:\\w+:)?${element}[\\s>][\\s\\S]*?</(?:\\w+:)?${element}>`, 'g'))].map(match => match[0]);
}

export function xmlText(xml: string, element: string) {
  return new RegExp(`<(?:\\w+:)?${element}>([^<]*)</(?:\\w+:)?${element}>`).exec(xml)?.[1] ?? null;
}

// Desktop GIS clients pick layers by name, so a name must be the one the operator chose, not an index or storage id.
export function expectReadableLayerName(label: string, name: string) {
  expect(name, `${label} is not a storage id`).not.toMatch(/^\d+$|[0-9a-f]{8}-[0-9a-f]{4}-/i);
  expect(name.toLowerCase(), `${label} names the published layer or service`).toContain(run);
}

// Every browser error on the stack and every failed call to it fails the journey; nothing is allow-listed.
// The hosted sign-in page belongs to the identity provider, not the stack.
export function watchStackHealth(page: Page) {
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

export async function getOk(api: APIRequestContext, route: string, apiKey: string) {
  const response = await api.get(stackPath(route), { headers: { 'X-API-Key': apiKey } });
  expect(response.status(), `GET ${route.split('?')[0]}`).toBe(200);
  return response;
}

export async function opaquePixels(page: Page, png: Buffer) {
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

function streamedMessages(text: string) {
  return text.split(/\r?\n\r?\n/)
    .map(event => event.split(/\r?\n/).filter(line => line.startsWith('data:')).map(line => line.slice(5).trim()).join(''))
    .filter(Boolean)
    .map(data => JSON.parse(data));
}

export function mcpClient(api: APIRequestContext, apiKey: string) {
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
    const streamed = (response.headers()['content-type'] ?? '').includes('event-stream');
    const message = (streamed ? streamedMessages(text) : [JSON.parse(text)]).find(candidate => candidate.id === requestId);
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
