using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Tests;

public sealed class ServiceReadAccessWarningTests
{
    private static readonly string[] ExistingRoles = ["gis-editors", "viewers"];

    [Fact]
    public void NoRoleListOrAnonymousReadNeedsNoWarning()
    {
        Assert.Null(ServiceReadAccessWarning.Describe(false, [], ExistingRoles));
        Assert.Null(ServiceReadAccessWarning.Describe(true, ["gis-editors"], ExistingRoles));
    }

    [Fact]
    public void ARoleListNamesWhoKeepsReadAccess()
    {
        var warning = ServiceReadAccessWarning.Describe(false, ["viewers", "gis-editors"], ExistingRoles);

        Assert.Equal("Only administrators and users with gis-editors, viewers will be able to read this service. Other signed-in users lose access when you save.", warning);
    }

    [Fact]
    public void RolesThatDoNotExistLeaveOnlyAdministrators()
    {
        var warning = ServiceReadAccessWarning.Describe(false, ["gis-editor"], ExistingRoles);

        Assert.Equal("None of these roles exists in this environment, so only administrators will be able to read this service.", warning);
    }
}
