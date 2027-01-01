using Xunit;

namespace Aftercore.Tests;

public class ShadowTrialTests {
    [Fact]
    public void Global_shadows_need_consent_and_leave_protected_characters_untouched() {
        var policy = new CharacterPolicy("Penumbra", false, true);
        var config = new Configuration { ScaleShadows = false, TargetFps = 30 };
        var scaler = new Scaler();
        ScalerSettings Settings(Overrides preset, Overrides scene) =>
            policy.Scaling(config, preset, scene, scaler.ActiveShadows, true);
        Assert.False(Settings(Overrides.None, Overrides.None).Shadows);
        config.ScaleGlobalShadows = true;
        foreach(var mode in new[] { CharacterShadows.Nobody, CharacterShadows.NearOnly }) {
            Assert.False(Settings(new(Characters: mode), Overrides.None).Shadows);
            Assert.False(Settings(Overrides.None, new(Characters: mode)).Shadows);
        }
        var settings = Settings(Overrides.None, Overrides.None);
        Assert.Equal(ShadowStep.Global, settings.ShadowOptions);
        for(var now = 0d; now < 15;) {
            var sample = scaler.Shadows ? new FrameSample(44.75f, 0.89f, 0, 0, 0, 0) : new FrameSample(211.52f, 0.25f, 0, 0, 0, 0);
            now += sample.Ms / 1000;
            scaler.Add(now, sample.ScalingMs, true, settings, 100, 100, scaler.ActiveShadows, sample.Ms);
        }
        Assert.Equal(new Overrides(Characters: CharacterShadows.Nobody), policy.Filter(scaler.Limits(config)));
        Assert.Equal(ShadowStep.None, scaler.PendingShadow);
        config.ResetAdvanced();
        Assert.False(config.ScaleGlobalShadows);
        scaler.Add(16, 44, true, Settings(Overrides.None, Overrides.None), 100, 100);
        Assert.False(scaler.Cutting);
    }

    [Fact]
    public void A_wait_dominated_stall_must_get_shorter_even_if_the_cpu_looks_less_busy() {
        var scaler = new Scaler();
        for(var i = 0; i < 100; i++)
            scaler.Add(i * 0.2, scaler.Shadows ? 42 : 60, true, Lamps, 99, 99, scaler.ActiveShadows, 200);
        Assert.False(scaler.Cutting);
    }

    [Fact]
    public void Three_shadow_cuts_restore_in_reverse_and_inactive_global_masks_roll_back() {
        var settings = Both with { ShadowOptions = ShadowStep.Both | ShadowStep.Global };
        foreach(var applied in new[] { ShadowStep.Both, settings.ShadowOptions }) {
            var scaler = new Scaler();
            var seen = new List<ShadowStep>();
            for(var i = 0; i < 60 * 65; i++) {
                var active = scaler.ActiveShadows;
                var work = i >= 60 * 30 ? 6 : 20 - 2 * System.Numerics.BitOperations.PopCount((uint)active);
                scaler.Add(i / 60d, work, true, settings, 100, 100, applied);
                if(scaler.PendingShadow == ShadowStep.None && (seen.Count == 0 || seen[^1] != scaler.ActiveShadows))
                    seen.Add(scaler.ActiveShadows);
            }
            var first = ShadowStep.Lamps;
            var second = first | ShadowStep.Global;
            Assert.Equal(applied == ShadowStep.Both
                ? new[] { ShadowStep.None, first, applied, first, ShadowStep.None }
                : new[] { ShadowStep.None, first, second, applied, second, first, ShadowStep.None }, seen);
        }
    }

    // Constant frames reconstructed from the supplied round summaries, not a live trace.
    [Theory]
    [InlineData(192.33f, 0.29f, 40.53f, 0.93f)]
    [InlineData(211.52f, 0.25f, 42.09f, 0.92f)]
    [InlineData(245.25f, 0.24f, 43.17f, 0.92f)]
    public void Venue_at_four_to_six_fps_can_collect_a_full_shadow_trial(float before, float busy, float after, float busyAfter) {
        var scaler = new Scaler();
        var settings = Lamps with { TargetMs = 1000f / 30 };
        var start = -1;
        var now = 0d;
        for(var i = 0; now < 14; i++) {
            var sample = new FrameSample(scaler.Shadows ? after : before, scaler.Shadows ? busyAfter : busy, 0, 0, 0, 0, PresentWait: 0);
            now += sample.Ms / 1000d;
            scaler.Add(now, sample.ScalingMs, true, settings, 100, 100, scaler.ActiveShadows, sample.Ms);
            if(start == -1 && scaler.Shadows) start = i;
        }
        Assert.InRange(start, 20, 22);
        Assert.Equal(ShadowStep.Lamps, scaler.ActiveShadows);
        Assert.Equal(ShadowStep.None, scaler.PendingShadow);
    }

    private static readonly ScalerSettings Both = new(12, false, ShadowStep.Both, false, 30);
    private static readonly ScalerSettings Lamps = Both with { ShadowOptions = ShadowStep.Lamps };

