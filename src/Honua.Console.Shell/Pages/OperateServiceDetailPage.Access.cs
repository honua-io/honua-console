using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Pages;

public partial class OperateServiceDetailPage
{
    private bool _savingAccess;
    private bool _reviewCurrentAccess;
    private ConsoleConfirmDialog? _accessConfirm;

    private bool HasAccessEdits =>
        _allowAnonymous != _settings.AllowAnonymous
        || _allowAnonymousWrite != _settings.AllowAnonymousWrite
        || !ReadRolesOnSave.SetEquals(_settings.AllowedRoles)
        || !WriteRolesOnSave.SetEquals(_settings.AllowedWriteRoles);

    // A role still in the text field is saved with the added ones.
    private HashSet<string> ReadRolesOnSave => WithTyped(SelectedReadRoles, _customReadRoleInput);

    private HashSet<string> WriteRolesOnSave => WithTyped(SelectedWriteRoles, _customWriteRoleInput);

    private static HashSet<string> WithTyped(HashSet<string> selected, string typed) =>
        new(selected.Concat(ParseRoles(typed)), selected.Comparer);

    private ServiceSettingsView EditedAccess => _settings with
    {
        HasAccessPolicy = true,
        AllowAnonymous = _allowAnonymous,
        AllowAnonymousWrite = _allowAnonymousWrite,
        AllowedRoles = Sorted(SelectedReadRoles),
        AllowedWriteRoles = Sorted(SelectedWriteRoles)
    };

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

        AddCustomReadRole();
        AddCustomWriteRole();
        var (command, edited, generation) = (AccessChanges(), EditedAccess, _serviceGeneration);
        _accessConfirm?.Open(
            $"Save the access policy of {ServiceName}?",
            () => SaveAccessAsync(command, edited, generation),
            ServiceReadAccess.OfSaving(edited),
            "Save access policy");
        return Task.CompletedTask;
    }

    private Task SaveAccessAsync(ServiceAccessPolicyCommand command, ServiceSettingsView edited, int generation)
    {
        if (_savingProtocols || _savingAccess || generation != _serviceGeneration)
        {
            return Task.CompletedTask;
        }

        _configResult = null;
        _reviewCurrentAccess = false;
        return Notifications.RunGuardedAsync(
            () => SendAccessAsync(command, edited, generation),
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
            await ReviewCurrentAccessAsync(result, command.ServiceName, generation);
        }
    }

    private async Task ReviewCurrentAccessAsync(ServiceConfigurationResult refusal, string serviceName, int generation)
    {
        var request = ++_settingsGeneration;
        var current = await ServiceConfig.GetSettingsAsync(serviceName);
        if (generation != _serviceGeneration || request != _settingsGeneration)
        {
            return;
        }

        if (!current.Bound)
        {
            _configResult = refusal with
            {
                Detail = $"{refusal.Detail} The current values could not be read. Your changes are still in the form; save again to retry."
            };
            return;
        }

        ApplySettings(current, expected: _settings);
        _reviewCurrentAccess = true;
    }
}
