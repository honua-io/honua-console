import { expect, test, type Page } from '@playwright/test';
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

// A trunk build has a much longer version than a pull request build, and no space to break it at.
async function showTrunkBuildVersion(page: Page) {
  for (const text of [page.locator('[data-support-documentation]'), page.locator('[data-help-version]')]) {
    await text.evaluate(element => {
      const version = [...element.childNodes].find(node => /^\d+\.\d+\.\d+\S*$/.test(node.textContent!));
      if (!version) throw new Error('No version is shown');
      version.textContent = '0.0.0-trunk.842dd65d48b9';
    });
    await expect(text).toContainText('0.0.0-trunk.842dd65d48b9');
  }
}

async function expectPageToFit(page: Page) {
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(page.viewportSize()!.width);
}

async function expectTextToFit(page: Page) {
  const help = page.locator('[data-help-menu] > summary');
  for (const mode of textModes) {
    const style = await applyTextMode(page, mode);
    await expectPageToFit(page);
    await help.click();
    await expectPageToFit(page);
    await expect.poll(() => page.locator('[data-help-version]').evaluate(element => element.scrollWidth - element.clientWidth)).toBeLessThanOrEqual(0);
    await help.click();
    await style.evaluate(element => element.remove());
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
      await showTrunkBuildVersion(page);
      await expectTextToFit(page);
    }
    await page.locator('[data-help-menu] > summary').click();
    await expect(page.locator('[data-help-documentation]')).toBeVisible();
    await expect(page.locator('[data-help-support]')).toHaveCount(0);
  } finally {
    await new Promise<void>((resolve, reject) => server.close(error => error ? reject(error) : resolve()));
  }
});
