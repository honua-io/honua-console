using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

[Collection(EditorRoundTripCollection.Name)]
public sealed class FormAndPublishCasesLiveTests(EditorRoundTripFixture server)
{

    [SkippableTheory]
    [MemberData(nameof(FormAndPublishCases.FormNames), MemberType = typeof(FormAndPublishCases))]
    public async Task PublishedForm_GivesTheExpectedVerdict(string name)
    {
        Skip.If(server.SkipReason is not null, server.SkipReason ?? string.Empty);
        var form = FormAndPublishCases.All.Forms.Single(item => item.Name == name);
        var layer = await SeededLayer.CreateEditableAsync(server);
        await AssertAttributesAsync(layer);

        var formId = await PublishAsync(form, layer);
        var (status, answer) = await SubmitAsync(form, formId);

        var verdict = status == 200 ? FormCase.Accepted : FormCase.Refused;
        var expected = form.KnownDisagreement?.ServerVerdict ?? form.Expected.Verdict;
        Assert.True(verdict == expected, $"Expected {expected}, but the server {verdict} it: {answer?.ToJsonString()}\n{WhenAgreed(form)}");
        if (form.KnownDisagreement?.ServerCode is { } code)
        {
            Assert.Contains(code, answer!.ToJsonString(), StringComparison.Ordinal);
        }
    }

    [SkippableTheory]
    [MemberData(nameof(FormAndPublishCases.PublishNames), MemberType = typeof(FormAndPublishCases))]
    public async Task PublishWizard_AsksBeforeItChangesTheServer(string name)
    {
        Skip.If(server.SkipReason is not null, server.SkipReason ?? string.Empty);
        var publish = FormAndPublishCases.All.Publishes.Single(item => item.Name == name);
        var existing = await SeededLayer.CreateEditableAsync(server);
        var table = $"{existing.Table}_{(publish.NewServiceNamedAsExisting ? "second" : "mixed")}";
        await server.ExecuteSqlAsync($"""
            CREATE TABLE public.{table} (id integer PRIMARY KEY, geom {publish.GeometryColumn} NOT NULL);
            INSERT INTO public.{table} VALUES (1, ST_SetSRID(ST_MakePoint(100, 200), 3857));
            """);
        var stored = await server.ReadStoredMetadataAsync();
        using var console = new LiveConsole(server);

        var wizard = OpenWizard(console);
        NameNewService(wizard, publish.NewServiceNamedAsExisting ? existing.ServiceName : $"new_{table}");
        if (!publish.NewServiceNamedAsExisting)
        {
            ChooseTable(wizard, existing.ConnectionId, $"public.{table}");
        }

        Assert.NotNull(wizard.Await(publish.Expected.Shows!));
        Assert.True(wizard.Find("button.publish-wizard-next").IsDisabled());
        Assert.Empty(console.Writes);
        Assert.Empty(JsonDifference.Between(stored, await server.ReadStoredMetadataAsync()));
    }

    private static IRenderedComponent<PublishWizardWorkspace> OpenWizard(LiveConsole console)
    {
        var wizard = console.Render<PublishWizardWorkspace>();
        wizard.WaitForState(() => wizard.FindAll("button.publish-segment-option").Count > 1, LivePage.Patience);
        return wizard;
    }

    private static void NameNewService(IRenderedComponent<PublishWizardWorkspace> wizard, string name)
    {
        wizard.Press("button.publish-segment-option + button.publish-segment-option");
        wizard.Use("[data-new-service-name]", control => control.Input(name));
    }

    private static void ChooseTable(IRenderedComponent<PublishWizardWorkspace> wizard, string connectionId, string table)
    {
        wizard.WaitForState(() => wizard.IsEnabled("button.publish-wizard-next"), LivePage.Patience);
        wizard.Press("button.publish-wizard-next");
        wizard.Await($"[data-connection-picker] option[value='{connectionId}']");
        wizard.Use("[data-connection-picker]", control => control.Change(connectionId));
        wizard.Await($"[data-table-picker] option[value='{table}']");
        wizard.Use("[data-table-picker]", control => control.Change(table));
    }

    private static string WhenAgreed(FormCase form) => form.KnownDisagreement is { } known
        ? $"If {known.Issue} is fixed, remove knownDisagreement from this case."
        : string.Empty;

    private async Task AssertAttributesAsync(SeededLayer layer)
    {
        var fields = (await server.GetAsync($"{layer.LayerPath}/fields"))["fields"]!.AsArray()
            .ToDictionary(field => (string)field!["name"]!, field => (string)field!["type"]!);
        Assert.All(FormAndPublishCases.All.Attributes, attribute => Assert.Equal(attribute.Value, fields[attribute.Key]));
    }

    private async Task<string> PublishAsync(FormCase form, SeededLayer layer)
    {
        var state = form.Build();
        state.ServiceId = layer.ServiceName;
        state.LayerId = SeededLayer.IndexInService;
        var document = JsonSerializer.SerializeToNode(StudioFormPackageMapper.ToDocument(state), JsonSerializerOptions.Web);
        var draft = await server.SendAsync(HttpMethod.Post, "/api/v1/admin/forms", document);
        await server.SendAsync(HttpMethod.Post, $"/api/v1/admin/forms/{draft["formId"]}/versions/{draft["version"]}/publish", new JsonObject());
        return (string)draft["formId"]!;
    }

    private async Task<(int Status, JsonNode? Answer)> SubmitAsync(FormCase form, string formId)
    {
        var submission = new JsonObject { ["idempotencyKey"] = Guid.NewGuid().ToString(), ["values"] = form.Answers.DeepClone() };
        var photo = Encoding.ASCII.GetBytes("photo");
        using var parts = new MultipartFormDataContent();
        if (form.PhotoFor is { } field)
        {
            submission["attachments"] = new JsonArray(new JsonObject
            {
                ["clientAttachmentId"] = "photo-1",
                ["fieldId"] = field,
                ["partName"] = "photo-1",
                ["filename"] = "photo.jpg",
                ["contentType"] = "image/jpeg",
                ["sizeBytes"] = photo.Length
            });
            var part = new ByteArrayContent(photo);
            part.Headers.ContentType = new("image/jpeg");
            parts.Add(part, "photo-1", "photo.jpg");
        }

        parts.Add(new StringContent(submission.ToJsonString()), "submission");
        using var request = new HttpRequestMessage(HttpMethod.Post, string.Create(CultureInfo.InvariantCulture, $"/api/v1/forms/{formId}/submissions"));
        request.Content = parts;
        return await server.TrySendAsync(request);
    }
}
