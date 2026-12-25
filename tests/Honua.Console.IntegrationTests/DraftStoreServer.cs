using System.Net;
using System.Net.Http.Json;
using Honua.Console.Contracts;

namespace Honua.Console.IntegrationTests;

// Keeps form versions the way honua-server does: an import or a reopen adds a draft and makes it the current
// one, and the earlier draft stays stored. It answers only the routes that the server maps.
internal sealed class DraftStoreServer : HttpMessageHandler
{
    private const string FormsPath = "/api/v1/admin/forms";
    private static readonly HonuaFormPackageClientOptions Options = new(new Uri("https://honua.test"));

    private readonly List<HonuaFormPackageVersion> _versions = [];
    private readonly Dictionary<string, int?> _currentDrafts = [];
    private int _revision;

    public string ImportFormId { get; init; } = "form-1";

    public string? ListFailure { get; set; }

    // The next draft update is stored, but its answer never arrives.
    public bool LoseNextSaveAnswer { get; set; }

    // The next draft update is refused and not stored.
    // Refuses the next save with this status.
    public HttpStatusCode? NextSaveRefusal { get; set; }

    // The next import or reopen is carried out, but its answer never arrives.
    public bool LoseNextNewDraftAnswer { get; set; }

    // The next import or reopen is cut off before it is carried out.
    public bool DropNextNewDraft { get; set; }

    public bool RefuseVersionList { get; set; }

    public int? RefusedVersion { get; set; }

    public Task ImportGate { get; set; } = Task.CompletedTask;

    // Holds back the answer to reading the current version of the form that the workbook names.
    public Task ImportedFormGate { get; init; } = Task.CompletedTask;

    public int HeldReads { get; private set; }

    public Task ListGate { get; set; } = Task.CompletedTask;

    public int Imports { get; private set; }

    public HonuaFormPackageHttpClient Forms() => new(new HttpClient(this, disposeHandler: false), Options);

    public HonuaFormXlsFormHttpClient XlsForms() => new(new HttpClient(this, disposeHandler: false), Options);

    public HonuaFormPackageVersion Version(string formId, int version) =>
        _versions.Single(stored => stored.FormId == formId && stored.Version == version);

    public int VersionCount(string formId) => _versions.Count(stored => stored.FormId == formId);

    public HonuaFormPackageVersion Store(string formId, string title) => Add(formId, new HonuaFormPackageDocument
    {
        FormId = formId,
        Title = title,
        Target = new HonuaFormTargetDefinition { ServiceId = "inspections", LayerId = 7 },
        Fields = [new HonuaFormFieldDefinition { FieldId = "name", Label = "Name", Type = "text", TargetField = "name" }],
        SubmitPolicy = new HonuaFormSubmitPolicy { AllowedOperations = ["create"] }
    });

    public void SaveElsewhere(HonuaFormPackageVersion draft, string title)
    {
        _currentDrafts[draft.FormId] = draft.Version;
        Replace(draft with { Package = draft.Package with { Title = title }, ETag = NextETag() });
    }

    public HonuaFormPackageVersion Publish(HonuaFormPackageVersion draft)
    {
        if (_currentDrafts[draft.FormId] == draft.Version)
        {
            _currentDrafts[draft.FormId] = null;
        }

        return Replace(draft with { Status = HonuaFormPackageStatus.Published });
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!ServerFormRoutes.Maps(request))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        if (request.Method == HttpMethod.Put)
        {
            return await UpdateAsync(request);
        }

        var route = request.RequestUri!.AbsolutePath[FormsPath.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        return route switch
        {
            [] when ListFailure is not null => throw new HttpRequestException(ListFailure),
            [] => await AnswerListAsync(),
            ["import"] => await ImportAsync(request),
            [var formId] => await AnswerCurrentAsync(formId),
            [_, "versions"] when RefuseVersionList => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            [var formId, "versions"] => Answer(_versions.Where(stored => stored.FormId == formId).OrderByDescending(stored => stored.Version).ToArray()),
            [_, "versions", var version] when int.Parse(version) == RefusedVersion => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            [var formId, "versions", var version] => Answer(Version(formId, int.Parse(version))),
            [_, "versions", _, "validate"] => Answer(new HonuaFormPackageValidationResult { IsValid = true }),
            [var formId, "versions", var version, "publish"] => Answer(Publish(Version(formId, int.Parse(version)))),
            [_, "versions", _, "reopen"] when TakeDrop() => throw new HttpRequestException("The connection was cut."),
            [var formId, "versions", var version, "reopen"] => AnswerNewDraft(Add(formId, Version(formId, int.Parse(version)).Package), HttpStatusCode.OK),
            _ => throw new NotSupportedException(request.RequestUri.AbsolutePath)
        };
    }

