# Console browser testing

The shipping Console is a static Blazor WebAssembly SPA. The browser loads the
bundle at `/console/` and calls Honua Server APIs directly using the configured
API base URL and the user's session or bearer token. A server-hosted Blazor
fixture remains in this repository for regression tests; its results do not
qualify the shipping SPA.

For release qualification of the shipping WebAssembly Console, use
[Shipping Console live replay](SHIPPING_LIVE_REPLAY.md). That suite runs the
released bundle against the packaged HTTPS quickstart with a real server at
1280 and 390 widths.

## Choose the evidence you need

| Goal | Harness | What a pass proves |
| --- | --- | --- |
| Published WASM boot, deep links and browser transport contracts | [`playwright.static.config.ts`](../../e2e/playwright/playwright.static.config.ts) | Published files work in desktop and mobile Chromium; transport fixtures exercise API contracts |
| Legacy host rendering and missing-binding behavior | `npm run e2e:smoke` | Test-only server-hosted components render |
| Legacy host workflows against a real server | `npm run e2e:live` | The selected live backend works with the regression fixture; see the [live harness guide](../../e2e/README.md) |
| Release candidate customer journey | Deployed static bundle and live API, with an authenticated test operator | The recorded journey works on that particular Console/server pair |

The static suite uses local contract fixtures. A green result does not establish
live sign-in, approval, provider execution or deployment readiness. Node tests
and HTTP smoke checks are also useful but do not substitute for a browser journey.

## Test a published static bundle

Use the [`Console static bundle` workflow](../../.github/workflows/static-bundle.yml)
as the canonical build recipe. It selects the SDK pinned in
`src/Honua.Console.Web/global.json`, restores locked dependencies, fetches and
verifies Cesium and Studio assets, publishes WASM, runs browser tests and packages
the release files. Do not substitute a legacy-host build for this artifact.
Honua lanes run all .NET builds and tests through `remote-dotnet` or `remote-run`
on the build host, including harnesses that start .NET implicitly.

Extract the published bundle's Console files into
`artifacts/static-publish/wwwroot/console` (so that `index.html` is directly in
that directory). With that bundle available, run these commands from the
repository root on the browser test machine:

```sh
npm ci --prefix e2e/playwright
(cd e2e/playwright && npx --no-install playwright install --with-deps chromium)
(cd e2e/playwright && npx --no-install playwright test --config playwright.static.config.ts)
```

By default the suite serves that directory at
`http://127.0.0.1:5184/console/`. Contract fixtures also use fixed ports
5185, 5186, 5187, 5188, 5195 and 5196.
`HONUA_CONSOLE_STATIC_ROOT` overrides the bundle path for the boot and transport
fixtures only; the alert fixtures still require the default directory above.
`HONUA_CONSOLE_STATIC_PORT` overrides the first port only. Keep ports 5184–5188,
5195 and 5196 free, or the overridden first port plus the fixed fixture ports.

Playwright retains failure traces and screenshots and writes an HTML report.
Inspect these together with browser console and network errors before changing
the application. The fixtures are test infrastructure, not deployment servers.

## Check a live candidate in a browser

Use the immutable Console bundle and server image selected for qualification.
Record their versions/digests, public Console URL, API origin, authentication
mode, journey steps and observed result. Preserve redacted browser/network
failure evidence; never include credentials, cookies, bearer tokens or CSRF
tokens in a report.

Check the deployed `config.json` at the Console mount: `apiBaseUrl` and `auth`
must describe the intended server and identity provider. Exercise sign-in and
refresh, navigate to a deep link, perform the task with an authenticated operator,
and verify its persisted result through the live API. For approval journeys,
verify the approval result and the destination after navigation as well.

For same-origin hosting, the browser uses the server's session cookie and
identity-bound CSRF token for mutations. For a separate Console origin, verify
the configured bearer flow and the server's explicit CORS allowlist. Never put
an admin API key in the static bundle or browser configuration.

An interactive browser tool, including Playwright MCP when installed, can drive
these checks. The repository's Playwright tests also drive real browsers; MCP is
not required to run them. A fixture response or scripted provider answer must be
identified as such and cannot be recorded as a live release pass.

## Troubleshooting

- **Bundle fails before rendering:** inspect failed `_framework` requests, WASM
  content types, missing assets and the `/console/` base path. Follow the static
  workflow's asset verification steps.
- **Deep link returns 404:** check that the host serves the SPA entry point for
  Console navigation while leaving API routes with the API origin.
- **401 or 403 on a live mutation:** inspect session expiry, operator permissions,
  token audience, CSRF and the configured API origin. A working admin-key verifier
  does not establish that the browser operator is authenticated.
- **Separate-origin requests fail:** inspect CORS and the bearer flow rather than
  adding credentials to the bundle.
- **Legacy smoke passes but the candidate fails:** reproduce against the deployed
  WASM artifact; the legacy fixture has a different host and authentication path.

### Installed journey

`e2e/playwright/installed/` is release-gate row `journey-installed`: one operator's first day on a
real installed stack. Given a stack URL and the stack's test operator, it signs in with the
authenticator code (or, when `HONUA_GATE_OPERATOR_TOTP_SECRET` is unset, through an external
identity provider that asks for no second factor) and then:

- imports a GeoJSON, a shapefile and a GeoPackage and reads each import report;
- publishes the GeoJSON table as a layer, colours it by category on the layer style page, saves
  and reopens the style;
- fetches a vector tile and a raster tile, and reads the layer through OGC API Features, WFS
  and WMS, whose capabilities must name it by the name the operator chose;
- mints an agent API key, lists MCP tools and calls a read tool with it, then approves the
  agent's import proposal in the Console;
- publishes a hosted map route through a second approved agent proposal, reads the route back and
  finds the publication on the Publishing page;
- deletes the service, every imported table and the key, and signs out.

Any browser console error or failed call to the stack fails the run. Everything it creates is
named `gate_<run>` or `gate-<run>`, and a failed run still removes what it can. The server has no
delete for a map publication, so each run leaves its `gate-<run>-map` record on the stack. The
route read checks that record (title, kind and slug); it does not draw a map.

It writes `journey-installed.json` with `executed`, the check count and the served Console bundle
version (from `version.json` when served, otherwise the Support page).

The **Console E2E** workflow runs it on manual dispatch with a `stack_url` input. Configure the
`HONUA_GATE_OPERATOR_USERNAME` and `HONUA_GATE_OPERATOR_PASSWORD` secrets with the stack's test
operator first, and `HONUA_GATE_OPERATOR_TOTP_SECRET` when its sign-in asks for an authenticator code.
With `HONUA_GATE_IDP_ORIGIN` set, the journey types the credentials only on a sign-in page served
from that origin; without an authenticator secret it refuses to run unless that origin is set. The run uploads
only the receipt: no traces, videos or screenshots, because the journey types the password and
holds an API key.

Locally:

```bash
cd e2e/playwright
HONUA_GATE_STACK_URL=https://example.test \
HONUA_GATE_OPERATOR_USERNAME=… HONUA_GATE_OPERATOR_PASSWORD=… HONUA_GATE_OPERATOR_TOTP_SECRET=… \
npm run e2e:gate
```
