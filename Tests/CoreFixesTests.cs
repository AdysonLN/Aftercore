using System.Reflection;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Plugin.Services;
using Xunit;

namespace Aftercore.Tests;

public class GameVersionTests {
    private const string Next = "2027.02.01.0000.0000";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void An_empty_version_is_neither_a_patch_nor_saved(string? version) {
        var config = new Configuration { Enabled = true, GameVersion = GameVersion.Built };
        Assert.Null(GameVersion.Check(config, version));
        Assert.True(config.Enabled);
        Assert.Equal(GameVersion.Built, config.GameVersion);
    }

    [Theory]
    [InlineData(GameVersion.Built, GameVersion.Built, false, true)]
    [InlineData(GameVersion.Built, Next, true, false)]
    [InlineData("", GameVersion.Built, false, true)]      // saved by 0.8.0 without a version
    [InlineData("", Next, true, false)]
    [InlineData(Next, GameVersion.Built + "\r\n", true, false)]
    public void Only_another_version_switches_it_off(string saved, string now, bool updated, bool enabled) {
        var config = new Configuration { Enabled = true, GameVersion = saved };
        Assert.Equal(updated, GameVersion.Check(config, now));
        Assert.Equal((enabled, now.Trim()), (config.Enabled, config.GameVersion));
        Assert.False(GameVersion.Check(config, now));
    }

    [Fact]
    public void A_patch_while_it_was_off_is_no_news() =>
        Assert.False(GameVersion.Check(new Configuration { Enabled = false, GameVersion = GameVersion.Built }, Next));
}

public class RenderThreadTests {
    private static FrameSample Frame(float ms, float busy, float render) => new(ms, busy, 0, 0, 0, 0, PresentWait: 0) { RenderWait = render };

    [Fact]
    public void The_wait_for_the_render_thread_counts_as_load_but_not_as_work() {
        var frame = Frame(25, 0.52f, 11);
        Assert.Equal(25 * 0.52f / 0.85f, frame.ScalingMs, 3);
        Assert.Equal(25, frame.LoadMs, 3);
        Assert.Equal(frame.ScalingMs, (frame with { RenderWait = 0 }).LoadMs);
        Assert.Equal(frame.ScalingMs, (frame with { Missing = TimingGaps.RenderThread }).LoadMs);
        // (a frame limit sleeps elsewhere)
        Assert.True(Frame(33.3f, 0.3f, 0).LoadMs < 12);
        var parts = new float[2 * Breakdown.Count];
        parts[Breakdown.Count + Breakdown.Handover] = 11;
        Assert.Equal(frame.LoadMs, (frame with { Parts = parts, RenderWait = null }).LoadMs);
    }

    private static readonly ScalerSettings All = new(16.7f, true, ShadowStep.Lamps, true, 30);

    private static void Run(Scaler scaler, double until, ref double now, Func<FrameSample> next, ScalerSettings settings) {
        while(now < until) {
            var frame = next();
            now += frame.Ms / 1000;
            scaler.Add(now, frame.ScalingMs, true, settings, 90, 90, scaler.ActiveShadows, frame.Ms, frame.LoadMs);
        }
    }

    [Fact]
    public void It_tries_shadows_alone_and_keeps_them_when_the_wait_gets_shorter() {
        var (scaler, now) = (new Scaler(), 0d);
        Run(scaler, 15, ref now, () => scaler.Shadows ? Frame(15, 0.8f, 1) : Frame(25, 0.52f, 11), All);
        Assert.Equal((ShadowStep.Lamps, ShadowStep.None, false, null), (scaler.ActiveShadows, scaler.PendingShadow, scaler.Physics, scaler.Characters));
        Assert.False(scaler.RenderBound);
    }

    [Fact]
    public void It_puts_them_back_when_the_graphics_card_was_the_reason_and_says_so() {
        var (scaler, now) = (new Scaler(), 0d);
        Run(scaler, 20, ref now, () => Frame(25, 0.52f, 11), All);
        Assert.False(scaler.Cutting);
        Assert.True(scaler.RenderBound);
        Assert.False(scaler.Exhausted);
        scaler.Reset();
        Assert.False(scaler.RenderBound);
    }

    [Fact]
    public void A_frame_limit_is_still_no_reason_to_cut() {
        var (scaler, now) = (new Scaler(), 0d);
        Run(scaler, 20, ref now, () => Frame(33.3f, 0.3f, 0), All);
        Assert.False(scaler.Cutting || scaler.RenderBound || scaler.Exhausted);
    }
}

