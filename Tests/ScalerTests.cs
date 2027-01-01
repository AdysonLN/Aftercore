using Xunit;

namespace Aftercore.Tests;

/// <summary>The scaler against a pretend game: 5 ms fixed, physics 0.4, shadows 1.6 and 0.06 ms for every character shown.</summary>
public class ScalerTests {
    private static readonly ScalerSettings Ninety = new(1000f / 90, true, true, true, 30);

    private sealed record Moment(double At, float Work, (bool, bool, int?) State);

    private static double Noise(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());

    private static (List<Moment> Log, Scaler Scaler) Play(Func<double, int> crowd, ScalerSettings settings, double seconds, int seed = 1, float wait = 0, Func<double, ScalerSettings>? change = null) {
        var random = new Random(seed);
        var scaler = new Scaler();
        var log = new List<Moment>();
        for(var now = 0.0; now < seconds;) {
            var total = crowd(now);
            var shown = Math.Min(total, scaler.Characters ?? int.MaxValue);
            var work = (float)(5 + (scaler.Physics ? 0 : 0.4) + (scaler.Shadows ? 0 : 1.6) + shown * 0.06 + Noise(random) * 0.5 + (random.NextDouble() < 0.01 ? 15 : 0));
            now += (work + wait) / 1000;
            scaler.Add(now, work, true, change?.Invoke(now) ?? settings, shown, total);
            log.Add(new(now, work, (scaler.Physics, scaler.Shadows, scaler.Characters)));
        }
        return (log, scaler);
    }

    private static int Changes(List<Moment> log, double from) {
        var late = log.Where(m => m.At > from).ToArray();
        return late.Zip(late.Skip(1)).Count(p => p.First.State != p.Second.State);
    }

