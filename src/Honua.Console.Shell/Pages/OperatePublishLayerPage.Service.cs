using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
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

    private bool CreatesService => string.Equals(_serviceSelection, NewServiceSentinel, StringComparison.Ordinal);

    private OperateServiceDetail? ServiceUsingNewName => CreatesService ? _directory.Find(_serviceName) : null;

    private async Task LoadServicesAsync()
    {
        await _directory.ReadAsync(OperateData);
        _servicesRequested = true;
        SelectRequestedService();
    }

    // Read again just before the publish: another person or tab can create the service while this page is open.
    private async Task<string?> NewServiceProblemAsync(string serviceName)
    {
        await _directory.ReadAsync(OperateData, _lifetime.Token);
        if (_directory.IsRead && !_serviceRequestSettled && !string.IsNullOrWhiteSpace(RequestedService))
        {
            SelectRequestedService();
            return "The list of services has now been read. Check the service, then publish. Nothing was published.";
        }

        return _directory.NewServiceProblem(serviceName);
    }

    private void UseExistingService(OperateServiceDetail service) => ChooseService(service.Name);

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
        var match = _directory.Find(RequestedService);
        _serviceRequestSettled = match is not null || _directory.IsRead;
        if (match is null) _serviceNotice = ServiceNotSelected(RequestedService);
        else ChooseService(match.Name);
    }

    private string ServiceNotSelected(string service) => _directory.IsRead
        ? $"The service {service} is not in the list of services. Choose a service, or name a new one."
        : $"The services could not be read, so {service} is not selected. Try again to read them.";

    private void ChooseService(string selection)
    {
        _serviceSelection = selection;
        _serviceName = CreatesService ? string.Empty : selection;
        _serviceNotice = null;
        ClearResult();
    }
}
