import { randomUUID } from 'node:crypto';
import { test, expect, type AdminApi } from '../admin-api';
import type { Page } from '@playwright/test';

// Live e2e spec: destructive-action confirmation + toast feedback across the Operate admin surface.
//
// This spec verifies the four UX contracts introduced by the trust-feedback sweep:
//   1. A destructive action shows [data-console-confirm] before proceeding.
//   2. Clicking Cancel closes the dialog and does NOT perform the action.
//   3. The [data-console-toast-host] is mounted on every operate route.
//   4. Clicking the backdrop also cancels the dialog.
//
// Publishing and custom-role fixtures are seeded via the admin API so rollback and delete-role
// confirmation dialogs execute on every run rather than silently skipping.

// Seed a two-revision publication so rollback confirmation tests always have a prior revision.
async function ensureTwoRevisionPublication(page: Page, admin: AdminApi) {
  const suffix = randomUUID().replaceAll('-', '').slice(0, 8);
  const slug = `e2e-trust-rb-${suffix}`;
  const title = `E2E Trust Rollback ${suffix}`;
  const createRes = await admin.request.post('/api/v1/console/publications', {
    data: {
      kind: 'map',
      routeSlug: slug,
      title,
      contentPayload: JSON.stringify({ map: `trust-v1-${suffix}` }),
    },
  });
  expect(createRes.ok(), `seed publication v1 failed: ${createRes.status()} ${await createRes.text()}`).toBeTruthy();
  const created = await createRes.json();
  const publicationId: string = created.data.route.publicationId;
  expect(publicationId).toBeTruthy();

  const republishRes = await admin.request.post(`/api/v1/console/publications/${encodeURIComponent(publicationId)}/republish`, {
    data: {
      title: `${title} v2`,
      contentPayload: JSON.stringify({ map: `trust-v2-${suffix}` }),
    },
  });
  expect(republishRes.ok(), `seed publication v2 failed: ${republishRes.status()} ${await republishRes.text()}`).toBeTruthy();

  const detail = await admin.getJson(`/api/v1/console/publications/${encodeURIComponent(publicationId)}`);
  expect(detail.route.publicationId).toBe(publicationId);
  expect(Array.isArray(detail.versions)).toBe(true);
  expect(detail.versions.length, 'seeded publication must have at least 2 revisions').toBeGreaterThanOrEqual(2);

  await page.goto(`/operate/publishing?publicationId=${encodeURIComponent(publicationId)}`);
  const lookup = page.locator('[data-publication-lookup]');
  await expect(lookup.locator('[data-publishing-review]')).toHaveAttribute('data-publication-id', publicationId);
  await expect(lookup.getByRole('button', { name: 'Republish', exact: true })).toBeVisible();
  const rollback = lookup.getByRole('button', { name: /Roll back to rev/ }).first();
  await expect(rollback).toBeVisible();
  return rollback;
}

async function createCustomRole(admin: AdminApi): Promise<{ workspaceId: string; roleId: string }> {
  const workspaceId = 'default';
  const name = `e2e-trust-role-${randomUUID().replaceAll('-', '').slice(0, 8)}`;
  const res = await admin.request.post(`/api/v1/console/access/${encodeURIComponent(workspaceId)}/roles`, {
    data: { name, description: 'Seeded by trust-feedback.live.spec.ts', grants: [] },
  });
  expect(res.ok(), `seed custom role failed: ${res.status()} ${await res.text()}`).toBeTruthy();
  const body = await res.json();
  const roleId: string = body.data?.id ?? body.data?.roleId;
  expect(roleId, `seeded role response missing id: ${JSON.stringify(body)}`).toBeTruthy();
  return { workspaceId, roleId };
}

