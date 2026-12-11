import assert from 'node:assert/strict';
import { test } from 'node:test';

test('the server default basemap is drawn from the server tile route', async () => {
    globalThis.window ??= {};
    const { basemapSource } = await import('../../src/Honua.Console.Shell/wwwroot/map-preview.js');
    const serverTiles = 'https://api.example/api/v1/admin/server/basemap/tiles/{z}/{x}/{y}';

    assert.deepEqual(basemapSource(serverTiles).tiles, [serverTiles]);
    assert.match(basemapSource(undefined).tiles[0], /^https:\/\/tile\.openstreetmap\.org\//);
});
