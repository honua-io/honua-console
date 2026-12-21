// Prefer /console/version.json when served, falling back to the Support page (which reads the
// bundle assembly's informational version). Uses APIRequestContext so a 404 on stacks without
// version.json never fails the browser network watch.
export async function readConsoleVersion(api, consoleUrl, readSupportPageVersion) {
  const response = await api.get(new URL('version.json', consoleUrl).href, {
    headers: { accept: 'application/json' },
  });
  if (response.ok() && (response.headers()['content-type'] ?? '').toLowerCase().includes('json')) {
    try {
      const body = await response.json();
      if (typeof body?.version === 'string' && body.version.trim()) {
        return body.version.trim();
      }
    } catch {
      // Malformed JSON falls back to the Support page version.
    }
  }
  return readSupportPageVersion();
}
