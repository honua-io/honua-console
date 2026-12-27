using Honua.Console.Contracts;
using Honua.Console.Shell.Services;
using Honua.Sdk.Admin.Models;

namespace Honua.Console.Shell.Models;

public enum ConsolePublicationNodeKind { Environment, Folder, Service, Layer }

public sealed class ConsolePublicationNode
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public string? ShortLabel { get; init; }
    public string ShortestLabel => ShortLabel ?? Label;
    public required ConsolePublicationNodeKind Kind { get; init; }
    public string? Href { get; init; }
    public string? ServiceName { get; init; }
    public string? PublicName { get; init; }
    public string? GeometryType { get; init; }
    public ConsoleServiceCategory ServiceCategory { get; init; } = ConsoleServiceCategory.Data;
    public int ReportedCount { get; init; }
    public List<ConsolePublicationNode> Children { get; set; } = [];
    public bool Expanded { get; set; }
    public bool ChildrenLoaded { get; set; }
    public bool Loading { get; set; }
    public string? ReadMessage { get; set; }
    public OperateSectionStatus? ReadStatus { get; set; }
    public int VisibleOffset { get; set; }
    public int VisibleLimit { get; set; }
    public bool ChildrenComplete { get; set; } = true;
    public int? ChildCount => Kind switch
    {
        ConsolePublicationNodeKind.Folder when ChildrenComplete && Children.Count > 0 => Children.Count,
        ConsolePublicationNodeKind.Service when ServiceCategory == ConsoleServiceCategory.Data => ReportedCount,
        _ => null
    };
    public bool IsLoadedEmptyService => Kind == ConsolePublicationNodeKind.Service && ServiceCategory == ConsoleServiceCategory.Data && ChildrenLoaded && Children.Count == 0 && ReadStatus is null;
    public bool HasReadStatus => Loading || ReadStatus is not null || ReadMessage is not null || IsLoadedEmptyService;
    public bool HasChildren => Children.Count > 0 || (Kind == ConsolePublicationNodeKind.Service && ServiceCategory == ConsoleServiceCategory.Data && ReportedCount > 0);
}

public sealed class ConsolePublicationTree
{
    public const int PageSize = 25;
    public int ChildPageSize { get; init; } = PageSize;
    private Dictionary<string, bool>? _unfilteredExpansion;
    public ConsolePublicationNode Root { get; private set; } = new()
    {
        Key = "environment",
        Label = "Services",
        Kind = ConsolePublicationNodeKind.Environment,
        Href = "/",
        Expanded = true
    };
    public string Filter { get; set; } = "";
    public int ServiceCount { get; private set; }
    public int LayerTotal { get; private set; }
    public int SearchLimit { get; private set; } = PageSize;
    public int LoadedServiceCount => Descendants(Root).Count(node => node.Kind == ConsolePublicationNodeKind.Service);
    public IEnumerable<ConsolePublicationNode> MatchingServices => Descendants(Root)
        .Where(node => node.Kind == ConsolePublicationNodeKind.Service && IsMatch(node));
    public int LoadedLayerCount => Descendants(Root).Count(node => node.Kind == ConsolePublicationNodeKind.Layer);
    public bool HasUnloadedServices => LoadedServiceCount < ServiceCount;
    public bool HasHiddenSearchMatches => SearchLimit < MatchingServices.Count();
    public bool HasMoreSearchResults => HasHiddenSearchMatches || HasUnloadedServices;
    public int SearchMatchCount => HasUnloadedServices ? ServiceCount : MatchingServices.Count();

    public bool HasHiddenLoadedChildren(ConsolePublicationNode parent) =>
        MatchingChildren(parent).Count > parent.VisibleOffset + Limit(parent);

    private int Limit(ConsolePublicationNode parent) => parent.VisibleLimit > 0 ? parent.VisibleLimit : ChildPageSize;

