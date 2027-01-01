using System.Diagnostics;
using Xunit;
using Xunit.Abstractions;

namespace Aftercore.Tests;

/// <summary>What Aftercore does in every frame has to stay far below anything that could cost FPS. The game's side of it is measured by the test "Aftercore itself" in game.</summary>
public class CostTests(ITestOutputHelper output) {
    [Fact]
    public void Stationary_limits_and_inspector_counters_do_not_allocate() {
        var session = new PhysicsRest();
        var meter = new PhaseAllocations();
        var (_, bytes) = Measure("Stationary physics and phase counters", () => {
            session.Set(10, new(0, 1, 2), 0, 0);
            meter.Switch(Breakdown.HudUpdate);
            meter.Switch(Breakdown.Physics);
            meter.Switch(Breakdown.Bones);
            meter.Finish();
        });
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void Recent_frame_summary_has_no_per_frame_scratch_array() {
        var parts = new float[Breakdown.Count * 2];
        parts[Breakdown.Physics] = 4;
        var recent = new Queue<FrameSample>(Enumerable.Repeat(new FrameSample(10, 1, 0, 0, 0, 0, parts), 1200));
        var (_, bytes) = Measure("Five second summary", () => Summary.Of(recent), 100, 201);
        Assert.True(bytes < 1024, $"{bytes} bytes");
        Assert.Equal(4, Summary.Of(recent).Parts![Breakdown.Physics]);
    }

    // (the middle one of many, so a slow moment of this PC doesn't count)
    private (double Us, double Bytes) Measure(string name, Action once, int warm = 3000, int times = 2001) {
        for(var i = 0; i < warm; i++) once();
        var took = new double[times];
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        for(var i = 0; i < times; i++) {
            var start = Stopwatch.GetTimestamp();
            once();
            took[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        }
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Array.Sort(took);
        output.WriteLine($"{name}: {took[times / 2]:0.00} us, slowest 1% {took[times * 99 / 100]:0.00} us, {bytes / (double)times:0} bytes");
        return (took[times / 2], bytes / (double)times);
    }

    [Fact]
    public void Deciding_what_to_cut() {
        var config = new Configuration { Enabled = true, Usual = Preset.Custom, UseLights = true, UseDistance = true, UsePhysics = true };
        var (gate, scaler, cost, held) = (new CrowdGate(), new Scaler(), new Cost(), new Held<int>());
        var (time, field, sum) = (0.0, 5, 0f);
        var (us, bytes) = Measure("Deciding", () => {
            time += 0.01;
            var now = new Situation(false, false, false, true, gate.Update(time, 30, config.CrowdFrom));
            var wanted = Overrides.Strictest(Presets.Of(Places.Choose(config, now).Preset, config), new(Lights: 0));
            scaler.Add(time, 12, true, config.ScalerSettings(), 40, 60);
            held.Set(ref field, wanted.Lights);
            cost.Add(0.01);
            sum += wanted.Distance ?? 0;
        });
        Assert.True(us < 5, $"{us} us");
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void Adaptive_shadow_decisions_reuse_timing_buffers() {
        var scaler = new Scaler();
        var policy = new CharacterPolicy("Penumbra", false, false);
        var config = new Configuration();
        var scene = new Overrides(Distance: 120, Lights: 2);
        var frame = 0;
        var (_, bytes) = Measure("Adaptive shadows", () => {
            var settings = policy.Scaling(config, Overrides.None, scene, scaler.ActiveShadows, true);
            scaler.Add(frame++ / 90d, 15, true, settings, 20, 20, scaler.ActiveShadows, 16);
        }, 3000, 9001);
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void Scaler_wait_timing_does_not_allocate_per_frame() {
        var breakdown = new Breakdown();
        long t = 0;
        var (_, bytes) = Measure("Present wait only", () => {
            breakdown.Switch(Breakdown.Present, t += 100, (ulong)t);
            breakdown.TakeWaits(t += 100, (ulong)t, 10000, 1);
        });
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void Splitting_a_frame_while_the_stats_are_open() {
        var breakdown = new Breakdown();
        var clock = 0L;
        var (us, bytes) = Measure("Splitting into parts", () => {
            for(var i = 0; i < 200; i++) breakdown.Switch(i % Breakdown.Count, clock += 100, (ulong)clock * 400);
            breakdown.Take(clock += 100, (ulong)clock * 400, 10000, 400);
        });
        Assert.True(us < 20, $"{us} us");
        Assert.True(bytes < 1024, $"{bytes} bytes");
    }

    // (twice a second, in a house full to the last place)
    [Fact]
    public void Choosing_which_furniture_keeps_its_effects() {
        var random = new Random(2);
        var all = Enumerable.Range(1, 600).Select(i => ((nint)i, random.NextSingle() * 900)).ToArray();
        var (found, hidden) = (new List<(nint, float)>(), new HashSet<nint>());
        var (us, bytes) = Measure("Furniture effects", () => {
            found.Clear();
            found.AddRange(all);
            Furniture.Choose(found, 6, hidden);
        }, 500, 501);
        Assert.True(us < 400, $"{us} us");
        Assert.Equal(0, bytes);
    }
}
