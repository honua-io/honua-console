namespace Honua.Console.IntegrationTests.EditorRoundTrips;

internal static class StoredDocumentEditors
{
    public static IReadOnlyList<StoredDocumentEditor> All => [.. Types.Select(Create)];

    private static readonly Type[] Types =
        [.. typeof(StoredDocumentEditor).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(StoredDocumentEditor)) && !type.IsAbstract)];

    public static StoredDocumentEditor Create(string name) => All.Single(editor => editor.Name == name);

    private static StoredDocumentEditor Create(Type type) => (StoredDocumentEditor)Activator.CreateInstance(type)!;
}
