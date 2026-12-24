using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Pages;

public partial class OperateServiceDetailPage
{
    private bool _savingAccess;
    private bool _reviewCurrentAccess;
    private ConsoleConfirmDialog? _accessConfirm;

    private Task RequestSaveAccessAsync()
    {
        if (_savingProtocols || _savingAccess)
        {
            return Task.CompletedTask;
        }

        if (string.IsNullOrWhiteSpace(_settings.MetadataEtag))
        {
            _configResult = new ServiceConfigurationResult
            {
                State = "Not saved",
                Detail = "honua-server did not report the version of these settings, so a save could replace newer access values. Reload the page and try again."
            };
            return Task.CompletedTask;
        }

        if (_allowAnonymousWrite && !_settings.AllowAnonymousWrite && _accessConfirm is not null)
        {
            _accessConfirm.Open(
                "Allow anonymous write access?",
                SaveAccessAsync,
                body: $"Unauthenticated visitors will be able to add, modify, or delete features in {ServiceName}. Confirm only if this service is intentionally open for public writes.",
                confirmLabel: "Allow anonymous write",
                cancelLabel: "Cancel");
            return Task.CompletedTask;
        }

        return SaveAccessAsync();
    }

    private Task SaveAccessAsync()
    {
        if (_savingProtocols || _savingAccess)
        {
            return Task.CompletedTask;
        }

        var generation = _serviceGeneration;
        var command = AccessChanges();
        var saved = _settings with
        {
            AllowAnonymous = _allowAnonymous,
            AllowAnonymousWrite = _allowAnonymousWrite,
            AllowedRoles = Sorted(SelectedReadRoles),
            AllowedWriteRoles = Sorted(SelectedWriteRoles)
        };
        _configResult = null;
        _reviewCurrentAccess = false;
        return Notifications.RunGuardedAsync(
            () => SendAccessAsync(command, saved, generation),
            setBusy: busy =>
            {
                if (generation == _serviceGeneration)
                {
                    _savingAccess = busy;
                    StateHasChanged();
                }
            },
            failureMessage: "Couldn't save access policy");
    }

    // The first save on a service without a policy creates one, so it states every value.
    private ServiceAccessPolicyCommand AccessChanges()
    {
        var creates = !_settings.HasAccessPolicy;
        return new ServiceAccessPolicyCommand
        {
            ServiceName = ServiceName,
            ExpectedMetadataEtag = _settings.MetadataEtag,
            AllowAnonymous = creates || _allowAnonymous != _settings.AllowAnonymous ? _allowAnonymous : null,
            AllowAnonymousWrite = creates || _allowAnonymousWrite != _settings.AllowAnonymousWrite ? _allowAnonymousWrite : null,
            AllowedRoles = creates || !SelectedReadRoles.SetEquals(_settings.AllowedRoles) ? Sorted(SelectedReadRoles) : null,
            AllowedWriteRoles = creates || !SelectedWriteRoles.SetEquals(_settings.AllowedWriteRoles) ? Sorted(SelectedWriteRoles) : null
        };
    }

    private static string[] Sorted(HashSet<string> roles) => roles.OrderBy(role => role, StringComparer.OrdinalIgnoreCase).ToArray();

    private async Task SendAccessAsync(ServiceAccessPolicyCommand command, ServiceSettingsView saved, int generation)
    {
        var result = await ServiceConfig.UpdateAccessPolicyAsync(command);
        if (generation != _serviceGeneration)
        {
            return;
        }

        _configResult = result;
        if (result.Succeeded)
        {
            await LoadSettingsAsync(command.ServiceName, generation, saved);
        }
        else if (result.ChangedSinceRead)
        {
            await ReviewCurrentAccessAsync(command.ServiceName, generation);
        }
    }

    private async Task ReviewCurrentAccessAsync(string serviceName, int generation)
    {
        var request = ++_settingsGeneration;
        var current = await ServiceConfig.GetSettingsAsync(serviceName);
        if (generation != _serviceGeneration || request != _settingsGeneration || !current.Bound)
        {
            return;
        }

        CarryEdits(_selectedProtocols, _settings.EnabledProtocols, current.EnabledProtocols);
        CarryEdits(SelectedReadRoles, _settings.AllowedRoles, current.AllowedRoles);
        CarryEdits(SelectedWriteRoles, _settings.AllowedWriteRoles, current.AllowedWriteRoles);
        ApplySettings(current, expected: _settings);
        _reviewCurrentAccess = true;
    }

    // Repeats on the current values what the operator added to and removed from the ones first read.
    private static void CarryEdits(HashSet<string> selection, IReadOnlyList<string> read, IReadOnlyList<string> current)
    {
        var added = selection.Except(read, selection.Comparer).ToArray();
        var removed = read.Except(selection, selection.Comparer).ToArray();
        selection.Clear();
        selection.UnionWith(current);
        selection.UnionWith(added);
        selection.ExceptWith(removed);
    }
}
