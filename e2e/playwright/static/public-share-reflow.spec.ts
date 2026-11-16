import { expect, test } from '@playwright/test';
import { fileURLToPath } from 'node:url';
import { startStaticBundleServer } from '../static-bundle-server.mjs';
import { createContractApi } from '../static-contract-server.mjs';

const metadata = {
  tag: 'public-geospatial-metadata'.repeat(16),
  description: 'UnbrokenPublicDescription'.repeat(16),
  owner: 'public-data-publisher'.repeat(16),
};

for (const v4Enabled of [false, true]) {
  for (const width of [320, 390, 1280]) {
    for (const doubledText of [false, true]) {
      test(`public Share wraps long metadata at ${width}px, v4=${v4Enabled}, doubled text=${doubledText}`, async ({ page, context }, testInfo) => {
        test.skip(testInfo.project.name !== 'desktop', 'Explicit viewport matrix covers desktop and mobile widths.');
        const { server, origin, observations } = await startPublicShareServer(v4Enabled);
        try {
          await page.setViewportSize({ width, height: 900 });
          await page.goto(`${origin}/console/share/public/items/public-layer`);
          const landing = page.locator('[data-share-opendata-landing]');
          await expect(landing).toBeVisible();
          if (doubledText) {
            await page.evaluate(() => {
              const sizes = [...document.querySelectorAll<HTMLElement>('body, body *')]
                .map(element => [element, parseFloat(getComputedStyle(element).fontSize)] as const);
              for (const [element, size] of sizes) element.style.fontSize = `${size * 2}px`;
            });
          }
          await expect(landing.locator('h1')).toHaveText('Public layer');
          await expect(landing.locator('.console-chip-row span').filter({ hasText: metadata.tag })).toHaveText(`#${metadata.tag}`);
          await expect(landing.locator('.share-opendata-intro')).toHaveText(metadata.description);
          await expect(landing.locator('[data-share-opendata-footer] p').first()).toHaveText(`Owner: ${metadata.owner}`);
          await expect(landing.locator('.share-opendata-back')).toHaveCount(v4Enabled ? 1 : 0);
          if (v4Enabled) await expect(landing.locator('.share-opendata-back')).toHaveAttribute('href', '/console/share/public');

          const layout = await landing.evaluate(element => ({
            documentWidth: document.documentElement.scrollWidth,
            viewportWidth: innerWidth,
            clipped: [...element.querySelectorAll<HTMLElement>('h1, .console-chip-row span, .share-opendata-intro, footer p')]
              .filter(node => node.scrollWidth > node.clientWidth + 1)
              .map(node => node.className || node.tagName),
          }));
          expect(layout.clipped, 'metadata remains readable without truncation or clipping').toEqual([]);
          expect(layout.documentWidth, 'document stays within the viewport').toBeLessThanOrEqual(layout.viewportWidth + 1);
          expect(await context.cookies()).toEqual([]);
          expect(observations).toEqual([]);
          await testInfo.attach('public-share-reflow', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' });
        } finally {
          await new Promise<void>((resolve, reject) => server.close(error => error ? reject(error) : resolve()));
        }
      });
    }
  }
}

async function startPublicShareServer(v4Enabled: boolean) {
  const observations: string[] = [];
  let contract: ReturnType<typeof createContractApi>;
  const server = await startStaticBundleServer(
    fileURLToPath(new URL('../../../artifacts/static-publish/wwwroot/console', import.meta.url)), 0, {
      configuration: { apiBaseUrl: '/', auth: { mode: 'builtin' }, v4Enabled },
      handleApi: async (request, response) => {
        const path = new URL(request.url!, 'http://localhost').pathname;
        if (request.method !== 'GET' || request.headers.authorization || request.headers.cookie) {
          observations.push(`${request.method} ${path}`);
          response.writeHead(403).end('{}');
          return;
        }
        let data;
        if (path === '/api/v1/capabilities/manifest') {
          data = { schemaVersion: 'honua.capability_manifest.v1', capabilities: [{
            id: 'console.content.persistent', lifecycle: 'Implemented', optInRequired: false, available: true, supported: true,
          }] };
        } else if (path === '/api/v1/console/content/public-layer') {
          data = { success: true, data: {
            id: 'public-layer', name: 'public-layer', title: 'Public layer', itemType: 'layer',
            visibility: 'public', ownerId: metadata.owner, actions: ['view'],
            tags: [metadata.tag], description: metadata.description,
          } };
        } else {
          await contract(request, response);
          return;
        }
        response.writeHead(200, { 'Content-Type': 'application/json' });
        response.end(JSON.stringify(data));
      },
    });
  const address = server.address();
  if (!address || typeof address === 'string') throw new Error('Console fixture did not bind a TCP port');
  const origin = `http://127.0.0.1:${address.port}`;
  contract = createContractApi({ allowedOrigin: origin });
  return { server, origin, observations };
}