public class TestSceneTests {
    private static readonly CharacterPolicy Free = new(null, false, false);

    [Fact]
    public void A_test_leaves_out_what_cant_change_anything_here() {
        var left = new List<string>();
        var inside = new TestScene(new Overrides(Distance: 0, Lights: 2), false);
        var plan = new TestPlans(new Configuration()).For(TestOf.Controls, Free, inside, left);
        Assert.Equal(["Cascades 1", "Distance 40", "At most 60 characters", "No furniture effects"], left);
        Assert.Contains(plan, v => v.Overrides.Lights == 0);
        Assert.Equal(Overrides.None, plan[0].Overrides);
    }

    [Fact]
    public void Both_shadow_changes_at_once_say_nothing_new_without_a_sun() {
        var plan = new TestPlans(new Configuration()).For(TestOf.Shadows, Free, new TestScene(new Overrides(Distance: 0, Lights: 2), true));
        Assert.Equal(["Vanilla", "No lamp shadows"], plan.Select(v => v.Name));
    }

    [Fact]
    public void Presets_keep_their_values_and_Aftercores_own_test_stays_whole() {
        var nothing = new TestScene(new Overrides(Distance: 0, Lights: 0, Characters: CharacterShadows.Nobody), false);
        var config = new Configuration();
        Assert.Equal(3, new TestPlans(config).For(TestOf.Aftercore, Free, nothing).Length);
        Assert.Contains(new TestPlans(config).For(TestOf.Presets, Free, nothing), v => v.Overrides == Free.Filter(Presets.Of(Preset.Maximum, config)));
    }

    [Fact]
    public void Three_rounds_from_an_older_version_become_five() {
        var config = new Configuration { Version = 2, TestRounds = 3, Usual = Preset.Light, UseLights = true };
        config.Migrate();
        Assert.Equal((5, Preset.Light, false), (config.TestRounds, config.Usual, config.Enabled));
        config.TestRounds = 3;
        config.Migrate();
        Assert.Equal(3, config.TestRounds);
    }

    [Fact]
    public void Reports_name_the_hardware_and_what_was_left_out() {
        Assert.Contains($"{Environment.ProcessorCount} threads", Hardware.Cpu);
        Assert.NotEmpty(Hardware.Gpu);
        var test = new AbTest([new("A", Overrides.None)], 1, 1, new Random(6));
        test.Add(0, default, true);
        test.Add(4, new(10, 1, 0, 0, 0, 0), true);
        var text = TestReport.Format(test, test.Results(), new ReportScene { Cpu = "Some CPU", Gpu = "Some GPU", Skipped = ["Distance 40"] }, "");
        Assert.Contains("CPU Some CPU | GPU Some GPU", text);
        Assert.Contains("nothing for them to change here | Distance 40", text);
    }

    [Fact]
    public void The_inspector_separates_preparing_physics_from_the_rest() {
        var capture = new BaselineCapture();
        var parts = new float[2 * Breakdown.Count];
        parts[Breakdown.Physics] = 7;
        for(var i = 0; i <= 200; i++)
            capture.Add(i * 0.1, new FrameSample(20, 1, 0, 0, 0, 0, parts) { Preparation = new(120, 3) }, true, default, default);
        Assert.Contains("typical 120.0 skeletons/frame, 3.000 ms preparing, 4.000 ms for the rest", capture.Report(default(ReportScene) with { Zone = 1 }));
    }

    [Theory]
    [InlineData(40, "other threads | typical 40.0 skeletons/frame, 2.500 ms added up")]
    [InlineData(0, "the watched function never ran")]
    public void The_inspector_tells_other_threads_from_nothing_seen(int others, string expected) {
        var capture = new BaselineCapture();
        for(var i = 0; i <= 200; i++)
            capture.Add(i * 0.1, new FrameSample(20, 1, 0, 0, 0, 0, new float[2 * Breakdown.Count]) { Preparation = new(0, 0, others, others / 16f) }, true, default, default);
        Assert.Contains(expected, capture.Report(default(ReportScene) with { Zone = 1 }));
    }