    public void Load(HonuaAdminServicePage page, string environmentLabel, IReadOnlyList<Folder>? catalogFolders = null)
    {
        var services = page.Items ?? [];
        Filter = string.Empty;
        SearchLimit = PageSize;
        _unfilteredExpansion = null;
        ServiceCount = page.Total;
        LayerTotal = page.LayerTotal;
        Root = new()
        {
            Key = "environment",
            Label = environmentLabel,
            Kind = ConsolePublicationNodeKind.Environment,
            Href = "/",
            Expanded = true,
            ChildrenLoaded = true,
            ReportedCount = page.Total
        };
        var folders = new Dictionary<string, ConsolePublicationNode>(StringComparer.Ordinal);
        foreach (var folder in ConsoleFolderCatalog.Active(catalogFolders))
        {
            var node = new ConsolePublicationNode
            {
                Key = "folder:" + Uri.EscapeDataString(folder.Metadata.Id),
                Label = ConsoleFolderCatalog.Label(folder),
                ShortLabel = string.IsNullOrWhiteSpace(folder.Metadata.Title) ? null : folder.Metadata.Title,
                PublicName = folder.Metadata.Name,
                Href = FolderHref(folder.Metadata.Id),
                Kind = ConsolePublicationNodeKind.Folder,
                ChildrenLoaded = true
            };
            if (!folders.TryAdd(folder.Metadata.Id, node)) continue;
            Root.Children.Add(node);
        }
        foreach (var service in services.OrderBy(DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            var parent = GetOrAddServiceParent(service, folders);
            parent.Children.Add(ServiceNode(service));
        }
        foreach (var folder in Root.Children.Where(node => node.Kind == ConsolePublicationNodeKind.Folder))
            folder.ChildrenComplete = !HasUnloadedServices;
        Root.Children = Ordered(Root.Children);
    }

    public void Append(HonuaAdminServicePage page)
    {
        ServiceCount = page.Total;
        LayerTotal = page.LayerTotal;
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in Descendants(Root))
        {
            if (node.Kind == ConsolePublicationNodeKind.Service && node.ServiceName is { } name)
                known.Add(name);
        }

        var folders = IndexFolders();
        foreach (var service in page.Items ?? [])
        {
            if (string.IsNullOrWhiteSpace(service.ServiceName) || !known.Add(service.ServiceName)) continue;
            InsertSorted(GetOrAddServiceParent(service, folders), ServiceNode(service));
        }

        foreach (var folder in Root.Children.Where(node => node.Kind == ConsolePublicationNodeKind.Folder))
            folder.ChildrenComplete = !HasUnloadedServices;
        Root.Children = Ordered(Root.Children);
    }

    private Dictionary<string, ConsolePublicationNode> IndexFolders()
    {
        var folders = new Dictionary<string, ConsolePublicationNode>(StringComparer.Ordinal);
        foreach (var node in Root.Children)
        {
            if (node.Kind != ConsolePublicationNodeKind.Folder || !node.Key.StartsWith("folder:", StringComparison.Ordinal))
                continue;
            folders[Uri.UnescapeDataString(node.Key["folder:".Length..])] = node;
        }

        return folders;
    }

    private static void InsertSorted(ConsolePublicationNode parent, ConsolePublicationNode service)
    {
        var index = parent.Children.FindIndex(child =>
            string.Compare(child.Label, service.Label, StringComparison.OrdinalIgnoreCase) > 0);
        if (index < 0) parent.Children.Add(service);
        else parent.Children.Insert(index, service);
    }

    private static string FolderHref(string id) => "/operate/folders/" + Uri.EscapeDataString(id);

    private static List<ConsolePublicationNode> Ordered(List<ConsolePublicationNode> children) =>
        children.OrderBy(node => node.Kind).ThenBy(node => node.Label, StringComparer.OrdinalIgnoreCase).ToList();

    private ConsolePublicationNode GetOrAddServiceParent(Honua.Sdk.Admin.Models.ServiceSummary service, Dictionary<string, ConsolePublicationNode> folders)
    {
        if (service.FolderId is null) return Root;
        if (folders.TryGetValue(service.FolderId, out var parent)) return parent;
        parent = new()
        {
            Key = "folder:" + Uri.EscapeDataString(service.FolderId),
            Label = ConsoleFolderCatalog.LocationLabel(service.FolderId, service.FolderName),
            Href = FolderHref(service.FolderId),
            Kind = ConsolePublicationNodeKind.Folder,
            ChildrenLoaded = true
        };
        folders.Add(service.FolderId, parent);
        Root.Children.Add(parent);
        return parent;
    }

    public IReadOnlyList<ConsolePublicationNode> MatchingChildren(ConsolePublicationNode parent) =>
        parent.Children.Where(IsMatch).ToArray();

    public IReadOnlyList<ConsolePublicationNode> VisibleChildren(ConsolePublicationNode parent) =>
        MatchingChildren(parent).Skip(parent.VisibleOffset).Take(Limit(parent)).ToArray();

    public void ShowMoreSearch() => SearchLimit += PageSize;

    public void ShowMore(ConsolePublicationNode parent) => parent.VisibleLimit = Limit(parent) + ChildPageSize;

    public void SetFilter(string filter)
    {
        if (string.IsNullOrWhiteSpace(Filter) && !string.IsNullOrWhiteSpace(filter))
            _unfilteredExpansion = Descendants(Root).Prepend(Root).ToDictionary(node => node.Key, node => node.Expanded);
        Filter = filter;
        SearchLimit = PageSize;
        foreach (var node in Descendants(Root).Prepend(Root)) ShowFirstPage(node);
        if (string.IsNullOrWhiteSpace(filter))
        {
            RestoreUnfilteredExpansion();
            return;
        }
        Root.Expanded = true;
        foreach (var node in Descendants(Root).Where(node => MatchingChildren(node).Count > 0)) node.Expanded = true;
    }