    private static void Run(Scaler scaler, int from, int until, ScalerSettings settings,
        float lampSaving, float distanceSaving = 0, ShadowStep applied = ShadowStep.Both,
        bool stutters = false, int total = 80) {
        for(var i = from * 60; i < until * 60; i++) {
            var active = scaler.ActiveShadows;
            var work = 14f;
            if((active & ShadowStep.Lamps) != 0) work -= lampSaving;
            if((active & ShadowStep.Distance) != 0) work -= distanceSaving;
            var frame = stutters && scaler.Shadows && i % 8 == 0 ? 32 : work;
            scaler.Add(i / 60d, work, true, settings, total, total, applied, frame);
        }
    }

    [Fact]
    public void Lamp_only_savings_stop_the_scaler_without_changing_distance() {
        var scaler = new Scaler();
        Run(scaler, 0, 3, Both, 2.5f);
        Assert.Equal(ShadowStep.Lamps, scaler.PendingShadow);
        Run(scaler, 3, 40, Both, 2.5f);
        Assert.Equal(ShadowStep.None, scaler.PendingShadow);
        Assert.Equal(new Overrides(Lights: 0), scaler.Limits(new Configuration()));
    }

    // Synthetic constant frames using the three separate median measurements from each housing run.
    [Theory]
    [InlineData(13.33f, 10.76f, 13.38f)]
    [InlineData(12.56f, 10.79f, 12.49f)]
    public void Housing_medians_favor_lamps_and_reject_distance_alone(float original, float lampMs, float distanceMs) {
        var lamps = new Scaler();
        var distance = new Scaler();
        var config = new Configuration();
        var policy = new CharacterPolicy("Penumbra", false, true);
        for(var frame = 0; frame < 20 * 90; frame++) {
            var now = frame / 90d;
            var both = policy.Scaling(config, Overrides.None, new Overrides(Lights: 2, Distance: 100), lamps.ActiveShadows, true);
            lamps.Add(now, lamps.Shadows ? lampMs : original, true, both, 10, 10, lamps.ActiveShadows);
            distance.Add(now, distance.Shadows ? distanceMs : original, true,
                both with { ShadowOptions = ShadowStep.Distance }, 10, 10, distance.ActiveShadows);
        }
        Assert.Equal(ShadowStep.Lamps, lamps.ActiveShadows);
        Assert.Equal(ShadowStep.None, distance.ActiveShadows);
    }

    [Fact]
    public void Failed_lamps_do_not_block_distance_or_return_during_cooldown() {
        var scaler = new Scaler();
        Run(scaler, 0, 20, Both, 0.06f, 1);
        Assert.Equal(new Overrides(Distance: 40), scaler.Limits(new Configuration()));
        for(var i = 20; i < 65; i++) {
            Run(scaler, i, i + 1, Both, 0, 1);
            Assert.Equal(ShadowStep.Distance, scaler.ActiveShadows);
        }
        Run(scaler, 65, 80, Both, 1.5f, 1);
        Assert.Equal(ShadowStep.Both, scaler.ActiveShadows);
    }

    [Theory]
    [InlineData(0, true, false)]
    [InlineData(-2, true, false)]
    [InlineData(2, false, false)]
    [InlineData(2, true, true)]
    public void Rejects_ineffective_inactive_or_stuttering_changes(float gain, bool active, bool stutters) {
        var scaler = new Scaler();
        Run(scaler, 0, 30, Lamps, gain, applied: active ? ShadowStep.Lamps : ShadowStep.Distance, stutters: stutters);
        Assert.False(scaler.Cutting);
    }

    [Fact]
    public void Failed_trial_is_rolled_back_even_after_a_temporary_improvement() {
        var scaler = new Scaler();
        Run(scaler, 0, 3, Lamps, 0);
        Run(scaler, 3, 5, Lamps, 3);
        Run(scaler, 5, 9, Lamps, 0);
        Assert.False(scaler.Shadows);
    }

    [Fact]
    public void Distance_rejection_keeps_the_successful_lamp_setting() {
        var scaler = new Scaler();
        Run(scaler, 0, 12, Both, 1);
        Assert.Equal(ShadowStep.Distance, scaler.PendingShadow);
        Run(scaler, 12, 30, Both, 1);
        Assert.Equal(ShadowStep.Lamps, scaler.ActiveShadows);
    }

    [Fact]
    public void Interruptions_and_changed_population_invalidate_the_comparison() {
        var scaler = new Scaler();
        Run(scaler, 0, 3, Lamps, 2);
        scaler.Add(3, 10, false, Lamps, 80, 80);
        Assert.False(scaler.Cutting);
        scaler.Reset();
        Run(scaler, 4, 7, Lamps, 2);
        Assert.True(scaler.Shadows);
        Run(scaler, 7, 14, Lamps, 2, total: 40);
        Assert.False(scaler.Cutting);
    }

    [Fact]
    public void Transition_spikes_are_excluded_and_disabled_steps_are_released() {
        var scaler = new Scaler();
        Run(scaler, 0, 4, Both, -15);
        Run(scaler, 4, 8, Both, 2.5f);
        Assert.Equal(ShadowStep.Lamps, scaler.ActiveShadows);
        Assert.Equal(ShadowStep.None, scaler.PendingShadow);
        scaler.Add(8, 12, true, Both with { ShadowOptions = ShadowStep.Distance }, 80, 80);
        Assert.False(scaler.Shadows);
    }
}
