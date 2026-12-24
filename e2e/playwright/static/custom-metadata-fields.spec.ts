import { expect, test, type Locator, type Page } from '@playwright/test';
import { signInWithFixturePassword } from './fixture-sign-in';

const connection = '11111111-1111-1111-1111-111111111111';
const contract = 'http://127.0.0.1:5185';

test('invalid number and date text blocks the save and stays in its field', async ({ page }) => {
  const saves = await openCustomFields(page, { reviewYear: 2024, inspectedOn: '2026-03-15' });
  const year = field(page, 'reviewYear');
  const inspected = field(page, 'inspectedOn');

  await replaceText(year, '12-5');
  await save(page);
  await expect(fieldError(page, 'reviewYear')).toHaveText('Review year must be a number.');
  await expect(page.locator('[data-discovery-validation-error]')).toHaveText('Review year must be a number.');
  expect(await hasInvalidText(year)).toBe(true);

  await replaceText(year, '2025');
  await clearOneDatePart(inspected);
  await save(page);
  await expect(fieldError(page, 'inspectedOn')).toHaveText('Inspected on must be a complete date.');
  await expect(fieldError(page, 'reviewYear')).toHaveCount(0);
  expect(await hasInvalidText(inspected)).toBe(true);
  expect(saves).toEqual([]);

  await inspected.fill('2026-04-01');
  await save(page);
  await expect(page.locator('[data-discovery-saved]')).toBeVisible();
  expect(saves).toEqual([{ reviewYear: 2025, inspectedOn: '2026-04-01', legacyCode: 'R-17' }]);
});

test('invalid text in fields that hold nothing yet is not dropped', async ({ page }) => {
  const saves = await openCustomFields(page, {});

  await replaceText(field(page, 'reviewYear'), '2024-2025');
  await field(page, 'inspectedOn').focus();
  await page.keyboard.type('03');
  await save(page);

  await expect(fieldError(page, 'reviewYear')).toHaveText('Review year must be a number.');
  await expect(fieldError(page, 'inspectedOn')).toHaveText('Inspected on must be a complete date.');
  await expect(page.locator('[data-discovery-saved]')).toHaveCount(0);
  expect(saves).toEqual([]);
});

test('emptied optional fields are cleared', async ({ page }) => {
  const saves = await openCustomFields(page, { reviewYear: 2024, inspectedOn: '2026-03-15' });

  await replaceText(field(page, 'reviewYear'), '');
  await field(page, 'inspectedOn').fill('');
  await save(page);

  await expect(page.locator('[data-discovery-saved]')).toBeVisible();
  expect(saves).toEqual([{ legacyCode: 'R-17' }]);
  await expect(field(page, 'reviewYear')).toHaveValue('');
  await expect(field(page, 'inspectedOn')).toHaveValue('');
});

const field = (page: Page, name: string) => page.locator(`[data-discovery-custom="${name}"]`);
const fieldError = (page: Page, name: string) => page.locator(`[data-discovery-custom-error="${name}"]`);
const save = (page: Page) => page.locator('[data-discovery-save]').click();
const hasInvalidText = (input: Locator) => input.evaluate((element: HTMLInputElement) => element.validity.badInput);

async function replaceText(input: Locator, text: string) {
  await input.click();
  await input.press('ControlOrMeta+a');
  await input.press('Delete');
  await input.pressSequentially(text);
}

async function clearOneDatePart(input: Locator) {
  await input.focus();
  await input.press('Delete');
}

async function openCustomFields(page: Page, stored: Record<string, unknown>) {
  const saves: unknown[] = [];
  let customFields: Record<string, unknown> = { ...stored, legacyCode: 'R-17' };
  await page.route('**/api/v1/admin/**', async route => {
    const path = new URL(route.request().url()).pathname.replace(/\/$/, '');
    let data: unknown;
    if (path === '/api/v1/admin/services') {
      data = { items: [{ serviceName: 'cadastre', layerCount: 1 }], total: 1, page: 1, pageSize: 100 };
    } else if (path === `/api/v1/admin/connections/${connection}/layers`) {
      data = { items: [{ layerId: 7, layerName: 'Parcels', tableName: 'parcels',
        serviceName: 'cadastre', geometryType: 'Polygon', enabled: true }], total: 1, page: 1, pageSize: 100 };
    } else if (path === '/api/v1/admin/metadata/layers/7/discovery') {
      if (route.request().method() === 'PUT') {
        customFields = route.request().postDataJSON().customFields ?? customFields;
        saves.push(customFields);
      }
      data = { etag: 'browser-fixture', entityId: 'parcels', title: 'Parcels', customFields, customFieldSchemas: [
        { name: 'reviewYear', title: 'Review year', type: 'number', required: false },
        { name: 'inspectedOn', title: 'Inspected on', type: 'date', required: false },
      ] };
    } else {
      await route.continue();
      return;
    }
    await route.fulfill({ json: { success: true, data } });
  });
  await signInWithFixturePassword(page, contract, '/operate/connections');
  await page.goto(`${contract}/console/operate/layers/${connection}-layer-7`);
  await expect(field(page, 'reviewYear')).toBeVisible();
  return saves;
}
