import { appendFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

const MANIFEST_URL = 'https://raw.githubusercontent.com/honua-io/honua-release/trunk/platform-manifest.yaml';

// The manifest's honua-server component block: the 4-space `image:` and `digest:` keys belong to the
// server itself; deeper keys (the Compose executor) do not.
export function releasePinnedServerImage(manifest) {
  const lines = manifest.split('\n');
  const start = lines.findIndex(line => line === '  honua-server:');
  if (start < 0) throw new Error('platform-manifest.yaml has no components.honua-server entry');
  const end = lines.findIndex((line, index) => index > start && /^ {2}\S/.test(line));
  const block = lines.slice(start + 1, end < 0 ? undefined : end);
  const value = key => block
    .map(line => line.match(new RegExp(`^ {4}${key}: "([^"]+)"`)))
    .find(Boolean)?.[1];
  const image = value('image');
  const digest = value('digest');
  if (!image || !digest) throw new Error('components.honua-server needs an image and a digest');
  return `${image}@${digest}`;
}

// honua-server images only certified trunk shas and moves this tag to the newest one.
const CERTIFIED_SERVER_IMAGE = 'ghcr.io/honua-io/honua-server:nightly-aot';
const MANIFEST_MEDIA_TYPES = [
  'application/vnd.oci.image.index.v1+json',
  'application/vnd.docker.distribution.manifest.list.v2+json',
  'application/vnd.oci.image.manifest.v1+json',
].join(', ');

export async function newestCertifiedServerImage(fetchImpl = fetch) {
  const [, repository, tag] = CERTIFIED_SERVER_IMAGE.match(/^ghcr\.io\/([^:]+):(.+)$/);
  const token = await fetchImpl(`https://ghcr.io/token?scope=repository:${repository}:pull`);
  if (!token.ok) throw new Error(`Could not get a GHCR pull token: HTTP ${token.status}`);
  const manifest = await fetchImpl(`https://ghcr.io/v2/${repository}/manifests/${tag}`, {
    method: 'HEAD',
    headers: { Authorization: `Bearer ${(await token.json()).token}`, Accept: MANIFEST_MEDIA_TYPES },
  });
  const digest = manifest.headers.get('docker-content-digest');
  if (!manifest.ok || !/^sha256:[0-9a-f]{64}$/.test(digest ?? '')) {
    throw new Error(`${CERTIFIED_SERVER_IMAGE} has no digest: HTTP ${manifest.status}`);
  }
  return `${CERTIFIED_SERVER_IMAGE}@${digest}`;
}

async function releasePinnedServerImageFromManifest() {
  const response = await fetch(MANIFEST_URL);
  if (!response.ok) throw new Error(`Could not read ${MANIFEST_URL}: HTTP ${response.status}`);
  return releasePinnedServerImage(await response.text());
}

// HONUA_CONSOLE_E2E_SERVER_CHANNEL selects the newest certified image (the default) or the release-pinned one.
async function main() {
  if (process.env.HONUA_CONSOLE_E2E_SERVER_IMAGE) {
    console.log(`Using the requested server image ${process.env.HONUA_CONSOLE_E2E_SERVER_IMAGE}`);
    return;
  }
  const channel = process.env.HONUA_CONSOLE_E2E_SERVER_CHANNEL || 'certified';
  const resolvers = { certified: newestCertifiedServerImage, pinned: releasePinnedServerImageFromManifest };
  if (!resolvers[channel]) throw new Error(`Unknown server image channel ${channel}; use certified or pinned`);
  const image = await resolvers[channel]();
  appendFileSync(process.env.GITHUB_ENV, `HONUA_CONSOLE_E2E_SERVER_IMAGE=${image}\n`);
  console.log(`Using the ${channel} server image ${image}`);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  await main();
}
