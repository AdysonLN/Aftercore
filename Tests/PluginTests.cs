using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Dalamud.Hooking;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Xunit;

namespace Aftercore.Tests;

public class PluginTests {
    private static void Record(PluginTrial trial, double ms, int around = 40, int noise = 0) {
        var (step, random) = (trial.Step, new Random(7));
        for(var i = 0; i < 100_000 && trial.Step == step; i++) trial.Add(new FrameSample { Ms = (float)(ms + noise * (random.NextDouble() - 0.5)) }, true, around);
        Assert.NotEqual(step, trial.Step);
    }

    private static PluginTrial Trial(double first, double off, double again, int crowdAgain = 40, int noise = 0) {
        var trial = new PluginTrial("PoseTool", "Pose Tool");
        Record(trial, first, noise: noise);
        Assert.Equal(TrialStep.SwitchOff, trial.Step);
        trial.Continue();
        Record(trial, off, noise: noise);
        Assert.Equal(TrialStep.SwitchOn, trial.Step);
        trial.Continue();
        Record(trial, again, crowdAgain, noise);
        Assert.Equal((TrialStep.Done, 1f), (trial.Step, trial.Progress));
        return trial;
    }

    [Fact]
    public void A_plugin_that_costs_time_is_measured() {
        var result = Trial(20.9, 16.1, 20.9, noise: 2).Result();
        Assert.Null(result.Details);
        Assert.True(result is { Clear: true, Crowd: false });
        Assert.Equal(4.8, result.Saved, 0.1);
        Assert.Equal((48, 62), ((int)Math.Round(result.FpsWith), (int)Math.Round(result.FpsWithout)));
    }

    [Fact]
    public void Detailed_trials_match_all_three_legs_and_drop_interrupted_blocks() {
        var trial = new PluginTrial("Example", "Example", true);
        Assert.True(trial.Detailed);
        void Leg(int duration, int multiplier) {
            for(var i = 0; i < 3; i++) trial.Add(new FrameSample { Ms = 1000 }, true, 40);
            trial.Add(new FrameSample { Ms = 400, GcMs = 300 }, true, 40);
            trial.Add(default, false, 40);
            trial.Add(new FrameSample { Ms = 1000 }, true, 40);
            var parts = new float[Breakdown.Count * 2];
            parts[Breakdown.Bones] = 4 * multiplier;
            parts[Breakdown.Count + Breakdown.Bones] = multiplier;
            parts[Breakdown.Physics] = multiplier;
            parts[Breakdown.HudInput] = parts[Breakdown.HudUpdate] = parts[Breakdown.HudDraw] = multiplier;
            var frame = new FrameSample { Ms = duration, Parts = parts, Allocations = new(2000 * multiplier, 0, 0, 1500 * multiplier) };
            for(var i = 0; i < PluginTrial.Seconds * 1000 / duration; i++)
                trial.Add(i % 2 == 0 ? frame : frame with { GcMs = 2 }, true, 40);
        }
        Leg(20, 2);
        trial.Continue();
        Leg(10, 0);
        trial.Continue();
        Leg(25, 4);
        var rows = trial.Result().Details!.ToDictionary(r => r.Name);
        Assert.Equal(22.5, rows["P95 (ms)"].On);
        Assert.Equal(12.5, rows["P99 (ms)"].Saved);
        Assert.Equal(9, rows["Bones (ms)"].Saved);
        Assert.Equal(3, rows["Physics (ms)"].Saved);
        Assert.Equal(9, rows["HUD (ms)"].Saved);
        Assert.Equal(4.5, rows["Bones (KB)"].Saved);
        Assert.Equal(6, rows["HUD (KB)"].Saved);
        Assert.Equal(0, rows["Physics (KB)"].Saved);
        Assert.Equal(1, rows["GC pause (ms)"].On);
        Assert.Equal(25, rows["Frame with GC (ms)"].Again);
        Assert.Equal(10, rows["Frame without GC (ms)"].Off);
        Assert.Contains("Bones (KB),3.000,0.000,6.000,4.500,4.500", trial.Report(default, 120));
    }

