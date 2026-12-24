using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Tests;

public sealed class ServiceReadAccessWarningTests
{
    private static readonly string[] ExistingRoles = ["gis-editors", "viewers"];

    [Fact]
    public void NoRoleListNeedsNoWarning() =>
        Assert.Null(ServiceReadAccessWarning.Describe([], ExistingRoles));

    [Fact]
    public void ARoleListIsNamed()
    {
        var warning = ServiceReadAccessWarning.Describe(["viewers", "gis-editors"], ExistingRoles);

        Assert.Equal("Read roles: gis-editors, viewers.", warning);
    }

    [Fact]
    public void RolesThatDoNotExistDependOnTheIdentityProvider()
    {
        var warning = ServiceReadAccessWarning.Describe(["gis-editor"], ExistingRoles);

        Assert.Equal("Read roles: gis-editor. None of these roles exists in Honua. Check that your identity provider sends one of them.", warning);
    }
}
