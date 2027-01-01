using System.Collections;
using System.Reflection;
using Dalamud.Hooking;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using Task = System.Threading.Tasks.Task;

namespace Aftercore;

internal sealed record OtherPlugin(string Id, string Name, bool HasSettings);

/// <summary>A part of the frame that other plugins put their own code into.</summary>
internal enum Inside { Physics, Bones, Drawing }

/// <summary>
/// Which plugins are loaded, what each of them takes, and who of them is inside the game's work on bones and physics. Nothing
/// here knows a plugin by name. Dalamud keeps a list of all hooks with their addresses, for its own windows. It's only read here,
/// and not at all when a later Dalamud keeps it differently.
/// </summary>
internal sealed unsafe class PluginWatch : IDisposable {
    // BonePhysicsUpdater.Update, and the function that bones are moved in right before drawing. Seen in 2026.11.25.0000.0000.
    private const string PhysicsSignature = "48 89 5C 24 ?? 48 89 6C 24 ?? 48 89 74 24 ?? 57 41 54 41 56 48 83 EC ?? 48 8B 59 ?? 45 33 E4";
    private const string BonesSignature = "E8 ?? ?? ?? ?? 48 81 C3 ?? ?? ?? ?? BF ?? ?? ?? ?? 33 ED";

    private readonly IDalamudPluginInterface plugin;
    private readonly IPluginLog log;
    private readonly Dictionary<nint, Inside> places = new();
    private volatile bool reading, stale = true;
    private readonly PluginTimes times;
    private volatile bool told;
    private long readAt, timedAt;

    /// <summary>The loaded plugins, by name, without this one.</summary>
    public OtherPlugin[] Loaded { get; private set; } = [];
    public bool Ready { get; private set; }
    /// <summary>Internal names of who is hooked where. Null when it can't be read.</summary>
    public IReadOnlyDictionary<Inside, string[]>? Hooks { get; private set; }
    /// <summary>How many functions of the game each plugin has code in, outside of the places above. The most first.</summary>
    public (string Id, int Functions)[] Elsewhere { get; private set; } = [];
    private NativeCode? game;
    /// <summary>Updates and windows of each plugin, this one too. Null: not measured yet.</summary>
    public PluginTime[]? Times { get; private set; }
    public bool TimesProblem { get; private set; }
    /// <summary>The tick in Simple Heels.</summary>
    public bool LivePoseOn { get; private set; }
    private volatile bool checking;
    private bool unreadable;
    private long checkedAt;

    public PluginWatch(IDalamudPluginInterface plugin, IFramework framework, IPluginLog log) {
        (this.plugin, this.log, times) = (plugin, log, new PluginTimes(framework));
    }

    internal void Initialize(NativeCode code) {
        game = code;
        var physics = code.Unique(PhysicsSignature);
        var bones = code.Unique(BonesSignature);
        var drawing = (nint)Manager.MemberFunctionPointers.Render;
        if(physics != 0) places[physics] = Inside.Physics;
        if(bones != 0) places[bones] = Inside.Bones;
        if(code.Contains(drawing)) places[drawing] = Inside.Drawing;
    }

    public void Changed() => (stale, unreadable) = (true, false);

    /// <summary>
    /// Once a frame. While somebody looks, it finds out every two seconds who is there, or at once after a plugin came or went.
    /// That's done away from the game's thread, and only adding up the times isn't.
    /// </summary>
    /// <param name="measure">Also lets Dalamud take the time of every plugin.</param>
    public void Update(long milliseconds, bool looking, bool measure) {
        if(!times.Readable) NoTimes(null);
        try {
            times.Update(looking && measure && !TimesProblem);
            if(!looking) {
                Times = null;
                return;
            }
            if(!measure || TimesProblem) Times = null;
            else if(milliseconds - timedAt >= 1000) {
                timedAt = milliseconds;
                Times = times.Read();
            }
        } catch(Exception ex) {
            NoTimes(ex);
        }
        if(reading || !stale && milliseconds - readAt < 2000) return;
        (reading, stale, readAt) = (true, false, milliseconds);
        Task.Run(Read);
    }

    /// <summary>Once a frame while the window is open, whatever its page. Looks every two seconds, away from the game's thread.</summary>
    public void Check(long milliseconds) {
        if(checking || unreadable || milliseconds - checkedAt < 2000) return;
        (checking, checkedAt) = (true, milliseconds);
        Task.Run(() => {
            try {
                LivePoseOn = LivePose.Ticked(plugin.InstalledPlugins);
            } catch(Exception ex) {
                // (a later version keeps it elsewhere: no warning is better than a wrong one)
                (LivePoseOn, unreadable) = (false, true);
                log.Warning(ex, "The LivePose setting of Simple Heels can't be read.");
            } finally {
                checking = false;
            }
        });
    }

