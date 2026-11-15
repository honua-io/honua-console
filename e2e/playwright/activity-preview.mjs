import assert from "node:assert/strict";
import path from "node:path";
import { runV4PagePresentation } from "./console-presentation.mjs";

await runV4PagePresentation({
  previews: path.resolve(process.env.HONUA_ACTIVITY_PREVIEW_DIR ?? "artifacts/activity-preview"),
  pageNames: ["activity-selected", "activity-empty"],
  title: "Activity presentation fixture",
  stylesheet: "operate-activity-v4.css",
  heading: "Activity",
  scope: ".console-activity-v4",
  controls: "#events :is(a[href], input, select, button, summary, [tabindex='0']):not(:disabled):visible",
  inspect: async (page, name) => {
    assert.equal(await page.locator("[data-timeline-row]").count(), name === "activity-selected" ? 2 : 0);
    const width = page.viewportSize().width;
    assert.equal(await page.locator("h1").evaluate(element => getComputedStyle(element).fontSize), width === 390 ? "22px" : "28px");
    for (const heading of await page.locator("h2").all()) {
      const expected = await heading.evaluate(element => element.parentElement.classList.contains("console-panel-heading") ? "16px" : "22px");
      assert.equal(await heading.evaluate(element => getComputedStyle(element).fontSize), expected);
    }
    if (name === "activity-selected") {
      const timeline = page.locator(".operate-table-panel .operate-timeline");
      assert.equal(await timeline.evaluate(element => getComputedStyle(element).borderTopWidth), "0px");
      assert.equal(await page.locator(".operate-event-table th").first().evaluate(element => {
        const probe = document.createElement("span");
        probe.style.color = "var(--c-text-3)";
        element.append(probe);
        const matches = getComputedStyle(element).color === getComputedStyle(probe).color;
        probe.remove();
        return matches;
      }), true, "Activity keeps its quiet table headers");
      // At phone width the event history stacks into labelled rows; every value, including the
      // full correlation id, stays inside its card instead of a hidden column.
      if (width === 390) {
        const cells = await page.locator(".operate-table-panel:has(.operate-event-table)").evaluate(panel => {
          const edge = panel.getBoundingClientRect().right;
          return Array.from(panel.querySelectorAll("[data-timeline-row] td")).map(cell => ({
            label: cell.getAttribute("data-label"),
            inside: cell.getBoundingClientRect().right <= edge + 1 && Array.from(cell.querySelectorAll("*")).every(child => child.getBoundingClientRect().right <= edge + 1),
          }));
        });
        assert.equal(cells.length, 10);
        for (const cell of cells) assert.ok(cell.inside, `${cell.label} cell overflows its card at ${width}px`);
        assert.equal(await page.locator(".operate-event-table thead").evaluate(element => element.getBoundingClientRect().height <= 1), true, "stacked rows replace the header row");
        const chip = page.locator(".operate-event-table [data-correlation-chip]").first();
        assert.match(await chip.innerText(), /^00-[0-9a-f]{32}-[0-9a-f]{16}-02$/, "the full correlation id stays readable");
        assert.equal(await chip.locator(".console-mono").evaluate(element => element.scrollWidth <= element.clientWidth && getComputedStyle(element).whiteSpace !== "nowrap"), true, "the correlation id wraps rather than truncating");
        const labels = await page.locator("[data-timeline-row]").first().locator("td").evaluateAll(cells => cells.map(cell => {
          const value = cell.firstElementChild ?? cell;
          return value === cell || getComputedStyle(value).gridColumnStart === "2";
        }));
        assert.deepEqual(labels, [true, true, true, true, true], "every value sits beside its label");
      }
    }
  },
});