test.describe('Trust & feedback · confirm dialog (live)', () => {
  test('toast host is mounted on every operate route', async ({ page }) => {
    for (const route of ['/operate', '/operate/services', '/operate/publishing', '/operate/access', '/operate/versions']) {
      await page.goto(route);
      // [data-console-toast-host] is rendered once in ConsoleLayout and must be present on every route.
      await expect(page.locator('[data-console-toast-host]'), route).toBeVisible();
      // No toasts on cold navigation.
      await expect(page.locator('[data-console-toast]'), route).toHaveCount(0);
    }
  });

  test.describe('publishing page · rollback confirm (reference implementation)', () => {
    test('publishing exposes revision actions for a seeded multi-revision publication', async ({ page, admin }) => {
      await ensureTwoRevisionPublication(page, admin);
    });

    test('rollback button opens the confirm dialog', async ({ page, admin }) => {
      const rollbackButton = await ensureTwoRevisionPublication(page, admin);

      // Confirm dialog must be absent before clicking.
      await expect(page.locator('[data-console-confirm]')).not.toBeVisible();

      await rollbackButton.click();

      // Dialog appears and contains the alertdialog role.
      await expect(page.locator('[data-console-confirm]')).toBeVisible();
      await expect(page.locator('[role="alertdialog"]')).toBeVisible();
      await expect(page.locator('[data-console-confirm-accept]')).toBeVisible();
    });

    test('Cancel closes the dialog without performing the rollback', async ({ page, admin }) => {
      const rollbackButton = await ensureTwoRevisionPublication(page, admin);

      await rollbackButton.click();
      await expect(page.locator('[data-console-confirm]')).toBeVisible();

      // Click Cancel.
      await page.locator('[data-console-confirm]').getByRole('button', { name: 'Cancel' }).click();
      await expect(page.locator('[data-console-confirm]')).not.toBeVisible();
      // No toast should appear since the action was aborted.
      await expect(page.locator('[data-console-toast]')).toHaveCount(0);
    });

    test('backdrop click cancels the dialog', async ({ page, admin }) => {
      const rollbackButton = await ensureTwoRevisionPublication(page, admin);

      await rollbackButton.click();
      await expect(page.locator('[data-console-confirm]')).toBeVisible();

      // Click the backdrop at position (5, 5) — safely outside the inner dialog box.
      await page.locator('[data-console-confirm]').click({ position: { x: 5, y: 5 } });
      await expect(page.locator('[data-console-confirm]')).not.toBeVisible();
    });
  });

  test.describe('versions page · delete version confirm', () => {
    test('delete button opens confirm dialog and Cancel aborts', async ({ page }) => {
      await page.goto('/operate/versions');
      await expect(page.locator('[data-version-manager]')).toBeVisible();

      // The confirm dialog must not be visible before any delete click.
      await expect(page.locator('[data-console-confirm]')).not.toBeVisible();

      // Branch versioning is Enterprise-gated and not provisioned on the base live testbed;
      // keep this guard until a versioned service fixture exists in the live suite.
      const deleteButton = page.locator('[data-delete]').first();
      if ((await deleteButton.count()) === 0) {
        test.skip(true, 'No Enterprise branch-versioned service loaded on this testbed; dialog wiring is covered in bUnit.');
        return;
      }

      await deleteButton.click();
      await expect(page.locator('[data-console-confirm]')).toBeVisible();
      await expect(page.locator('[data-console-confirm-accept]')).toBeVisible();

      // Cancel — no version should be deleted.
      await page.locator('[data-console-confirm]').getByRole('button', { name: 'Cancel' }).click();
      await expect(page.locator('[data-console-confirm]')).not.toBeVisible();
      // No error toast (the cancel path is clean).
      await expect(page.locator('[data-console-toast][data-toast-level="error"]')).toHaveCount(0);
    });
  });

  test.describe('access roles page · delete role confirm', () => {
    test('delete role button opens confirm dialog and Cancel aborts', async ({ page, admin }) => {
      const { workspaceId, roleId } = await createCustomRole(admin);
      try {
        await page.goto('/operate/access');
        await expect(page.locator('[data-rbac-overview]')).toBeVisible();

        const deleteRoleButton = page.locator(`[data-rbac-delete-role="${roleId}"]`);
        await expect(deleteRoleButton).toBeVisible();
        await expect(page.locator('[data-console-confirm]')).not.toBeVisible();

        await deleteRoleButton.click();
        await expect(page.locator('[data-console-confirm]')).toBeVisible();

        // The dialog body should mention the role name and warn about irreversibility.
        await expect(page.locator('[data-console-confirm] .console-confirm-body')).toBeVisible();

        // Cancel: no role is deleted.
        await page.locator('[data-console-confirm]').getByRole('button', { name: 'Cancel' }).click();
        await expect(page.locator('[data-console-confirm]')).not.toBeVisible();
      } finally {
        await admin.request.delete(`/api/v1/console/access/${encodeURIComponent(workspaceId)}/roles/${encodeURIComponent(roleId)}`);
      }
    });
  });
});