    /// <summary>While windows are drawn.</summary>
    public void Draw() {
        try {
            times.Draw();
        } catch(Exception ex) {
            NoTimes(ex);
        }
    }

    private void NoTimes(Exception? ex) {
        if(TimesProblem) return;
        (TimesProblem, Times) = (true, null);
        log.Warning(ex, "Dalamud's times of plugins can't be read.");
    }

    public void Dispose() {
        try {
            times.Stop();
        } catch(Exception ex) {
            log.Warning(ex, "Could not restore Dalamud profiling flags.");
        }
    }

    private void Read() {
        try {
            var all = plugin.InstalledPlugins.Where(p => p.IsLoaded).ToArray();
            var others = all.Where(p => p.InternalName != plugin.InternalName).ToArray();
            var ids = others.Select(p => p.InternalName).ToHashSet();
            IReadOnlyDictionary<Inside, string[]>? hooks = null;
            (string, int)[] elsewhere = [];
            try {
                var tracked = Tracked().ToArray();
                // (hundreds of hooks, but only as many owners as there are plugins)
                var owners = tracked.Select(t => t.Owner).OfType<Assembly>().Distinct().ToDictionary(a => a, a => plugin.GetPlugin(a)?.InternalName is { } id && ids.Contains(id) ? id : null);
                // (without all three addresses an empty place could just be one that wasn't found)
                if(places.Count == 3) hooks = Sort(tracked, places, a => owners[a]);
                if(game is { } code) elsewhere = Others(tracked, places, a => owners[a], code.Contains);
            } catch(Exception ex) {
                if(!told) log.Warning(ex, "Dalamud's list of hooks can't be read.");
                told = true;
            }
            try {
                times.Find(all);
            } catch(Exception ex) {
                NoTimes(ex);
            }
            Show(others.Select(p => new OtherPlugin(p.InternalName, p.Name, p.HasConfigUi)), hooks, elsewhere);
        } catch(Exception ex) {
            log.Warning(ex, "The list of plugins can't be read.");
        } finally {
            reading = false;
        }
    }

    internal void Show(IEnumerable<OtherPlugin> loaded, IReadOnlyDictionary<Inside, string[]>? hooks, (string, int)[]? elsewhere = null) {
        Loaded = loaded.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        Hooks = hooks;
        Elsewhere = elsewhere ?? [];
        Ready = true;
    }

    public string NameOf(string id) => Loaded.FirstOrDefault(p => p.Id == id)?.Name ?? id;

    private static IEnumerable<(IDalamudHook Hook, Assembly? Owner)> Tracked() {
        const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var manager = typeof(IDalamudHook).Assembly.GetType("Dalamud.Hooking.Internal.HookManager", true)!;
        var all = (IDictionary)manager.GetProperty("TrackedHooks", any)!.GetValue(null)!;
        PropertyInfo? hook = null, code = null;
        foreach(var info in all.Values) {
            hook ??= info!.GetType().GetProperty("Hook", any)!;
            code ??= info!.GetType().GetProperty("Delegate", any)!;
            if(hook.GetValue(info) is IDalamudHook one) yield return (one, (code.GetValue(info) as Delegate)?.Method.Module.Assembly);
        }
    }

    internal static (string Id, int Functions)[] Others(IEnumerable<(IDalamudHook Hook, Assembly? Owner)> hooks, IReadOnlyDictionary<nint, Inside> places, Func<Assembly, string?> nameOf, Func<nint, bool> inGame) =>
        hooks.Where(h => h is { Owner: not null, Hook: { IsDisposed: false, IsEnabled: true } } && !places.ContainsKey(h.Hook.Address) && inGame(h.Hook.Address))
            .Select(h => (Id: nameOf(h.Owner!), h.Hook.Address)).Where(h => h.Id != null).Distinct()
            .GroupBy(h => h.Id!).Select(g => (g.Key, g.Count())).OrderByDescending(g => g.Item2).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToArray();

    internal static Dictionary<Inside, string[]> Sort(IEnumerable<(IDalamudHook Hook, Assembly? Owner)> hooks, IReadOnlyDictionary<nint, Inside> places, Func<Assembly, string?> nameOf) {
        var found = Enum.GetValues<Inside>().ToDictionary(p => p, _ => new SortedSet<string>(StringComparer.OrdinalIgnoreCase));
        foreach(var (hook, owner) in hooks) {
            if(hook.IsDisposed || !places.TryGetValue(hook.Address, out var place) || !hook.IsEnabled) continue;
            if(owner != null && nameOf(owner) is { } id) found[place].Add(id);
        }
        return found.ToDictionary(f => f.Key, f => f.Value.ToArray());
    }
}
