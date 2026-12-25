import assert from "node:assert/strict";
import { EventEmitter } from "node:events";
import test from "node:test";
import { openStyledPage } from "../../e2e/playwright/styled-page.mjs";

const url = "http://localhost/page";
const request = (name, resourceType, errorText) => ({
  url: () => `http://localhost/css/${name}`, resourceType: () => resourceType, failure: () => ({ errorText }),
});

function pageThat(load, loaded = ["/css/honua-console.css", "/css/tokens.css"]) {
  const page = new EventEmitter();
  page.goto = async () => load(page);
  page.waitForFunction = async () => {};
  page.evaluate = async () => loaded;
  return page;
}

test("a stylesheet that is not found is named", async () => {
  const page = pageThat(page => page.emit("response", { status: () => 404, request: () => request("tokens.css", "stylesheet") }));
  await assert.rejects(openStyledPage(page, url), /\/css\/tokens\.css: 404/);
  assert.equal(page.listenerCount("response"), 0);
});

test("a stylesheet whose request fails is named", async () => {
  const page = pageThat(page => page.emit("requestfailed", request("v4-shell.css", "stylesheet", "net::ERR_FAILED")));
  await assert.rejects(openStyledPage(page, url), /\/css\/v4-shell\.css: net::ERR_FAILED/);
  assert.equal(page.listenerCount("requestfailed"), 0);
});

test("other failed requests and loaded stylesheets are accepted", async () => {
  await openStyledPage(pageThat(page => {
    page.emit("requestfailed", request("logo.png", "image", "net::ERR_FAILED"));
    page.emit("response", { status: () => 200, request: () => request("tokens.css", "stylesheet") });
  }), url);
});

test("a page without its own stylesheet is refused", async () => {
  await assert.rejects(openStyledPage(pageThat(() => {}), url, "operate-activity-v4.css"), /does not use operate-activity-v4\.css/);
});

test("a stylesheet that fails during the wait for the tokens is named", async () => {
  const page = pageThat(() => {});
  page.waitForFunction = async () => page.emit("requestfailed", request("v4-shell.css", "stylesheet", "net::ERR_FAILED"));
  await assert.rejects(openStyledPage(page, url), /\/css\/v4-shell\.css: net::ERR_FAILED/);
});

test("tokens that never apply are named", async () => {
  const page = pageThat(() => {});
  page.waitForFunction = async () => { throw new Error("Timeout"); };
  await assert.rejects(openStyledPage(page, url), /no --text-2xl from tokens\.css/);
});
