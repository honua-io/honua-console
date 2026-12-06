import { expect, test, type Page, type TestInfo } from '@playwright/test';
import { populatedMembersFixture } from './populated-members-fixture';
import { applyTextMode, textModes } from './reflow-typography';

async function checkUsersReflow(page: Page, context: { v4Enabled: boolean; testInfo: TestInfo }) {
  const region = page.getByRole('region', { name: 'Users', exact: true });
  for (const mode of textModes) {
    const style = await applyTextMode(page, mode);
    await region.evaluate(element => { element.scrollLeft = 0; });
    await page.evaluate(() => window.scrollTo(0, 0));
    await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth))
      .toBeLessThanOrEqual(page.viewportSize()!.width);
    await region.focus();
    await expect(region).toBeFocused();
    if (await region.evaluate(element => element.scrollWidth > element.clientWidth)) {
      await page.keyboard.press('ArrowRight');
      await expect.poll(() => region.evaluate(element => element.scrollLeft), 'keyboard scroll exposes user columns')
        .toBeGreaterThan(0);
      await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth))
        .toBeLessThanOrEqual(page.viewportSize()!.width);
    }
    await context.testInfo.attach(`users-reflow-${page.viewportSize()!.width}-${mode}-v4-${context.v4Enabled}`, {
      body: await page.screenshot({ fullPage: true }), contentType: 'image/png',
    });
    await style.evaluate(element => element.remove());
  }
}

for (const v4Enabled of [false, true]) {
  test(`Populated users remain inside the page with enlarged text (v4=${v4Enabled})`, async ({ page }, testInfo) => {
    const fixture = await populatedMembersFixture(v4Enabled);
    const errors: string[] = [];
    page.on('pageerror', error => errors.push(error.message));
    try {
      const address = fixture.server.address();
      if (!address || typeof address === 'string') throw new Error('Fixture did not bind TCP');
      await page.goto(`http://127.0.0.1:${address.port}/console/operate/access/members?environment=first`);
      const region = page.getByRole('region', { name: 'Users', exact: true });
      await expect(region.locator('tbody')).toContainText('Synthetic operator');
      await page.evaluate(() => document.fonts.ready);
      await expect(page.locator('[data-rbac-users-source]')).toContainText('identity provider');
      await expect(page.getByRole('region', { name: 'Pending invitations', exact: true })).toContainText('synthetic-invitation');
      await checkUsersReflow(page, { v4Enabled, testInfo });
      if (page.viewportSize()!.width < 400) {
        await page.setViewportSize({ width: 320, height: 844 });
        await checkUsersReflow(page, { v4Enabled, testInfo });
      }
      expect(fixture.requests, 'roster preview does not mutate users').toEqual([]);
      expect(errors).toEqual([]);
    } finally {
      await new Promise<void>((resolve, reject) => fixture.server.close(error => error ? reject(error) : resolve()));
    }
  });
}
