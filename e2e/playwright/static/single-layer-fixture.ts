import type { Locator, Page, Request } from '@playwright/test';
import { signInWithFixturePassword } from './fixture-sign-in';

const connection = '11111111-1111-1111-1111-111111111111';
const contract = 'http://127.0.0.1:5185';

// Answers the admin reads that find layer 7. The given function answers the other admin requests, or gives undefined.
export async function openLayerPage(page: Page, tab: string, answer: (request: Request, path: string) => unknown) {
  await page.route('**/api/v1/admin/**', async route => {
    const path = new URL(route.request().url()).pathname.replace(/\/$/, '');
    let data: unknown;
    if (path === '/api/v1/admin/services') {
      data = { items: [{ serviceName: 'cadastre', layerCount: 1 }], total: 1, page: 1, pageSize: 100 };
    } else if (path === `/api/v1/admin/connections/${connection}/layers`) {
      data = { items: [{ layerId: 7, layerName: 'Parcels', tableName: 'parcels',
        serviceName: 'cadastre', geometryType: 'Polygon', enabled: true }], total: 1, page: 1, pageSize: 100 };
    } else {
      data = answer(route.request(), path);
    }
    if (data === undefined) await route.continue();
    else await route.fulfill({ json: { success: true, data } });
  });
  await signInWithFixturePassword(page, contract, '/operate/connections');
  await page.goto(`${contract}/console/operate/layers/${connection}-layer-7${tab}`);
}

export const hasInvalidText = (input: Locator) => input.evaluate((element: HTMLInputElement) => element.validity.badInput);

export async function replaceText(input: Locator, text: string) {
  await input.click();
  await input.press('ControlOrMeta+a');
  await input.press('Delete');
  await input.pressSequentially(text);
}
