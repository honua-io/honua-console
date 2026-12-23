using Microsoft.AspNetCore.Components;

namespace Honua.Console.Shell.Pages;

public partial class OperatePublishLayerPage
{
    [SupplyParameterFromQuery(Name = "service")]
    public string? RequestedService { get; set; }

    private string? _serviceRequest;
    private string? _serviceNotice;
    private bool _serviceRequestSettled;
    private bool _servicesRequested;
    private bool _servicesRead;

    private void ApplyServiceRequestChange()
    {
        if (string.Equals(_serviceRequest, RequestedService, StringComparison.Ordinal)) return;
        _serviceRequest = RequestedService;
        _serviceRequestSettled = false;
        ChooseService(NewServiceSentinel);
        SelectRequestedService();
    }

    // A request stays open while the services cannot be read, so that a retry can still select its service.
    private void SelectRequestedService()
    {
        if (!_servicesRequested || _serviceRequestSettled || string.IsNullOrWhiteSpace(RequestedService)) return;
        var match = _existingServices.FirstOrDefault(service =>
            string.Equals(service.Name, RequestedService, StringComparison.OrdinalIgnoreCase));
        _serviceRequestSettled = match is not null || _servicesRead;
        if (match is null) _serviceNotice = ServiceNotSelected(RequestedService);
        else ChooseService(match.Name);
    }

    private string ServiceNotSelected(string service) => _servicesRead
        ? $"The service {service} is not in the list of services. Choose a service, or name a new one."
        : $"The services could not be read, so {service} is not selected. Reload the page to try again.";

    private void ChooseService(string selection)
    {
        _serviceSelection = selection;
        _serviceName = string.Equals(selection, NewServiceSentinel, StringComparison.Ordinal) ? string.Empty : selection;
        _serviceNotice = null;
        ClearResult();
    }
}
