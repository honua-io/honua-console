import assert from "node:assert/strict";
import path from "node:path";
import { checkKeyboardControls, runV4PagePresentation } from "./console-presentation.mjs";
const names = ["roles", "roles-create", "roles-unbound", "users", "users-unbound"];
const headings = Object.fromEntries(names.map(name => [
  `access-${name}-v4`, name.startsWith("roles") ? "Roles and permissions" : "Users",
]));
await runV4PagePresentation({
  previews: path.resolve(process.env.HONUA_CATALOG_PREVIEW_DIR || "artifacts/catalog-preview"),
  pageNames: names.map(name => `access-${name}-v4`),
  title: "Access rollout", stylesheet: "v4-access.css", prepareMarkup: markup => markup,
  heading: name => headings[name],
  scope: "main", controls: null,
  inspect: async (page, name) => {
    assert.equal(await page.locator(".console-page-heading-v4").count(), 1);
    assert.equal(await page.locator("h1").evaluate(element => getComputedStyle(element).fontSize), page.viewportSize().width < 640 ? "22px" : "28px");
    assert.equal(await page.locator(".console-metric-tile").count(), name.includes("unbound") ? 0 : 1);
    await checkKeyboardControls(page, { controls: "main :is(a[href],button,input,select,textarea):not(:disabled):not(input[type=radio]:not(:checked)):visible", sizedControls: "button,input,select,textarea", minimumHeight:24 });
    if (name.includes("roles-create")) assert.equal(await page.locator("[data-rbac-create-form]").count(), 1);
  },
});
