import { expect, test } from '@playwright/test';
import type { IncomingMessage, ServerResponse } from 'node:http';
import { fileURLToPath } from 'node:url';
import { startStaticBundleServer } from '../static-bundle-server.mjs';
import { applyTextMode, textModes } from './reflow-typography';

const bundle = fileURLToPath(new URL('../../../artifacts/static-publish/wwwroot/console', import.meta.url));

async function answerAsSignedInAdministrator(request: IncomingMessage, response: ServerResponse) {
  response.setHeader('Content-Type', 'application/json');
  const path = new URL(request.url!, 'http://localhost').pathname;
  if (path.endsWith('/auth/session')) {
    response.end(JSON.stringify({ isAuthenticated: true, claims: [
      { type: 'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier', value: 'fixture-operator' },
      { type: 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role', value: 'admin' },
    ] }));
  } else if (path.endsWith('/auth/csrf')) {
    response.end(JSON.stringify({ requestToken: 'fixture-only' }));
  } else {
    response.writeHead(404).end('{}');
  }
}

test('the shipped Console offers no support ticket and points to the documentation', async ({ page }) => {
  const server = await startStaticBundleServer(bundle, 0, {
    configuration: { apiBaseUrl: '/', auth: { mode: 'builtin' } },
    handleApi: answerAsSignedInAdministrator,
  });
  try {
    const address = server.address();
    if (!address || typeof address === 'string') throw new Error('Fixture did not bind TCP');
    for (const [route, heading] of [['support', 'Support'], ['support/tickets/ticket-9', 'Ticket ticket-9']]) {
      await page.goto(`http://127.0.0.1:${address.port}/console/${route}`);
      await expect(page.getByRole('heading', { level: 1 })).toHaveText(heading);
      const notice = page.locator('[data-support-not-available]');
      await expect(notice).toContainText('Support tickets are not available on this page');
      await expect(notice.getByRole('link', { name: 'Honua documentation' })).toHaveAttribute('href', 'https://honua.io/docs/');
      await expect(page.getByRole('button', { name: 'Submit ticket' })).toHaveCount(0);
      for (const mode of textModes) {
        const style = await applyTextMode(page, mode);
        await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(page.viewportSize()!.width);
        await style.evaluate(element => element.remove());
      }
    }
    await page.locator('[data-help-menu] > summary').click();
    await expect(page.locator('[data-help-documentation]')).toBeVisible();
    await expect(page.locator('[data-help-support]')).toHaveCount(0);
  } finally {
    await new Promise<void>((resolve, reject) => server.close(error => error ? reject(error) : resolve()));
  }
});
