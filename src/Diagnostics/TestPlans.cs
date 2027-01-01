namespace Aftercore;

public enum TestOf { Presets, Controls, Aftercore, Shadows }

/// <summary>What there is to cut here: the game's own shadow values, and more characters than the limit allows or not.</summary>
internal readonly record struct TestScene(Overrides Shadows, bool OverLimit) {
    /// <summary>The same without what can't make a difference here.</summary>
    public Overrides Possible(in Overrides wanted) {
        var characters = Shadows.Characters == CharacterShadows.Game ? wanted.Characters : CharacterShadows.Game;
        return wanted with {
            Cascades = Shadows.Distance > 0 ? wanted.Cascades : null,
            Distance = wanted.Distance < Shadows.Distance ? wanted.Distance : null,
            Lights = wanted.Lights < Shadows.Lights ? wanted.Lights : null,
            Characters = characters,
            NearRange = characters == CharacterShadows.NearOnly ? wanted.NearRange : Overrides.None.NearRange,
            Visible = OverLimit ? wanted.Visible : null
        };
    }
}

internal sealed class TestPlans(Configuration config) {
    public static Variant[] Physics(CharacterPolicy policy, float range, bool maxFps = false) {
        var common = maxFps ? policy.Filter(Presets.Maximum) : Overrides.None;
        var baseline = new Variant(maxFps ? "Max FPS" : "Game physics", common);
        var limit = policy.Filter(common, range);
        if(!policy.CanExperiment || maxFps && range != Overrides.Nobody) return [baseline];
        if(maxFps) return [baseline, new("Experimental", limit)];
        var name = range switch { Overrides.OnlyMe => "Only me", Overrides.Nobody => "No physics", _ => $"Within {range:0} yalms" };
        return [baseline, new(name, limit)];
    }

    private Variant[] PresetVariants() => Presets.All
        .Select(p => new Variant(Presets.Name(p), Presets.Of(p, config))).ToArray();

    private Variant[] ControlVariants() => new Variant[] {
        new("Vanilla", Overrides.None),
        new($"Cascades {config.Cascades}", new Overrides(Cascades: config.Cascades)),
        new($"Distance {config.Distance:0}", new Overrides(Distance: config.Distance)),
        new($"Shadow lamps {config.Lights}", new Overrides(Lights: config.Lights)),
        new(config.Characters == CharacterShadows.NearOnly ? $"Shadows within {config.NearRange:0}" : "No character shadows",
            new Overrides(Characters: config.Characters, NearRange: config.NearRange)),
        new($"Physics within {config.PhysicsRange:0}", new Overrides(PhysicsRange: config.PhysicsRange)),
        new("No physics", new Overrides(PhysicsRange: Overrides.Nobody)),
        new($"At most {config.Visible} characters", new Overrides(Visible: config.Visible)),
        new("No name plates", new Overrides(NoNamePlates: true)),
        new("No furniture effects", new Overrides(Effects: 0)),
    };

    private Variant[] ShadowVariants() => new Variant[] {
        new("Vanilla", Overrides.None),
        new("No lamp shadows", new Overrides(Lights: 0)),
        new($"Distance {config.Distance:0}", new Overrides(Distance: config.Distance)),
        new($"Both at {config.Distance:0}", new Overrides(Distance: config.Distance, Lights: 0))
    };

    // Nothing is cut in any of these, so the difference is what the hooks and the counting take. The limits are far beyond
    // everything, so every control does its work and finds nothing.
    private static Variant[] OwnVariants() => new Variant[] {
        new("Aftercore resting", Overrides.None, Detail.Waits),
        new("Controls working", new Overrides(Distance: 1e6f, PhysicsRange: 1e6f, Effects: int.MaxValue), Detail.Waits),
        new("Detailed profiling", Overrides.None),
    };

    private Variant[] Requested(TestOf what) => what switch {
        TestOf.Presets => PresetVariants(),
        TestOf.Controls => ControlVariants(),
        TestOf.Aftercore => OwnVariants(),
        TestOf.Shadows => ShadowVariants(),
        _ => throw new ArgumentOutOfRangeException(nameof(what))
    };

    /// <param name="scene">Leaves out what would measure the same as an earlier one here. Null: unknown, so all of them stay.</param>
    /// <param name="skipped">Gets the names of those.</param>
    public Variant[] For(TestOf what, CharacterPolicy policy, TestScene? scene = null, List<string>? skipped = null) {
        var seen = new HashSet<(Overrides, Detail)>();
        var result = new List<Variant>();
        foreach(var variant in Requested(what)) {
            var effective = policy.Filter(variant.Overrides);
            // (Aftercore's own test changes nothing on purpose)
            var possible = what != TestOf.Aftercore && scene is { } here ? here.Possible(effective) : effective;
            if(seen.Add((possible, variant.Measure))) result.Add(variant with { Overrides = effective });
            else skipped?.Add(variant.Name);
        }
        return result.ToArray();
    }
}
