import { strict as assert } from "node:assert";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const repoRoot = resolve(fileURLToPath(new URL("../..", import.meta.url)));
const read = (path) => readFileSync(resolve(repoRoot, path), "utf8");

function loadHandoff(clipboard) {
  let onClick;
  const status = { textContent: "" };
  const document = {
    addEventListener: (type, handler) => { if (type === "click") onClick = handler; },
    querySelector: (selector) => selector === "[data-local-agent-prompt]" ? { textContent: "  Install Honua locally  " }
      : selector === "[data-agent-handoff-status]" ? status : null,
  };
  vm.runInNewContext(read("src/Honua.Console.Web/wwwroot/js/local-agent-handoff.js"), { document, navigator: { clipboard } });
  const click = (isHandoff) => onClick({ target: { closest: (selector) => isHandoff && selector === "[data-agent-handoff]" ? {} : null } });
  return { click, status };
}

test("the shipped Console loads the local-agent copy handler", () => {
  const index = read("src/Honua.Console.Web/wwwroot/index.html");
  assert.match(index, /<script src="js\/local-agent-handoff\.js"><\/script>/u);
});

test("copying the local-agent request writes the prompt and confirms it", async () => {
  const written = [];
  const { click, status } = loadHandoff({ writeText: async (text) => { written.push(text); } });
  await click(true);
  assert.deepEqual(written, ["Install Honua locally"]);
  assert.equal(status.textContent, "Copied. Paste this into your local agent.");
});

test("a refused clipboard asks the operator to copy the request by hand", async () => {
  const { click, status } = loadHandoff({ writeText: async () => { throw new Error("denied"); } });
  await click(true);
  assert.equal(status.textContent, "Select and copy the request above, then paste it into your local agent.");
});

test("other clicks leave the clipboard alone", async () => {
  const written = [];
  const { click, status } = loadHandoff({ writeText: async (text) => { written.push(text); } });
  await click(false);
  assert.deepEqual(written, []);
  assert.equal(status.textContent, "");
});
