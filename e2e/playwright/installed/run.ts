import { fileURLToPath } from 'node:url';
import { gateConsoleUrl } from './stack-url.mjs';

// One journey run against one installed stack. Everything the run creates carries its gate_<run> or gate-<run> name.
export const consoleUrl = gateConsoleUrl(process.env.HONUA_GATE_STACK_URL);
export const stackOrigin = new URL(consoleUrl).origin;
export const fixtures = fileURLToPath(new URL('./fixtures/', import.meta.url));

export const run = Date.now().toString(36);
export const imports = [
  { file: 'gate-sites.geojson', table: `gate_${run}_sites`, rows: 3 },
  { file: 'gate-parcels.zip', table: `gate_${run}_parcels`, rows: 2 },
  { file: 'gate-roads.gpkg', table: `gate_${run}_roads`, rows: 2 },
];
export const sites = imports[0];
export const serviceName = `gate-${run}`;
export const layerTitle = `Gate sites ${run}`;
export const agentDataset = `gate_${run}_agent`;
export const apiKeyName = `gate-${run}-agent`;
export const mapTitle = `Gate map ${run}`;
export const mapRoute = `gate-${run}-map`;
export const sitesLocation = { longitude: -157.858, latitude: 21.315 };

export function importedTable(table: string) {
  return `imported_${table}`;
}

export function storedTable(table: string) {
  return `honua_data.${importedTable(table)}`;
}

export const createdTables = [...imports.map(item => item.table), agentDataset].map(storedTable);

export function consolePath(route: string) {
  return new URL(route, consoleUrl).href;
}

export function stackPath(route: string) {
  return new URL(route, stackOrigin).href;
}

export function isStack(url: string) {
  return url.startsWith(stackOrigin);
}
