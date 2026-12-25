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

const networkChanged = "net::ERR_NETWORK_CHANGED";
const lostShell = request("v4-shell.css", "stylesheet", networkChanged);
const lostScript = request("theme.js", "script", networkChanged);

function pageThatLoses(...lostByLoad) {
  const loads = lostByLoad.values();
  return pageThat(page => (loads.next().value ?? []).forEach(lost => page.emit("requestfailed", lost)));
}

test("a page that lost files to a network change is loaded once more, and the log names the cause", async context => {
  const warn = context.mock.method(console, "warn", () => {});
  const page = pageThatLoses([lostShell, lostScript]);
  const goto = context.mock.method(page, "goto");
  await openStyledPage(page, url);
  assert.equal(goto.mock.callCount(), 2);
  assert.equal(warn.mock.callCount(), 1);
  assert.match(warn.mock.calls[0].arguments[0], /ERR_NETWORK_CHANGED/);
});

test("a second network change is reported with the files", async context => {
  context.mock.method(console, "warn", () => {});
  const page = pageThatLoses([lostShell], [lostShell]);
  const goto = context.mock.method(page, "goto");
  await assert.rejects(openStyledPage(page, url), /\/css\/v4-shell\.css: net::ERR_NETWORK_CHANGED/);
  assert.equal(goto.mock.callCount(), 2);
});

test("a network change together with another failure is not loaded again", async context => {
  const page = pageThatLoses([lostShell, request("tokens.css", "stylesheet", "net::ERR_FAILED")]);
  const goto = context.mock.method(page, "goto");
  await assert.rejects(openStyledPage(page, url), /v4-shell\.css: net::ERR_NETWORK_CHANGED\n\/css\/tokens\.css: net::ERR_FAILED/);
  assert.equal(goto.mock.callCount(), 1);
});

test("a stylesheet that is not found is not loaded again", async context => {
  const page = pageThat(page => page.emit("response", { status: () => 404, request: () => request("tokens.css", "stylesheet") }));
  const goto = context.mock.method(page, "goto");
  await assert.rejects(openStyledPage(page, url), /\/css\/tokens\.css: 404/);
  assert.equal(goto.mock.callCount(), 1);
});

test("a script of the page that fails is named", async () => {
  const page = pageThatLoses([request("theme.js", "script", "net::ERR_FAILED")]);
  await assert.rejects(openStyledPage(page, url), /\/css\/theme\.js: net::ERR_FAILED/);
});

function pageThatDoesNotOpen(...reasonByLoad) {
  const reasons = reasonByLoad.values();
  return pageThat(() => {
    const reason = reasons.next().value;
    if (reason) throw new Error(`page.goto: ${reason} at ${url}`);
  });
}

test("a page that is itself lost to a network change is loaded once more, and the log names the cause", async context => {
  const warn = context.mock.method(console, "warn", () => {});
  const page = pageThatDoesNotOpen(networkChanged);
  const goto = context.mock.method(page, "goto");
  await openStyledPage(page, url);
  assert.equal(goto.mock.callCount(), 2);
  assert.equal(warn.mock.callCount(), 1);
  assert.match(warn.mock.calls[0].arguments[0], /ERR_NETWORK_CHANGED/);
});

test("a page that is lost to a second network change is reported", async context => {
  context.mock.method(console, "warn", () => {});
  const page = pageThatDoesNotOpen(networkChanged, networkChanged);
  const goto = context.mock.method(page, "goto");
  await assert.rejects(openStyledPage(page, url), /page\.goto: net::ERR_NETWORK_CHANGED/);
  assert.equal(goto.mock.callCount(), 2);
});

test("a page that does not open for another reason is not loaded again", async context => {
  const page = pageThatDoesNotOpen("net::ERR_CONNECTION_REFUSED");
  const goto = context.mock.method(page, "goto");
  await assert.rejects(openStyledPage(page, url), /page\.goto: net::ERR_CONNECTION_REFUSED/);
  assert.equal(goto.mock.callCount(), 1);
});
