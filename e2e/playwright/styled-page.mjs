import assert from "node:assert/strict";

const loadedStylesheets = page => page.evaluate(() => {
  const loaded = [];
  const collect = sheet => {
    loaded.push(new URL(sheet.href ?? location.href).pathname);
    for (const rule of sheet.cssRules) if (rule.styleSheet) collect(rule.styleSheet);
  };
  [...document.styleSheets].forEach(collect);
  return loaded;
});

// A stylesheet that is missing leaves the plain styles in place, which a measurement reports as a wrong size or colour.
export async function openStyledPage(page, url, requiredStylesheet = "honua-console.css") {
  const missing = [];
  const note = (request, reason) => {
    if (request.resourceType() === "stylesheet") missing.push(`${new URL(request.url()).pathname}: ${reason}`);
  };
  const onResponse = response => { if (response.status() !== 200) note(response.request(), response.status()); };
  const onRequestFailed = request => note(request, request.failure()?.errorText ?? "failed");
  page.on("response", onResponse);
  page.on("requestfailed", onRequestFailed);
  try {
    await page.goto(url);
    assert.deepEqual(missing, [], `Stylesheets of ${url} did not load`);
    await page.waitForFunction(() => getComputedStyle(document.documentElement).getPropertyValue("--text-2xl") !== "");
    const loaded = await loadedStylesheets(page);
    assert.ok(loaded.some(name => name.endsWith(`/${requiredStylesheet}`)), `${url} does not use ${requiredStylesheet}`);
  } finally {
    page.off("response", onResponse);
    page.off("requestfailed", onRequestFailed);
  }
}
