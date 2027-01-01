using Xunit;

namespace Aftercore.Tests;

public class BaselineCaptureTests {
    [Fact]
    public void Allocation_counters_exclude_nested_phases_and_reset_after_a_frame() {
        var meter = new PhaseAllocations();
        meter.Switch(Breakdown.HudUpdate);
        GC.KeepAlive(new byte[512]);
        meter.Switch(Breakdown.Bones);
        GC.KeepAlive(new byte[8192]);
        meter.Switch(Breakdown.HudUpdate);
        GC.KeepAlive(new byte[512]);
        meter.Switch(Breakdown.Physics);
        GC.KeepAlive(new byte[2048]);
        meter.Switch(Breakdown.SkeletonAnimation);
        GC.KeepAlive(new byte[1024]);
        var result = meter.Finish();
        Assert.InRange(result.Hud, 1024, 2047);
        Assert.InRange(result.Animation, 1024, 2047);
        Assert.InRange(result.Physics, 2048, 4095);
        Assert.True(result.Bones >= 8192);
        Assert.Equal(default, meter.Finish());
    }

    [Fact]
    public void Inspector_reports_allocation_deltas_without_fabricating_missing_bone_data() {
        var capture = new BaselineCapture();
        var parts = new float[2 * Breakdown.Count];
        for(var i = 0; i <= 20; i++) {
            var sample = new FrameSample(i == 8 ? 100 : 12, 1, 0, 0, 0, 0, parts) {
                Missing = TimingGaps.Bones,
                Allocations = new(i == 8 ? 2048 : 32, 0, 128, 0)
            };
            capture.Add(i, sample, true, Settings, default);
        }
        var report = capture.Report(Scene);
        Assert.Contains("drawing\",32.0,2048.0,2016.0", report);
        Assert.Contains("physics\",128.0,128.0,0.0", report);
        Assert.DoesNotContain("\"Shared bone processing\",0.0", report);
        Assert.Contains("Shared bone processing | call counts unavailable", report);
    }

    private static readonly CaptureSettings Settings = new(Preset.Balanced, new Overrides(Lights: 0), 100, true);
    private static readonly ReportScene Scene = new(DateTime.UnixEpoch, "test", 1251, 9, "Penumbra", false, 3, 0.01);

    [Fact]
    public void Context_is_sampled_only_at_boundaries_of_usable_intervals() {
        var capture = new BaselineCapture();
        var reads = 0;
        CaptureContext Read() {
            reads++;
            return new(new(9, reads), new(2, 1), reads * 1048576L, reads * 2, reads, 0);
        }
        var frame = new FrameSample(10, 1, 0, 0, 0, 0);
        for(var i = 0; i <= 30; i++) capture.Add(i, frame, i != 9, Settings, default, Read);
        Assert.Equal(3, reads);
        var report = capture.Report(Scene);
        Assert.Contains("Hotbars at start | standard visible 2, hidden 7", report);
        Assert.Contains("Hotbars at end | standard visible 3, hidden 6", report);
        Assert.Contains("1.00 MiB | GC counts by generation 2, 1, 0", report);
    }

    [Fact]
    public void Slowest_frames_are_ranked_by_elapsed_time_and_split_into_active_and_waiting() {
        var capture = new BaselineCapture();
        for(var i = 0; i <= 100; i++) {
            var slow = i % 20 == 5;
            var parts = new float[2 * Breakdown.Count];
            parts[Breakdown.Bones] = slow ? 10 : 2;
            parts[Breakdown.Bones + Breakdown.Count] = slow ? 3 : 1;
            capture.Add(i / 5.0, new(slow ? 25 : 10, 0.8f, 0, 0, 0, 0, parts) { BoneCalls = slow ? 4 : 2 }, true, Settings, new(9, 14, 0));
        }
        var report = capture.Report(Scene);
        Assert.Contains("Typical 95 frames | slowest 5% 5 frames", report);
        Assert.Contains("Over budget 5 frames", report);
        Assert.Contains("\"Shared bone processing\",1.000,7.000,6.000,1.000,3.000", report);
        Assert.Contains("Mean shown 9.0 of 14.0", report);
        Assert.Contains("typical 2.00 calls/frame, 500.00 active us/call | slow 4.00 calls/frame, 1750.00 active us/call", report);
        Assert.Contains("Lamp views | call counts unavailable", report);
        Assert.Contains("managed allocation breakdown unavailable", report);
    }

    [Fact]
    public void Focus_loss_and_scaler_changes_restart_the_whole_capture() {
        var capture = new BaselineCapture();
        var changed = Settings with { Applied = new Overrides(Distance: 20, Lights: 0) };
        var frame = new FrameSample(10, -1, 0, 0, 0, 0);
        capture.Add(0, frame, true, Settings, default);
        capture.Add(15, frame, true, Settings, default);
        capture.Add(16, frame, false, Settings, default);
        capture.Add(55, frame, true, Settings, default);
        Assert.Equal(0, capture.Elapsed);
        capture.Add(61, frame, true, Settings, default);
        capture.Add(65, frame, true, changed, default);
        capture.Add(84, frame, true, changed, default);
        Assert.False(capture.Done);
        Assert.Throws<InvalidOperationException>(() => capture.Report(Scene));
        capture.Add(85, frame, true, changed, default);
        var report = capture.Report(Scene);
        Assert.Contains("2 frames", report);
        Assert.Contains("Phase comparison unavailable", report);
    }
}
