using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace Aftercore;

/// <summary>
/// .NET compiles a method when it's first called. For a tab of the window that was up to 30 ms in the middle of a frame.
/// The plugin is made on a thread of its own, before anything of it can be opened, so it's all compiled there instead.
/// </summary>
internal static class Warmup {
    private const BindingFlags Own = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(c => c.Value);

    /// <returns>How many methods are ready now.</returns>
    public static int Run() {
        var seen = new HashSet<MethodBase>();
        var open = new Stack<MethodBase>();
        foreach(var type in typeof(Warmup).Assembly.GetTypes()) {
            if(type.ContainsGenericParameters) continue;
            foreach(var method in type.GetMethods(Own).Cast<MethodBase>().Concat(type.GetConstructors(Own))) open.Push(method);
        }
        var ready = 0;
        while(open.TryPop(out var method)) {
            if(!seen.Add(method) || method.IsAbstract || method.ContainsGenericParameters) continue;
            try {
                var types = method.DeclaringType is { IsGenericType: true } owner ? owner.GetGenericArguments() : Type.EmptyTypes;
                var arguments = method.IsGenericMethod ? method.GetGenericArguments() : Type.EmptyTypes;
                if(types.Length + arguments.Length == 0) RuntimeHelpers.PrepareMethod(method.MethodHandle);
                else RuntimeHelpers.PrepareMethod(method.MethodHandle, types.Concat(arguments).Select(t => t.TypeHandle).ToArray());
                ready++;
                foreach(var called in Called(method, types, arguments))
                    if(Worthwhile(called)) open.Push(called);
            } catch(Exception) {
                // (it's compiled when it's called then, as always)
            }
        }
        try {
            Rehearse();
        } catch(Exception) {
            // (only costs the first visit some time)
        }
        return ready;
    }

    // What LINQ puts together only while it runs can't be seen in the code. None of this touches the game.
    private static void Rehearse() {
        var parts = new float[Breakdown.Count * 2];
        for(var i = 0; i < Breakdown.Count; i++) parts[i] = i % 7 * 0.1f;
        _ = Breakdown.Rows(parts).Max(r => r.Ms) + parts.Take(Breakdown.Count).Sum() + Breakdown.GroupMs(parts).Sum();
        _ = Summary.Of(new Queue<FrameSample>(new[] { new FrameSample(10, 1, 0, 0, 0, 0, parts) }));
        var config = new Configuration();
        foreach(var what in Enum.GetValues<TestOf>())
            _ = new AbTest(new TestPlans(config).For(what, default, new TestScene(Overrides.None, true), []), 3, 1, new Random(1)).SecondsLeft;
        foreach(var preset in Presets.All) _ = Presets.Changes(Presets.Of(preset, config)).Count();
    }

    // What this plugin is the first or only one to use: its own code, Dalamud's, and lists or texts made of its own types.
    private static bool Worthwhile(MethodBase method) =>
        method.IsGenericMethod || method.DeclaringType is { } type &&
        (type.IsGenericType || type.Assembly == typeof(Warmup).Assembly || type.Assembly.GetName().Name!.StartsWith("Dalamud", StringComparison.Ordinal));

    private static IEnumerable<MethodBase> Called(MethodBase method, Type[] types, Type[] arguments) {
        if(method.GetMethodBody()?.GetILAsByteArray() is not { } code) yield break;
        for(var at = 0; at < code.Length;) {
            short value = code[at++];
            if(value == 0xFE) value = (short)(0xFE00 | code[at++]);
            if(!Codes.TryGetValue(value, out var op)) yield break;
            if(op.OperandType is OperandType.InlineMethod or OperandType.InlineTok) {
                MethodBase? called = null;
                try {
                    called = method.Module.ResolveMember(BitConverter.ToInt32(code, at), types, arguments) as MethodBase;
                } catch(Exception) {
                    // (not one that exists here)
                }
                if(called != null) yield return called;
            }
            at += op.OperandType switch {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(code, at),
                _ => 4,
            };
        }
    }
}