    [Fact]
    public void Skeletons_prepared_on_other_threads_are_counted_apart() {
        var profiler = (Profiler)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Profiler));
        profiler.Prepared(System.Diagnostics.Stopwatch.Frequency / 1000, true);
        Parallel.For(0, 1000, _ => profiler.Prepared(System.Diagnostics.Stopwatch.Frequency / 1000, false));
        Assert.Equal(new PhysicsPreparation(1, 1, 1000, 1000), profiler.TakePreparation());
        Assert.Equal(default, profiler.TakePreparation());
    }

    [Fact]
    public void Worker_counts_and_time_always_land_in_the_same_frame() {
        var profiler = (Profiler)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Profiler));
        const int calls = 100_000;
        var ticks = System.Diagnostics.Stopwatch.Frequency / 1000;
        var worker = Task.Run(() => {
            for(var i = 0; i < calls; i++) profiler.Prepared(ticks, false);
        });
        var total = 0;
        do {
            var sample = profiler.TakePreparation();
            Assert.Equal(sample.OtherSkeletons, sample.OtherMs, 2);
            total += sample.OtherSkeletons;
        } while(!worker.IsCompleted);
        var last = profiler.TakePreparation();
        Assert.Equal(last.OtherSkeletons, last.OtherMs, 2);
        Assert.Equal(calls, total + last.OtherSkeletons);
    }

    // Everything but the commands is missing on purpose: nothing else may be asked before.
    [Fact]
    public void A_second_copy_refuses_to_start() {
        var commands = Stub.Of<Dalamud.Plugin.Services.ICommandManager>(("AddHandler", () => false));
        var error = Assert.Throws<InvalidOperationException>(() => new Plugin(null!, commands, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!));
        Assert.Contains("Another copy of Aftercore", error.Message);
    }

    [Fact]
    public void Everything_is_compiled_before_the_window_can_be_opened() => Assert.True(Warmup.Run() > 1000);
}

public class StatusBarTests {
    public class Entry : DispatchProxy {
        public readonly Dictionary<string, object?> Values = new();
        public int Writes, Removed;
        protected override object? Invoke(MethodInfo? method, object?[]? arguments) {
            var name = method!.Name;
            if(name == "Remove") Removed++;
            if(name.StartsWith("set_")) (Values[name[4..]], Writes) = (arguments![0], Writes + 1);
            return name.StartsWith("get_") ? Values.GetValueOrDefault(name[4..]) : null;
        }
    }

    [Fact]
    public void It_shows_the_state_only_when_asked_and_writes_only_changes() {
        var entry = DispatchProxy.Create<IDtrBarEntry, Entry>();
        var seen = (Entry)(object)entry;
        var (asked, opened, toggled) = (0, 0, 0);
        var bar = Stub.Of<IDtrBar>(("Get", () => { asked++; return entry; }));
        var status = new StatusBar(bar, () => opened++, () => toggled++, Stub.Of<IPluginLog>());
        status.Update(false, true, false, Preset.Light);
        Assert.Equal(0, asked);
        status.Update(true, true, false, Preset.Light);
        Assert.EndsWith(" On", seen.Values["Text"]!.ToString());
        Assert.Contains("Light", seen.Values["Tooltip"]!.ToString());
        var writes = seen.Writes;
        for(var i = 0; i < 100; i++) status.Update(true, true, false, Preset.Light);
        Assert.Equal(writes, seen.Writes);
        status.Update(true, true, true, Preset.Light);
        Assert.EndsWith(" Paused", seen.Values["Text"]!.ToString());
        status.Update(true, false, true, Preset.Light);
        Assert.EndsWith(" Off", seen.Values["Text"]!.ToString());
        var click = (Delegate)seen.Values["OnClick"]!;
        var with = click.Method.GetParameters()[^1].ParameterType;
        foreach(var type in new[] { MouseClickType.Left, MouseClickType.Right }) {
            var data = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(with);
            Stage.Set(data, "ClickType", type);
            click.DynamicInvoke(data);
        }
        Assert.Equal((1, 1), (opened, toggled));
        status.Update(false, false, false, Preset.Light);
        Assert.Equal(1, seen.Removed);
    }

    [Fact]
    public void A_name_thats_taken_is_tried_once() {
        var asked = 0;
        var status = new StatusBar(Stub.Of<IDtrBar>(("Get", () => { asked++; throw new ArgumentException("taken"); })), () => { }, () => { }, Stub.Of<IPluginLog>());
        for(var i = 0; i < 10; i++) status.Update(true, i % 2 == 0, false, Preset.Light);
        Assert.Equal(1, asked);
    }
}
