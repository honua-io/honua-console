import { expect, test, type Page } from '@playwright/test';
import { hasInvalidText, openLayerPage, replaceText } from './single-layer-fixture';

const symbol = (red: number) => ({ type: 'esriSFS', style: 'esriSFSSolid', color: [red, 20, 30, 255] });

test('invalid text in an empty minimum blocks the save, and emptying it allows the save', async ({ page }) => {
  const saves = await openClassBreaks(page, {});

  await replaceText(minimum(page), '1e');
  await page.locator('[data-style-transparency]').fill('40');
  await save(page).click();
  await expect(fieldError(page)).toBeVisible();
  await expect(page.locator('[data-layer-style-number-error]')).toBeVisible();
  await expect(minimum(page)).toHaveAttribute('aria-invalid', 'true');
  expect(await hasInvalidText(minimum(page))).toBe(true);
  expect(saves).toEqual([]);

  await replaceText(minimum(page), '');
  await expect(fieldError(page)).toHaveCount(0);
  await save(page).click();
  await expect(page.locator('[data-layer-style-saved]')).toBeVisible();
  expect(saves).toEqual([drawing({}, 40)]);
});

test('invalid text in a stored minimum blocks the save, and emptying it removes the minimum', async ({ page }) => {
  const saves = await openClassBreaks(page, { minValue: 5 });

  await replaceText(minimum(page), '1e');
  await save(page).click();
  await expect(fieldError(page)).toBeVisible();
  expect(await hasInvalidText(minimum(page))).toBe(true);
  expect(saves).toEqual([]);

  await replaceText(minimum(page), '');
  await expect(fieldError(page)).toHaveCount(0);
  await save(page).click();
  await expect(page.locator('[data-layer-style-saved]')).toBeVisible();
  expect(saves).toEqual([drawing({}, 0)]);
});

test('a minimum that is cleared right before the save is removed', async ({ page }) => {
  const saves = await openClassBreaks(page, { minValue: 5 });

  await replaceText(minimum(page), '');
  await save(page).click();

  await expect(page.locator('[data-layer-style-saved]')).toBeVisible();
  expect(saves).toEqual([drawing({}, 0)]);
});

test('invalid text in a stored minimum keeps it while the renderer type changes', async ({ page }) => {
  const saves = await openClassBreaks(page, { minValue: 5 });

  await replaceText(minimum(page), '1e');
  await showSingleSymbolAndClassesAgain(page);
  await expect(minimum(page)).toHaveValue('5');
  await page.locator('[data-style-transparency]').fill('40');
  await save(page).click();

  await expect(page.locator('[data-layer-style-saved]')).toBeVisible();
  expect(saves).toEqual([drawing({ minValue: 5 }, 40)]);
});

test('a minimum that is cleared right before the renderer type changes is removed', async ({ page }) => {
  const saves = await openClassBreaks(page, { minValue: 5 });

  await replaceText(minimum(page), '');
  await showSingleSymbolAndClassesAgain(page);
  await expect(minimum(page)).toHaveValue('');
  await save(page).click();

  await expect(page.locator('[data-layer-style-saved]')).toBeVisible();
  expect(saves).toEqual([drawing({}, 0)]);
});

test('the note about a new renderer fits the page, and its type brings the previous one back', async ({ page }) => {
  const saves = await openClassBreaks(page, { minValue: 5 });

  await page.locator('[data-style-renderer-type="simple"]').click();
  const notice = page.locator('[data-style-new-renderer]');
  await expect(notice).toContainText('This renderer is new');
  await expect(notice).toContainText('choose its type again');
  expect(await notice.evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true);
  await notice.screenshot({ path: test.info().outputPath('new-renderer.png') });
  await page.locator('[data-style-renderer-type="classBreaks"]').click();

  await expect(notice).toHaveCount(0);
  await page.locator('[data-style-transparency]').fill('40');
  await save(page).click();
  await expect(page.locator('[data-layer-style-saved]')).toBeVisible();
  expect(saves).toEqual([drawing({ minValue: 5 }, 40)]);
});

test('a cleared minimum is removed when the check script fails to load at first', async ({ page }) => {
  const failed: string[] = [];
  let available = false;
  await page.route('**/input-validity*.js*', route => {
    if (available) return route.continue();
    failed.push(route.request().url());
    return route.fulfill({ status: 503 });
  });
  const saves = await openClassBreaks(page, { minValue: 5 });
  await expect.poll(() => failed.length).toBeGreaterThan(0);
  available = true;

  await replaceText(minimum(page), '');
  await save(page).click();

  await expect(page.locator('[data-layer-style-saved]')).toBeVisible();
  expect(saves).toEqual([drawing({}, 0)]);
});

test('an empty maximum blocks the save', async ({ page }) => {
  const saves = await openClassBreaks(page, {});

  await replaceText(page.locator('[data-style-break-max="0"]'), '');
  await save(page).click();

  await expect(fieldError(page)).toBeVisible();
  expect(saves).toEqual([]);
});

async function showSingleSymbolAndClassesAgain(page: Page) {
  await page.locator('[data-style-renderer-type="simple"]').click();
  await page.locator('[data-style-renderer-type="classBreaks"]').click();
}

const minimum = (page: Page) => page.locator('[data-style-break-min="0"]');
const fieldError = (page: Page) => page.locator('[data-number-input-error]');
const save = (page: Page) => page.locator('[data-layer-style-save]');

const drawing = (limits: { minValue?: number }, transparency: number) => ({
  renderer: { type: 'classBreaks', field: 'assessed_value', ...limits, classBreakInfos: [
    { classMaxValue: 100, label: 'Low', symbol: symbol(10) },
    { classMaxValue: 200, label: 'High', symbol: symbol(200) },
  ] },
  transparency,
});

async function openClassBreaks(page: Page, limits: { minValue?: number }) {
  const saves: unknown[] = [];
  let document: unknown = drawing(limits, 0);
  await openLayerPage(page, '/style', (request, path) => {
    if (path === '/api/v1/admin/metadata/layers/7/popup-info') return { layerId: 7, document: null };
    if (path !== '/api/v1/admin/metadata/layers/7/drawing-info') return undefined;
    if (request.method() === 'PUT') {
      document = request.postDataJSON();
      saves.push(document);
    }
    return { layerId: 7, document };
  });
  await expect(minimum(page)).toBeVisible();
  return saves;
}
