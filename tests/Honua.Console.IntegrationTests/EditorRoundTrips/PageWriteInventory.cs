using System.Reflection;
using Honua.Console.Contracts;
using Honua.Console.Shell.Pages;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

internal sealed record PageWrite(string Component, string Operation)
{
    public override string ToString() => $"{Component} -> {Operation}";
}

internal sealed class PageWriteInventory
{
    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly Assembly[] ConsoleAssemblies =
        [typeof(OperatePage).Assembly, typeof(IHonuaAdminOperateClient).Assembly, typeof(Honua.Sdk.Admin.HonuaAdminClient).Assembly];

    private readonly Dictionary<MethodBase, MethodBase[]> _calls = [];
    private readonly Dictionary<MethodBase, bool> _writes = [];

    private PageWriteInventory(Assembly pages)
    {
        var types = ConsoleAssemblies.SelectMany(assembly => assembly.GetTypes()).ToArray();
        foreach (var method in types.Union(pages.GetTypes()).SelectMany(MethodsOf))
        {
            _calls[method] = [.. IlReferences.CalledFrom(method).Distinct()];
        }

        foreach (var implementation in types.Where(type => type is { IsClass: true, IsAbstract: false }))
        {
            AddImplementationCalls(implementation);
        }
    }

    public static IReadOnlySet<PageWrite> Read() => Read(ConsoleAssemblies[0]);

    public static IReadOnlySet<PageWrite> Read(Assembly pages)
    {
        var inventory = new PageWriteInventory(pages);
        return pages.GetTypes()
            .Where(type => typeof(IComponent).IsAssignableFrom(type) && !type.IsAbstract)
            .SelectMany(inventory.WritesOf)
            .ToHashSet();
    }

    private IEnumerable<PageWrite> WritesOf(Type component)
    {
        var seen = new HashSet<MethodBase>();
        var pending = new Stack<MethodBase>(TypesWithin(component).SelectMany(MethodsOf));
        while (pending.TryPop(out var method))
        {
            if (!seen.Add(method))
            {
                continue;
            }

            var isContract = method.DeclaringType is { IsInterface: true };
            if (isContract ? ReachesAWrite(method) : SendsAWrite(method))
            {
                yield return new PageWrite(component.Name, $"{method.DeclaringType!.Name}.{method.Name}");
            }

            if (isContract)
            {
                continue;
            }

            foreach (var call in _calls.GetValueOrDefault(method, []))
            {
                pending.Push(call);
            }
        }
    }

    private bool ReachesAWrite(MethodBase start)
    {
        if (_writes.TryGetValue(start, out var known))
        {
            return known;
        }

        var seen = new HashSet<MethodBase>();
        var pending = new Stack<MethodBase>([start]);
        while (pending.TryPop(out var method))
        {
            if (SendsAWrite(method))
            {
                return _writes[start] = true;
            }

            if (seen.Add(method) && _calls.TryGetValue(method, out var calls))
            {
                foreach (var call in calls)
                {
                    pending.Push(call);
                }
            }
        }

        return _writes[start] = false;
    }

    private static bool SendsAWrite(MethodBase method) =>
        method.DeclaringType == typeof(HttpMethod)
            ? method.Name is "get_Put" or "get_Patch" or "get_Post"
            : method.DeclaringType?.Namespace?.StartsWith("System.Net.Http", StringComparison.Ordinal) is true
                && (method.Name.StartsWith("Put", StringComparison.Ordinal)
                    || method.Name.StartsWith("Patch", StringComparison.Ordinal)
                    || method.Name.StartsWith("Post", StringComparison.Ordinal));

    private void AddImplementationCalls(Type implementation)
    {
        foreach (var contract in implementation.GetInterfaces().Where(IsConsoleType))
        {
            var map = implementation.GetInterfaceMap(contract);
            for (var index = 0; index < map.InterfaceMethods.Length; index++)
            {
                AddCall(map.InterfaceMethods[index], map.TargetMethods[index]);
            }
        }

        foreach (var method in implementation.GetMethods(Declared).Where(method => method.IsVirtual))
        {
            var original = method.GetBaseDefinition();
            if (original != method && IsConsoleType(original.DeclaringType!))
            {
                AddCall(original, method);
            }
        }
    }

    private void AddCall(MethodBase from, MethodBase to)
    {
        var caller = IlReferences.Definition(from);
        _calls[caller] = [.. _calls.GetValueOrDefault(caller, []), IlReferences.Definition(to)];
    }

    private static bool IsConsoleType(Type type) => ConsoleAssemblies.Contains(type.Assembly);

    private static IEnumerable<MethodBase> MethodsOf(Type type) =>
        type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));

    private static IEnumerable<Type> TypesWithin(Type type) =>
        type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SelectMany(TypesWithin).Prepend(type);
}