    [Fact]
    public void Detailed_trial_accumulation_reuses_its_storage() {
        var details = new TrialDetails();
        var sample = new FrameSample { Ms = 10, Parts = new float[Breakdown.Count * 2], Allocations = new PhaseBytes() };
        void RecordLeg() {
            for(var i = 0; i < 1500; i++) details.Add(sample);
            details.FinishBlock(0, true);
        }
        RecordLeg();
        var before = GC.GetAllocatedBytesForCurrentThread();
        RecordLeg();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Missing_bone_counters_do_not_look_like_a_saving() {
        var trial = new PluginTrial("Example", "Example", true);
        var frame = new FrameSample { Ms = 20, Parts = new float[Breakdown.Count * 2], Allocations = new PhaseBytes() };
        for(var leg = 0; leg < 3; leg++) {
            trial.Continue();
            for(var i = 0; i < 3; i++) trial.Add(new FrameSample { Ms = 1000 }, true, 40);
            for(var i = 0; i < PluginTrial.Seconds * 50; i++)
                trial.Add(leg == 1 && i == 0 ? frame with { Missing = TimingGaps.Bones } : frame, true, 40);
        }
        var rows = trial.Result().Details!.ToDictionary(r => r.Name);
        Assert.Null(rows["Bones (ms)"].Saved);
        Assert.Null(rows["Bones (KB)"].Off);
        Assert.Equal(0, rows["Physics (ms)"].Off);
        Assert.Equal(0, rows["GC pause (ms)"].On);
        Assert.Null(rows["Frame with GC (ms)"].On);
        Assert.Contains("Bones (ms),0.000,n/a,0.000,0.000,n/a", trial.Report(default, 120));
    }

    // Somebody left meanwhile: on, off and on again just gets faster each time
    [Fact]
    public void A_scene_that_changes_by_itself_is_no_proof() => Assert.False(Trial(20, 18, 16).Result().Clear);

    [Fact]
    public void Another_crowd_is_told() {
        var trial = Trial(20, 16, 20, crowdAgain: 50);
        Assert.True(trial.Result().Crowd);
        Assert.False(trial.Result().Clear);
        Assert.Contains("| unclear", trial.Report(new ReportScene(), 60));
        Assert.Contains("more than a tenth", trial.Report(new ReportScene(), 60));
    }

    [Fact]
    public void Alternating_frame_times_have_the_same_median_as_a_steady_run() {
        var trial = new PluginTrial("Example", "Example");
        void Alternating() {
            for(var i = 0; i < 3; i++) trial.Add(new FrameSample { Ms = 1000 }, true, 40);
            for(var i = 0; i < 25 * PluginTrial.Seconds; i++) {
                trial.Add(new FrameSample { Ms = 10 }, true, 40);
                trial.Add(new FrameSample { Ms = 30 }, true, 40);
            }
        }
        Alternating();
        trial.Continue();
        Record(trial, 20);
        trial.Continue();
        Alternating();
        Assert.Equal(0, trial.Result().Saved);
        Assert.False(trial.Result().Clear);
    }

    [Fact]
    public void Only_usable_frames_count_and_only_while_recording() {
        var trial = new PluginTrial("StudioTool", "StudioTool");
        for(var i = 0; i < 10_000; i++) trial.Add(new FrameSample { Ms = 16 }, false, 40);
        Assert.Equal((TrialStep.With, 0f), (trial.Step, trial.Progress));
        trial.Continue();
        Assert.Equal(TrialStep.With, trial.Step);
        Record(trial, 16);
        for(var i = 0; i < 10_000; i++) trial.Add(new FrameSample { Ms = 16 }, true, 40);
        Assert.Equal(TrialStep.SwitchOff, trial.Step);
        Assert.Throws<InvalidOperationException>(() => trial.Result());
    }

    [Fact]
    public void Hooks_are_sorted_by_place_and_owner() {
        static IDalamudHook Hook(nint at, bool enabled = true, bool disposed = false) =>
            Stub.Of<IDalamudHook>(("get_Address", () => at), ("get_IsEnabled", () => enabled), ("get_IsDisposed", () => disposed));
        var (mine, other) = (typeof(Plugin).Assembly, typeof(object).Assembly);
        var found = PluginWatch.Sort(new[] { (Hook(1), mine), (Hook(1), mine), (Hook(2, enabled: false), mine), (Hook(3, disposed: true), mine), (Hook(3), other), (Hook(3), null), (Hook(9), mine) },
            new Dictionary<nint, Inside> { [1] = Inside.Physics, [2] = Inside.Bones, [3] = Inside.Drawing }, owner => owner == mine ? "Mine" : null);
        Assert.Equal(new[] { "Mine" }, found[Inside.Physics]);
        Assert.Empty(found[Inside.Bones]);
        Assert.Empty(found[Inside.Drawing]);
    }

    [Fact]
    public void Every_plugin_with_code_in_the_game_is_named() {
        static IDalamudHook Hook(nint at, bool enabled = true) => Stub.Of<IDalamudHook>(("get_Address", () => at), ("get_IsEnabled", () => enabled), ("get_IsDisposed", () => false));
        var (first, second, dalamud) = (typeof(Plugin).Assembly, typeof(PluginTests).Assembly, typeof(object).Assembly);
        var found = PluginWatch.Others(new[] { (Hook(1), first), (Hook(10), first), (Hook(11), second), (Hook(12), second), (Hook(12), second), (Hook(13, false), first), (Hook(500), first), (Hook(14), dalamud), (Hook(15), null) },
            new Dictionary<nint, Inside> { [1] = Inside.Physics }, owner => owner == first ? "First" : owner == second ? "Second" : null, at => at < 100);
        Assert.Equal(new[] { ("Second", 2), ("First", 1) }, found);
    }

    // The real list of the Dalamud this is built against. A player's newer one may differ, then the tab says so.
    [Fact]
    public void Dalamud_still_keeps_its_list_of_hooks() {
        var manager = typeof(IDalamudHook).Assembly.GetType("Dalamud.Hooking.Internal.HookManager", true)!;
        var list = manager.GetProperty("TrackedHooks", Any)!.PropertyType;
        Assert.True(typeof(System.Collections.IDictionary).IsAssignableFrom(list));
        var info = list.GetGenericArguments()[1];
        Assert.True(typeof(IDalamudHook).IsAssignableFrom(info.GetProperty("Hook", Any)!.PropertyType));
        Assert.True(typeof(Delegate).IsAssignableFrom(info.GetProperty("Delegate", Any)!.PropertyType));
    }

    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static object New(string type) => RuntimeHelpers.GetUninitializedObject(typeof(IDalamudHook).Assembly.GetType(type, true)!);
    private static void Tick(IFramework _) { }

    // With Dalamud's own classes, put together like in the game
    [Fact]
    public void Times_of_a_plugin_are_found_in_Dalamud() {
        var (framework, scoped, local, face, builder, windows) = (New("Dalamud.Game.Framework"), New("Dalamud.Game.FrameworkPluginScoped"), New("Dalamud.Plugin.Internal.Types.LocalPlugin"),
            New("Dalamud.Plugin.DalamudPluginInterface"), New("Dalamud.Interface.UiBuilder"), New("Dalamud.Interface.PluginDrawStatistics"));
        foreach(var one in new[] { framework, local, face, builder }) GC.SuppressFinalize(one);
        var manifest = local.GetType().GetField("manifest", Any)!;
        var named = Activator.CreateInstance(manifest.FieldType)!;
        named.GetType().GetProperty("InternalName", Any)!.SetValue(named, "Somebody");
        manifest.SetValue(local, named);
        Stage.Set(windows, "AverageDrawTime", Stopwatch.Frequency / 2000);
        Stage.Set(builder, "PluginDrawStatistics", windows);
        Stage.Set(face, "uiBuilder", builder);
        Stage.Set(local, "dalamudInterface", face);
        Stage.Set(scoped, "plugin", local);
        Stage.Set(scoped, "frameworkService", framework);
        Stage.Set(scoped, "Update", (IFramework.OnUpdateDelegate)Tick);
        Stage.Set(framework, "Update", scoped.GetType().GetMethod("OnUpdateForward", Any)!.CreateDelegate<IFramework.OnUpdateDelegate>(scoped));
        var (updates, draws) = (framework.GetType().GetProperty("StatsEnabled", Any)!, builder.GetType().GetProperty("DoStats", Any)!);
        var history = (Dictionary<string, List<double>>)framework.GetType().GetProperty("StatsHistory", Any)!.GetValue(null)!;
        var (key, drawsBefore) = ($"{typeof(PluginTests).FullName}::{nameof(Tick)}", draws.GetValue(null));
        try {
            draws.SetValue(null, false);
            history[key] = Enumerable.Repeat(50.0, 200).Concat(Enumerable.Repeat(0.25, 100)).ToList();
            var times = new PluginTimes((IFramework)scoped);
            Assert.True(times.Readable);
            times.Find([(IExposedPlugin)Activator.CreateInstance(typeof(IDalamudHook).Assembly.GetType("Dalamud.Plugin.ExposedPlugin", true)!, local)!]);

            times.Update(false);
            times.Draw();
            Assert.Equal((false, false), (updates.GetValue(null), draws.GetValue(null)));
            times.Update(true);
            // (within an update only the windows, or Dalamud fails in its own)
            Assert.Equal((false, true), (updates.GetValue(null), draws.GetValue(null)));
            times.Draw();
            Assert.Equal(true, updates.GetValue(null));
            Assert.Null(times.Read());
            for(var i = 0; i < 100; i++) times.Update(true);
            var one = Assert.Single(times.Read()!);
            Assert.Equal(("Somebody", 0.25f, 0.5f), (one.Id, one.UpdateMs, one.DrawMs));
            times.Stop();
            Assert.Equal((false, false), (updates.GetValue(null), draws.GetValue(null)));
            // (the player has them on in /xlstats: they stay on)
            updates.SetValue(null, true);
            times.Update(true);
            times.Draw();
            times.Update(false);
            Assert.Equal((true, false), (updates.GetValue(null), draws.GetValue(null)));
        } finally {
            history.Remove(key);
            updates.SetValue(null, false);
            draws.SetValue(null, drawsBefore);
        }
    }

    private sealed class Settings { public bool LivePoseEnabled = true; }
    private sealed class Heels { public static Settings Config { get; } = new(); }
    private sealed class Renamed { public static object Config { get; } = new(); }

    [Fact]
    public void The_LivePose_tick_is_read_from_the_running_plugin() {
        var local = New("Dalamud.Plugin.Internal.Types.LocalDevPlugin");
        GC.SuppressFinalize(local);
        var declared = typeof(IDalamudHook).Assembly.GetType("Dalamud.Plugin.Internal.Types.LocalPlugin", true)!;
        var manifest = declared.GetField("manifest", Any)!;
        var named = Activator.CreateInstance(manifest.FieldType)!;
        named.GetType().GetProperty("InternalName", Any)!.SetValue(named, LivePose.Plugin);
        manifest.SetValue(local, named);
        declared.GetProperty("State", Any)!.SetValue(local, Enum.Parse(declared.GetProperty("State", Any)!.PropertyType, "Loaded"));
        var heels = (IExposedPlugin)Activator.CreateInstance(typeof(IDalamudHook).Assembly.GetType("Dalamud.Plugin.ExposedPlugin", true)!, local)!;
        var instance = declared.GetField("instance", Any)!;
        Assert.False(LivePose.Ticked([]));
        Assert.False(LivePose.Ticked([heels]));      // (still loading)
        instance.SetValue(local, new Heels());
        Assert.True(LivePose.Ticked([heels]));
        Heels.Config.LivePoseEnabled = false;
        Assert.False(LivePose.Ticked([heels]));
        instance.SetValue(local, new Renamed());
        Assert.Throws<MissingMemberException>(() => LivePose.Ticked([heels]));
    }

    // What a player would take as an accusation has to come from their own PC
    [Fact]
    public void No_plugin_is_known_by_name_but_the_one_with_LivePose() {
        var code = Directory.GetFiles(Path.Combine(Root(), "src"), "*.cs", SearchOption.AllDirectories).Where(f => Path.GetFileName(f).Contains("Plugin"));
        foreach(var file in code) Assert.DoesNotMatch("\"SimpleHeels|\"LivePose|Customize|Brio|Slappy", File.ReadAllText(file));
    }

    private static string Root([CallerFilePath] string here = "") => Path.GetDirectoryName(Path.GetDirectoryName(here))!;
}
