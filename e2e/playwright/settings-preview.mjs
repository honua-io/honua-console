import assert from "node:assert/strict";
import path from "node:path";
import { runV4PagePresentation } from "./console-presentation.mjs";

await runV4PagePresentation({
  previews: path.resolve(process.env.HONUA_CATALOG_PREVIEW_DIR ?? "artifacts/catalog-preview"),
  pageNames: ["settings-v4", "settings-legacy"],
  title: "Settings presentation fixture",
  stylesheet: "v4-shell.css",
  heading: "Settings",
  scope: "main",
  controls: "main [tabindex='0']:visible",
  prepareMarkup: markup => markup,
  inspect: async (page, name) => {
    const width = page.viewportSize().width;
    assert.equal(await page.locator("[data-server-info-table]").getByRole("columnheader").count(), 4);
    assert.equal(await page.locator("[data-server-info-table] tbody td").last().textContent(), "Server runtime");
    // Without bound runtime settings the only buttons are the section tabs.
    assert.equal(await page.locator("input, select, textarea, button:not([role='tab'])").count(), 0);
    if (name === "settings-v4") {
      assert.equal(await page.locator("h1").evaluate(element => getComputedStyle(element).fontSize), width === 390 ? "22px" : "28px");
      assert.equal(await page.getByRole("heading", { name: "Server Information" }).count(), 1);
    } else {
      assert.equal(await page.locator(".console-page-heading-v4").count(), 1);
    }
  },
});
