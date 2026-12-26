import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { fileURLToPath } from 'node:url';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const wwwroot = path.join(repoRoot, 'src', 'Honua.Console.Web', 'wwwroot');

test('index.html references the Honua SVG and PNG favicons instead of the default template icon', () => {
    const html = fs.readFileSync(path.join(wwwroot, 'index.html'), 'utf8');
    assert.match(html, /<link\s+rel="icon"\s+type="image\/svg\+xml"\s+href="favicon\.svg"\s*\/>/);
    assert.match(html, /<link\s+rel="icon"\s+type="image\/png"\s+sizes="32x32"\s+href="favicon\.png"\s*\/>/);

    const svg = fs.readFileSync(path.join(wwwroot, 'favicon.svg'), 'utf8');
    assert.match(svg, /<title id="honua-logo-title">Honua logo<\/title>/);

    const pngHash = crypto.createHash('sha256').update(fs.readFileSync(path.join(wwwroot, 'favicon.png'))).digest('hex');
    assert.notEqual(pngHash, 'e265ac0f2dda1e5dfa65b1adf330722bb3ef7789115283604d8cd19f098f1f08');
});
