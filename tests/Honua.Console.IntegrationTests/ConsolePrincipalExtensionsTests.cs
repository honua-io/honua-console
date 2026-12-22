using System.Security.Claims;
using Honua.Console.Web.Runtime;

namespace Honua.Console.IntegrationTests;

public sealed class ConsolePrincipalExtensionsTests
{
    [Fact]
    public void AccountIdReturnsNameIdentifierWhenPresent()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "name-id-123")],
            authenticationType: "test"));

        Assert.Equal("name-id-123", principal.AccountId());
    }

    [Fact]
    public void AccountIdFallsBackToSubWhenNameIdentifierIsAbsent()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", "oidc-subject-456")],
            authenticationType: "test"));

        Assert.Equal("oidc-subject-456", principal.AccountId());
    }

    [Fact]
    public void AccountIdPrefersNameIdentifierOverSub()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("sub", "oidc-subject-456"),
                new Claim(ClaimTypes.NameIdentifier, "name-id-123")
            ],
            authenticationType: "test"));

        Assert.Equal("name-id-123", principal.AccountId());
    }

    [Fact]
    public void AccountIdReturnsNullWhenNoAccountClaimIsPresent()
    {
        Assert.Null(new ClaimsPrincipal().AccountId());
        Assert.Null(new ClaimsPrincipal(new ClaimsIdentity()).AccountId());

        var unrelated = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, "operator"), new Claim(ClaimTypes.Role, "admin")],
            authenticationType: "test"));
        Assert.Null(unrelated.AccountId());
    }

    [Fact]
    public void AccountIdFindsClaimOnSecondaryIdentity()
    {
        var principal = new ClaimsPrincipal(
            [
                new ClaimsIdentity([new Claim(ClaimTypes.Name, "primary")], authenticationType: "primary"),
                new ClaimsIdentity([new Claim("sub", "secondary-sub")], authenticationType: "secondary")
            ]);

        Assert.Equal("secondary-sub", principal.AccountId());
    }

    [Fact]
    public void AccountIdDoesNotFallThroughFromEmptyNameIdentifier()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, string.Empty),
                new Claim("sub", "oidc-subject-456")
            ],
            authenticationType: "test"));

        Assert.Equal(string.Empty, principal.AccountId());
    }
}
