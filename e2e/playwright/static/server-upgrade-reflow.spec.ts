import { expect, test, type Page } from '@playwright/test';
import { fileURLToPath } from 'node:url';
import { startStaticBundleServer } from '../static-bundle-server.mjs';
import { applyTextMode, textModes } from './reflow-typography';

const bundle = fileURLToPath(new URL('../../../artifacts/static-publish/wwwroot/console', import.meta.url));

// A trunk build has a much longer version than a release, and no space to break it at.
const versions = ['2026.1', `0.0.0-trunk.${'842dd65d48b9'.repeat(4).slice(0, 40)}`];

const answers: Record<string, unknown> = {
  '/auth/session': { isAuthenticated: true, claims: [
    { type: 'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier', value: 'fixture-operator' },
    { type: 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role', value: 'admin' },
  ] },
  '/auth/csrf': { requestToken: 'fixture-only' },
};

async function answerAsServer(page: Page, serverVersion: string) {
  const manifest = {
    schemaVersion: 'honua.capability_manifest.v1',
    capabilities: [],
    server: { serverVersion, apiVersion: 'v1', metadataApiVersion: 'v2', metadataSchemaVersion: '2', deploymentEnvironment: 'staging' },
  };
  await page.route('**/api/v1/**', route => {
    const path = new URL(route.request().url()).pathname;
    const answer = path.endsWith('/capabilities/manifest')
      ? manifest
      : Object.entries(answers).find(([known]) => path.endsWith(known))?.[1];
    return route.fulfill({ status: answer ? 200 : 404, json: answer ?? {} });
  });
}

// Measures the text itself: a word that is too long leaves its element without making the element wider.
async function measureUpgradeCard(page: Page) {
  return page.locator('.operate-upgrade-card').evaluate(card => {
    const right = Math.min(card.getBoundingClientRect().right, innerWidth);
    const words = document.createTreeWalker(card, NodeFilter.SHOW_TEXT);
    const escaped: string[] = [];
    while (words.nextNode()) {
      const range = document.createRange();
      range.selectNodeContents(words.currentNode);
      if (range.getBoundingClientRect().right > right + 1) escaped.push(words.currentNode.textContent!.trim());
    }
    const factColumns = getComputedStyle(card.querySelector('.operate-upgrade-facts')!).gridTemplateColumns.split(' ').length;
    return { rootWidth: document.documentElement.scrollWidth, viewport: innerWidth, escaped, factColumns };
  });
}

for (const version of versions) {
  test(`the server upgrade card fits a phone viewport with version ${version}`, async ({ page }, testInfo) => {
    const server = await startStaticBundleServer(bundle, 0, {
      configuration: { apiBaseUrl: '/', auth: { mode: 'builtin' } },
    });
    try {
      const address = server.address();
      if (!address || typeof address === 'string') throw new Error('Fixture did not bind TCP');
      await answerAsServer(page, version);
      await page.setViewportSize({ width: 390, height: 844 });
      await page.goto(`http://127.0.0.1:${address.port}/console/operate/deploy`);
      await expect(page.locator('[data-detected-version]')).toHaveText(version);
      await page.locator('[data-target-version]').fill(version);
      await expect(page.locator('[data-version-comparison]')).toBeVisible();
      for (const mode of textModes) {
        const style = await applyTextMode(page, mode);
        const card = await measureUpgradeCard(page);
        await testInfo.attach(`server-upgrade-390-${mode}`, {
          body: await page.locator('.operate-upgrade-card').screenshot(), contentType: 'image/png' });
        expect.soft(card.rootWidth, `${mode}: document width`).toBeLessThanOrEqual(card.viewport);
        expect.soft(card.escaped, `${mode}: text stays inside the card`).toEqual([]);
        expect.soft(card.factColumns, `${mode}: each label has its own line`).toBe(1);
        await style.evaluate(element => element.remove());
      }
    } finally {
      await page.close();
      await new Promise<void>((resolve, reject) => server.close(error => error ? reject(error) : resolve()));
    }
  });
}
