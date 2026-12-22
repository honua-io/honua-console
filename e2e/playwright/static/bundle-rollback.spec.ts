import { expect, test } from '@playwright/test';

test('static bundle serves non-immutable entrypoints and fails missing hashed assets with 404', async ({ request }) => {
  for (const path of ['/console/index.html', '/console/config.json']) {
    const response = await request.get(path);
    expect(response.status()).toBe(200);
    const cacheControl = (response.headers()['cache-control'] ?? '').toLowerCase();
    expect(cacheControl).not.toContain('immutable');
    expect(cacheControl.includes('no-store') || cacheControl.includes('no-cache')).toBe(true);
  }

  const missing = await request.get('/console/_framework/reverted-build.00000000.wasm', {
    headers: { accept: '*/*' },
  });
  expect(missing.status()).toBe(404);
  expect((missing.headers()['content-type'] ?? '').toLowerCase()).not.toContain('text/html');
});

test('static bundle surfaces an explicit error state when the server reports an incompatible contract', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));

  await page.route('**/api/v1/admin/auth/session', async route => {
    await route.fulfill({ status: 426, json: { title: 'Incompatible server version' } });
  });

  await page.goto('/console/');
  await expect(page.getByRole('heading', { name: 'Console could not load' })).toBeVisible();
  await expect(page.getByText('Loading Honua Console…', { exact: true })).toHaveCount(0);
  expect(errors).toEqual([]);
});
