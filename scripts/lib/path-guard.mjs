import { resolve, sep } from "node:path";

export function resolveWithinRoot(root, relativePath) {
  if (typeof relativePath !== "string" || relativePath.length === 0 || relativePath.startsWith("/")) {
    return null;
  }
  const resolved = resolve(root, relativePath);
  return resolved.startsWith(`${root}${sep}`) ? resolved : null;
}
