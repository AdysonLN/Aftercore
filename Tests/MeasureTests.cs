using Xunit;

namespace Aftercore.Tests;

public class MeasureTests {
    private static double Noise(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());

    // 15 ms frames with spikes, and a crowd that slowly makes everything 3 ms slower. "real" saves 0.6 ms, "nothing" saves none.
    // The first 2 s after a switch are wrong on purpose: they must not count.
    private static VariantResult[] Run(int seed, bool interrupt = false) {
        var random = new Random(seed);
        var test = new AbTest(new Variant[] { new("base", Overrides.None), new("real", new(Cascades: 1)), new("nothing", new(Lights: 0)) }, 5, 4, new Random(seed + 1000));
        double now = 0, since = 0, walk = 0;
        for(var step = 0; !test.Done;) {
            if(test.Step != step) (step, since) = (test.Step, now);
            walk += Noise(random) * 0.004;
            var ms = 15 + 3 * Math.Min(1, now / 100) + walk + Noise(random) * 0.7 + (random.NextDouble() < 0.01 ? 20 : 0) - (test.Current.Name == "real" ? 0.6 : 0);
            if(now - since < 2) ms += 50;
            var usable = !(interrupt && now is > 30 and < 40);
            if(!usable) (ms, since) = (66, now);
            now += ms / 1000;
            test.Add(now, new FrameSample((float)ms, 0.92f, 5, 3, 1, 0, Acted: test.Current.Name != "nothing"), usable);
        }
        return test.Results();
    }

    [Fact]
    public void Finds_a_known_saving_and_hardly_ever_a_false_one() {
        const int runs = 200;
        int found = 0, wrong = 0;
        var sum = 0.0;
        for(var i = 0; i < runs; i++) {
            var result = Run(10 + i);
            Assert.InRange(result[0].MedianMs, 14, 19);
            if(result[1].Clear) found++;
            if(MathF.Abs(result[2].Saved) > result[2].Margin) wrong++;
            sum += result[1].Saved;
        }
        Assert.InRange(sum / runs, 0.54, 0.66);
        Assert.True(found > runs * 0.85, $"found {found}");
        Assert.True(wrong < runs * 0.12, $"wrong {wrong}");
    }

    [Fact]
    public void Time_out_of_focus_doesnt_count() => Assert.All(Run(2, true), r => Assert.True(r.MedianMs < 20));

    [Fact]
    public void A_control_with_nothing_to_cut_is_said_to_be_idle() {
        var result = Run(3);
        Assert.True(result[2].Idle);
        Assert.False(result[2].Clear);
        Assert.False(result[1].Idle);
    }

    [Fact]
    public void Takes_as_long_as_it_says() {
        var test = new AbTest(new Variant[] { new("a", Overrides.None), new("b", new(Lights: 0)), new("c", new(Visible: 60)) }, 5, 4, new Random(3));
        var (now, says) = (0.0, test.SecondsLeft);
        for(; !test.Done; now += 0.01) test.Add(now, new FrameSample(10, 1, 0, 0, 0, 0), true);
        Assert.InRange(now, says - 1, says + 1);
    }

    // One tick is 1 us and two cycles
    [Fact]
    public void The_parts_add_up_to_the_frame() {
        var split = new Breakdown();
        long t = 5000;
        ulong c = 77;
        void Pass(long ticks, bool asleep = false) { t += ticks; if(!asleep) c += (ulong)ticks * 2; }
        split.Restart(t, c);
        for(var frame = 0; frame < 2; frame++) {
            var from = t;
            Pass(1000); split.Switch(Breakdown.GameLogic, t, c); Pass(2000); Pass(1000, true); split.Switch(Breakdown.Finishing, t, c);
            split.Switch(Breakdown.Drawing, t, c); Pass(100);
            var render = split.Switch(Breakdown.Bones, t, c); Pass(400); split.Switch(render, t, c);
            var outer = split.Switch(Breakdown.MainView, t, c); Pass(700); split.Switch(outer, t, c); Pass(50); split.Switch(Breakdown.Finishing, t, c);
            Pass(200); split.Switch(Breakdown.Present, t, c); Pass(2000, true); split.Switch(Breakdown.Between, t, c); Pass(300);
            var parts = split.Take(t, c, 1000, 2);
            Assert.Equal((t - from) / 1000f, parts.Take(Breakdown.Count).Sum(), 3);
            Assert.Equal(0.15f, parts[Breakdown.Drawing], 4);
            Assert.Equal(0.4f, parts[Breakdown.Bones], 4);
            Assert.Equal(0.7f, parts[Breakdown.MainView], 4);
            Assert.Equal((1f, 2f), (parts[Breakdown.Count + Breakdown.GameLogic], parts[Breakdown.Count + Breakdown.Present]));
            Assert.Equal(parts.Take(Breakdown.Count).Sum(), Breakdown.GroupMs(parts).Sum(), 3);
            Assert.Equal(parts.Take(Breakdown.Count).Sum(), Breakdown.Rows(parts).Sum(r => r.Ms), 3);
            Assert.Equal((t - from) / 1000f - 2, new FrameSample((t - from) / 1000f, 1, 0, 0, 0, 0, parts).WorkMs, 3);
        }
    }

    [Fact]
    public void Every_group_is_explained() {
        Assert.Equal(Breakdown.Groups.Length, Breakdown.GroupHelp.Length);
        Assert.All(Enumerable.Range(0, Breakdown.Count), i => Assert.InRange(Breakdown.Group(i), 0, Breakdown.Groups.Length - 1));
    }
}
