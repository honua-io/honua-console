import { expect, test, type Page } from '@playwright/test';

const origin = 'http://127.0.0.1:5185';
const catalog = '/console/catalogs';
const publicCatalog = '/console/share/public';
const item = {
  itemId: 'coastal-flood-service',
  title: 'Coastal Flood Service',
  description: 'Coastal flood hazard data for planning and emergency response.',
  publisherName: 'Resilience team',
  license: 'CC BY 4.0',
  updatedAt: '2026-08-20T12:00:00Z',
  tags: ['coastal', 'flood'],
  distributions: [{
    accessUrl: 'https://data.example.org/ogc/features/collections/coastal-flood-hazard-zones',
    format: 'OGC:API:Features',
  }],
};

const newerItem = {
  ...item,
  itemId: 'inland-river-levels',
  title: 'Inland River Levels',
  description: 'River monitoring data.',
  updatedAt: '2026-08-21T12:00:00Z',
  tags: ['river'],
  distributions: [{ accessUrl: 'https://data.example.org/river-levels.csv', format: 'CSV' }],
};

const publications = [item, newerItem];

// Catalog administration is off in the static bundle, so every admin route says so in place of the page.
const catalogAdministrationOff = 'Catalogs are not available on this install';

const screens = [
  { id: '10-catalogs', path: catalog },
  { id: '11-catalog-overview', path: catalog + '/coastal' },
  { id: '12-catalog-settings', path: catalog + '/coastal/settings' },
  { id: '13-catalog-item', path: catalog + '/coastal/items/flood' },
  { id: '14-catalog-categories', path: catalog + '/coastal/categories' },
  { id: '15-public-catalog', path: publicCatalog, heading: 'Explore open data' },
  { id: '16-public-service', path: publicCatalog + '/items/' + item.itemId, heading: item.title },
  { id: '17-catalog-templates', path: catalog + '/coastal/templates' },
  { id: '18-catalog-template-editor', path: catalog + '/coastal/templates/flood' },
];

test.beforeEach(async ({ page }) => {
  await page.route(`${origin}/api/v1/capabilities/manifest`, route => route.fulfill({
    json: {
      schemaVersion: 'honua.capability_manifest.v1',
      capabilities: [{
        id: 'console.content.persistent',
        lifecycle: 'Implemented',
        optInRequired: false,
        available: true,
        supported: true,
      }],
    },
  }));
});

for (const screen of screens) {
  test(`${screen.path} works with the catalog fixture`, async ({ page, context }, testInfo) => {
    const width = testInfo.project.name === 'mobile' ? 390 : 1440;
    if (!screen.heading) {
      await context.addCookies([{ name: 'console-fixture-session', value: 'issued', url: origin }]);
    }
    await mockPublications(page);
    if (screen.id === '16-public-service') {
      await context.grantPermissions(['clipboard-read', 'clipboard-write'], { origin });
    }
    await page.setViewportSize({ width, height: width === 390 ? 844 : 900 });
    await page.goto(origin + screen.path);
    await expect(page.getByRole('heading', {
      name: screen.heading ?? catalogAdministrationOff,
      exact: true,
    })).toBeVisible();
    if (screen.id === '15-public-catalog') {
      await expect(page.getByRole('link', { name: item.title, exact: true })).toBeVisible();
    }
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
    if (screen.id === '16-public-service') {
      await checkPublicItem(page);
    }
    if (screen.id === '15-public-catalog') {
      await checkCatalogSearchAndNavigation(page);
    }
  });
}

async function mockPublications(page: Page) {
  await page.route(`${origin}/api/v1/open-data/datasets**`, async route => {
    const path = new URL(route.request().url()).pathname;
    const publication = publications.find(entry => path.endsWith('/' + entry.itemId));
    const data = publication ?? { items: publications.map(page => ({ itemType: 'service', page })) };
    await route.fulfill({ json: { success: true, data } });
  });
}

