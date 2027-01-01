using System.Collections;
using System.Diagnostics;
using System.Reflection;
using Dalamud.Hooking;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace Aftercore;

/// <summary>What one plugin takes of a frame, on average.</summary>
internal readonly record struct PluginTime(string Id, float UpdateMs, float DrawMs) {
    public float Ms => UpdateMs + DrawMs;
}

/// <summary>
/// The times Dalamud takes of every plugin's updates and windows, the ones in /xlstats. They're only taken while somebody looks,
/// and what was switched on here is switched off again.
/// </summary>
internal sealed class PluginTimes(IFramework framework) {
    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const int Frames = 100;     // (Dalamud's own average of the windows has as many)
    private sealed record Meter(string Id, string[] Handlers, object? Windows);
    private sealed record Switch(Func<bool> On, Action<bool> Set);

    private static readonly Assembly Dalamud = typeof(IDalamudHook).Assembly;
    private readonly Switch? updates = Find("Dalamud.Game.Framework", "StatsEnabled"), draws = Find("Dalamud.Interface.UiBuilder", "DoStats");
    private readonly PropertyInfo? history = Dalamud.GetType("Dalamud.Game.Framework")?.GetProperty("StatsHistory", Any),
        average = Dalamud.GetType("Dalamud.Interface.PluginDrawStatistics")?.GetProperty("AverageDrawTime", Any);
    private volatile Meter[] meters = [];
    private bool wanted, ownUpdates, ownDraws;
    private int frames;

    public bool Readable => updates != null && draws != null && history != null && average != null;

    /// <summary>In the game's update. Windows aren't drawn there, so taking their time can't begin half way.</summary>
    public void Update(bool want) {
        if(!Readable || !want && !wanted) return;
        wanted = want;
        if(!want) {
            Stop();
            return;
        }
        ownDraws |= SwitchOn(draws!);
        if(updates!.On()) frames++;
    }

    /// <summary>While windows are drawn. Begun within an update, Dalamud would look for entries that it doesn't have yet.</summary>
    public void Draw() {
        if(wanted) ownUpdates |= SwitchOn(updates!);
    }

    private static Switch? Find(string type, string name) => Dalamud.GetType(type)?.GetProperty(name, Any) is { GetMethod: { IsStatic: true } get, SetMethod: { } set } found && found.PropertyType == typeof(bool)
        ? new(get.CreateDelegate<Func<bool>>(), set.CreateDelegate<Action<bool>>()) : null;

    private static bool SwitchOn(Switch what) {
        if(what.On()) return false;
        what.Set(true);
        return true;
    }

    public void Stop() {
        var (stopUpdates, stopDraws) = (ownUpdates, ownDraws);
        (wanted, ownUpdates, ownDraws, frames) = (false, false, false, 0);
        try {
            if(stopUpdates) updates!.Set(false);
        } finally {
            if(stopDraws) draws!.Set(false);
        }
    }

    /// <summary>Finds out whose each of the times is. Changes nothing, and can run on any thread.</summary>
    public void Find(IEnumerable<IExposedPlugin> loaded) {
        if(!Readable) return;
        var handlers = new Dictionary<string, string[]>();
        var all = Of(Of(framework, "frameworkService"), "Update") as Delegate;
        foreach(var one in all?.GetInvocationList() ?? []) {
            if(one.Target?.GetType() != framework.GetType() || Of(one.Target, "Update") is not Delegate its) continue;
            handlers[(string)Of(Of(one.Target, "plugin"), "InternalName")!] = its.GetInvocationList().Select(Name).ToArray();
        }
        meters = loaded.Select(p => new Meter(p.InternalName, handlers.GetValueOrDefault(p.InternalName) ?? [],
            Of(Of(Of(Local(p)?.Value, "DalamudInterface"), "LocalUiBuilder"), "PluginDrawStatistics"))).ToArray();
    }

    /// <summary>Dalamud's own entry behind what it shows to plugins.</summary>
    internal static (Type Declared, object Value)? Local(IExposedPlugin plugin) {
        var field = plugin.GetType().GetFields(Any).First(f => f.FieldType.Name == "LocalPlugin");
        return field.GetValue(plugin) is { } local ? (field.FieldType, local) : null;
    }

    // (Dalamud names them like this, in Framework.ProfileAndInvoke)
    private static string Name(Delegate one) => $"{one.Method.DeclaringType?.FullName ?? one.Target}::{one.Method.Name}";

    internal static object? Of(object? target, string name) => target == null ? null :
        target.GetType().GetProperty(name, Any) is { } property ? property.GetValue(target) :
        (target.GetType().GetField(name, Any) ?? throw new MissingMemberException(target.GetType().Name, name)).GetValue(target);

    /// <summary>The slowest first. Null while there isn't enough yet. Only on the game's thread, Dalamud writes there.</summary>
    public PluginTime[]? Read() => !Readable || frames < Frames || meters.Length == 0 ? null : Sum((IDictionary)history!.GetValue(null)!);

    private PluginTime[] Sum(IDictionary times) => meters.Select(m => new PluginTime(m.Id, m.Handlers.Sum(h => Recent(times[h] as List<double>)),
        m.Windows != null && average!.GetValue(m.Windows) is long and > 0 and var ticks ? (float)(ticks * 1000.0 / Stopwatch.Frequency) : 0)).OrderByDescending(t => t.Ms).ToArray();

    internal static float Recent(List<double>? times) {
        if(times is not { Count: > 0 }) return 0;
        var (sum, from) = (0.0, Math.Max(0, times.Count - Frames));
        for(var i = from; i < times.Count; i++) sum += times[i];
        return (float)(sum / (times.Count - from));
    }
}
