using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Sdk.Admin.Models;

namespace Honua.Console.Shell.Services;

// The services with one name, whatever its letter case. The server's name filter also returns names that only contain it.
internal static class ServiceByNameReader
{
    public static async Task<OperateSectionResult<IReadOnlyList<ServiceSummary>>> ReadAsync(
        IConsolePublicationNavigationSource source, string serviceName, CancellationToken token)
    {
        var services = new List<ServiceSummary>();
        var query = HonuaAdminCatalogQuery.First with { NameQuery = serviceName };
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var read = await source.ReadServicesAsync(query, token);
            if (!read.IsAllowed)
                return OperateSectionResult<IReadOnlyList<ServiceSummary>>.Denied(read.Status, read.Message);
            if (read.PartialResult || read.Value is null)
                return OperateSectionResult<IReadOnlyList<ServiceSummary>>.Denied(
                    OperateSectionStatus.Unavailable, "The service catalog read was incomplete.");
            var page = read.Value;
            if (!HonuaAdminCatalogReader.IsValidPage(page, query) || (long)services.Count + page.Items.Length > page.Total)
                return OperateSectionResult<IReadOnlyList<ServiceSummary>>.Denied(
                    OperateSectionStatus.Unavailable, "The service catalog did not return a valid page.");
            services.AddRange(page.Items);
            if (services.Count >= page.Total)
                return OperateSectionResult<IReadOnlyList<ServiceSummary>>.Allowed(services
                    .Where(service => string.Equals(service.ServiceName, serviceName, StringComparison.OrdinalIgnoreCase)).ToArray());
            query = query.Next();
        }
    }
}