async function checkPublicItem(page: Page) {
  await expect(page.getByRole('heading', { name: 'Connect from your software', exact: true })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Download data', exact: true })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Apps using this', exact: true })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Details', exact: true })).toBeVisible();
  await expect(page.locator('[data-share-opendata-routes] .public-item-proto')).toHaveText('OGC API Features');
  await expect(page.locator('[data-share-opendata-routes] code')).toHaveText(item.distributions[0].accessUrl);
  await expect(page.getByRole('button', { name: /^Copy:/ })).toBeVisible();
  await expect(page.locator('[data-share-opendata-downloads] a')).toHaveAttribute('href', item.distributions[0].accessUrl);
  await expect(page.locator('.public-item-kv')).toContainText(item.publisherName);
  await expect(page.getByText(item.license, { exact: true })).toBeVisible();
  const copy = page.getByRole('button', { name: /^Copy:/ });
  await copy.press('Enter');
  await expect(copy).toHaveText('Copied');
  await expect.poll(() => page.evaluate(() => navigator.clipboard.readText()))
    .toBe(item.distributions[0].accessUrl);
}

async function checkCatalogSearchAndNavigation(page: Page) {
  await expect(page.locator('.public-catalog-brand strong')).toHaveText('Open data catalog');
  await expect(page.locator('.public-catalog-brand small')).toBeVisible();
  await expect(page.locator('.public-catalog-card .public-catalog-thumb')).toHaveCount(2);
  await expect(page.locator('.public-catalog-notice')).toContainText('For developers and data portals:');
  await expect(page.locator('.public-catalog-footer')).toContainText('Served by this Honua server');
  const search = page.getByRole('searchbox', { name: 'Search open data' });
  const resultLinks = page.locator('.public-catalog-card h3 a');
  await expect(resultLinks).toHaveText([newerItem.title, item.title]);
  await page.getByLabel('Sort').selectOption('title');
  await expect(resultLinks).toHaveText([item.title, newerItem.title]);
  const format = page.getByRole('button', { name: 'CSV', exact: true });
  await format.press('Enter');
  await expect(format).toHaveAttribute('aria-pressed', 'true');
  await expect(resultLinks).toHaveText([newerItem.title]);
  await page.getByRole('button', { name: 'Remove CSV filter' }).press('Enter');
  await expect(resultLinks).toHaveText([item.title, newerItem.title]);
  await search.fill('no matching publication');
  await search.press('Enter');
  await expect(page.getByRole('heading', { name: '0 results', exact: true })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'No matching public items' })).toBeVisible();
  await search.fill('coastal');
  await search.press('Enter');
  await expect(page.getByRole('heading', { name: '1 results', exact: true })).toBeVisible();
  await page.getByRole('button', { name: /^Service.*\(2\)$/ }).click();
  await page.getByRole('button', { name: /^Remove Service.* filter$/ }).click();
  await page.getByRole('link', { name: item.title, exact: true }).press('Enter');
  await expect(page).toHaveURL(/\/console\/share\/public\/items\/coastal-flood-service$/);
  await expect(page.getByRole('heading', { name: item.title, exact: true })).toBeVisible();
}

test('public catalog explains when no items are published', async ({ page }) => {
  await page.route(`${origin}/api/v1/open-data/datasets**`, route => route.fulfill({
    json: { success: true, data: { items: [] } },
  }));

  await page.goto(origin + publicCatalog);

  await expect(page.getByRole('heading', { name: 'No public open-data items' })).toBeVisible();
  await expect(page.getByText('Publish a service, layer, or document as public open data to expose it here.')).toBeVisible();
});

test('public catalog explains when the result set is incomplete', async ({ page }) => {
  const requestedCursors: (string | null)[] = [];
  await page.route(url => url.origin === origin && url.pathname === '/api/v1/open-data/datasets', async route => {
    const cursor = new URL(route.request().url()).searchParams.get('cursor');
    requestedCursors.push(cursor);
    const pageNumber = Number(cursor ?? '1');
    await route.fulfill({
      json: {
        success: true,
        data: {
          items: [{ itemType: 'service', page: { ...item, itemId: `publication-${pageNumber}` } }],
          nextCursor: String(pageNumber + 1),
        },
      },
    });
  });

  await page.goto(origin + publicCatalog);

  await expect(page.getByText('Search and filters cover only the items shown here. The server has more public items.'))
    .toBeVisible();
  expect(requestedCursors).toEqual([null, '2', '3', '4']);
});

