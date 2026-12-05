using System.Globalization;
using System.Text.Json;

namespace Honua.Console.Contracts;

//   GET  /api/v1/admin/import/reports?table=&schema=           -> { reports: [...] } newest first
//   GET  /api/v1/admin/import/reports/{id}                     -> report
//   GET  /api/v1/admin/import/reports/{id}/rows?offset&limit   -> page of rejected and repaired rows
//   GET  /api/v1/admin/import/reports/{id}/rejected-rows       -> CSV or GeoJSON file
//   POST /api/v1/admin/import/reports/{id}/acknowledge         -> 204; 403 for a read-only caller
//   GET  /api/v1/admin/import/attention                        -> { items: [...] }
// A server without import reports answers 404 on every route.
public interface IHonuaImportReportClient
{
    Task<HonuaAdminEndpointResult<HonuaImportReport[]>> ListReportsAsync(
        HonuaImportDataset dataset,
        CancellationToken cancellationToken = default);

    Task<HonuaAdminEndpointResult<HonuaImportReport>> GetReportAsync(
        string reportId,
        CancellationToken cancellationToken = default);

    Task<HonuaAdminEndpointResult<HonuaImportReportRowPage>> ListRowsAsync(
        HonuaImportReportRowRequest request,
        CancellationToken cancellationToken = default);

    Task<HonuaAdminEndpointResult<HonuaRejectedRowsFile>> DownloadRejectedRowsAsync(
        string reportId,
        CancellationToken cancellationToken = default);

    Task<HonuaAdminEndpointResult<bool>> AcknowledgeAsync(
        string reportId,
        CancellationToken cancellationToken = default);

    Task<HonuaAdminEndpointResult<HonuaImportAttentionItem[]>> ListAttentionAsync(
        CancellationToken cancellationToken = default);
}

public sealed class HonuaImportReportHttpClient : IHonuaImportReportClient
{
    private const string ImportBase = "/api/v1/admin/import";
    private const string ReportsBase = ImportBase + "/reports";
    private const string TruncatedHeader = "X-Honua-Rejected-Rows-Truncated";

    private static readonly AdminBodyFormat Body = new(
        new JsonSerializerOptions(JsonSerializerDefaults.Web),
        AdminBodyRead.Buffered,
        "The Honua server import report response did not match the expected contract");

    private readonly Uri _baseUri;
    private readonly AdminEndpointTransport _transport;

    public HonuaImportReportHttpClient(HttpClient httpClient, HonuaAdminOperateClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(options);

        _baseUri = options.BaseUri;
        _transport = new AdminEndpointTransport(
            httpClient,
            options.ApiKey,
            AdminTransportFailure.Unreachable("The Honua server import report endpoint"));
    }

    public Task<HonuaAdminEndpointResult<HonuaImportReport[]>> ListReportsAsync(
        HonuaImportDataset dataset,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataset.Table);

        var query = $"?table={Uri.EscapeDataString(dataset.Table)}" +
            (string.IsNullOrWhiteSpace(dataset.Schema) ? string.Empty : $"&schema={Uri.EscapeDataString(dataset.Schema)}");
        return GetAsync<ReportList, HonuaImportReport[]>(new(ReportsBase + query, "GET " + ReportsBase), list => list.Reports ?? [], cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<HonuaImportReport>> GetReportAsync(
        string reportId,
        CancellationToken cancellationToken = default) =>
        GetAsync<HonuaImportReport, HonuaImportReport>(new(ReportPath(reportId), $"GET {ReportsBase}/{{reportId}}"), report => report, cancellationToken);

    public Task<HonuaAdminEndpointResult<HonuaImportReportRowPage>> ListRowsAsync(
        HonuaImportReportRowRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var query = string.Create(CultureInfo.InvariantCulture, $"/rows?offset={request.Offset}&limit={request.Limit}");
        return GetAsync<HonuaImportReportRowPage, HonuaImportReportRowPage>(
            new(ReportPath(request.ReportId) + query, $"GET {ReportsBase}/{{reportId}}/rows"), page => page, cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<HonuaRejectedRowsFile>> DownloadRejectedRowsAsync(
        string reportId,
        CancellationToken cancellationToken = default)
    {
        var path = ReportPath(reportId) + "/rejected-rows";
        var call = new AdminEndpointCall<HonuaRejectedRowsFile>(
            () => new HttpRequestMessage(HttpMethod.Get, AdminEndpointPaths.Resolve(_baseUri, path)),
            $"GET {ReportsBase}/{{reportId}}/rejected-rows",
            new(AdminFailureMappings.ServerMessage, (_, response, token) => ReadFileAsync(reportId, response, token)));
        return _transport.SendAsync(call, cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<bool>> AcknowledgeAsync(
        string reportId,
        CancellationToken cancellationToken = default)
    {
        var path = ReportPath(reportId) + "/acknowledge";
        var call = new AdminEndpointCall<bool>(
            () => new HttpRequestMessage(HttpMethod.Post, AdminEndpointPaths.Resolve(_baseUri, path)),
            $"POST {ReportsBase}/{{reportId}}/acknowledge",
            new(AdminFailureMappings.ServerMessage, (_, _, _) => Task.FromResult(HonuaAdminEndpointResult<bool>.FromData(true))));
        return _transport.SendAsync(call, cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<HonuaImportAttentionItem[]>> ListAttentionAsync(
        CancellationToken cancellationToken = default) =>
        GetAsync<AttentionList, HonuaImportAttentionItem[]>(
            new(ImportBase + "/attention", $"GET {ImportBase}/attention"), list => list.Items ?? [], cancellationToken);

    private static string ReportPath(string reportId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportId);
        return $"{ReportsBase}/{Uri.EscapeDataString(reportId)}";
    }

    private Task<HonuaAdminEndpointResult<T>> GetAsync<TBody, T>(
        ReadRoute route,
        Func<TBody, T> project,
        CancellationToken cancellationToken)
    {
        var call = new AdminEndpointCall<T>(
            () => new HttpRequestMessage(HttpMethod.Get, AdminEndpointPaths.Resolve(_baseUri, route.Path)),
            route.Contract,
            new(
                AdminFailureMappings.ServerMessage,
                AdminResponseBodies.Required(Body, "The Honua server import report response body was empty.", project)));
        return _transport.SendAsync(call, cancellationToken);
    }

    private static async Task<HonuaAdminEndpointResult<HonuaRejectedRowsFile>> ReadFileAsync(
        string reportId,
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        var disposition = response.Content.Headers.ContentDisposition;
        var fileName = (disposition?.FileNameStar ?? disposition?.FileName)?.Trim('"');
        var truncated = response.Headers.TryGetValues(TruncatedHeader, out var values) &&
            values.Any(value => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase));
        return HonuaAdminEndpointResult<HonuaRejectedRowsFile>.FromData(new HonuaRejectedRowsFile
        {
            FileName = string.IsNullOrWhiteSpace(fileName) ? $"{reportId}-rejected-rows" : fileName,
            ContentType = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream",
            Content = content,
            Truncated = truncated
        });
    }

    private sealed record ReadRoute(string Path, string Contract);

    private sealed record ReportList
    {
        public HonuaImportReport[]? Reports { get; init; }
    }

    private sealed record AttentionList
    {
        public HonuaImportAttentionItem[]? Items { get; init; }
    }
}
