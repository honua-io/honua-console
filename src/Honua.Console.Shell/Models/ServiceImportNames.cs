using System.Security.Cryptography;
using System.Text;

namespace Honua.Console.Shell.Models;

// The Honua names an import gives to the services of one discovery. Services that would share a service or
// table name get a suffix from their own address, so the names depend neither on order nor on the selection.
public sealed class ServiceImportNames
{
    private const string Prefix = "imp";
    private const int MaxServiceNameLength = 56;
    private const int MaxTableStemLength = 48;
    private const int SuffixLength = 6;

    private readonly HashSet<string> _sharing;

    public ServiceImportNames(IEnumerable<ConsoleServiceImportService> services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _sharing = services
            .Where(service => service.IsGeoServices)
            .SelectMany(service => PlainNames(service).Select(name => (Name: name, Address: Address(service))))
            .GroupBy(use => use.Name, use => use.Address, StringComparer.Ordinal)
            .Select(uses => uses.Distinct(StringComparer.Ordinal).ToArray())
            .Where(addresses => addresses.Length > 1)
            .SelectMany(addresses => addresses)
            .ToHashSet(StringComparer.Ordinal);
    }

    // Null when no other service of the discovery would get the same names.
    public string? Suffix(ConsoleServiceImportService service) =>
        _sharing.Contains(Address(service))
            ? Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Address(service))))[..SuffixLength]
            : null;

    public string Service(ConsoleServiceImportService service) => WithSuffix(PlainService(service), Suffix(service));

    public string Table(ConsoleServiceImportService service, ConsoleServiceImportLayer layer) =>
        $"{WithSuffix(TableStem(service, layer), Suffix(service))}_{layer.LayerId}";

    private static string WithSuffix(string name, string? suffix) => suffix is null ? name : $"{name}_{suffix}";

    private static IEnumerable<string> PlainNames(ConsoleServiceImportService service) =>
        service.Layers.Select(layer => $"table {TableStem(service, layer)}_{layer.LayerId}").Prepend($"service {PlainService(service)}");

    private static string PlainService(ConsoleServiceImportService service) =>
        Shorten($"{Prefix}_{Sanitize(service.ServiceName)}", MaxServiceNameLength);

    private static string TableStem(ConsoleServiceImportService service, ConsoleServiceImportLayer layer)
    {
        var stem = $"{Prefix}_{Sanitize(service.ServiceName)}_{Sanitize(layer.Name)}";
        while (stem.Contains("__", StringComparison.Ordinal))
        {
            stem = stem.Replace("__", "_", StringComparison.Ordinal);
        }

        return Shorten(stem, MaxTableStemLength);
    }

    private static string Shorten(string name, int length)
    {
        var trimmed = name.Trim('_');
        return trimmed.Length > length ? trimmed[..length].Trim('_') : trimmed;
    }

    private static string Sanitize(string value) =>
        string.Concat(value.Select(character => char.IsAsciiLetterOrDigit(character) ? char.ToLowerInvariant(character) : '_'));

    private static string Address(ConsoleServiceImportService service) =>
        service.ServiceUrl?.TrimEnd('/') ?? $"{service.FolderPath}/{service.ServiceName}/{service.ServiceType}";
}
