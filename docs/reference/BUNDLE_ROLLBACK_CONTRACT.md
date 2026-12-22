---
type: reference
title: "Console bundle rollback and N-1 compatibility contract"
description: "Immutable bundle metadata, cache rules, and server compatibility verification for safe Console rollbacks."
tags: [deployment, rollback, compatibility, contract]
---
# Console bundle rollback and N-1 compatibility contract

Honua Console ships as a version-locked static SPA archive (`honua-console-<version>.zip`).
An installer or CDN operator can roll the Console back independently of Honua Server, or roll
Honua Server back behind the current Console, only when the bundle metadata, asset hashes,
and cache-control headers obey this contract.

## Immutable bundle metadata

Every published bundle carries:

- Companion archive receipt `honua-console-<version>.zip.json` (`asset`, `version`, `files`,
  `uncompressedBytes`, `zipBytes`, `sha256`).
- Bundle metadata `version.json` emitted inside the published bundle by
  `scripts/write-build-metadata.mjs` (with `HONUA_CONSOLE_INCLUDE_ASSET_HASHES=1`):

```json
{
  "format": "honua.console-bundle-metadata/v1",
  "name": "honua-console",
  "version": "0.1.0",
  "commit": "<40-char lowercase git sha>",
  "shortCommit": "<12-char prefix>",
  "ref": "<tag or branch>",
  "builtAt": "<ISO-8601 timestamp>",
  "contracts": { "admin": "v1" },
  "schemas": { "diagnostic-bundle": "1.0" },
  "assetHashes": {
    "index.html": "<64-char sha256>",
    "config.json": "<64-char sha256>",
    "_framework/blazor.webassembly.js": "<64-char sha256>"
  }
}
```

Deployment tooling selects the previous release by its immutable `version` and `sha256`,
verifies the archive bytes against the receipt before extracting, and never mutates an
already-published asset version.

## Server and Console compatibility matrix

| Console bundle | Honua Server | Expected behavior |
| --- | --- | --- |
| N (current) | N (current) | Compatible; normal boot with matching `contracts.admin` major version. |
| N-1 (reverted) | N (current) | Compatible; server API evolution is additive within a contract major version. |
| N (current) | N-1 (reverted) | Compatible when server serves the required `contracts.admin` major version. |
| Any | Missing or incompatible contract version | Fail closed with an explicit error status; never render a blank screen or silent fallback. |

## Cache and asset invalidation rules

1. Unhashed entrypoints (`index.html`, `config.json`, `version.json`, and
   `_framework/blazor.boot.json`) must be served with `Cache-Control: no-store` (or `no-cache`,
   never `immutable`). A reverted `index.html` must be picked up immediately so browsers do
   not keep requesting hashed assets from the rolled-back build.
2. Fingerprinted assets (content-hashed `.wasm`, `.js`, `.css`) may use
   `public, max-age=31536000, immutable`.
3. Missing static assets under `/console/` must return HTTP `404` (never SPA fallback
   `index.html` with `text/html`), so mismatched cached references fail visibly instead of
   throwing opaque syntax errors.

## Verification

```bash
node scripts/verify-bundle-rollback.mjs --bundle <dir> --manifest <version.json> [--receipt <asset>.json --archive <asset>.zip]
node scripts/verify-bundle-rollback.mjs --check-compat --manifest <version.json> --server-version <url-or-file>
node scripts/verify-bundle-rollback.mjs --check-origin <origin> --missing-asset /console/_framework/nonexistent.00000000.wasm
```

Automated coverage lives in `scripts/__tests__/bundle-rollback.test.mjs` and
`e2e/playwright/static/bundle-rollback.spec.ts`.
