import { strict as assert } from "node:assert";
import { spawnSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";

// The server makes no model calls and serves no /api/v1/studio/ai routes (Platform ADR-0081).
const repoRoot = resolve(fileURLToPath(new URL("../..", import.meta.url)));
const read = (path) => readFileSync(resolve(repoRoot, path), "utf8");

function trackedFiles(pattern, ...roots) {
  const listed = spawnSync("git", ["ls-files", "-z", ...roots], { cwd: repoRoot, encoding: "utf8" });
  assert.equal(listed.status, 0, listed.stderr);
  return listed.stdout.split("\0").filter((path) => pattern.test(path));
}

test("no browser module or host route calls the removed server model routes", () => {
  const callers = trackedFiles(/\.(?:m?js|cs|razor)$/u, "src", "tests/Honua.Console.LegacyHost")
    .filter((path) => !path.includes("/wwwroot/vendor/"))
    .filter((path) => read(path).includes("api/v1/studio/ai"));
  assert.deepEqual(callers, []);
});

test("the shipped Console mounts no conversation drawer and loads none of its scripts", () => {
  const index = read("src/Honua.Console.Web/wwwroot/index.html");
  assert.doesNotMatch(index, /conversation-drawer\.js|agent-workspace\.mjs/u);
  assert.doesNotMatch(read("src/Honua.Console.Web/Components/App.razor"), /ConsoleConversationDrawer/u);
});

test("the shipped Console has no conversation entry page", () => {
  const pages = trackedFiles(/\.razor$/u, "src").filter((path) => /@page\s+"\/operate\/ai"/u.test(read(path)));
  assert.deepEqual(pages, []);
});

test("only the release witness still reads a removed server Studio route", () => {
  const callers = trackedFiles(/\.(?:m?js|cs|razor)$/u, "src", "tests/Honua.Console.LegacyHost")
    .filter((path) => !path.includes("/wwwroot/vendor/"))
    .filter((path) => read(path).includes("api/v1/studio/"));
  assert.deepEqual(callers, ["src/Honua.Console.Shell/Services/HttpConsoleReleaseWitnessClient.cs"]);
});
