using Honua.Console.Shell.Models;
using Honua.Console.Shell.Validation;

namespace Honua.Console.Shell.Tests;

public sealed class Wave5ValidatorTests
{
    // --- Share manage ---

    private static ShareManageState ValidShare(DateTimeOffset now) => new("item-123", now.AddDays(7), now);

    [Fact]
    public void Share_Valid_NoErrors()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Empty(ShareManageValidator.Instance.Evaluate(ValidShare(now)));
    }

    [Fact]
    public void Share_NoExpiry_IsValid()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Empty(ShareManageValidator.Instance.Evaluate(new ShareManageState("item-123", ExpiresAt: null, now)));
    }

    [Fact]
    public void Share_PastExpiry_ErrorsOnExpiry()
    {
        var now = DateTimeOffset.UtcNow;
        var error = Assert.Single(
            ShareManageValidator.Instance.Evaluate(new ShareManageState("item-123", now.AddDays(-1), now)),
            e => e.FieldKey == ShareManageFieldKeys.ExpiresAt);
        Assert.Equal("share.expiresAt.future", error.Code);
    }

    [Fact]
    public void Share_MalformedItemId_ErrorsOnItemId()
    {
        var now = DateTimeOffset.UtcNow;
        var error = Assert.Single(
            ShareManageValidator.Instance.Evaluate(new ShareManageState("bad id", now.AddDays(1), now)),
            e => e.FieldKey == ShareManageFieldKeys.ItemId);
        Assert.Equal("share.itemId.format", error.Code);
    }

    // --- Operate temporal diff selection ---

    private static TemporalCheckpoint Checkpoint(string id, DateTimeOffset createdAt) =>
        new(id, "src-1", TemporalCursorType.Timestamp, id, id, createdAt, null, null, null, null);

    [Fact]
    public void TemporalDiff_OrderedSelection_NoErrors()
    {
        // Checkpoints are listed newest-first: index 0 = newer ("now"), index 1 = older ("as-of").
        var newer = Checkpoint("cp-new", DateTimeOffset.UtcNow);
        var older = Checkpoint("cp-old", DateTimeOffset.UtcNow.AddDays(-2));
        // from = older (index 1), to = newer (index 0) -> ordered.
        var state = new TemporalDiffSelection("cp-old", "cp-new", new[] { newer, older });
        Assert.Empty(TemporalDiffSelectionValidator.Instance.Evaluate(state));
    }

    [Fact]
    public void TemporalDiff_FromAfterTo_FlagsOrderError()
    {
        var newer = Checkpoint("cp-new", DateTimeOffset.UtcNow);
        var older = Checkpoint("cp-old", DateTimeOffset.UtcNow.AddDays(-2));
        // from = newer (index 0), to = older (index 1) -> inverted by list position.
        var state = new TemporalDiffSelection("cp-new", "cp-old", new[] { newer, older });
        var error = Assert.Single(
            TemporalDiffSelectionValidator.Instance.Evaluate(state),
            e => e.FieldKey == TemporalDiffFieldKeys.From);
        Assert.Equal("temporal.diff.order", error.Code);
    }

    [Fact]
    public void TemporalDiff_SameCheckpoint_IsOrdered()
    {
        var cp = Checkpoint("cp", DateTimeOffset.UtcNow);
        var state = new TemporalDiffSelection("cp", "cp", new[] { cp });
        Assert.Empty(TemporalDiffSelectionValidator.Instance.Evaluate(state));
    }

    [Fact]
    public void TemporalDiff_MissingSelection_Blocks()
    {
        var state = new TemporalDiffSelection(null, null, Array.Empty<TemporalCheckpoint>());
        var errors = TemporalDiffSelectionValidator.Instance.Evaluate(state);
        Assert.Contains(errors, e => e.FieldKey == TemporalDiffFieldKeys.From && e.Severity == ConsoleValidationSeverity.Blocker);
        Assert.Contains(errors, e => e.FieldKey == TemporalDiffFieldKeys.To && e.Severity == ConsoleValidationSeverity.Blocker);
    }

    // --- Operate publishing lookup ---

    [Fact]
    public void Publishing_ValidLookupId_NoErrors() =>
        Assert.Empty(PublishingLookupValidator.Instance.Evaluate(new PublishingLookupState("pub-123", RepublishTitle: null)));

    [Fact]
    public void Publishing_RepublishTitle_IsNeverValidated() =>
        Assert.Empty(PublishingLookupValidator.Instance.Evaluate(new PublishingLookupState("pub-123", "any free text title!!")));

    [Fact]
    public void Publishing_MissingLookupId_Blocks()
    {
        var error = Assert.Single(
            PublishingLookupValidator.Instance.Evaluate(new PublishingLookupState("  ", null)),
            e => e.FieldKey == PublishingLookupFieldKeys.LookupId);
        Assert.Equal(ConsoleValidationSeverity.Blocker, error.Severity);
    }

    [Fact]
    public void Publishing_MalformedLookupId_Errors()
    {
        var error = Assert.Single(
            PublishingLookupValidator.Instance.Evaluate(new PublishingLookupState("bad id", null)),
            e => e.FieldKey == PublishingLookupFieldKeys.LookupId);
        Assert.Equal("publishing.lookupId.format", error.Code);
    }

    // --- Environment profile ---

    private static EnvironmentProfileState ValidProfile() =>
        new("Honua Prod", "https://prod.honua.example");

    [Fact]
    public void Environment_Valid_NoErrors() =>
        Assert.Empty(EnvironmentProfileValidator.Instance.Evaluate(ValidProfile()));

    [Fact]
    public void Environment_MissingDisplayName_Blocks()
    {
        var error = Assert.Single(
            EnvironmentProfileValidator.Instance.Evaluate(ValidProfile() with { DisplayName = "  " }),
            e => e.FieldKey == EnvironmentProfileFieldKeys.DisplayName);
        Assert.Equal(ConsoleValidationSeverity.Blocker, error.Severity);
    }

    [Theory]
    [InlineData("http://insecure.example")]
    [InlineData("prod.honua.example")]
    [InlineData("")]
    public void Environment_NonHttpsServerUri_Blocks(string uri)
    {
        var error = Assert.Single(
            EnvironmentProfileValidator.Instance.Evaluate(ValidProfile() with { ServerBaseUri = uri }),
            e => e.FieldKey == EnvironmentProfileFieldKeys.ServerBaseUri);
        Assert.Equal("environment.serverBaseUri.https", error.Code);
    }
}
