namespace Honua.Console.Contracts;

public partial interface IHonuaAdminOperateClient
{
    // ── OIDC / SSO Providers ─────────────────────────────────────────────────

    Task<HonuaAdminEndpointResult<AdminOidcProviderResponse[]>> ListOidcProviderConfigsAsync(
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<AdminOidcProviderResponse[]>.FromIssue(
                new("Unsupported", "OIDC providers", "OIDC provider management is unavailable.")));

    Task<HonuaAdminEndpointResult<AdminIdentityProvidersResponse>> ListIdentityProvidersAsync(
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<AdminIdentityProvidersResponse>.FromIssue(
                new("Unsupported", "Identity providers", "The server configuration's identity providers are unavailable.")));

    Task<HonuaAdminEndpointResult<AdminOidcProviderResponse>> CreateOidcProviderAsync(
        CreateAdminOidcProviderRequest request,
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<AdminOidcProviderResponse>.FromIssue(
                new("Unsupported", "OIDC providers", "OIDC provider creation is unavailable.")));

    Task<HonuaAdminEndpointResult<AdminOidcProviderResponse>> UpdateOidcProviderAsync(
        Guid providerId,
        UpdateAdminOidcProviderRequest request,
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<AdminOidcProviderResponse>.FromIssue(
                new("Unsupported", "OIDC providers", "OIDC provider updates are unavailable.")));

    Task<HonuaAdminEndpointResult<bool>> DeleteOidcProviderAsync(
        Guid providerId,
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<bool>.FromIssue(
                new("Unsupported", "OIDC providers", "OIDC provider deletion is unavailable.")));

    Task<HonuaAdminEndpointResult<AdminOidcProviderTestResponse>> TestOidcProviderAsync(
        Guid providerId,
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<AdminOidcProviderTestResponse>.FromIssue(
                new("Unsupported", "OIDC providers", "OIDC provider testing is unavailable.")));

    Task<HonuaAdminEndpointResult<AdminSettingsRevisionResponse[]>> ListOidcProviderRevisionsAsync(
        Guid providerId,
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<AdminSettingsRevisionResponse[]>.FromIssue(
                new("Unsupported", "OIDC providers", "OIDC provider revision history is unavailable.")));

    Task<HonuaAdminEndpointResult<AdminSettingsRevisionResponse>> UndoOidcProviderChangeAsync(
        Guid providerId,
        UndoAdminSettingsChangeRequest request,
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<AdminSettingsRevisionResponse>.FromIssue(
                new("Unsupported", "OIDC providers", "OIDC provider undo is unavailable.")));

    // ── OAuth2 Clients ───────────────────────────────────────────────────────

    Task<HonuaAdminEndpointResult<AdminOAuthClientResponse[]>> ListOAuthClientsAsync(
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<AdminOAuthClientResponse[]>.FromIssue(
                new("Unsupported", "OAuth2 clients", "OAuth2 client management is unavailable.")));

    Task<HonuaAdminEndpointResult<AdminOAuthScopeResponse[]>> ListOAuthScopesAsync(
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<AdminOAuthScopeResponse[]>.FromIssue(
                new("Unsupported", "OAuth2 scopes", "The OAuth2 scope catalogue is unavailable.")));

    Task<HonuaAdminEndpointResult<AdminOAuthClientSecretResponse>> CreateOAuthClientAsync(
        CreateAdminOAuthClientRequest request,
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<AdminOAuthClientSecretResponse>.FromIssue(
                new("Unsupported", "OAuth2 clients", "OAuth2 client registration is unavailable.")));

    Task<HonuaAdminEndpointResult<bool>> DeleteOAuthClientAsync(
        Guid clientId,
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<bool>.FromIssue(
                new("Unsupported", "OAuth2 clients", "OAuth2 client deletion is unavailable.")));

    // ── Row-Level Security (RLS) & Field-Mask Policies ───────────────────────

    Task<HonuaAdminEndpointResult<AdminRlsPolicyResponse[]>> ListRlsPoliciesAsync(
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<AdminRlsPolicyResponse[]>.FromIssue(
                new("Unsupported", "RLS policies", "Row-level security policy management is unavailable.")));

    Task<HonuaAdminEndpointResult<AdminRlsPolicyResponse>> CreateRlsPolicyAsync(
        CreateAdminRlsPolicyRequest request,
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<AdminRlsPolicyResponse>.FromIssue(
                new("Unsupported", "RLS policies", "Row-level security policy creation is unavailable.")));

    Task<HonuaAdminEndpointResult<bool>> DeleteRlsPolicyAsync(
        Guid policyId,
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<bool>.FromIssue(
                new("Unsupported", "RLS policies", "Row-level security policy deletion is unavailable.")));

