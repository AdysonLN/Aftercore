using Xunit;

namespace Aftercore.Tests;

public class ReportTests {
    [Fact]
    public void Budget_summary_weights_fps_and_wait_by_measured_frames() {
        var test = new AbTest([new("A", Overrides.None)], 2, 1, new Random(6), 30);
        FrameSample Sample(float ms, float wait) {
            var parts = new float[2 * Breakdown.Count];
            parts[Breakdown.Finishing] = wait;
            parts[Breakdown.Finishing + Breakdown.Count] = wait;
            return new(ms, 0.4f, 0, 0, 0, 1, parts);
        }
        test.Add(0, default, true);
        test.Add(3, Sample(10, 2), true);
        test.Add(4, Sample(10, 2), true);
        test.Add(8, Sample(100, 80), true);
        var results = test.Results();
        Assert.Equal(25, results[0].Fps, 3);
        var text = TestReport.Format(test, results, default(ReportScene) with { Cores = float.NaN }, "");
        Assert.Contains("n/a cores", text);
        Assert.Contains("1,3,25.00,1,33.3,28.000,0.000,1.000", text);
        Assert.Contains("game unknown", text);
    }

    [Fact]
    public void Focus_loss_replays_the_interrupted_pair_only() {
        var test = new AbTest([new("A", Overrides.None), new("B", new(Lights: 0))], 2, 1, new Random(8));
        FrameSample Sample(float ms) => new(ms, 1, 0, 0, 0, 0);
        test.Add(0, default, true);
        test.Add(4, Sample(10), true);
        test.Add(8, Sample(10), true);
        test.Add(12, Sample(50), true);
        Assert.Equal(3, test.Step);
        test.Add(13, default, false);
        Assert.Equal(2, test.Step);
        test.Add(30, default, true);
        test.Add(34, Sample(14), true);
        test.Add(38, Sample(14), true);
        Assert.All(test.Results(), result => {
            Assert.Equal(12, result.MedianMs);
            Assert.Equal(0, result.Saved);
        });
    }

    [Fact]
    public void Unknown_wait_and_view_costs_are_distinct_from_zero() {
        var test = new AbTest([new("test", Overrides.None)], 1, 1, new Random(6));
        var sample = new FrameSample(16, 0.5f, 0, float.NaN, float.NaN, 0, new float[2 * Breakdown.Count]) {
            Missing = TimingGaps.Views | TimingGaps.Present
        };
        Assert.Equal(8, sample.WorkMs);
        Assert.Equal(16, (sample with { Missing = TimingGaps.None }).WorkMs);
        test.Add(0, default, true);
        test.Add(4, sample, true);
        var text = TestReport.Format(test, test.Results(), default, "");
        Assert.Contains("Present, Views", text);
        Assert.Contains(",0.000,n/a,n/a,", text);
        Assert.DoesNotContain("NaN", text);
    }

    [Fact]
    public void Shadow_comparison_varies_only_lamps_and_distance() {
        var plan = new TestPlans(new Configuration { Distance = 32 }).For(TestOf.Shadows, new("Penumbra", false, true));
        Assert.Equal(new[] { Overrides.None, new Overrides(Lights: 0), new Overrides(Distance: 32),
            new Overrides(Distance: 32, Lights: 0) }, plan.Select(v => v.Overrides));
    }

    [Fact]
    public void Incomplete_and_unfocused_intervals_never_enter_the_report() {
        var test = new AbTest([new("A", Overrides.None)], 1, 1, new Random(6), 100);
        var sample = new FrameSample(30, -1, 1, 1, 0, 0, Reloads: 1);
        test.Add(0, sample, true);
        test.Add(3, sample, true, new(100, 100, 100));
        test.Add(3.2, sample, false);
        test.Add(20, sample, true);
        Assert.Throws<InvalidOperationException>(() => test.Runs().ToArray());
        test.Add(23, new(10, 0.8f, 1, 1, 0, 0), true, new(10, 20, 1));
        test.Add(24, sample, true, new(12, 22, 3));
        var run = Assert.Single(test.Runs());
        Assert.Equal((11f, 21f, 2f), (run.Shown, run.Total, run.Resting));
        Assert.Equal(1, run.Summary.OverBudget);
        Assert.Equal(1, run.Summary.Reloads);
        Assert.Equal(29f, run.Summary.P95Ms, 3);
        Assert.Equal(0.8f, run.Summary.Busy);
    }

    [Fact]
    public void Paired_savings_and_phase_waits_follow_variant_identity() {
        var test = new AbTest([new("A", Overrides.None, Detail.Waits), new("B", new(Lights: 0))], 3, 1, new Random(1));
        var parts = new float[2 * Breakdown.Count];
        parts[Breakdown.Bones] = 4;
        parts[Breakdown.Bones + Breakdown.Count] = 1;
        var now = 0;
        test.Add(0, default, true);
        while(!test.Done) {
            var baseline = test.Current.Name == "A";
            test.Add(now += 4, new((baseline ? 14 : 12) + test.Step / 2, 1, 0, 0, 0, 0, baseline ? null : parts), true);
        }
        Assert.Equal(6, test.Runs().Count());
        Assert.All(test.Runs(), r => Assert.Equal(r.Index == 1 ? 0 : 2, r.Saved));
        var text = TestReport.Format(test, test.Results(), new(DateTime.Now, "game", 1251, 12, "Penumbra", false, 3, 0), "");
        Assert.Contains("Character protection = Penumbra", text);
        Assert.Contains("2,\"Shared bone processing\",4.000,1.000,3.000", text);
        Assert.Contains("baseline", text);
        Assert.Contains("faster", text);
    }
}
