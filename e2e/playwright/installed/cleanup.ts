import { expect, type Locator, type Page } from '@playwright/test';
import { apiKeyName, consolePath, createdTables, serviceName } from './run';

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
  await deleteService(page).catch(ignore);
  await page.goto(consolePath('operate/data')).catch(ignore);
  for (const table of createdTables) await deleteUnpublishedTable(page, table).catch(ignore);
}