async function assertPhoneSingleColumnCatalog(page: Page, label: string) {
  const layout = await page.evaluate(() => {
    const facets = document.querySelector('.public-catalog-facets')?.getBoundingClientRect();
    const results = document.querySelector('.public-catalog-results')?.getBoundingClientRect();
    const cards = Array.from(document.querySelectorAll('.public-catalog-card')).map(el => el.getBoundingClientRect());
    const links = Array.from(document.querySelectorAll('.public-catalog-card h3 a')).map(el => ({
      text: el.textContent?.trim() ?? '',
      rect: el.getBoundingClientRect(),
    }));
    return {
      innerWidth: window.innerWidth,
      scrollWidth: document.documentElement.scrollWidth,
      facetsBottom: facets?.bottom ?? Infinity,
      resultsTop: results?.top ?? -Infinity,
      cardCount: cards.length,
      firstCardBottom: cards[0]?.bottom ?? Infinity,
      secondCardTop: cards[1]?.top ?? -Infinity,
      links,
    };
  });
  expect(layout.scrollWidth, `horizontal overflow (${label})`).toBeLessThanOrEqual(layout.innerWidth);
  expect(layout.facetsBottom, `catalog facets must sit above results (${label})`).toBeLessThanOrEqual(layout.resultsTop + 1);
  expect(layout.cardCount).toBeGreaterThanOrEqual(2);
  expect(layout.firstCardBottom, `catalog cards must stack in a single column (${label})`).toBeLessThanOrEqual(layout.secondCardTop + 1);
  for (const link of layout.links) {
    expect(link.text.length, `readable link text (${label})`).toBeGreaterThan(0);
    expect(link.rect.width, `link visible width (${label})`).toBeGreaterThan(0);
    expect(link.rect.height, `link visible height (${label})`).toBeGreaterThan(0);
    expect(link.rect.right, `item link fits viewport (${label})`).toBeLessThanOrEqual(layout.innerWidth + 1);
  }
}

async function assertPhoneSingleColumnItem(page: Page, label: string) {
  const layout = await page.evaluate(() => {
    const main = document.querySelector('.public-item-main')?.getBoundingClientRect();
    const aside = document.querySelector('.public-item-aside')?.getBoundingClientRect();
    const links = Array.from(document.querySelectorAll('.share-opendata-back, [data-share-opendata-downloads] a'))
      .map(el => ({ text: el.textContent?.trim() ?? '', rect: el.getBoundingClientRect() }));
    return {
      innerWidth: window.innerWidth,
      scrollWidth: document.documentElement.scrollWidth,
      mainBottom: main?.bottom ?? Infinity,
      asideTop: aside?.top ?? -Infinity,
      links,
    };
  });
  expect(layout.scrollWidth, `horizontal overflow (${label})`).toBeLessThanOrEqual(layout.innerWidth);
  expect(layout.mainBottom, `public item main column must sit above details aside (${label})`).toBeLessThanOrEqual(layout.asideTop + 1);
  expect(layout.links.length).toBeGreaterThanOrEqual(2);
  for (const link of layout.links) {
    expect(link.text.length, `readable item link text (${label})`).toBeGreaterThan(0);
    expect(link.rect.width, `item link visible width (${label})`).toBeGreaterThan(0);
    expect(link.rect.right, `item link fits viewport (${label})`).toBeLessThanOrEqual(layout.innerWidth + 1);
  }
}

for (const fontSize of [16, 32]) {
  test(`public catalog phone layout stacks facets above single-column results at ${fontSize}px text`, async ({ page }, testInfo) => {
    test.skip(testInfo.project.name !== 'mobile', 'Phone layout verification runs on the 390px mobile project.');
    await mockPublications(page);
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto(origin + publicCatalog);
    await expect(page.getByRole('heading', { name: 'Explore open data', exact: true })).toBeVisible();
    await expect(page.locator('.public-catalog-facets')).toBeVisible();
    if (fontSize !== 16) {
      await page.addStyleTag({ content: `html { font-size: ${fontSize}px !important; }` });
    }
    await assertPhoneSingleColumnCatalog(page, `public catalog 390px ${fontSize}px`);
  });

  test(`public item phone layout stays single-column with readable links at ${fontSize}px text`, async ({ page }, testInfo) => {
    test.skip(testInfo.project.name !== 'mobile', 'Phone layout verification runs on the 390px mobile project.');
    await mockPublications(page);
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto(origin + publicCatalog + '/items/' + item.itemId);
    await expect(page.getByRole('heading', { name: item.title, exact: true })).toBeVisible();
    if (fontSize !== 16) {
      await page.addStyleTag({ content: `html { font-size: ${fontSize}px !important; }` });
    }
    await assertPhoneSingleColumnItem(page, `public item 390px ${fontSize}px`);
  });
}
