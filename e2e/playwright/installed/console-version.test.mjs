import test from 'node:test';
import assert from 'node:assert/strict';
import { readConsoleVersion } from './console-version.mjs';

const consoleUrl = 'https://example.test/console/';

function mockApi(status, contentType, body) {
  const requests = [];
  return {
    requests,
    async get(url, options) {
      requests.push({ url, options });
      return {
        ok: () => status >= 200 && status < 300,
        headers: () => ({ 'content-type': contentType }),
        json: async () => JSON.parse(body),
      };
    },
  };
}

test('prefers /console/version.json from the stack when served', async () => {
  const api = mockApi(200, 'application/json; charset=utf-8', JSON.stringify({
    version: '0.0.0-trunk.ed2109cfe623',
    sourceRevision: 'ed2109cfe623453020885ce71c914662c392ee92',
    mode: 'static-bundle',
  }));
  let fallbackCalls = 0;

  const version = await readConsoleVersion(api, consoleUrl, async () => {
    fallbackCalls++;
    return '1.0.0';
  });

  assert.equal(version, '0.0.0-trunk.ed2109cfe623');
  assert.equal(fallbackCalls, 0);
  assert.equal(api.requests.length, 1);
  assert.equal(api.requests[0].url, 'https://example.test/console/version.json');
});

test('falls back to the support page when /console/version.json is absent, HTML, or unusable', async () => {
  const cases = [
    [404, 'text/plain; charset=utf-8', 'not found'],
    [200, 'text/html; charset=utf-8', '<!doctype html><html></html>'],
    [200, 'application/json', '{invalid'],
    [200, 'application/json', JSON.stringify({ version: '   ' })],
    [200, 'application/json', JSON.stringify({ version: 123 })],
    [200, 'application/json', JSON.stringify({})],
  ];

  for (const [status, contentType, body] of cases) {
    const api = mockApi(status, contentType, body);
    const version = await readConsoleVersion(api, consoleUrl, async () => '0.0.0-trunk.ed2109cfe623');
    assert.equal(version, '0.0.0-trunk.ed2109cfe623', `case ${status} ${contentType} ${body}`);
  }
});
