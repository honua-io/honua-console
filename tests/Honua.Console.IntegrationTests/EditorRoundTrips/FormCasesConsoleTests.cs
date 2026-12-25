using Honua.Console.Shell.Models;
using Honua.Console.Shell.Validation;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

public sealed class FormCasesConsoleTests
{
    [Theory]
    [MemberData(nameof(FormAndPublishCases.FormNames), MemberType = typeof(FormAndPublishCases))]
    public void BuilderAndPreview_GiveTheExpectedVerdict(string name)
    {
        var form = FormAndPublishCases.All.Forms.Single(item => item.Name == name);
        var state = form.Build();
        state.ServiceId = "assets";
        state.LayerId = 1;
        var answers = form.Answers.ToDictionary(answer => answer.Key, answer => answer.Value!.ToString());

        Assert.DoesNotContain(StudioFormValidator.Instance.Evaluate(state), error => error.IsBlocking);
        var problems = FormBuilderLogicEvaluator.ValidatePreviewSubmission(state.Fields, answers);

        Assert.True((problems.Count == 0 ? FormCase.Accepted : FormCase.Refused) == form.Expected.Verdict, string.Join("\n", problems));
    }
}
