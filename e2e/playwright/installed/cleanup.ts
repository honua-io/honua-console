import { expect, type Locator, type Page } from '@playwright/test';
import { apiKeyName, consolePath, createdTables, packageKey, serviceName } from './run';

// The embedded Studio release has no Delete action for a saved map, so the journey uses the server's Studio route
// with the operator's own browser session.
export async function deleteStudioMap(page: Page) {
  return page.evaluate(async mapKey => {
    const read = async (route: string) => {
      const response = await fetch(route, { credentials: 'same-origin' });
      if (!response.ok) throw new Error(`GET ${route} returned ${response.status}`);
      return response.json();
    };
    const { requestToken } = await read('/api/v1/admin/auth/csrf');
    const { data } = await read('/api/v1/studio/content-items');
    const map = data.items.find((item: { packageKey: string }) => item.packageKey === mapKey);
    if (!map) throw new Error(`Studio does not list the map ${mapKey}`);
    const response = await fetch(`/api/v1/studio/map/${map.itemId}`,
      { method: 'DELETE', credentials: 'same-origin', headers: { 'X-Honua-CSRF': requestToken } });
    return response.status;
  }, packageKey);
}

async function confirmDelete(scope: Locator) {
  await scope.locator('[data-catalog-delete-toggle]').click();
  await scope.locator('[data-catalog-delete-accept]').click();
}

// Deleting the service also deletes its layer. A successful delete returns to Services; a refusal stays and says why.
export async function deleteService(page: Page) {
  await page.goto(consolePath(`operate/services/${encodeURIComponent(serviceName)}/settings`));
  await page.getByRole('tab', { name: 'General & Metadata', exact: true }).click();
  await confirmDelete(page.locator('[data-catalog-delete]').filter({ visible: true }));
  const refusal = page.locator('[data-catalog-delete-error]').filter({ visible: true });
  await expect(page.getByRole('heading', { level: 1, name: 'Services', exact: true }).or(refusal)).toBeVisible({ timeout: 60_000 });
  if (await refusal.count()) throw new Error(`The service was not deleted: ${(await refusal.innerText()).replace(/\s+/g, ' ')}`);
}

export async function deleteUnpublishedTable(page: Page, table: string) {
  const row = page.locator(`[data-unpublished-table="${table}"]`);
  await expect(row, `${table} is listed as unpublished`).toHaveCount(1, { timeout: 60_000 });
  await confirmDelete(row);
  await expect(row).toHaveCount(0).catch(async (error: Error) => {
    throw new Error(`${table} was not deleted: ${(await row.innerText()).replace(/\s+/g, ' ')}`, { cause: error });
  });
}

export async function deleteCreatedTables(page: Page) {
  await page.goto(consolePath('operate/data'));
  for (const table of createdTables) await deleteUnpublishedTable(page, table);
}

export async function revokeApiKey(page: Page) {
  await page.goto(consolePath('operate/settings/api-keys'));
  const revoke = page.getByRole('button', { name: `Revoke ${apiKeyName}`, exact: true });
  await revoke.click();
  await page.locator('[data-console-confirm-accept]').click();
  await expect(revoke).toHaveCount(0);
}

// After a failed step, remove whatever the journey made so a release gate never leaves a live key or data behind.
export async function sweepLeftovers(page: Page) {
  const ignore = () => undefined;
  await revokeApiKey(page).catch(ignore);
  await deleteStudioMap(page).catch(ignore);
  await deleteService(page).catch(ignore);
  await page.goto(consolePath('operate/data')).catch(ignore);
  for (const table of createdTables) await deleteUnpublishedTable(page, table).catch(ignore);
}
