import assert from 'node:assert/strict';
import { test } from 'node:test';
import { newestCertifiedServerImage, releasePinnedServerImage } from '../resolve-live-server-image.mjs';

const manifest = `components:
  honua-server:
    # certified source
    image: "ghcr.io/honua-io/honua-server:nightly-8628668"   # immutable per-sha tag
    digest: "sha256:${'a'.repeat(64)}"
    executor:
      image: "ghcr.io/honua-io/honua-server:nightly-compose-executor-8628668"
      digest: "sha256:${'b'.repeat(64)}"
  honua-console:
    image: "ghcr.io/honua-io/honua-console:nightly-c63b37fd1788"
    digest: "sha256:${'c'.repeat(64)}"
`;

test('the release-pinned server image is the server component, not its executor or another component', () => {
  assert.equal(
    releasePinnedServerImage(manifest),
    `ghcr.io/honua-io/honua-server:nightly-8628668@sha256:${'a'.repeat(64)}`);
});

test('a manifest without a pinned server fails instead of guessing', () => {
  assert.throws(() => releasePinnedServerImage('components:\n  honua-console:\n'), /no components.honua-server/);
  assert.throws(() => releasePinnedServerImage('components:\n  honua-server:\n    image: "x"\n'), /needs an image and a digest/);
});

test('the newest certified server image is the certified channel tag pinned to its current digest', async () => {
  const digest = `sha256:${'d'.repeat(64)}`;
  const requests = [];
  const fetchImpl = async (url, init = {}) => {
    requests.push({ url, init });
    return url.includes('/token?')
      ? new Response(JSON.stringify({ token: 'pull-token' }))
      : new Response(null, { headers: { 'docker-content-digest': digest } });
  };
  assert.equal(await newestCertifiedServerImage(fetchImpl), `ghcr.io/honua-io/honua-server:nightly-aot@${digest}`);
  assert.equal(requests[1].url, 'https://ghcr.io/v2/honua-io/honua-server/manifests/nightly-aot');
  assert.equal(requests[1].init.headers.Authorization, 'Bearer pull-token');
});

test('a certified tag without a digest fails instead of running an unpinned image', async () => {
  const fetchImpl = async url => url.includes('/token?')
    ? new Response(JSON.stringify({ token: 't' }))
    : new Response(null, { status: 404 });
  await assert.rejects(newestCertifiedServerImage(fetchImpl), /has no digest: HTTP 404/);
});