    private bool TakeDrop()
    {
        var drop = DropNextNewDraft;
        DropNextNewDraft = false;
        return drop;
    }

    private static HttpResponseMessage Answer<T>(T body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = JsonContent.Create(body) };

    private async Task<HttpResponseMessage> AnswerListAsync()
    {
        await ListGate;
        return Answer(_versions.GroupBy(stored => stored.FormId).Select(Summary).ToArray());
    }

    private async Task<HttpResponseMessage> AnswerCurrentAsync(string formId)
    {
        if (formId == ImportFormId)
        {
            HeldReads++;
            await ImportedFormGate;
            HeldReads--;
        }

        return Answer(Current(formId));
    }

    private HttpResponseMessage AnswerNewDraft(HonuaFormPackageVersion draft, HttpStatusCode status)
    {
        if (LoseNextNewDraftAnswer)
        {
            LoseNextNewDraftAnswer = false;
            throw new HttpRequestException("The connection was cut.");
        }

        return Answer(draft, status);
    }

    private async Task<HttpResponseMessage> ImportAsync(HttpRequestMessage request)
    {
        if (request.Content is not MultipartFormDataContent parts
            || parts.All(part => part.Headers.ContentDisposition?.Name?.Trim('"') != "file"))
        {
            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        }

        Imports++;
        await ImportGate;
        if (TakeDrop())
        {
            throw new HttpRequestException("The connection was cut.");
        }

        return AnswerNewDraft(Store(ImportFormId, "From the workbook"), HttpStatusCode.Created);
    }

    private async Task<HttpResponseMessage> UpdateAsync(HttpRequestMessage request)
    {
        var segments = request.RequestUri!.AbsolutePath.Split('/');
        var draft = Version(segments[^3], int.Parse(segments[^1]));
        if (draft.Status != HonuaFormPackageStatus.Draft || request.Headers.GetValues("If-Match").Single() != draft.ETag)
        {
            return new HttpResponseMessage(HttpStatusCode.Conflict);
        }

        if (NextSaveRefusal is { } refusal)
        {
            NextSaveRefusal = null;
            return new HttpResponseMessage(refusal);
        }

        var document = (await request.Content!.ReadFromJsonAsync<HonuaFormPackageDocument>())!;
        _currentDrafts[draft.FormId] = draft.Version;
        var updated = Replace(draft with { Package = document, ETag = NextETag() });
        if (LoseNextSaveAnswer)
        {
            LoseNextSaveAnswer = false;
            throw new HttpRequestException("The connection was cut.");
        }

        return Answer(updated);
    }

    private HonuaFormPackageVersion Current(string formId) => _currentDrafts[formId] is { } draft
        ? Version(formId, draft)
        : _versions.Last(stored => stored.FormId == formId && stored.Status == HonuaFormPackageStatus.Published);

    private HonuaFormPackageVersion Add(string formId, HonuaFormPackageDocument document)
    {
        var added = new HonuaFormPackageVersion { FormId = formId, Version = VersionCount(formId) + 1, Package = document, ETag = NextETag() };
        _versions.Add(added);
        _currentDrafts[formId] = added.Version;
        return added;
    }

    private HonuaFormPackageVersion Replace(HonuaFormPackageVersion changed)
    {
        _versions[_versions.FindIndex(stored => stored.FormId == changed.FormId && stored.Version == changed.Version)] = changed;
        return changed;
    }

    private string NextETag() => $"\"{++_revision}\"";

    private HonuaFormPackageSummary Summary(IGrouping<string, HonuaFormPackageVersion> form) => new()
    {
        FormId = form.Key,
        Title = form.Last().Package.Title!,
        ServiceId = "inspections",
        LayerId = 7,
        CurrentDraftVersion = _currentDrafts[form.Key],
        CurrentPublishedVersion = form.LastOrDefault(version => version.Status == HonuaFormPackageStatus.Published)?.Version
    };
}
