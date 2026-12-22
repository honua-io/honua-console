using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

// Console-side projections of the honua-server Console metadata/RBAC surface (honua-server#1162), scoped
// to the authenticated Settings > Access screens (RBAC overview + team members). These are immutable view
// records the Access pages render; they carry no local RBAC state and never fabricate role/member data —
// when the server is unbound, the environment is missing, or a read is rejected, the surface renders a
// capability state instead (Console Patterns Charter section 11).

public sealed record RbacCapabilityState(
    string Surface,
    string State,
    string Contract,
    string Detail)
{
    public RbacBindingPresentation ToPresentation() => State switch
    {
        "Missing binding" => new("error", "Access (RBAC) API is not bound"),
        "Missing permission" => new("denied", "Permission required"),
        "Unavailable" or "Throttled" => new("error", "Temporarily unavailable") { CanRetry = true },
        "Unsupported" => new("missing", "Access (RBAC) API is not available"),
        _ => new("error", "Could not load access settings") { CanRetry = true }
    };
}

public sealed record RbacBindingPresentation(string Kind, string Title)
{
    public bool CanRetry { get; init; }
}

public sealed record RbacScopeView(
    string Level,
    string Label,
    string? Description);

public sealed record RbacPermissionView(
    string Key,
    string Label);

public sealed record RbacGrantView(
    string Permission,
    string Grant,
    string? Qualifier)
{
    public bool IsGranted => string.Equals(Grant, HonuaConsolePermissionGrants.Granted, StringComparison.Ordinal);

    public bool IsNotGranted =>
        string.IsNullOrEmpty(Grant)
        || string.Equals(Grant, HonuaConsolePermissionGrants.NotGranted, StringComparison.Ordinal);
}

public sealed record RbacRoleView(
    string Id,
    string Name,
    string? Description,
    bool IsCustom,
    IReadOnlyList<RbacGrantView> Grants)
{
    public RbacGrantView GrantFor(string permissionKey) =>
        Grants.FirstOrDefault(grant => string.Equals(grant.Permission, permissionKey, StringComparison.Ordinal))
        ?? new RbacGrantView(permissionKey, HonuaConsolePermissionGrants.NotGranted, null);
}

public sealed record RbacOverviewView(
    string EnvironmentId,
    string? EnvironmentName,
    IReadOnlyList<RbacScopeView> Scopes,
    IReadOnlyList<RbacPermissionView> Permissions,
    IReadOnlyList<RbacRoleView> Roles,
    int BuiltInRoleCount,
    int CustomRoleCount,
    int MembersAffected,
    bool CanManageRoles)
{
    public string DisplayEnvironment => string.IsNullOrWhiteSpace(EnvironmentName) ? EnvironmentId : EnvironmentName!;
}

public sealed record RbacOverviewLoad(
    RbacOverviewView? Overview,
    IReadOnlyList<RbacCapabilityState> CapabilityStates)
{
    public bool HasOverview => Overview is not null;
}

public sealed record TeamMemberView(
    string Id,
    string DisplayName,
    string? Identity,
    string? RoleId,
    string RoleName,
    bool IsCustomRole,
    string? Scope,
    string? LastActive,
    string? Source,
    string? PrincipalKind)
{
    public string Initials
    {
        get
        {
            if (string.Equals(PrincipalKind, "api-key", StringComparison.Ordinal))
            {
                return "API";
            }

            if (string.Equals(PrincipalKind, "group", StringComparison.Ordinal))
            {
                return "GRP";
            }

            var letters = DisplayName
                .Where(ch => char.IsLetterOrDigit(ch))
                .Take(2)
                .ToArray();
            return letters.Length == 0 ? "?" : new string(letters).ToUpperInvariant();
        }
    }
}

public sealed record TeamInvitationView(
    string Id,
    string Identity,
    string RoleName,
    bool IsCustomRole,
    string? Scope,
    string? Status);

public sealed record TeamMembershipView(
    string EnvironmentId,
    string? EnvironmentName,
    IReadOnlyList<TeamMemberView> Members,
    IReadOnlyList<TeamInvitationView> Invitations,
    int ActiveCount,
    int PendingCount,
    int DeactivatedCount,
    bool CanInvite)
{
    public string DisplayEnvironment => string.IsNullOrWhiteSpace(EnvironmentName) ? EnvironmentId : EnvironmentName!;
}

public sealed record TeamMembershipLoad(
    TeamMembershipView? Membership,
    IReadOnlyList<RbacCapabilityState> CapabilityStates)
{
    public bool HasMembership => Membership is not null;
}

public sealed record RbacAuditEntryView(
    long Id,
    string? Timestamp,
    string? Actor,
    string? Action,
    string? RoleId,
    string? Outcome);

public sealed record RbacAuditLoad(
    IReadOnlyList<RbacAuditEntryView> Entries,
    IReadOnlyList<RbacCapabilityState> CapabilityStates)
{
    public bool HasMoreEntries { get; init; }
    public bool HasEntries => Entries.Count > 0;
    public RbacCapabilityState? FirstIssue => CapabilityStates.FirstOrDefault();
}

public sealed record RbacRoleMutationResult(bool Succeeded, string? Error);

public static class RbacAccessMapper
{
    public static RbacOverviewView ToView(HonuaConsoleRbacOverview overview)
    {
        ArgumentNullException.ThrowIfNull(overview);

        return new RbacOverviewView(
            EnvironmentId: overview.EnvironmentId,
            EnvironmentName: overview.EnvironmentName,
            Scopes: (overview.Scopes ?? [])
                .Select(scope => new RbacScopeView(scope.Level, scope.Label, scope.Description))
                .ToArray(),
            Permissions: (overview.Permissions ?? [])
                .Select(permission => new RbacPermissionView(permission.Key, permission.Label))
                .ToArray(),
            Roles: (overview.Roles ?? [])
                .Select(role => new RbacRoleView(
                    role.Id,
                    role.Name,
                    role.Description,
                    role.IsCustom,
                    (role.Grants ?? [])
                        .Select(grant => new RbacGrantView(grant.Permission, grant.Grant, grant.Qualifier))
                        .ToArray()))
                .ToArray(),
            BuiltInRoleCount: overview.BuiltInRoleCount,
            CustomRoleCount: overview.CustomRoleCount,
            MembersAffected: overview.MembersAffected,
            CanManageRoles: overview.CanManageRoles);
    }

    public static TeamMembershipView ToView(HonuaConsoleTeamMembership membership)
    {
        ArgumentNullException.ThrowIfNull(membership);

        return new TeamMembershipView(
            EnvironmentId: membership.EnvironmentId,
            EnvironmentName: membership.EnvironmentName,
            Members: (membership.Members ?? [])
                .Select(member => new TeamMemberView(
                    member.Id,
                    member.DisplayName,
                    member.Identity,
                    member.RoleId,
                    member.RoleName,
                    member.IsCustomRole,
                    member.Scope,
                    member.LastActive,
                    member.Source,
                    member.PrincipalKind))
                .ToArray(),
            Invitations: (membership.Invitations ?? [])
                .Select(invitation => new TeamInvitationView(
                    invitation.Id,
                    invitation.Identity,
                    invitation.RoleName,
                    invitation.IsCustomRole,
                    invitation.Scope,
                    invitation.Status))
                .ToArray(),
            ActiveCount: membership.ActiveCount,
            PendingCount: membership.PendingCount,
            DeactivatedCount: membership.DeactivatedCount,
            CanInvite: membership.CanInvite);
    }
}
