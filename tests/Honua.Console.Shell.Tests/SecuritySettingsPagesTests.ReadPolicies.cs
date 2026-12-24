using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Pages;

namespace Honua.Console.Shell.Tests;

public sealed partial class SecuritySettingsPagesTests
{
    [Fact]
    public void AreaGeometryAsksForTheFormatTheServerReads()
    {
        using var page = new SecurityPage<OperateDataSecurityPage>(new(Guid.NewGuid()));
        var area = page.View.Find("[data-rls-area-geometry]");

        Assert.Contains("GeoJSON Polygon or MultiPolygon", area.ParentElement!.TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("WKT", area.ParentElement.TextContent, StringComparison.Ordinal);
        using var example = JsonDocument.Parse(area.GetAttribute("placeholder")!);
        Assert.Equal("Polygon", example.RootElement.GetProperty("type").GetString());
    }

    [Theory]
    [InlineData("[data-rls-form]")]
    [InlineData("[data-mask-form]")]
    public void NoPolicyIsAddedWhileTheCurrentOnesCannotBeRead(string form)
    {
        using var page = new SecurityPage<OperateDataSecurityPage>(new(Guid.NewGuid()));
        FillRowPolicy(page, "*");
        if (form == "[data-mask-form]") FillFieldMask(page);
        page.Server.RefusesPolicyReads = true;

        page.View.Find(form).Submit();

        Assert.Equal(0, page.Server.Writes);
        Assert.Contains("nothing was changed", page.View.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("rls")]
    [InlineData("mask")]
    public void NoPolicyIsDeletedWhileTheCurrentOnesCannotBeRead(string kind)
    {
        var (row, mask) = (RowPolicy("viewer", "roads"), Mask("viewer", "roads", "owner_ssn"));
        using var page = new SecurityPage<OperateDataSecurityPage>(new(Guid.NewGuid()) { StoredRlsPolicies = [row], StoredMasks = [mask] });
        page.Click($"[data-datasec-tab='{(kind == "rls" ? "rls" : "masks")}']");
        page.Server.RefusesPolicyReads = true;

        page.Click($"[data-{kind}-delete='{(kind == "rls" ? row.PolicyId : mask.PolicyId)}']");

        Assert.Equal(0, page.Server.Writes);
        Assert.Empty(page.View.FindAll("[data-console-confirm]"));
        Assert.Contains("nothing was changed", page.View.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("rls", "Other row policies that can apply to the same layers: none.")]
    [InlineData("mask", "Other field masks that can apply to the same layers: none.")]
    public void TheFirstPolicyOfAKindDoesNotDenyPoliciesOfTheOtherKind(string kind, string expected)
    {
        using var page = new SecurityPage<OperateDataSecurityPage>(new(Guid.NewGuid())
        {
            StoredRlsPolicies = kind == "rls" ? [] : [RowPolicy("viewer", "parcels")],
            StoredMasks = kind == "rls" ? [Mask("viewer", "parcels", "phone")] : [],
        });
        if (kind == "rls") FillRowPolicy(page, "parcels");
        else FillFieldMask(page);

        page.View.Find($"[data-{kind}-form]").Submit();

        Assert.Contains(expected, page.View.Find("[data-console-confirm]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ARowPolicyIsConfirmedWithEveryValueThatIsSent()
    {
        const string area = """{"type":"Polygon","coordinates":[[[0,0],[1,0],[1,1],[0,0]]]}""";
        using var page = new SecurityPage<OperateDataSecurityPage>(new(Guid.NewGuid()));
        FillRowPolicy(page, "parcels");
        page.View.Find("[data-rls-claim]").Change("region");
        page.View.Find("[data-rls-comparison]").Change("equals");
        page.View.Find("[data-rls-filter-expression]").Change("status = 'active'");
        page.View.Find("[data-rls-area-geometry]").Change(area);
        page.View.Find("[data-rls-description]").Change("Field crews");

        page.View.Find("[data-rls-form]").Submit();

        Assert.Equal("Add a row policy for inspector on parcels/*?", page.View.Find(".console-confirm-title").TextContent);
        Assert.StartsWith(
            $"Attribute / column: district_id\nIdentity claim type: region\nComparison: equals\nAdditional filter expression: status = 'active'\nArea geometry: {area}\nDescription: Field crews\n\n",
            page.View.Find(".console-confirm-body").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void AFieldMaskIsConfirmedWithEveryValueThatIsSent()
    {
        using var page = new SecurityPage<OperateDataSecurityPage>(new(Guid.NewGuid()));
        FillFieldMask(page);
        page.View.Find("[data-mask-description]").Change("Field crews");

        page.View.Find("[data-mask-form]").Submit();

        Assert.Equal("Add a mask on phone for inspector on parcels/*?", page.View.Find(".console-confirm-title").TextContent);
        Assert.StartsWith("Description: Field crews\n\n", page.View.Find(".console-confirm-body").TextContent, StringComparison.Ordinal);
        page.Click("[data-console-confirm-accept]");
        page.View.WaitForAssertion(() => Assert.Equal(1, page.Server.Writes));
        using var body = JsonDocument.Parse(page.Server.LastRequestBody!);
        Assert.Equal(
            ["parcels", "*", "inspector", "phone", "Field crews"],
            new[] { "service", "layer", "role", "attribute", "description" }.Select(name => body.RootElement.GetProperty(name).GetString()));
    }

    [Theory]
    [InlineData("rls", "add", "rows they could not read before")]
    [InlineData("rls", "delete", "rows they could not read before")]
    [InlineData("mask", "add", "show fields to some callers")]
    [InlineData("mask", "delete", "show fields to some callers")]
    public void AnyChangeToAReadPolicyStatesTheRuleAndTheStoredPoliciesFirst(string kind, string change, string rule)
    {
        var (row, mask) = (RowPolicy("viewer", "roads"), Mask("viewer", "roads", "owner_ssn"));
        using var page = new SecurityPage<OperateDataSecurityPage>(new(Guid.NewGuid()) { StoredRlsPolicies = [row], StoredMasks = [mask] });
        if (kind == "rls") FillRowPolicy(page, "parcels");
        else FillFieldMask(page);
        Assert.Contains(rule, page.View.Find($"[data-{kind}-rule]").TextContent, StringComparison.Ordinal);
        page.Server.StoredRlsPolicies = [row, RowPolicy("admin", "*")];
        page.Server.StoredMasks = [mask, Mask("admin", "*", "phone")];

        if (change == "add") page.View.Find($"[data-{kind}-form]").Submit();
        else page.Click($"[data-{kind}-delete='{(kind == "rls" ? row.PolicyId : mask.PolicyId)}']");

        Assert.Equal(0, page.Server.Writes);
        var confirmation = page.View.Find("[data-console-confirm]").TextContent;
        Assert.Contains(rule, confirmation, StringComparison.Ordinal);
        Assert.Contains("Check the result for each role that reads the layer.", confirmation, StringComparison.Ordinal);
        Assert.Contains($"same layers: {(change == "add" ? "viewer on roads/*" : "admin on */*")}", confirmation, StringComparison.Ordinal);
        Assert.Contains("admin on */*", confirmation, StringComparison.Ordinal);
        page.Click("[data-console-confirm-accept]");
        page.View.WaitForAssertion(() => Assert.Equal(1, page.Server.Writes));
    }

    private static void FillFieldMask(SecurityPage<OperateDataSecurityPage> page)
    {
        page.Click("[data-datasec-tab='masks']");
        page.View.Find("[data-mask-role]").Change("inspector");
        page.View.Find("[data-mask-service]").Change("__custom__");
        page.View.Find("[data-mask-service-custom]").Change("parcels");
        page.View.Find("[data-mask-attribute]").Change("phone");
    }

    private static void FillRowPolicy(SecurityPage<OperateDataSecurityPage> page, string service)
    {
        page.View.Find("[data-rls-role]").Change("inspector");
        page.View.Find("[data-rls-service]").Change("__custom__");
        page.View.Find("[data-rls-service-custom]").Change(service);
        page.View.Find("[data-rls-attribute]").Change("district_id");
    }

    private static AdminRlsPolicyResponse RowPolicy(string role, string service) => new()
    {
        PolicyId = Guid.NewGuid(),
        Role = role,
        Service = service,
        Layer = "*",
        Attribute = "district_id",
        ClaimType = "region",
        Comparison = "in",
    };

    private static AdminFieldMaskPolicyResponse Mask(string role, string service, string field) => new()
    {
        PolicyId = Guid.NewGuid(),
        Role = role,
        Service = service,
        Layer = "*",
        Attribute = field,
    };
}