    [Fact]
    public void The_preset_decides_which_steps_are_still_available() {
        var config = new Configuration();
        ScalerSettings Settings(Preset p, bool duty = false) => config.ScalerSettings(Presets.Of(p, config), duty);
        Assert.Equal(Ninety, Settings(Preset.Light));
        foreach(var preset in new[] { Preset.Balanced, Preset.Maximum }) {
            var scaler = new Scaler();
            var available = Settings(preset);
            Assert.Equal(Ninety with { Physics = false, ShadowOptions = ShadowStep.None }, available);
            for(var i = 0; i <= 120; i++) scaler.Add(i / 60d, 16, true, available, 100, 150);
            Assert.Equal((false, false, (int?)69), (scaler.Physics, scaler.Shadows, scaler.Characters));
            scaler.Add(2.1, 16, true, Settings(preset, true), 100, 150);
            Assert.False(scaler.Cutting);
        }
        config.Distance = 20;
        Assert.True(Settings(Preset.Balanced).Shadows);
        Assert.False(Settings(Preset.Maximum).Shadows);
        config.Physics = PhysicsFor.OnlyMe;
        Assert.True(Settings(Preset.Balanced).Physics);
        Assert.False(Settings(Preset.Maximum).Physics);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_eight_ms_sleep_in_a_sixteen_ms_frame_does_not_hide_characters(bool inPresent) {
        var split = new Breakdown();
        split.Restart(0, 0);
        var scaler = new Scaler();
        for(var i = 0; i <= 360; i++) {
            var t = i * 16;
            var c = (ulong)i * 8 + 8;
            split.Switch(inPresent ? Breakdown.Present : Breakdown.Between, t + 8, c);
            var wait = split.TakeWaits(t + 16, c, 1, 1).Present;
            Assert.Equal(inPresent ? 8 : 0, wait);
            var frame = new FrameSample(16, 0.5f, 0, 0, 0, 0, PresentWait: wait);
            scaler.Add(i / 60d, frame.ScalingMs, true, Ninety, 100, 150);
        }
        Assert.False(scaler.Cutting);
    }

    [Fact]
    public void Consecutive_over_budget_windows_cannot_span_a_loading_screen() {
        var scaler = new Scaler();
        foreach(var t in new[] { 0, 1, 2, 3 }) scaler.Add(t, 16, t != 2, Ninety, 100, 150);
        Assert.False(scaler.Cutting);
        scaler.Add(4, 16, true, Ninety, 100, 150);
        Assert.True(scaler.Physics);
    }

    [Fact]
    public void Lamp_shadows_get_the_first_trial_when_timing_is_lightweight() {
        var scaler = new Scaler();
        for(var i = 0; i <= 180; i++) scaler.Add(i / 60d, 16, true, Ninety, 90, 90);
        Assert.Equal(ShadowStep.Lamps, scaler.PendingShadow);
        Assert.False(scaler.Physics);
    }

    [Theory]
    [InlineData(0, 0f, false)]
    [InlineData(20, 0.05f, false)]
    [InlineData(20, 0.6f, true)]
    [InlineData(20, null, true)]
    public void Lamp_trials_use_only_known_view_costs(int calls, float? ms, bool tryLamps) {
        var scaler = new Scaler();
        for(var i = 0; i <= 180; i++)
            scaler.Add(i / 60d, 16, true, Ninety, 90, 90, lampViewCalls: calls, lampViewMs: ms);
        Assert.Equal(tryLamps, scaler.PendingShadow == ShadowStep.Lamps);
        Assert.Equal(!tryLamps, scaler.PendingPhysics);
    }

    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, true, false)]
    [InlineData(false, true, true, false)]
    [InlineData(true, true, false, true)]
    [InlineData(false, true, false, true)]
    public void Character_changes_require_applied_frames_lower_median_and_stable_p95(bool physics, bool acted, bool stutter, bool sameMedian) {
        var settings = new ScalerSettings(12, physics, false, !physics, 20);
        var scaler = new Scaler();
        for(var i = 0; i < 8 * 60; i++) {
            var work = scaler.Cutting ? 10 : 20;
            var frame = stutter && scaler.Cutting && i % 8 == 0 ? 35 : sameMedian ? 20 : work;
            scaler.Add(i / 60d, work, true, settings, scaler.Characters ?? 90, 90, frameMs: frame,
                physicsActed: acted, charactersActed: acted);
        }
        Assert.False(scaler.Cutting);
    }

    [Fact]
    public void Failed_second_character_cut_restores_the_first_limit() {
        var settings = new ScalerSettings(12, false, false, true, 20);
        var scaler = new Scaler();
        var second = false;
        for(var i = 0; i < 30 * 60; i++) {
            var shown = scaler.Characters ?? 100;
            scaler.Add(i / 60d, shown == 100 ? 20 : 16, true, settings, shown, 100);
            second |= scaler.PendingCharacters && scaler.Characters < 60;
        }
        Assert.True(second);
        Assert.False(scaler.PendingCharacters);
        Assert.Equal(60, scaler.Characters);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ineffective_character_and_physics_limits_are_reverted_and_wait_before_retry(bool physics) {
        var settings = new ScalerSettings(12, physics, false, !physics, 20);
        var scaler = new Scaler();
        var started = false;
        for(var i = 0; i < 60 * 60; i++) {
            scaler.Add(i / 60d, 20, true, settings, scaler.Characters ?? 90, 90);
            started |= scaler.Cutting;
            if(i > 60 * 10) Assert.False(scaler.Cutting);
        }
        Assert.True(started);
        Assert.True(scaler.Exhausted);
        for(var i = 60 * 60; i < 75 * 60; i++) {
            scaler.Add(i / 60d, scaler.Cutting ? 10 : 20, true, settings, scaler.Characters ?? 90, 90);
        }
        Assert.True(scaler.Cutting);
    }

    [Fact]
    public void Fast_enough_means_nothing_is_cut() {
        var (log, scaler) = Play(_ => 40, Ninety, 60);
        Assert.False(scaler.Cutting);
        Assert.Equal(0, Changes(log, 0));
    }

    [Fact]
    public void Holds_the_target_in_a_crowd() {
        var (log, _) = Play(_ => 150, Ninety, 300);
        Assert.True(log.Where(m => m.At > 30).Average(m => m.Work) < Ninety.TargetMs + 0.2);
    }

    [Fact]
    public void Never_goes_back_and_forth() {
        for(var seed = 0; seed < 20; seed++)
            for(var crowd = 40; crowd <= 200; crowd += 20)
                Assert.True(Changes(Play(_ => crowd, Ninety, 300, seed).Log, 60) <= 20, $"crowd {crowd}, seed {seed}");
    }

    [Fact]
    public void Gives_everything_back_once_the_crowd_left() => Assert.False(Play(t => t < 60 ? 150 : 25, Ninety, 200).Scaler.Cutting);

    [Fact]
    public void Waiting_for_the_graphics_card_cuts_nothing() => Assert.False(Play(_ => 40, Ninety, 60, wait: 12).Scaler.Cutting);

    [Fact]
    public void Stops_at_the_fewest_and_says_so() {
        var scaler = Play(_ => 200, Ninety with { TargetMs = 5 }, 60).Scaler;
        Assert.Equal((30, true), (scaler.Characters, scaler.Exhausted));
    }

    [Fact]
    public void Cuts_only_what_it_may() {
        Assert.False(Play(_ => 200, new(5, false, false, false, 30), 60).Scaler.Cutting);
        Assert.True(Play(_ => 200, new(5, false, true, false, 30), 60).Scaler is { Physics: false, Shadows: true, Characters: null });
    }

    [Fact]
    public void What_it_may_no_longer_cut_comes_back() =>
        Assert.True(Play(_ => 200, Ninety, 40, change: t => t < 39 ? Ninety : Ninety with { Physics = false, Characters = false }).Scaler is { Physics: false, Shadows: true, Characters: null });
}
