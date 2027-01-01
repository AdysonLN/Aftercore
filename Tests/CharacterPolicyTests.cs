using Xunit;

namespace Aftercore.Tests;

public class CharacterPolicyTests {
    [Fact]
    public void Experimental_physics_only_me_waits_for_the_local_module() {
        var session = new PhysicsRest();
        session.Set(Overrides.OnlyMe, default, 0, 0);
        Assert.False(session.Limit!.Rests(12, default));
    }

    [Theory]
    [InlineData("Penumbra")]
    [InlineData("LightlessSync")]
    [InlineData("PlayerSync")]
    public void Experimental_physics_never_unlocks_other_controls(string guard) {
        var policy = new CharacterPolicy(guard, false, false);
        var wanted = new Overrides(Characters: CharacterShadows.NearOnly, Visible: 10, PhysicsRange: Overrides.Nobody);
        Assert.Equal(Overrides.None, policy.Filter(wanted));
        Assert.Equal(new Overrides(PhysicsRange: 7), policy.Filter(wanted, 7));
        Assert.False(policy.Filter(new Configuration().ScalerSettings()).Physics);
        var plan = TestPlans.Physics(policy, 7);
        Assert.Equal(2, plan.Length);
        Assert.Equal(Overrides.None, plan[0].Overrides);
        Assert.Equal(new Overrides(PhysicsRange: 7), plan[1].Overrides);
        foreach(var blocked in new[] { policy with { Duty = true }, policy with { Guard = "Always on" },
            policy with { Guard = "Loading" }, policy with { Guard = "Group pose or cutscene" },
            policy with { Guard = "Plugin list unavailable" } }) {
            Assert.Equal(Overrides.None, blocked.Filter(wanted, 7));
            Assert.Single(TestPlans.Physics(blocked, 7));
        }
    }

    [Fact]
    public void Physics_snapshots_are_coherent_and_counts_belong_to_one_scene() {
        var session = new PhysicsRest();
        session.Set(5, new(1, 0, 0), 0, 0);
        var near = session.Limit!;
        session.Set(5, new(1, 0, 0), 0, 0);
        Assert.Same(near, session.Limit);
        session.Set(0, default, 10, 11);
        Assert.False(near.Rests(12, new(6, 0, 0)));
        Assert.True(near.Rests(12, new(7, 0, 0)));
        Assert.False(session.Limit!.Rests(10, default));
        Assert.False(session.Limit.Rests(11, default));
        Assert.True(session.Limit.Rests(12, default));
        session.Set(-1, default, 0, 0);
        Assert.True(session.Limit.Rests(10, default));
        session.Resume();
        Assert.Null(session.Limit);
        session.Sleep(12, 13);
        Assert.Equal(0, new PhysicsRest().TakeSkipped());
        Assert.Equal(1, session.TakeSkipped());
        Assert.Equal(0, session.TakeSkipped());
    }

    [Fact]
    public void Loading_and_pose_do_not_discard_the_underlying_guard() {
        var settings = new Configuration { AlwaysProtectCharacters = true };
        var limits = new Overrides(Visible: 10, PhysicsRange: 0, Characters: CharacterShadows.NearOnly);
        settings.ResetAdvanced();
        foreach(var detected in new[] { "LightlessSync", "Plugin list unavailable", null }) {
            foreach(var scene in new[] { default(Situation), new Situation(true, false, false, false, false),
                new Situation(false, true, true, false, false), default(Situation) }) {
                var manual = settings.AlwaysProtectCharacters;
                Assert.Equal("Loading", CharacterPolicy.For(detected, manual, true, scene).Guard);
                var next = CharacterPolicy.For(detected, manual, false, scene);
                Assert.Equal(scene.Staged ? "Group pose or cutscene" : detected ?? "Always on", next.Guard);
                Assert.Equal(Overrides.None, next.Filter(limits));
                Assert.Equal(Overrides.None, next.Filter(limits, Overrides.OnlyMe));
            }
        }
        Assert.Equal(limits, CharacterPolicy.For(null, false, false, default).Filter(limits));
    }

    [Theory]
    [InlineData("Penumbra")]
    [InlineData("lightlessSYNC")]
    [InlineData("MareSempiterne")]
    [InlineData("umbraeReSynchronos")]
    [InlineData("PlayerSync")]
    [InlineData("WTSync")]
    public void Known_plugins_require_protection(string name) {
        Assert.True(CharacterPolicy.RequiresProtection(name));
        Assert.False(CharacterPolicy.RequiresProtection("Aftercore"));
    }

