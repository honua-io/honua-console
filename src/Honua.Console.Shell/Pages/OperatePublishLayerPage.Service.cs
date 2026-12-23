using Microsoft.AspNetCore.Components;

namespace Honua.Console.Shell.Pages;

public partial class OperatePublishLayerPage
{
    [SupplyParameterFromQuery(Name = "service")]
    public string? RequestedService { get; set; }

    private string? _appliedServiceRequest;
    private string? _serviceNotice;
    private bool _servicesRead;

    // Runs once per requested service, so reading the connections again keeps the service chosen since.
    private void SelectRequestedService()
    {
        if (!_servicesRead || string.Equals(_appliedServiceRequest, RequestedService, StringComparison.Ordinal)) return;
        _appliedServiceRequest = RequestedService;
        var match = _existingServices.FirstOrDefault(service =>
            string.Equals(service.Name, RequestedService, StringComparison.OrdinalIgnoreCase));
        ChooseService(match?.Name ?? NewServiceSentinel);
        _serviceNotice = match is null && !string.IsNullOrWhiteSpace(RequestedService)
            ? $"The service {RequestedService} is not in the list of services. Choose a service, or name a new one."
            : null;
    }

    private void ChooseService(string selection)
    {
        _serviceSelection = selection;
        _serviceName = string.Equals(selection, NewServiceSentinel, StringComparison.Ordinal) ? string.Empty : selection;
        _serviceNotice = null;
        ClearResult();
    }
}
