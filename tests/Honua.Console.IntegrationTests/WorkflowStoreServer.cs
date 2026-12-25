using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

// Keeps one workflow, its versions and its publications the way honua-server does, behind the Console's own HTTP client.
internal sealed class WorkflowStoreServer : HttpMessageHandler
{
    public const string PackageId = "stored";
    private const string Root = "/api/v1/console/";
    private static readonly Uri Address = new("https://honua.test");

    private int _revision;

    public WorkflowStoreServer(string graph) => Package = new WorkflowPackage
    {
        PackageId = PackageId,
        Name = "Stored",
        Description = "As opened",
        Namespace = "county",
        Metadata = new Dictionary<string, string> { ["owner"] = "maui" },
        Graph = JsonSerializer.Deserialize<WorkflowGraph>(graph)!,
        UpdatedAt = DateTimeOffset.UnixEpoch
    };

    public WorkflowPackage Package { get; private set; }

    public List<WorkflowPackageVersion> Versions { get; } = [];

    public List<int> PublishedVersions { get; } = [];

    // Takes the place of the answer to the next update, which is stored by then.
    public Func<HttpResponseMessage>? NextSaveAnswer { get; set; }

    public ServerStudioWorkflowPackageClient Client() => new(new HttpWorkflowPackageApiClient(
        new HttpClient(this, disposeHandler: false),
        new WorkflowPackageClientOptions(Address)));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var route = $"{request.Method} {request.RequestUri!.AbsolutePath[Root.Length..]}";
        return route switch
        {
            "GET workflow-node-registry" => Answer(new WorkflowNodeRegistrySnapshot
            {
                Nodes = [new WorkflowNodeDefinition { NodeTypeId = "process:test.echo", Title = "Echo", Category = "Source" }]
            }),
            $"GET workflow-packages/{PackageId}" => Answer(Package),
            $"PUT workflow-packages/{PackageId}" => await UpdateAsync(request, cancellationToken),
            $"POST workflow-packages/{PackageId}/versions" => AddVersion(),
            "GET workflow-publications" => Answer(new WorkflowPublicationListResponse()),
            _ when route.EndsWith("/publish", StringComparison.Ordinal) => Publish(int.Parse(route.Split('/')[^2])),
            _ when route.EndsWith("/runs", StringComparison.Ordinal) => Answer(new WorkflowPublicationRunResult { JobId = "job-1" }),
            _ => throw new NotSupportedException(route)
        };
    }

    private async Task<HttpResponseMessage> UpdateAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var sent = (await request.Content!.ReadFromJsonAsync<SaveWorkflowPackageRequest>(cancellationToken))!;
        Package = Package with
        {
            Name = sent.Name.Trim(),
            Description = sent.Description?.Trim(),
            Namespace = sent.Namespace?.Trim(),
            Graph = sent.Graph,
            Metadata = sent.Metadata,
            UpdatedAt = DateTimeOffset.UnixEpoch.AddMinutes(++_revision)
        };
        var answer = NextSaveAnswer;
        NextSaveAnswer = null;
        return answer?.Invoke() ?? Answer(Package);
    }

    private HttpResponseMessage AddVersion()
    {
        var version = new WorkflowPackageVersion
        {
            PackageId = PackageId,
            Version = Versions.Count + 1,
            SchemaVersion = Package.Graph.SchemaVersion,
            Graph = Package.Graph,
            Validation = new WorkflowPackageValidationResult { IsValid = true }
        };
        Versions.Add(version);
        Package = Package with { LatestVersion = version.Version };
        return Answer(version);
    }

    private HttpResponseMessage Publish(int version)
    {
        PublishedVersions.Add(version);
        return Answer(new WorkflowPublication { PublicationId = "pub-1", PackageId = PackageId, PackageVersion = version });
    }

    private static HttpResponseMessage Answer<T>(T data) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new WorkflowApiResponse<T>(true, data, null, null))
    };
}
