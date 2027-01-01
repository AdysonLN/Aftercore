using Xunit;

namespace Aftercore.Tests;

public class CrowdReviewTests {
    [Fact]
    public void The_preset_pair_changes_only_unlocked_physics() {
        var policy = new CharacterPolicy("Penumbra", false, true);
        var pair = TestPlans.Physics(policy, Overrides.Nobody, true);
        Assert.Equal(2, pair.Length);
        Assert.Equal(policy.Filter(Presets.Maximum), pair[0].Overrides);
        Assert.Null(pair[0].Overrides.PhysicsRange);
        Assert.Equal(pair[0].Overrides with { PhysicsRange = Overrides.Nobody }, pair[1].Overrides);
        Assert.Single(TestPlans.Physics(policy with { Duty = true }, Overrides.Nobody, true));
        Assert.Single(TestPlans.Physics(policy, Overrides.OnlyMe, true));
    }

    private static AbTest Compare(bool limit = false, bool drift = false, int spikes = 0) {
        var test = new AbTest([new("base", Overrides.None), new("change", limit ? new(Visible: 20) : new(Lights: 0))], 5, 1, new Random(12));
        double now = 0;
        test.Add(now, default, true);
        while(!test.Done) {
            var changed = test.Current.Name == "change";
            var step = test.Step;
            now += limit ? 6 : AbTest.SettleSeconds;
            for(var i = 0; i <= 100 && test.Step == step; i++) {
                var population = changed && drift && step / 2 == 2 ? 40 : 60;
                var ms = !changed ? 20 : i < spikes ? 32 : 16;
                test.Add(now + i * 0.01, new(ms, 1, 0, 0, 0, 0), true,
                    new(changed && limit ? 20 : population, population, 0));
            }
            now += 1;
        }
        return test;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Crowd_drift_is_checked_within_pairs(bool limit) {
        Assert.True(Compare(limit).Results()[1].Clear);
        var test = Compare(limit, true);
        var results = test.Results();
        Assert.True(results[1].CrowdChanged);
        Assert.False(results[1].Clear);
        Assert.Contains("unclear (crowd changed)", TestReport.Format(test, results, default, ""));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(10)]
    public void A_repeatable_tail_regression_blocks_a_faster_verdict(int spikes) {
        var test = Compare(spikes: spikes);
        var results = test.Results();
        var result = results[1];
        Assert.Equal(4, result.Saved);
        Assert.True(result.TailRegression);
        Assert.False(result.Clear);
        Assert.Contains("unclear (p95 or p99 increased)", TestReport.Format(test, results, default, ""));
    }

    [Fact]
    public void Memory_windows_use_actual_elapsed_time_and_distinguish_missing_frames() {
        var window = new MemoryWindow();
        var start = new GcCounters(500, 7, 5, 3);
        var end = new GcCounters(500 + 2 * 1048576, 9, 6, 3);
        window.Add(default, start);
        var frame = new FrameSample(200, 1, 0, 0, 0, 0);
        window.Add(frame);
        Assert.Null(window.Latest);
        window.Add(frame with { Ms = 1800, GcMs = 5 }, end);
        var sample = window.Latest!.Value;
        Assert.Equal(1, sample.MiBPerSecond);
        Assert.Equal(1024, sample.KiBPerFrame);
        Assert.Equal((2, 1, 0), (sample.Change.Gen0, sample.Change.Gen1, sample.Change.Gen2));
        Assert.Equal(5, sample.PauseMs);
        Assert.Equal(1800, sample.WithPause);
        Assert.Equal(200, sample.WithoutPause);
        window.Add(frame with { Ms = 1000 }, end);
        Assert.Equal(0, window.Latest.Value.MiBPerSecond);
        Assert.Null(window.Latest.Value.WithPause);
        Assert.Equal(1000, window.Latest.Value.WithoutPause);
    }
}
