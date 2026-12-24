using System.Net;
using System.Text;
using System.Text.Json;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Tests;

internal sealed class SecurityApiHandler(Guid fixedId) : HttpMessageHandler
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);
    private static readonly string[] AgentPermissions = ["ops:read", "ops:propose"];
    private static readonly string[] AllowedReferrers = ["https://maps.example.com"];
    private static readonly string[] OfficeRange = ["203.0.113.0/24"];

    private bool _oidcCreated;
    private AdminApiKeyResponse? _storedKey;

    public IReadOnlyList<AdminOAuthScopeResponse> DefinedScopes { get; init; } =
    [
        new() { Scope = "parcels:read", Description = "Read parcels", Permissions = ["read:parcels"] },
        new() { Scope = "parcels:write", Permissions = ["write:parcels"] },
    ];

    public IReadOnlyList<AdminOAuthClientResponse> RegisteredClients { get; init; } = [];

    public IReadOnlyList<AdminOidcProviderResponse> StoredProviders { get; init; } = [];

    public AdminIdentityProvidersResponse? ConfiguredProviders { get; init; } = new();

    public IReadOnlyList<AdminRlsPolicyResponse> StoredRlsPolicies { get; set; } = [];

    public IReadOnlyList<AdminFieldMaskPolicyResponse> StoredMasks { get; set; } = [];

    public bool RefusesPolicyReads { get; set; }

    public int Writes { get; private set; }

    public HttpMethod? LastRequestMethod { get; private set; }

    public string? LastRequestPath { get; private set; }

    public string? LastRequestBody { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        LastRequestMethod = request.Method;
        LastRequestPath = request.RequestUri!.AbsolutePath;
        LastRequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        if (request.Method != HttpMethod.Get) Writes++;
        var path = LastRequestPath;
        var method = request.Method;

        return path switch
        {
            _ when path.StartsWith("/api/v1/admin/api-keys", StringComparison.Ordinal) => ApiKeys(path, method),
            _ when path.StartsWith("/api/v1/admin/oidc/providers", StringComparison.Ordinal) => OidcProviders(path, method),
            "/api/v1/admin/identity/providers" => ConfiguredProviders is null ? new(HttpStatusCode.ServiceUnavailable) : Json(ConfiguredProviders),
            _ when path.StartsWith("/api/v1/admin/oauth-clients", StringComparison.Ordinal) => OAuthClients(method),
            _ when path.StartsWith("/api/v1/admin/oauth-scopes", StringComparison.Ordinal) => Json(DefinedScopes),
            _ when path.StartsWith("/api/v1/admin/roles", StringComparison.Ordinal) => Roles(),
            _ when path.StartsWith("/api/v1/admin/rls-policies", StringComparison.Ordinal) => RlsPolicies(method),
            _ when path.StartsWith("/api/v1/admin/field-mask-policies", StringComparison.Ordinal) => FieldMaskPolicies(method),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
    }

    private HttpResponseMessage ApiKeys(string path, HttpMethod method)
    {
        if (method == HttpMethod.Get)
        {
            return Json(_storedKey is null ? [] : new[] { _storedKey });
        }

        if (path.EndsWith("/restrictions", StringComparison.Ordinal))
        {
            return Json(_storedKey = FieldCopilotKey(["203.0.113.0/24", "198.51.100.0/24"]));
        }

        var secret = path.EndsWith("/rotate", StringComparison.Ordinal) ? "hn_live_rotated_secret" : "hn_live_created_secret";
        return Json(new AdminApiKeySecretResponse { ApiKey = _storedKey = FieldCopilotKey(OfficeRange), Key = secret });
    }

    private HttpResponseMessage OidcProviders(string path, HttpMethod method)
    {
        if (path.EndsWith("/test", StringComparison.Ordinal))
        {
            return Json(new AdminOidcProviderTestResponse
            {
                ProviderId = fixedId,
                IsReachable = true,
                Message = "Discovery document reachable.",
                TestedAt = DateTimeOffset.UtcNow,
            });
        }

        if (path.EndsWith("/revisions", StringComparison.Ordinal))
        {
            return Json(new[]
            {
                new AdminSettingsRevisionResponse { RevisionId = 2, Change = "updated", Generation = 2, ChangedAt = DateTimeOffset.UtcNow },
                new AdminSettingsRevisionResponse { RevisionId = 1, Change = "created", Generation = 1, ChangedAt = DateTimeOffset.UtcNow.AddMinutes(-5) },
            });
        }

        if (path.EndsWith("/undo", StringComparison.Ordinal))
        {
            return Json(new AdminSettingsRevisionResponse { RevisionId = 3, Change = "updated", Generation = 3, RestoredFrom = 1, ChangedAt = DateTimeOffset.UtcNow });
        }

        return OidcProviderCollection(method);
    }

    private HttpResponseMessage OidcProviderCollection(HttpMethod method)
    {
        if (method == HttpMethod.Delete)
        {
            _oidcCreated = false;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        if (method == HttpMethod.Get)
        {
            return Json(_oidcCreated ? [CorporateEntra()] : StoredProviders);
        }

        _oidcCreated = true;
        return Json(CorporateEntra());
    }

    private HttpResponseMessage OAuthClients(HttpMethod method)
    {
        if (method == HttpMethod.Delete)
        {
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        if (method == HttpMethod.Get)
        {
            return Json(RegisteredClients);
        }

        return Json(new AdminOAuthClientSecretResponse
        {
            Client = new AdminOAuthClientResponse
            {
                Id = fixedId,
                ClientId = "honua_cli_abc",
                ClientType = "confidential",
                Name = "Parcel sync",
                AllowedGrantTypes = ["client_credentials"],
                AllowedScopes = ["parcels:read"],
                Status = "active",
            },
            ClientSecret = "oauth-secret-once",
        });
    }

    private static HttpResponseMessage Roles() => Json(new[]
    {
        new AdminSecurityRoleSummary { RoleId = Guid.NewGuid(), Name = "admin" },
        new AdminSecurityRoleSummary { RoleId = Guid.NewGuid(), Name = "viewer" },
        new AdminSecurityRoleSummary { RoleId = Guid.NewGuid(), Name = "inspector" },
    });

    private HttpResponseMessage RlsPolicies(HttpMethod method)
    {
        if (method == HttpMethod.Delete) return new HttpResponseMessage(HttpStatusCode.NoContent);
        if (method == HttpMethod.Get) return RefusesPolicyReads ? new(HttpStatusCode.ServiceUnavailable) : Json(StoredRlsPolicies);
        return Json(new AdminRlsPolicyResponse
        {
            PolicyId = fixedId,
            Role = "inspector",
            Service = "*",
            Layer = "*",
            Attribute = "district_id",
            ClaimType = "region",
            Comparison = "equals",
        });
    }

    private HttpResponseMessage FieldMaskPolicies(HttpMethod method)
    {
        if (method == HttpMethod.Delete) return new HttpResponseMessage(HttpStatusCode.NoContent);
        if (method == HttpMethod.Get) return RefusesPolicyReads ? new(HttpStatusCode.ServiceUnavailable) : Json(StoredMasks);
        return Json(new AdminFieldMaskPolicyResponse
        {
            PolicyId = fixedId,
            Role = "viewer",
            Service = "*",
            Layer = "*",
            Attribute = "owner_ssn",
        });
    }

    private AdminOidcProviderResponse CorporateEntra() => new()
    {
        ProviderId = fixedId,
        Name = "Corporate Entra",
        ProviderType = "entra-id",
        Authority = "https://login.microsoftonline.com/tenant/v2.0",
        ClientId = "entra-client-123",
        Enabled = true,
        IsHealthy = true,
        CreatedAt = DateTimeOffset.UtcNow,
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    private AdminApiKeyResponse FieldCopilotKey(IReadOnlyList<string> allowedIpRanges) => new()
    {
        Id = fixedId,
        Name = "Field Copilot",
        KeyPrefix = "hn_live",
        Kind = "agent",
        Permissions = AgentPermissions,
        Status = "active",
        AllowedReferrers = AllowedReferrers,
        AllowedIpRanges = allowedIpRanges,
    };

    private static HttpResponseMessage Json<T>(T data) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new { success = true, data }, WebJson), Encoding.UTF8, "application/json")
    };
}
