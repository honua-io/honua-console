namespace Honua.Console.Shell.Components.Operate;

// Why a save sent nothing, shown only while that reason applies.
internal sealed record SaveRefusal(string Text, Func<bool> Applies)
{
    public const string NoChanges = "There are no changes to save.";

    public const string NotReadAgain = "Nothing was saved. The stored values could not be read again after the last save. Try again.";

    public const string ReadAgainDetail = "The save was not confirmed. The stored values have been read again since. This page keeps your entries, which may differ from them.";

    public static SaveRefusal EditedMeanwhile(Func<int> countChanges) =>
        new("Nothing was saved. The entries changed before the save was sent. Save again.", () => countChanges() > 0);

    public string? CurrentText => Applies() ? Text : null;
}
