using Honua.Console.Shell.Models;

namespace Honua.Console.IntegrationTests;

internal static class ReportEditorLoads
{
    public static StudioReportEditorLoad WithoutPanels(StudioReportPublicationView publication)
    {
        var editor = new StudioReportEditorState { Title = publication.ActiveTitle ?? string.Empty };
        editor.Adopt(publication);
        return new StudioReportEditorLoad(editor, publication, []);
    }
}