    private void RestoreUnfilteredExpansion()
    {
        if (_unfilteredExpansion is null) return;
        foreach (var node in Descendants(Root).Prepend(Root))
            if (_unfilteredExpansion.TryGetValue(node.Key, out var expanded)) node.Expanded = expanded;
        _unfilteredExpansion = null;
    }

    public void CollapseAll()
    {
        foreach (var node in Descendants(Root)) node.Expanded = false;
        Root.Expanded = true;
        _unfilteredExpansion = null;
    }

    public void ShowFirstPage(ConsolePublicationNode parent)
    {
        parent.VisibleOffset = 0;
        parent.VisibleLimit = 0;
    }

    public IEnumerable<ConsolePublicationNode> VisibleNodes() => VisibleNodes(Root);

    private IEnumerable<ConsolePublicationNode> VisibleNodes(ConsolePublicationNode parent)
    {
        yield return parent;
        if (!parent.Expanded) yield break;
        foreach (var child in VisibleChildren(parent))
            foreach (var descendant in VisibleNodes(child)) yield return descendant;
    }

    public IReadOnlyList<ConsolePublicationNode> PathTo(string path)
    {
        var matches = Descendants(Root).Prepend(Root).Where(node => node.Href == path).Take(2).ToArray();
        if (matches.Length != 1) return [];
        return FindPath(Root, matches[0])?.ToArray() ?? [];
    }

    public static List<ConsolePublicationNode> LayerNodes(ConsolePublicationNode service, IReadOnlyList<ConsolePublicationLayer> layers) =>
        layers.Select(layer => new ConsolePublicationNode
        {
            Key = service.Key + ":layer:" + layer.ResourceId,
            Label = layer.Name,
            Kind = ConsolePublicationNodeKind.Layer,
            GeometryType = layer.GeometryType,
            Href = LayerHref(layer.ResourceId)
        }).ToList();

    public static string LayerHref(string resourceId) => $"/operate/layers/{Uri.EscapeDataString(resourceId)}";

    private static IEnumerable<ConsolePublicationNode>? FindPath(ConsolePublicationNode node, ConsolePublicationNode target)
    {
        if (node == target) return [node];
        foreach (var child in node.Children)
        {
            var path = FindPath(child, target);
            if (path is not null) return path.Prepend(node);
        }
        return null;
    }

    // Reveals the location only when it is a match, so revealing never clears a typed search.
    public void RevealMatchingPath(string path)
    {
        var target = Descendants(Root).FirstOrDefault(node => node.Href == path);
        if (target is null || IsMatch(target)) RevealPath(path);
    }

    public void RevealPath(string path)
    {
        var target = Descendants(Root).FirstOrDefault(node => node.Href == path);
        if (target is not null && !IsMatch(target)) SetFilter("");
        RevealPath(Root, path);
    }

    private bool RevealPath(ConsolePublicationNode parent, string path)
    {
        if (parent.Href == path) return true;
        var index = MatchingChildren(parent).ToList().FindIndex(child => RevealPath(child, path));
        if (index < 0) return false;
        parent.Expanded = true;
        parent.VisibleOffset = index / ChildPageSize * ChildPageSize;
        parent.VisibleLimit = 0;
        return true;
    }

    public bool IsMatch(ConsolePublicationNode node) => string.IsNullOrWhiteSpace(Filter)
        || node.Label.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase)
        || node.ServiceName?.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase) == true
        || node.PublicName?.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase) == true
        || node.Children.Any(IsMatch);

    public static IEnumerable<ConsolePublicationNode> Descendants(ConsolePublicationNode parent) =>
        parent.Children.SelectMany(child => Descendants(child).Prepend(child));

    private static string DisplayName(Honua.Sdk.Admin.Models.ServiceSummary service) =>
        new[] { service.Title, service.PublicName, service.ServiceName }.First(value => !string.IsNullOrWhiteSpace(value))!;

    private static ConsolePublicationNode ServiceNode(Honua.Sdk.Admin.Models.ServiceSummary service) => new()
    {
        Key = "service:" + Uri.EscapeDataString(service.ServiceName!),
        Label = DisplayName(service),
        Kind = ConsolePublicationNodeKind.Service,
        ServiceCategory = ConsoleServiceKind.Classify(service.EnabledProtocols),
        ServiceName = service.ServiceName,
        PublicName = service.PublicName,
        ReportedCount = service.LayerCount,
        Href = $"/operate/services/{Uri.EscapeDataString(service.ServiceName!)}/settings"
    };
}
