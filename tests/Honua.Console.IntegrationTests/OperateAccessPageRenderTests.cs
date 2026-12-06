using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class OperateAccessPageRenderTests
{
    private static readonly RbacCapabilityState MissingBinding = new(
        "Access (RBAC)",
        "Missing binding",
        "Honua:Server:BaseUrl",
        "Configure Honua:Server:BaseUrl so the Access surface can bind the Console metadata/RBAC API.");

    [Fact]
    public void RolesOverview_WhenBindingMissing_RendersNotBoundSurface()
    {
        var data = new FakeRbacDataSource { OverviewLoad = new RbacOverviewLoad(null, [MissingBinding]) };

        var page = RenderRoles(data);

        page.WaitForAssertion(
            () => Assert.Contains("Access (RBAC) API is not bound", page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        Assert.DoesNotContain("data-rbac-matrix", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("(contract:", page.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Missing permission", "Permission required")]
    [InlineData("Unsupported", "Access (RBAC) API is not available")]
    public void RolesAndMembers_NonRetryableFailures_RenderAccurateTitleWithoutRetry(
        string state,
        string expectedTitle)
    {
        var issue = new RbacCapabilityState("Access (RBAC)", state, "GET /api/v1/console/access/current/roles", "Operator-friendly detail.");
        var data = new FakeRbacDataSource
        {
            OverviewLoad = new RbacOverviewLoad(null, [issue]),
            MembershipLoad = new TeamMembershipLoad(null, [issue])
        };

        var roles = RenderRoles(data);
        roles.WaitForAssertion(() => Assert.Contains(expectedTitle, roles.Find("h2").TextContent, StringComparison.Ordinal));
        Assert.DoesNotContain("Access (RBAC) API is not bound", roles.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("(contract:", roles.Markup, StringComparison.Ordinal);
        Assert.Empty(roles.FindAll("[data-rbac-retry]"));

        var members = RenderMembers(data);
        members.WaitForAssertion(() => Assert.Contains(expectedTitle, members.Find("h2").TextContent, StringComparison.Ordinal));
        Assert.DoesNotContain("Access (RBAC) API is not bound", members.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("(contract:", members.Markup, StringComparison.Ordinal);
        Assert.Empty(members.FindAll("[data-rbac-retry]"));
    }

    [Theory]
    [InlineData("Unavailable")]
    [InlineData("Throttled")]
    public void RolesAndMembers_TransientFailures_RenderTemporaryUnavailableWithRetry(string state)
    {
        var issue = new RbacCapabilityState("Access (RBAC)", state, "GET /api/v1/console/access/current/roles", "Operator-friendly detail.");
        var data = new FakeRbacDataSource
        {
            OverviewLoad = new RbacOverviewLoad(null, [issue]),
            MembershipLoad = new TeamMembershipLoad(null, [issue])
        };

        var roles = RenderRoles(data);
        roles.WaitForAssertion(() => Assert.Contains("Temporarily unavailable", roles.Find("h2").TextContent, StringComparison.Ordinal));
        Assert.DoesNotContain("Access (RBAC) API is not bound", roles.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("(contract:", roles.Markup, StringComparison.Ordinal);
        Assert.Single(roles.FindAll("[data-rbac-retry]"));

        var members = RenderMembers(data);
        members.WaitForAssertion(() => Assert.Contains("Temporarily unavailable", members.Find("h2").TextContent, StringComparison.Ordinal));
        Assert.DoesNotContain("Access (RBAC) API is not bound", members.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("(contract:", members.Markup, StringComparison.Ordinal);
        Assert.Single(members.FindAll("[data-rbac-retry]"));
    }

    [Fact]
    public void RolesOverview_Loaded_RendersScopeStripMatrixAndLegend()
    {
        var data = new FakeRbacDataSource { OverviewLoad = new RbacOverviewLoad(SampleOverview(), []) };

        var page = RenderRoles(data);

        page.WaitForAssertion(
            () => Assert.Contains("data-rbac-matrix", page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));

        Assert.Empty(page.FindAll("[data-rbac-scope-filter]"));

        // Canonical four-level scope hierarchy strip.
        Assert.Contains("data-rbac-scope-strip", page.Markup, StringComparison.Ordinal);
        foreach (var level in new[] { "environment", "content", "layer", "dataset-field" })
        {
            Assert.Contains($"data-rbac-scope=\"{level}\"", page.Markup, StringComparison.Ordinal);
        }

        // Permission columns and role rows.
        Assert.Contains("data-rbac-permission=\"publish\"", page.Markup, StringComparison.Ordinal);
        Assert.Contains("data-rbac-role=\"publisher\"", page.Markup, StringComparison.Ordinal);
        Assert.Contains("data-rbac-role=\"gis-team\"", page.Markup, StringComparison.Ordinal);

        // The matrix legend distinguishes the four grant kinds.
        Assert.Contains("data-rbac-grant=\"granted\"", page.Markup, StringComparison.Ordinal);
        Assert.Contains("data-rbac-grant=\"env-scoped\"", page.Markup, StringComparison.Ordinal);
        Assert.Contains("data-rbac-grant=\"scoped\"", page.Markup, StringComparison.Ordinal);
        Assert.Contains("data-rbac-grant=\"not-granted\"", page.Markup, StringComparison.Ordinal);
        Assert.Contains("data-rbac-legend", page.Markup, StringComparison.Ordinal);

        // Counts strip.
        Assert.Contains("8 built-in roles", page.Markup, StringComparison.Ordinal);
        Assert.Contains("2 custom", page.Markup, StringComparison.Ordinal);
        Assert.Contains("14 users affected", page.Markup, StringComparison.Ordinal);

        // Role authoring + audit are now bound to the server contract (#1162): '+ Custom role' is enabled
        // when the caller may manage roles (SampleOverview sets CanManageRoles true), and 'Roles audit' is
        // enabled once the overview loads.
        var customRole = page.Find("[data-rbac-custom-role]");
        Assert.False(customRole.HasAttribute("disabled"));
        Assert.NotNull(page.Find("[data-rbac-audit]"));
    }

    [Fact]
    public void RolesOverview_CustomRoleAndAudit_EnabledWhenCallerCanManageRoles()
    {
        // With the manage-roles permission, both actions are enabled and wired to the server authoring/audit
        // contract — no longer a read-only projection.
        var canManage = new FakeRbacDataSource
        {
            OverviewLoad = new RbacOverviewLoad(SampleOverview() with { CanManageRoles = true }, [])
        };

        var page = RenderRoles(canManage);

        page.WaitForAssertion(
            () => Assert.NotNull(page.Find("[data-rbac-custom-role]")),
            TimeSpan.FromSeconds(5));
        Assert.False(page.Find("[data-rbac-custom-role]").HasAttribute("disabled"));
        Assert.False(page.Find("[data-rbac-audit]").HasAttribute("disabled"));

        // When the server does not offer role authoring, '+ Custom role' is disabled with the reason.
        var cannotManage = new FakeRbacDataSource
        {
            OverviewLoad = new RbacOverviewLoad(SampleOverview() with { CanManageRoles = false }, [])
        };

        var page2 = RenderRoles(cannotManage);

        page2.WaitForAssertion(
            () => Assert.NotNull(page2.Find("[data-rbac-custom-role]")),
            TimeSpan.FromSeconds(5));
        Assert.True(page2.Find("[data-rbac-custom-role]").HasAttribute("disabled"));
        Assert.Contains("identity-provider groups", page2.Find("[data-rbac-custom-role]").GetAttribute("title"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RoleAudit_UsesNamedFocusableScrollRegion(bool enabled)
    {
        var data = new FakeRbacDataSource
        {
            OverviewLoad = new RbacOverviewLoad(SampleOverview(), []),
            AuditLoad = new RbacAuditLoad([
                new RbacAuditEntryView(1, "2026-11-16T22:00:00Z", "fixture-operator", "role.created", "synthetic-role", "success")
            ], [])
        };
        var page = RenderRoles(data, new ConsoleV4Options { Enabled = enabled });
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-rbac-audit]")));

        page.Find("[data-rbac-audit]").Click();

        page.WaitForAssertion(() =>
        {
            var region = page.Find("[data-rbac-audit-panel] [role='region']");
            Assert.Equal("Role change audit", region.GetAttribute("aria-label"));
            Assert.Equal("0", region.GetAttribute("tabindex"));
            Assert.Contains("console-table-wrap", region.ClassList);
            Assert.Contains("fixture-operator", region.QuerySelector("[data-rbac-audit-table]")!.TextContent, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Members_WhenBindingMissing_RendersNotBoundSurface()
    {
        var data = new FakeRbacDataSource { MembershipLoad = new TeamMembershipLoad(null, [MissingBinding]) };

        var page = RenderMembers(data);

        page.WaitForAssertion(
            () => Assert.Contains("Access (RBAC) API is not bound", page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        Assert.DoesNotContain("data-rbac-members-table", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Members_EmptyRoster_ShowsIdentityProviderGuidanceInsteadOfEmptyTable()
    {
        var empty = SampleMembership() with { Members = [], Invitations = [] };
        var data = new FakeRbacDataSource
        {
            MembershipLoad = new TeamMembershipLoad(empty, []),
            OverviewLoad = new RbacOverviewLoad(SampleOverview(), [])
        };

        var page = RenderMembers(data);

        page.WaitForAssertion(
            () => Assert.NotNull(page.Find("[data-rbac-members-identity-provider]")),
            TimeSpan.FromSeconds(5));
        Assert.Contains("managed in your identity provider", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("data-rbac-members-table", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Members_Loaded_RendersRosterCountsAndPendingInvitations()
    {
        var data = new FakeRbacDataSource
        {
            MembershipLoad = new TeamMembershipLoad(SampleMembership(), []),
            OverviewLoad = new RbacOverviewLoad(SampleOverview(), [])
        };

        var page = RenderMembers(data);

        page.WaitForAssertion(
            () => Assert.Contains("data-rbac-members-table", page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));

        Assert.Contains("Public Works", page.Markup, StringComparison.Ordinal);
        Assert.Contains("14 active · 2 pending · 1 deactivated", page.Markup, StringComparison.Ordinal);
        Assert.Contains("data-rbac-member=\"jamie\"", page.Markup, StringComparison.Ordinal);
        // Custom-role members are badged distinctly.
        Assert.Contains("data-rbac-member-role=\"custom\"", page.Markup, StringComparison.Ordinal);
        // Pending invitations block.
        Assert.Contains("data-rbac-invitations", page.Markup, StringComparison.Ordinal);
        Assert.Contains("Pending invitations · 2", page.Markup, StringComparison.Ordinal);
        Assert.Contains("data-rbac-invitation=\"inv-1\"", page.Markup, StringComparison.Ordinal);
        // The invite drawer is not open until the action is invoked.
        Assert.DoesNotContain("data-rbac-invite-drawer", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Members_OpenInvite_RendersScopedDrawerWithGrantsPreview()
    {
        var data = new FakeRbacDataSource
        {
            MembershipLoad = new TeamMembershipLoad(SampleMembership(), []),
            OverviewLoad = new RbacOverviewLoad(SampleOverview(), [])
        };

        var page = RenderMembers(data);

        page.WaitForAssertion(
            () => Assert.NotNull(page.Find("[data-rbac-invite-open]")),
            TimeSpan.FromSeconds(5));

        page.Find("[data-rbac-invite-open]").Click();

        page.WaitForAssertion(
            () => Assert.Contains("data-rbac-invite-drawer", page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));

        // The drawer carries the Identity / Role / Scope / Limits groups and the "what this grants" preview.
        Assert.Contains("data-rbac-invite-group=\"identity\"", page.Markup, StringComparison.Ordinal);
        Assert.Contains("data-rbac-invite-group=\"role\"", page.Markup, StringComparison.Ordinal);
        Assert.Contains("data-rbac-invite-group=\"scope\"", page.Markup, StringComparison.Ordinal);
        Assert.Contains("data-rbac-invite-group=\"limits\"", page.Markup, StringComparison.Ordinal);
        Assert.Contains("data-rbac-invite-grants", page.Markup, StringComparison.Ordinal);
        Assert.Contains("data-rbac-invite-callout", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Members_OpenInvite_ActivatesFocusTrapAndDismissesOnEscape()
    {
        var data = new FakeRbacDataSource
        {
            MembershipLoad = new TeamMembershipLoad(SampleMembership(), []),
            OverviewLoad = new RbacOverviewLoad(SampleOverview(), [])
        };
        using var ctx = new Bunit.BunitContext();
        var overlayModule = ctx.JSInterop.SetupModule(Honua.Console.Shell.Components.ConsoleOverlayFocusTrap.ModulePath);
        overlayModule.SetupVoid("activate", _ => true);
        overlayModule.SetupVoid("deactivate", _ => true);
        ctx.Services.AddSingleton(new ConsoleV4Options());
        ctx.Services.AddSingleton<IRbacAccessDataSource>(data);

        var page = ctx.Render<OperateAccessMembersPage>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-rbac-invite-open]")), TimeSpan.FromSeconds(5));
        page.Find("[data-rbac-invite-open]").Click();

        var drawer = page.Find("[data-rbac-invite-drawer]");
        Assert.Equal("dialog", drawer.GetAttribute("role"));
        Assert.Single(overlayModule.Invocations, invocation => invocation.Identifier == "activate");

        drawer.KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });

        Assert.Empty(page.FindAll("[data-rbac-invite-drawer]"));
        Assert.Single(overlayModule.Invocations, invocation => invocation.Identifier == "deactivate");
    }

    [Fact]
    public void Members_OpenInvite_SendIsHonestlyDisabled_ButClientValidationStillSurfaces()
    {
        var data = new FakeRbacDataSource
        {
            MembershipLoad = new TeamMembershipLoad(SampleMembership(), []),
            OverviewLoad = new RbacOverviewLoad(SampleOverview(), [])
        };

        var page = RenderMembers(data);

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-rbac-invite-open]")), TimeSpan.FromSeconds(5));
        page.Find("[data-rbac-invite-open]").Click();
        page.WaitForAssertion(
            () => Assert.NotNull(page.Find("[data-rbac-invite-send]")),
            TimeSpan.FromSeconds(5));

        // Membership/invitations are a READ-ONLY projection of the server RBAC contract — there is no
        // invite-send mutation surface — so Send is honestly disabled (never a clickable no-op) regardless
        // of client-side validity. (Charter §11.)
        Assert.True(page.Find("[data-rbac-invite-send]").HasAttribute("disabled"));

        // Provide a valid email + the default dev scope: Send stays disabled (no server contract) but the
        // drawer remains a live scoped-invite preview, so its client-side CIDR validation still surfaces.
        page.Find("input[placeholder='name@example.gov']").Change("r.kim@example.gov");
        Assert.True(page.Find("[data-rbac-invite-send]").HasAttribute("disabled"));

        // The @bind-wired IP allowlist input round-trips and validates as CIDR.
        page.Find("input[placeholder='(none · global)']").Change("not-a-cidr");
        page.WaitForAssertion(
            () => Assert.Contains("valid CIDR block", page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Members_OpenInvite_BadEmail_ShowsInlineError()
    {
        var data = new FakeRbacDataSource
        {
            MembershipLoad = new TeamMembershipLoad(SampleMembership(), []),
            OverviewLoad = new RbacOverviewLoad(SampleOverview(), [])
        };

        var page = RenderMembers(data);

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-rbac-invite-open]")), TimeSpan.FromSeconds(5));
        page.Find("[data-rbac-invite-open]").Click();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("input[placeholder='name@example.gov']")), TimeSpan.FromSeconds(5));

        page.Find("input[placeholder='name@example.gov']").Change("bad@nodot");

        page.WaitForAssertion(
            () => Assert.Contains("Enter a valid email address", page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        Assert.Contains("console-validation-inline", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Members_OpenInvite_NoScope_ShowsScopeError()
    {
        var data = new FakeRbacDataSource
        {
            MembershipLoad = new TeamMembershipLoad(SampleMembership(), []),
            OverviewLoad = new RbacOverviewLoad(SampleOverview(), [])
        };

        var page = RenderMembers(data);

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-rbac-invite-open]")), TimeSpan.FromSeconds(5));
        page.Find("[data-rbac-invite-open]").Click();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-rbac-invite-group=\"scope\"] input[type=checkbox]")), TimeSpan.FromSeconds(5));

        // Deselect the default dev scope -> at least one environment scope rule fires.
        page.Find("[data-rbac-invite-group=\"scope\"] input[type=checkbox]").Change(false);

        page.WaitForAssertion(
            () => Assert.Contains("at least one environment scope", page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Members_WhenCannotInvite_DisablesInviteAction()
    {
        var membership = SampleMembership() with { CanInvite = false };
        var data = new FakeRbacDataSource { MembershipLoad = new TeamMembershipLoad(membership, []) };

        var page = RenderMembers(data);

        page.WaitForAssertion(
            () => Assert.NotNull(page.Find("[data-rbac-invite-open]")),
            TimeSpan.FromSeconds(5));
        Assert.True(page.Find("[data-rbac-invite-open]").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AccessRollout_PreservesLoadedViewsAndActions(bool enabled)
    {
        var options = new ConsoleV4Options { Enabled = enabled };
        var roles = RenderRoles(new FakeRbacDataSource { OverviewLoad = new RbacOverviewLoad(SampleOverview(), []) }, options);
        roles.WaitForAssertion(() => Assert.NotEmpty(roles.FindAll("[data-rbac-matrix]")));
        Assert.Equal(enabled ? 1 : 0, roles.FindAll(".console-page-heading-v4").Count);
        Assert.Equal(enabled ? 1 : 0, roles.FindAll(".console-metric-tile").Count);
        Assert.Equal(enabled ? 0 : 1, roles.FindAll("[data-rbac-toolbar]").Count);
        Assert.Equal(enabled ? 0 : 1, roles.FindAll("[data-rbac-counts]").Count);
        Assert.Equal(enabled ? 1 : 0, roles.FindAll("nav[aria-label='Access settings']").Count);
        if (enabled)
        {
            Assert.Equal("operate/access", roles.Find("nav[aria-label='Access settings'] [aria-current='page']").GetAttribute("href"));
            Assert.Equal(new[] { "/console/operate/access", "/console/operate/access/members" },
                roles.FindAll("nav[aria-label='Access settings'] a").Select(link =>
                    new Uri(new Uri("https://example.test/console/"), link.GetAttribute("href")!).AbsolutePath));
            Assert.Equal("10", roles.Find(".console-metric-value").TextContent.Trim());
            Assert.Contains("8 built-in roles · 2 custom · 14 users affected", roles.Find(".console-metric-tile").TextContent, StringComparison.Ordinal);
        }
        CapturePreview(roles, "roles", options);
        roles.Find("[data-rbac-custom-role]").Click();
        Assert.NotNull(roles.Find("[data-rbac-create-form]"));
        CapturePreview(roles, "roles-create", options);

        var members = RenderMembers(new FakeRbacDataSource { MembershipLoad = new TeamMembershipLoad(SampleMembership(), []) }, options);
        members.WaitForAssertion(() => Assert.NotEmpty(members.FindAll("[data-rbac-members-table]")));
        Assert.Equal(enabled ? 1 : 0, members.FindAll(".console-page-heading-v4").Count);
        Assert.Equal(enabled ? 1 : 0, members.FindAll(".console-metric-tile").Count);
        Assert.Equal(enabled ? 0 : 1, members.FindAll("[data-rbac-members-toolbar]").Count);
        Assert.Equal(enabled ? 0 : 1, members.FindAll("[data-rbac-member-counts]").Count);
        Assert.Equal(enabled ? 1 : 0, members.FindAll("nav[aria-label='Access settings']").Count);
        if (enabled)
        {
            Assert.Equal("operate/access/members", members.Find("nav[aria-label='Access settings'] [aria-current='page']").GetAttribute("href"));
            Assert.Equal(new[] { "/console/operate/access", "/console/operate/access/members" },
                members.FindAll("nav[aria-label='Access settings'] a").Select(link =>
                    new Uri(new Uri("https://example.test/console/"), link.GetAttribute("href")!).AbsolutePath));
            Assert.Equal("14", members.Find(".console-metric-value").TextContent.Trim());
            Assert.Contains("Public Works · 2 pending · 1 deactivated", members.Find(".console-metric-tile").TextContent, StringComparison.Ordinal);
        }
        CapturePreview(members, "users", options);
        members.Find("[data-rbac-invite-open]").Click();
        Assert.NotNull(members.Find("[data-rbac-invite-drawer]"));
        CapturePreview(members, "users-invite", options);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AccessRollout_PreservesMissingBinding(bool enabled)
    {
        var options = new ConsoleV4Options { Enabled = enabled };
        var roles = RenderRoles(new FakeRbacDataSource { OverviewLoad = new RbacOverviewLoad(null, [MissingBinding]) }, options);
        roles.WaitForAssertion(() => Assert.Contains("API is not bound", roles.Markup, StringComparison.Ordinal));
        Assert.Equal(enabled ? 0 : 2, roles.FindAll(".console-kicker").Count);
        if (!enabled) Assert.Contains(roles.FindAll(".console-kicker"), kicker => kicker.TextContent == MissingBinding.State);
        CapturePreview(roles, "roles-unbound", options);
        var members = RenderMembers(new FakeRbacDataSource { MembershipLoad = new TeamMembershipLoad(null, [MissingBinding]) }, options);
        members.WaitForAssertion(() => Assert.Contains("API is not bound", members.Markup, StringComparison.Ordinal));
        Assert.Equal(enabled ? 0 : 2, members.FindAll(".console-kicker").Count);
        if (!enabled) Assert.Contains(members.FindAll(".console-kicker"), kicker => kicker.TextContent == MissingBinding.State);
        CapturePreview(members, "users-unbound", options);
    }

    private static void CapturePreview<T>(IRenderedComponent<T> page, string name, ConsoleV4Options options)
        where T : Microsoft.AspNetCore.Components.IComponent =>
        CatalogAdminPreview.Capture($"access-{name}-{(options.Enabled ? "v4" : "legacy")}",
            $"<div class=\"console-shell\" {(options.Enabled ? "data-console-v4=\"true\"" : string.Empty)}>{page.Markup}</div>");

    private static IRenderedComponent<OperateAccessRolesPage> RenderRoles(FakeRbacDataSource data, ConsoleV4Options? options = null)
    {
        var ctx = new Bunit.BunitContext();
        ctx.AddConsoleNotifications();
        ctx.Services.AddSingleton(options ?? new ConsoleV4Options());
        ctx.Services.AddSingleton<IRbacAccessDataSource>(data);
        return ctx.Render<OperateAccessRolesPage>();
    }

    private static IRenderedComponent<OperateAccessMembersPage> RenderMembers(FakeRbacDataSource data, ConsoleV4Options? options = null)
    {
        var ctx = new Bunit.BunitContext();
        ctx.JSInterop.SetupModule(Honua.Console.Shell.Components.ConsoleOverlayFocusTrap.ModulePath).Mode = Bunit.JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(options ?? new ConsoleV4Options());
        ctx.Services.AddSingleton<IRbacAccessDataSource>(data);
        return ctx.Render<OperateAccessMembersPage>();
    }

    private static RbacOverviewView SampleOverview() => RbacAccessMapper.ToView(new HonuaConsoleRbacOverview
    {
        EnvironmentId = "ws-public-works",
        EnvironmentName = "Public Works",
        Scopes =
        [
            new HonuaConsoleAccessScope { Level = HonuaConsoleAccessScopeLevels.Environment, Label = "Environment", Description = "dev / staging / prod" },
            new HonuaConsoleAccessScope { Level = HonuaConsoleAccessScopeLevels.Content, Label = "Content", Description = "map / dashboard / report" },
            new HonuaConsoleAccessScope { Level = HonuaConsoleAccessScopeLevels.Layer, Label = "Layer", Description = "Dataset exposure through a Service" },
            new HonuaConsoleAccessScope { Level = HonuaConsoleAccessScopeLevels.DatasetField, Label = "Dataset field", Description = "Field-level policy override" },
        ],
        Permissions =
        [
            new HonuaConsoleRbacPermission { Key = "view-public", Label = "View public" },
            new HonuaConsoleRbacPermission { Key = "comment", Label = "Comment" },
            new HonuaConsoleRbacPermission { Key = "draft", Label = "Draft / collab" },
            new HonuaConsoleRbacPermission { Key = "publish", Label = "Publish" },
            new HonuaConsoleRbacPermission { Key = "manage-roles", Label = "Manage roles" },
        ],
        Roles =
        [
            new HonuaConsoleRbacRole
            {
                Id = "publisher",
                Name = "Publisher",
                Description = "creates + publishes content",
                IsCustom = false,
                Grants =
                [
                    new HonuaConsoleRbacGrant { Permission = "view-public", Grant = HonuaConsolePermissionGrants.Granted },
                    new HonuaConsoleRbacGrant { Permission = "comment", Grant = HonuaConsolePermissionGrants.Granted },
                    new HonuaConsoleRbacGrant { Permission = "draft", Grant = HonuaConsolePermissionGrants.Granted },
                    new HonuaConsoleRbacGrant { Permission = "publish", Grant = HonuaConsolePermissionGrants.EnvScoped },
                    new HonuaConsoleRbacGrant { Permission = "manage-roles", Grant = HonuaConsolePermissionGrants.NotGranted },
                ],
            },
            new HonuaConsoleRbacRole
            {
                Id = "draft-collaborator",
                Name = "Draft collaborator",
                Description = "scoped to specific drafts only",
                IsCustom = false,
                Grants =
                [
                    new HonuaConsoleRbacGrant { Permission = "view-public", Grant = HonuaConsolePermissionGrants.Granted },
                    new HonuaConsoleRbacGrant { Permission = "comment", Grant = HonuaConsolePermissionGrants.Granted },
                    new HonuaConsoleRbacGrant { Permission = "draft", Grant = HonuaConsolePermissionGrants.Scoped },
                    new HonuaConsoleRbacGrant { Permission = "publish", Grant = HonuaConsolePermissionGrants.NotGranted },
                    new HonuaConsoleRbacGrant { Permission = "manage-roles", Grant = HonuaConsolePermissionGrants.NotGranted },
                ],
            },
            new HonuaConsoleRbacRole
            {
                Id = "gis-team",
                Name = "GIS team",
                Description = "publisher + can edit access",
                IsCustom = true,
                Grants =
                [
                    new HonuaConsoleRbacGrant { Permission = "view-public", Grant = HonuaConsolePermissionGrants.Custom },
                    new HonuaConsoleRbacGrant { Permission = "comment", Grant = HonuaConsolePermissionGrants.Custom },
                    new HonuaConsoleRbacGrant { Permission = "draft", Grant = HonuaConsolePermissionGrants.Custom },
                    new HonuaConsoleRbacGrant { Permission = "publish", Grant = HonuaConsolePermissionGrants.Custom },
                    new HonuaConsoleRbacGrant { Permission = "manage-roles", Grant = HonuaConsolePermissionGrants.Custom },
                ],
            },
        ],
        BuiltInRoleCount = 8,
        CustomRoleCount = 2,
        MembersAffected = 14,
        CanManageRoles = true,
    });

    private static TeamMembershipView SampleMembership() => RbacAccessMapper.ToView(new HonuaConsoleTeamMembership
    {
        EnvironmentId = "ws-public-works",
        EnvironmentName = "Public Works",
        Members =
        [
            new HonuaConsoleTeamMember { Id = "jamie", DisplayName = "jamie", Identity = "jamie@example.gov", RoleName = "Workspace owner", IsCustomRole = false, Scope = "all envs", LastActive = "now", Source = "OIDC · Entra", PrincipalKind = "user" },
            new HonuaConsoleTeamMember { Id = "k.tan", DisplayName = "k.tan", Identity = "k.tan@example.gov", RoleName = "GIS team", IsCustomRole = true, Scope = "all envs", LastActive = "2m", Source = "OIDC · Entra", PrincipalKind = "user" },
            new HonuaConsoleTeamMember { Id = "partner-readonly", DisplayName = "partner-readonly", Identity = "api-key", RoleName = "Org viewer", IsCustomRole = false, Scope = "prod only", LastActive = "2m", Source = "API key", PrincipalKind = "api-key" },
            new HonuaConsoleTeamMember { Id = "field-team", DisplayName = "field-team", Identity = "group · 4 members", RoleName = "Editor", IsCustomRole = false, Scope = "dev only", LastActive = "1h", Source = "Entra group", PrincipalKind = "group" },
        ],
        Invitations =
        [
            new HonuaConsoleTeamInvitation { Id = "inv-1", Identity = "r.kim@example.gov", RoleName = "Editor", IsCustomRole = false, Scope = "all envs", Status = "sent 2d · expires in 5d" },
            new HonuaConsoleTeamInvitation { Id = "inv-2", Identity = "tile-warmer (machine)", RoleName = "Custom · tile-warm", IsCustomRole = true, Scope = "prod only · 2 services", Status = "sent 1h" },
        ],
        ActiveCount = 14,
        PendingCount = 2,
        DeactivatedCount = 1,
        CanInvite = true,
    });

    private sealed class FakeRbacDataSource : IRbacAccessDataSource
    {
        public RbacOverviewLoad OverviewLoad { get; set; } = new(null, []);
        public TeamMembershipLoad MembershipLoad { get; set; } = new(null, []);

        public Task<RbacOverviewLoad> LoadOverviewAsync(string environmentId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OverviewLoad);

        public Task<TeamMembershipLoad> LoadMembershipAsync(string environmentId, CancellationToken cancellationToken = default) =>
            Task.FromResult(MembershipLoad);

        public RbacRoleMutationResult CreateResult { get; set; } = new(true, null);
        public RbacRoleMutationResult DeleteResult { get; set; } = new(true, null);
        public RbacAuditLoad AuditLoad { get; set; } = new(Array.Empty<RbacAuditEntryView>(), Array.Empty<RbacCapabilityState>());

        public Task<RbacRoleMutationResult> CreateRoleAsync(string environmentId, string name, string? description, IReadOnlyList<string> grantedPermissionKeys, CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateResult);

        public Task<RbacRoleMutationResult> DeleteRoleAsync(string environmentId, string roleId, CancellationToken cancellationToken = default) =>
            Task.FromResult(DeleteResult);

        public Task<RbacAuditLoad> LoadAuditAsync(string environmentId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditLoad);
    }
}
