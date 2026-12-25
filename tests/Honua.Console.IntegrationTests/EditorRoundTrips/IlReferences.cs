using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

internal static class IlReferences
{
    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(opCode => opCode.Value);

    public static IEnumerable<MethodBase> CalledFrom(MethodBase method)
    {
        if (method.GetCustomAttribute<StateMachineAttribute>() is { } stateMachine)
        {
            yield return Definition(stateMachine.StateMachineType.GetMethod(
                "MoveNext", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                ?? AsyncIteratorStep(stateMachine.StateMachineType));
        }

        if (method.GetMethodBody()?.GetILAsByteArray() is not { } il)
        {
            yield break;
        }

        foreach (var token in MethodTokens(il))
        {
            if (Resolve(method, token) is { } called)
            {
                yield return Definition(called);
            }
        }
    }

    public static MethodBase Definition(MethodBase method) =>
        method.IsGenericMethod || method.DeclaringType is { IsGenericType: true }
            ? method.Module.ResolveMethod(method.MetadataToken)!
            : method;

    private static MethodInfo AsyncIteratorStep(Type stateMachine) =>
        stateMachine.GetInterfaceMap(typeof(IAsyncStateMachine)).TargetMethods
            .Single(target => target.Name.EndsWith("MoveNext", StringComparison.Ordinal));

    private static IEnumerable<int> MethodTokens(byte[] il)
    {
        for (var position = 0; position < il.Length;)
        {
            var opCode = il[position] == 0xFE
                ? OpCodesByValue[(short)(0xFE00 | il[position + 1])]
                : OpCodesByValue[il[position]];
            position += opCode.Size;
            if (opCode.OperandType is OperandType.InlineMethod)
            {
                yield return BitConverter.ToInt32(il, position);
            }

            position += OperandSize(opCode, il, position);
        }
    }

    private static int OperandSize(OpCode opCode, byte[] il, int position) => opCode.OperandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
        _ => 4
    };

    private static MethodBase? Resolve(MethodBase caller, int token)
    {
        var typeArguments = caller.DeclaringType is { IsGenericType: true } type ? type.GetGenericArguments() : null;
        var methodArguments = caller.IsGenericMethod ? caller.GetGenericArguments() : null;
        return caller.Module.ResolveMethod(token, typeArguments, methodArguments);
    }
}
