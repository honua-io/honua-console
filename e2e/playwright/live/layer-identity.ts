// honua-server names the publishing DTO's identifier storageLayerId; servers before 8 Nov
// sent layerId. The specs read layerId either way.
export function withLayerId<T extends { storageLayerId?: number; layerId?: number }>(layer: T): T & { layerId?: number } {
  return { ...layer, layerId: layer.storageLayerId ?? layer.layerId };
}

// GeoServices URLs (FeatureServer/{n}, MapServer/{n}) and Studio source locators address a layer by its
// index within the service, never by its storage id.
export function serviceLayerIndexOf(layer: { serviceLayerIndex?: number }): number {
  const index = layer.serviceLayerIndex;
  if (!Number.isSafeInteger(index) || index! < 0) throw new Error(`The server reported no service layer index: ${JSON.stringify(layer)}`);
  return index!;
}