    Task<HonuaAdminEndpointResult<AdminFieldMaskPolicyResponse[]>> ListFieldMaskPoliciesAsync(
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<AdminFieldMaskPolicyResponse[]>.FromIssue(
                new("Unsupported", "Field-mask policies", "Field-mask policy management is unavailable.")));

    Task<HonuaAdminEndpointResult<AdminFieldMaskPolicyResponse>> CreateFieldMaskPolicyAsync(
        CreateAdminFieldMaskPolicyRequest request,
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<AdminFieldMaskPolicyResponse>.FromIssue(
                new("Unsupported", "Field-mask policies", "Field-mask policy creation is unavailable.")));

    Task<HonuaAdminEndpointResult<bool>> DeleteFieldMaskPolicyAsync(
        Guid policyId,
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<bool>.FromIssue(
                new("Unsupported", "Field-mask policies", "Field-mask policy deletion is unavailable.")));

    Task<HonuaAdminEndpointResult<AdminSecurityRoleSummary[]>> ListSecurityRolesAsync(
        CancellationToken cancellationToken = default) => Task.FromResult(
            HonuaAdminEndpointResult<AdminSecurityRoleSummary[]>.FromIssue(
                new("Unsupported", "Roles", "Role listing is unavailable.")));
}

public sealed partial class HonuaAdminOperateHttpClient
{
    private const string IdentityProvidersPath = "/api/v1/admin/identity/providers";
    private const string OidcProvidersPath = "/api/v1/admin/oidc/providers";
    private const string OAuthClientsPath = "/api/v1/admin/oauth-clients";
    private const string OAuthScopesPath = "/api/v1/admin/oauth-scopes";
    private const string RlsPoliciesPath = "/api/v1/admin/rls-policies";
    private const string FieldMaskPoliciesPath = "/api/v1/admin/field-mask-policies";
    private const string SecurityRolesPath = "/api/v1/admin/roles";

    public Task<HonuaAdminEndpointResult<AdminOidcProviderResponse[]>> ListOidcProviderConfigsAsync(
        CancellationToken cancellationToken = default) =>
        GetEnvelopeAsync<AdminOidcProviderResponse[]>(
            OidcProvidersPath,
            "GET /api/v1/admin/oidc/providers",
            cancellationToken);

    public Task<HonuaAdminEndpointResult<AdminIdentityProvidersResponse>> ListIdentityProvidersAsync(
        CancellationToken cancellationToken = default) =>
        GetEnvelopeAsync<AdminIdentityProvidersResponse>(
            IdentityProvidersPath,
            "GET /api/v1/admin/identity/providers",
            cancellationToken);