    [Fact]
    public void Protected_plans_keep_environment_controls_and_saved_choices() {
        var policy = new CharacterPolicy("Penumbra", false, true);
        var config = new Configuration();
        config.CopyToCustom(new Overrides(Distance: 50, Lights: 0, Characters: CharacterShadows.NearOnly,
            NearRange: 20, PhysicsRange: 7, Visible: 30, Effects: 2));
        var original = config.Custom();
        Assert.Equal(new Overrides(Distance: 50, Lights: 0, Effects: 2), policy.Filter(original));
        foreach(var test in Enum.GetValues<TestOf>()) {
            var plan = new TestPlans(config).For(test, policy);
            Assert.True(plan.Length >= 2);
            Assert.Equal(Overrides.None, plan[0].Overrides);
            Assert.Equal(plan.Length, plan.DistinctBy(v => (v.Overrides, v.Measure)).Count());
            Assert.All(plan, variant => {
                Assert.Null(variant.Overrides.PhysicsRange);
                Assert.Null(variant.Overrides.Visible);
                Assert.NotEqual(CharacterShadows.NearOnly, variant.Overrides.Characters);
            });
        }
        Assert.Equal(original, config.Custom());
        Assert.Equal(original, new CharacterPolicy(null, false, true).Filter(original));
        Assert.Equal(CharacterShadows.Nobody, policy.Filter(Presets.Of(Preset.Maximum, config)).Characters);
    }

    [Fact]
    public void Duty_preserves_physics_but_suppresses_visibility_and_indoor_effects() {
        var policy = new CharacterPolicy(null, true, false);
        Assert.Equal(new Overrides(PhysicsRange: 5), policy.Filter(new Overrides(PhysicsRange: 5, Visible: 8, Effects: 3)));
    }

    [Fact]
    public void Protected_scaling_requires_a_shadow_setting_that_can_still_be_lowered() {
        var config = new Configuration { Lights = 0, Distance = 40 };
        var policy = new CharacterPolicy("Penumbra", false, true);
        ScalerSettings Options(Overrides preset, Overrides scene) =>
            policy.Scaling(config, preset, scene, ShadowStep.None, true);
        var indoor = new Overrides(Distance: 0, Lights: 2);
        var outdoor = new Overrides(Distance: 120, Lights: 0);
        Assert.True(Options(Overrides.None, indoor).Shadows);
        Assert.False(Options(new Overrides(Lights: 0), indoor).Shadows);
        Assert.True(Options(Overrides.None, outdoor).Shadows);
        Assert.False(Options(new Overrides(Distance: 25), outdoor).Shadows);
        Assert.Equal(ShadowStep.Lamps, Options(Overrides.None, indoor).ShadowOptions);
        Assert.Equal(ShadowStep.Distance, Options(Overrides.None, outdoor).ShadowOptions);
        Assert.Equal(ShadowStep.Lamps, policy.Scaling(config, Overrides.None, indoor, ShadowStep.Lamps, true).ShadowOptions);
        Assert.True(policy.Scaling(config, new Overrides(Lights: 0), indoor, ShadowStep.Distance, true).Shadows);
        Assert.False(default(CharacterPolicy).Scaling(config, Overrides.None, indoor, ShadowStep.None, false).Physics);
    }

    [Fact]
    public void Scaler_cannot_reintroduce_character_changes() {
        var policy = new CharacterPolicy("Always on", false, false);
        var settings = policy.Filter(new ScalerSettings(10, true, true, true, 30));
        var scaler = new Scaler();
        for(var i = 0; i < 3600; i++) scaler.Add(i / 60d, scaler.Shadows ? 17 : 20, true, settings, 90, 100);
        Assert.True(scaler.Shadows);
        Assert.False(scaler.Physics);
        Assert.Null(scaler.Characters);
    }

    [Fact]
    public void Restart_requires_the_same_module_and_skeleton_in_the_same_session() {
        var rest = new PhysicsRest();
        rest.Sleep(1, 2);
        Assert.False(rest.Wake(1, 3));
        Assert.False(rest.Wake(1, 2));
        rest.Sleep(1, 2);
        Assert.False(new PhysicsRest().Wake(1, 2));
        Assert.True(rest.Wake(1, 2));
        Assert.False(rest.Wake(1, 2));
        var owner = new ShadowOwner(1, 2, 3, 4);
        Assert.NotEqual(owner, owner with { Skeleton = 5 });
        Assert.NotEqual(owner, owner with { Entity = 6 });
    }

    [Fact]
    public void Count_only_contiguous_visibility_returns_for_identifiable_actors() {
        var shown = new VisibilitySample(1, 2, true);
        var hidden = shown with { Shown = false };
        Assert.True(shown.ReappearedAfter(hidden));
        Assert.False(shown.ReappearedAfter(default));
        Assert.False(shown.ReappearedAfter(shown));
        Assert.False(shown.ReappearedAfter(hidden with { Actor = 2 }));
        Assert.False(shown.ReappearedAfter(hidden with { Entity = 3 }));
        Assert.False(new VisibilitySample(1, 0xE0000000, true).ReappearedAfter(new(1, 0xE0000000, false)));
    }
}
