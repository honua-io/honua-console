#!/usr/bin/env node
import { appendFile, mkdtemp, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";

import {
  STUDIO_RELEASE_LOCK_PATH,
  fetchStudioRelease,
  isNewerStudioRelease,
  lockForStudioRelease,
  readStudioReleaseLock,
} from "./lib/studio-release.mjs";

const USAGE = "usage: node scripts/bump-studio-release-lock.mjs TAG   move the Studio release lock to TAG when it is newer";

const [tag, ...extra] = process.argv.slice(2);
try {
  if (!tag || extra.length > 0) throw new Error(USAGE);
  const current = await readStudioReleaseLock();
  if (!isNewerStudioRelease(tag, current.tag)) {
    console.log(`honua-studio ${tag} is not newer than the locked ${current.tag}; the lock stays`);
    await report({ changed: false, tag: current.tag });
  } else {
    await writeFile(STUDIO_RELEASE_LOCK_PATH, `${JSON.stringify(await verifiedLock(tag), null, 2)}\n`);
    console.log(`honua-studio lock moved from ${current.tag} to ${tag}`);
    await report({ changed: true, tag });
  }
} catch (error) {
  console.error(`honua-studio release lock bump: ${error.message}`);
  process.exit(1);
}

// The new lock is written only after its release vendors and verifies exactly as a build would.
async function verifiedLock(releaseTag) {
  const scratch = await mkdtemp(join(tmpdir(), "honua-studio-lock-bump-"));
  try {
    const cacheDirectory = join(scratch, "cache");
    const lock = await lockForStudioRelease(releaseTag, { cacheDirectory });
    await fetchStudioRelease(lock, join(scratch, "vendored"), { cacheDirectory });
    return lock;
  } finally {
    await rm(scratch, { recursive: true, force: true });
  }
}

async function report(outputs) {
  if (!process.env.GITHUB_OUTPUT) return;
  await appendFile(process.env.GITHUB_OUTPUT, Object.entries(outputs).map(([key, value]) => `${key}=${value}\n`).join(""));
}
