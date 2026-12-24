import { expect, test, type Page, type Route } from '@playwright/test';
import { signInWithFixturePassword } from './fixture-sign-in';

const origin = 'http://127.0.0.1:5185';
const settingsVersion = { etag: '"settings-1"' };

function serviceSettingsReadOnly() {
  return {
    success: true,
    data: {
      serviceName: 'roads',
      enabledProtocols: ['FeatureServer'],
      availableProtocols: ['FeatureServer', 'OgcFeatures'],
      accessPolicy: { allowAnonymous: false, allowAnonymousWrite: false, allowedRoles: [], allowedWriteRoles: [] },
    },
  };
}

function serviceSettingsAnonymousWrite() {
  return {
    success: true,
    data: {
      serviceName: 'roads',
      enabledProtocols: ['FeatureServer'],
      availableProtocols: ['FeatureServer', 'OgcFeatures'],
      accessPolicy: { allowAnonymous: false, allowAnonymousWrite: true, allowedRoles: [], allowedWriteRoles: [] },
    },
  };
}

function serviceListPayload() {
  return {
    success: true,
    data: {
      items: [{
        serviceName: 'roads',
        folderId: null,
        enabledProtocols: ['FeatureServer'],
        layerCount: 1,
        allowAnonymous: false,
      }],
      page: 1,
      pageSize: 100,
      total: 1,
      layerTotal: 1,
    },
  };
}

function createdApiKeyPayload() {
  return {
    success: true,
    data: {
      apiKey: {
        id: '11111111-1111-4111-8111-111111111111',
        name: 'CI Deploy',
        keyPrefix: 'hn_live_new',
        permissions: ['admin:read'],
        status: 'active',
        createdAt: '2026-11-24T01:00:00Z',
        updatedAt: '2026-11-24T01:00:00Z',
      },
      key: 'hn_live_secret_value_12345',
    },
  };
}

class HighStakesApiFixture {
  accessPutCount = 0;
  savedAccess: unknown;
  createdKeyPermissions: string[] = [];

  async attach(page: Page) {
    await page.route(`${origin}/api/v1/admin/services**`, route => this.handleService(route));
    await page.route(`${origin}/api/v1/admin/api-keys**`, route => {
      if (route.request().method() !== 'POST') return route.fulfill({ json: { success: true, data: [] } });
      this.createdKeyPermissions = route.request().postDataJSON().permissions;
      return route.fulfill({ status: 201, json: createdApiKeyPayload() });
    });
  }

  private async handleService(route: Route) {
    const { pathname } = new URL(route.request().url());
    if (pathname.endsWith('/access-policy') && route.request().method() === 'PUT') {
      this.accessPutCount++;
      this.savedAccess = route.request().postDataJSON();
      await route.fulfill({ json: serviceSettingsAnonymousWrite(), headers: settingsVersion });
      return;
    }
    if (pathname.endsWith('/settings')) {
      await route.fulfill({ json: serviceSettingsReadOnly(), headers: settingsVersion });
      return;
    }
    await route.fulfill({ json: serviceListPayload() });
  }
}

async function verifyAnonymousWriteConfirmation(page: Page, api: HighStakesApiFixture) {
  await signInWithFixturePassword(page, origin, '/operate/services/roads/settings?tab=access');
  await page.waitForURL(url => url.pathname === '/console/operate/services/roads/settings');
  await page.locator('#service-access-tab').click();

  const writeCheckbox = page.locator('[data-allow-anonymous-write]');
  await expect(writeCheckbox).toBeVisible();
  await writeCheckbox.check();
  await page.locator('[data-save-access]').click();

  const dialog = page.locator('[data-console-confirm]');
  await expect(dialog).toBeVisible();
  await expect(dialog).toContainText('Allow anonymous write access?');
  await dialog.getByRole('button', { name: 'Cancel', exact: true }).click();
  await expect(dialog).toHaveCount(0);
  expect(api.accessPutCount).toBe(0);

  await page.locator('[data-save-access]').click();
  await page.locator('[data-console-confirm-accept]').click();
  await expect.poll(() => api.accessPutCount).toBe(1);
  expect(api.savedAccess).toEqual({ expectedMetadataEtag: settingsVersion.etag, allowAnonymousWrite: true });
}

async function verifyApiKeyCopyReveal(page: Page, api: HighStakesApiFixture) {
  await page.goto(`${origin}/console/operate/settings/api-keys`);
  await page.getByLabel('Name', { exact: true }).fill('CI Deploy');
  await page.locator('[data-apikey-custom-details] > summary').click();
  await page.getByLabel('Permissions (comma-separated)', { exact: true }).pressSequentially('admin:read');
  await page.getByRole('button', { name: 'Create key', exact: true }).click();
  await expect(page.locator('#api-key-secret')).toHaveValue('hn_live_secret_value_12345');
  await expect(page.locator('[data-console-copy]')).toBeVisible();
  expect(api.createdKeyPermissions).toEqual(['admin:read']);
}

test('anonymous /environments/new avoids redirect loops and /console/catalog preserves pathbase', async ({ page }) => {
  await page.goto(`${origin}/console/environments/new`);
  await expect(page).toHaveURL(`${origin}/console/environments/new`);
  await expect(page.getByRole('heading', { name: 'Add environment', exact: true })).toBeVisible();

  await page.route(`${origin}/api/v1/capabilities/manifest`, route => route.fulfill({
    json: {
      schemaVersion: 'honua.capability_manifest.v1',
      capabilities: [{ id: 'console.content.persistent', lifecycle: 'Implemented', optInRequired: false, available: true, supported: true }],
    },
  }));
  await signInWithFixturePassword(page, origin, '/catalog');
  await page.waitForURL(url => url.pathname === '/console/catalog');
  await expect(page.locator('form.console-filter-bar')).toHaveAttribute('action', '/console/catalog');
});

test('high-stakes anonymous write requires confirmation and API key secret offers one-click copy', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name === 'mobile', 'Mutation confirmation flow runs once in desktop project');
  const api = new HighStakesApiFixture();
  await api.attach(page);
  await verifyAnonymousWriteConfirmation(page, api);
  await verifyApiKeyCopyReveal(page, api);
});
