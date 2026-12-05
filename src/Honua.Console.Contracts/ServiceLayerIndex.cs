using System.Globalization;

namespace Honua.Console.Contracts;

// A layer's position inside one service (0, 1, 2 ... per service). Routes under
// /api/v1/admin/services/{serviceName}/layers/{serviceLayerIndex} and the Export source take this,
// never the storage layer id that /api/v1/admin/metadata/layers/{storageLayerId} takes.
public readonly record struct ServiceLayerIndex(int Value)
{
    public static ServiceLayerIndex? From(int? value) => value is >= 0 ? new ServiceLayerIndex(value.Value) : null;

    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}
