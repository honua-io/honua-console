import { createHmac } from 'node:crypto';
import { expect, type Page } from '@playwright/test';

// The stack-created test operator. Credentials come from the environment only and are never logged,
// attached or written to the receipt. A stack that signs in through an external identity provider
// without a second factor has no authenticator secret.
export interface InstalledOperator {
  readonly username: string;
  readonly password: string;
  readonly totpSecret: string | null;
  // When set, the credentials are typed only on a sign-in page served from this origin.
  readonly identityProvider: string | null;
}

export function installedOperator(): InstalledOperator {
  const read = (name: string) => {
    const value = process.env[name]?.trim();
    if (!value) throw new Error(`${name} is required: the installed journey signs in as the stack's test operator.`);
    return value;
  };
  const totpSecret = authenticatorSecret();
  const identityProvider = process.env.HONUA_GATE_IDP_ORIGIN?.trim() || null;
  // Without a second factor the password alone signs in, so it goes only to a pinned https identity provider.
  if (!totpSecret && !identityProvider?.startsWith('https://')) {
    throw new Error('HONUA_GATE_IDP_ORIGIN (https) is required when the operator has no authenticator secret.');
  }
  return {
    username: read('HONUA_GATE_OPERATOR_USERNAME'),
    password: read('HONUA_GATE_OPERATOR_PASSWORD'),
    totpSecret,
    identityProvider,
  };
}

export function authenticatorSecret(): string | null {
  return process.env.HONUA_GATE_OPERATOR_TOTP_SECRET?.trim() || null;
}

const BASE32 = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';

function base32Bytes(secret: string): Buffer {
  const bits = secret.replace(/=+$/, '').replace(/\s/g, '').toUpperCase().split('')
    .map(character => {
      const index = BASE32.indexOf(character);
      if (index < 0) throw new Error('The TOTP secret is not base32.');
      return index.toString(2).padStart(5, '0');
    }).join('');
  const bytes = [];
  for (let offset = 0; offset + 8 <= bits.length; offset += 8) bytes.push(parseInt(bits.slice(offset, offset + 8), 2));
  return Buffer.from(bytes);
}

// RFC 6238 with the authenticator-app defaults Cognito uses: SHA-1, 30-second steps, six digits.
export function totpCode(secret: string, at = Date.now()): string {
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(at / 30_000)));
  const digest = createHmac('sha1', base32Bytes(secret)).update(counter).digest();
  const offset = digest[digest.length - 1] & 0xf;
  return ((digest.readUInt32BE(offset) & 0x7fffffff) % 1_000_000).toString().padStart(6, '0');
}

// A code entered in the last seconds of its step can expire in transit; wait for a fresh step.
async function freshTotpCode(secret: string): Promise<string> {
  const remaining = 30_000 - (Date.now() % 30_000);
  if (remaining < 5_000) await new Promise(resolve => setTimeout(resolve, remaining + 250));
  return totpCode(secret);
}

// Credentials are typed only while the current page is on the expected identity provider.
function requireIdentityProvider(page: Page, operator: InstalledOperator): void {
  if (operator.identityProvider && new URL(page.url()).origin !== operator.identityProvider) {
    throw new Error('the sign-in page is not on the expected identity provider');
  }
}

// Signs in through the stack's hosted sign-in page: username, password, then the authenticator code
// when the operator has one.
export async function signIn(page: Page, consoleUrl: string, operator: InstalledOperator): Promise<void> {
  await page.goto(consoleUrl);
  await page.getByRole('button', { name: /continue with|sign in/i }).first().click();
  const identityProvider = operator.identityProvider;
  if (identityProvider) {
    await page.waitForURL(url => url.origin === identityProvider, { timeout: 60_000 });
  }
  const username = page.locator('input[name="username"]:visible, input[type="email"]:visible').first();
  await username.waitFor();
  requireIdentityProvider(page, operator);
  await username.fill(operator.username);
  const password = page.locator('input[name="password"]:visible, input[type="password"]:visible').first();
  if (!await password.isVisible()) {
    await page.getByRole('button', { name: /next|continue|sign in/i }).first().click();
  }
  await password.waitFor();
  requireIdentityProvider(page, operator);
  await password.fill(operator.password);
  requireIdentityProvider(page, operator);
  await password.press('Enter');
  if (operator.totpSecret) {
    const code = page.locator('input[name*="code" i]:visible, input[autocomplete="one-time-code"]:visible').first();
    await code.waitFor();
    requireIdentityProvider(page, operator);
    await code.fill(await freshTotpCode(operator.totpSecret));
    await code.press('Enter');
  }
  await page.waitForURL(url => url.href.startsWith(consoleUrl), { timeout: 90_000 });
  await expect(page.locator('.console-shell')).toBeVisible();
}

export async function signOut(page: Page): Promise<void> {
  const account = page.locator('[data-navigation-menu="Account"]');
  if (await account.count()) await account.locator(':scope > summary').click();
  await page.locator('[data-console-signout]').click();
  await expect(page.getByRole('button', { name: /continue with|sign in/i }).or(page.locator('[data-console-signin]')).first())
    .toBeVisible({ timeout: 60_000 });
}