    public Task<HonuaAdminEndpointResult<AdminOidcProviderResponse>> CreateOidcProviderAsync(
        CreateAdminOidcProviderRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendEnvelopeAsync<AdminOidcProviderResponse>(
            () => JsonRequest(HttpMethod.Post, OidcProvidersPath, request),
            "POST /api/v1/admin/oidc/providers",
            cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<AdminOidcProviderResponse>> UpdateOidcProviderAsync(
        Guid providerId,
        UpdateAdminOidcProviderRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendEnvelopeAsync<AdminOidcProviderResponse>(
            () => JsonRequest(HttpMethod.Put, $"{OidcProvidersPath}/{providerId:D}", request),
            "PUT /api/v1/admin/oidc/providers/{id}",
            cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<bool>> DeleteOidcProviderAsync(
        Guid providerId,
        CancellationToken cancellationToken = default) =>
        SendDeleteAsync(
            $"{OidcProvidersPath}/{providerId:D}",
            "DELETE /api/v1/admin/oidc/providers/{id}",
            cancellationToken);

    public Task<HonuaAdminEndpointResult<AdminOidcProviderTestResponse>> TestOidcProviderAsync(
        Guid providerId,
        CancellationToken cancellationToken = default) =>
        SendEnvelopeAsync<AdminOidcProviderTestResponse>(
            () => Request(HttpMethod.Post, $"{OidcProvidersPath}/{providerId:D}/test"),
            "POST /api/v1/admin/oidc/providers/{id}/test",
            cancellationToken);

    public Task<HonuaAdminEndpointResult<AdminSettingsRevisionResponse[]>> ListOidcProviderRevisionsAsync(
        Guid providerId,
        CancellationToken cancellationToken = default) =>
        GetEnvelopeAsync<AdminSettingsRevisionResponse[]>(
            $"{OidcProvidersPath}/{providerId:D}/revisions",
            "GET /api/v1/admin/oidc/providers/{id}/revisions",
            cancellationToken);

    public Task<HonuaAdminEndpointResult<AdminSettingsRevisionResponse>> UndoOidcProviderChangeAsync(
        Guid providerId,
        UndoAdminSettingsChangeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendEnvelopeAsync<AdminSettingsRevisionResponse>(
            () => JsonRequest(HttpMethod.Post, $"{OidcProvidersPath}/{providerId:D}/undo", request),
            "POST /api/v1/admin/oidc/providers/{id}/undo",
            cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<AdminOAuthClientResponse[]>> ListOAuthClientsAsync(
        CancellationToken cancellationToken = default) =>
        GetEnvelopeAsync<AdminOAuthClientResponse[]>(
            OAuthClientsPath,
            "GET /api/v1/admin/oauth-clients",
            cancellationToken);

    public Task<HonuaAdminEndpointResult<AdminOAuthScopeResponse[]>> ListOAuthScopesAsync(
        CancellationToken cancellationToken = default) =>
        GetEnvelopeAsync<AdminOAuthScopeResponse[]>(
            OAuthScopesPath,
            "GET /api/v1/admin/oauth-scopes",
            cancellationToken);

    public Task<HonuaAdminEndpointResult<AdminOAuthClientSecretResponse>> CreateOAuthClientAsync(
        CreateAdminOAuthClientRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendEnvelopeAsync<AdminOAuthClientSecretResponse>(
            () => JsonRequest(HttpMethod.Post, OAuthClientsPath, request),
            "POST /api/v1/admin/oauth-clients",
            cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<bool>> DeleteOAuthClientAsync(
        Guid clientId,
        CancellationToken cancellationToken = default) =>
        SendDeleteAsync(
            $"{OAuthClientsPath}/{clientId:D}",
            "DELETE /api/v1/admin/oauth-clients/{id}",
            cancellationToken);

    public Task<HonuaAdminEndpointResult<AdminRlsPolicyResponse[]>> ListRlsPoliciesAsync(
        CancellationToken cancellationToken = default) =>
        GetEnvelopeAsync<AdminRlsPolicyResponse[]>(
            RlsPoliciesPath,
            "GET /api/v1/admin/rls-policies",
            cancellationToken);

    public Task<HonuaAdminEndpointResult<AdminRlsPolicyResponse>> CreateRlsPolicyAsync(
        CreateAdminRlsPolicyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendEnvelopeAsync<AdminRlsPolicyResponse>(
            () => JsonRequest(HttpMethod.Post, RlsPoliciesPath, request),
            "POST /api/v1/admin/rls-policies",
            cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<bool>> DeleteRlsPolicyAsync(
        Guid policyId,
        CancellationToken cancellationToken = default) =>
        SendDeleteAsync(
            $"{RlsPoliciesPath}/{policyId:D}",
            "DELETE /api/v1/admin/rls-policies/{id}",
            cancellationToken);

    public Task<HonuaAdminEndpointResult<AdminFieldMaskPolicyResponse[]>> ListFieldMaskPoliciesAsync(
        CancellationToken cancellationToken = default) =>
        GetEnvelopeAsync<AdminFieldMaskPolicyResponse[]>(
            FieldMaskPoliciesPath,
            "GET /api/v1/admin/field-mask-policies",
            cancellationToken);

    public Task<HonuaAdminEndpointResult<AdminFieldMaskPolicyResponse>> CreateFieldMaskPolicyAsync(
        CreateAdminFieldMaskPolicyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendEnvelopeAsync<AdminFieldMaskPolicyResponse>(
            () => JsonRequest(HttpMethod.Post, FieldMaskPoliciesPath, request),
            "POST /api/v1/admin/field-mask-policies",
            cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<bool>> DeleteFieldMaskPolicyAsync(
        Guid policyId,
        CancellationToken cancellationToken = default) =>
        SendDeleteAsync(
            $"{FieldMaskPoliciesPath}/{policyId:D}",
            "DELETE /api/v1/admin/field-mask-policies/{id}",
            cancellationToken);

    public Task<HonuaAdminEndpointResult<AdminSecurityRoleSummary[]>> ListSecurityRolesAsync(
        CancellationToken cancellationToken = default) =>
        GetEnvelopeAsync<AdminSecurityRoleSummary[]>(
            SecurityRolesPath,
            "GET /api/v1/admin/roles",
            cancellationToken);

    private Task<HonuaAdminEndpointResult<bool>> SendDeleteAsync(
        string path,
        string contract,
        CancellationToken cancellationToken) =>
        _transport.SendAsync(
            new AdminEndpointCall<bool>(
                () => Request(HttpMethod.Delete, path),
                contract,
                new(
                    AdminFailureMappings.ServerMessageAndFieldErrors,
                    (_, _, _) => Task.FromResult(HonuaAdminEndpointResult<bool>.FromData(true)))),
            cancellationToken);
}
