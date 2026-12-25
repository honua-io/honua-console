import assert from "node:assert/strict";

const tokenLimitMs = 10_000;
const token = "--text-2xl";
const neededTypes = ["stylesheet", "script"];
const networkChanged = "net::ERR_NETWORK_CHANGED";

const loadedStylesheets = page => page.evaluate(() => {
  const loaded = [];
  const collect = sheet => {
    loaded.push(new URL(sheet.href ?? location.href).pathname);
    for (const rule of sheet.cssRules) if (rule.styleSheet) collect(rule.styleSheet);
  };
  [...document.styleSheets].forEach(collect);
  return loaded;
});

async function waitForTokens(page, url) {
  try {
    await page.waitForFunction(
      name => getComputedStyle(document.documentElement).getPropertyValue(name) !== "", token, { timeout: tokenLimitMs });
  } catch (cause) {
    throw new Error(`${url} has no ${token} from tokens.css after ${tokenLimitMs} ms`, { cause });
  }
}

class MissingFilesError extends Error {
  constructor(url, missing) {
    super(`Files of ${url} did not load:\n${missing.map(file => `${file.path}: ${file.reason}`).join("\n")}`);
    this.isNetworkChange = missing.every(file => file.reason === networkChanged);
  }
}

const isNetworkChange = error => error instanceof MissingFilesError
  ? error.isNetworkChange
  : error.message.startsWith(`page.goto: ${networkChanged}`);

// A stylesheet that is missing leaves the plain styles in place, which a measurement reports as a wrong size or colour.
async function loadStyledPage(page, url, requiredStylesheet) {
  const missing = [];
  const note = (request, reason) => {
    const file = new URL(request.url());
    if (neededTypes.includes(request.resourceType()) && file.origin === new URL(url).origin) missing.push({ path: file.pathname, reason });
  };
  const assertAllLoaded = () => { if (missing.length > 0) throw new MissingFilesError(url, missing); };
  const onResponse = response => { if (response.status() !== 200) note(response.request(), response.status()); };
  const onRequestFailed = request => note(request, request.failure()?.errorText ?? "failed");
  page.on("response", onResponse);
  page.on("requestfailed", onRequestFailed);
  try {
    await page.goto(url);
    assertAllLoaded();
    await waitForTokens(page, url);
    const loaded = await loadedStylesheets(page);
    assert.ok(loaded.some(name => name.endsWith(`/${requiredStylesheet}`)), `${url} does not use ${requiredStylesheet}`);
    assertAllLoaded();
  } finally {
    page.off("response", onResponse);
    page.off("requestfailed", onRequestFailed);
  }
}

// The browser drops its open requests when a network of the machine appears or goes away. No page can cause that.
export async function openStyledPage(page, url, requiredStylesheet = "honua-console.css") {
  try {
    await loadStyledPage(page, url, requiredStylesheet);
  } catch (error) {
    if (!isNetworkChange(error)) throw error;
    console.warn(`${url} is loaded once more: the page or its files were lost to ${networkChanged}, a network change on this machine.`);
    await loadStyledPage(page, url, requiredStylesheet);
  }
}
