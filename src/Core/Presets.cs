using Dalamud.Interface;

namespace Aftercore;

/// <summary>How much to give up for FPS. Vanilla changes nothing at all; Custom is what the Advanced tab says.</summary>
// (saved by number: a new one goes to the end, and All has the order they are shown in)
public enum Preset { Vanilla, Light, Balanced, Maximum, Custom, Experimental }

public static class Presets {
    public static readonly Preset[] All = { Preset.Vanilla, Preset.Light, Preset.Balanced, Preset.Maximum, Preset.Experimental, Preset.Custom };

    // (the shadow values are the ones measured in game: 40 yalms and no lamps saved over 1 ms each)
    // None of them limits the characters. The game takes the nearest anew every frame and unloads the rest, so whoever walks
    // around at the edge loads again and again, and sync plugins put their mods on again every time.
    private static readonly Overrides Light = new(Distance: 80, Lights: 1, PhysicsRange: 25, Effects: 15);
    private static readonly Overrides Balanced = new(Distance: 40, Lights: 0, PhysicsRange: 10, Effects: 6);
    internal static readonly Overrides Maximum = new(Cascades: 1, Distance: 10, Lights: 0, Characters: CharacterShadows.Nobody, PhysicsRange: Overrides.OnlyMe, Effects: 0);
    // (with Penumbra or a sync client the policy takes the physics out again, until the player unlocks it for one area)
    private static readonly Overrides Experimental = Maximum with { PhysicsRange = Overrides.Nobody };

    public static Overrides Of(Preset preset, Configuration config) => preset switch {
        Preset.Light => Light,
        Preset.Balanced => Balanced,
        Preset.Maximum => Maximum,
        Preset.Experimental => Experimental,
        Preset.Custom => config.Custom(),
        _ => Overrides.None,
    };

    public static string Name(Preset preset) => preset switch {
        Preset.Maximum => "Max FPS",
        Preset.Experimental => "Max FPS - Experimental",
        _ => preset.ToString(),
    };

    public static FontAwesomeIcon Icon(Preset preset) => preset switch {
        Preset.Light => FontAwesomeIcon.Feather,
        Preset.Balanced => FontAwesomeIcon.BalanceScale,
        Preset.Maximum => FontAwesomeIcon.Bolt,
        Preset.Experimental => FontAwesomeIcon.Vial,
        Preset.Custom => FontAwesomeIcon.SlidersH,
        _ => FontAwesomeIcon.Leaf,
    };

    public static string About(Preset preset) => preset switch {
        Preset.Light => "Hard to notice. Trims what's far away.",
        Preset.Balanced => "Good for every day. No shadows from lamps, and less of what's far away.",
        Preset.Maximum => "Minimal shadows and no furniture effects in houses.",
        Preset.Experimental => "Max FPS, and hair and cloth hang still on everyone, where it's allowed.",
        Preset.Custom => "Your own mix from the Advanced tab.",
        _ => "The game exactly as you set it up. Nothing is changed.",
    };

    /// <summary>What it changes, one line each.</summary>
    public static IEnumerable<string> Changes(Overrides o) {
        if(o.Distance is { } far) yield return $"Sun shadows up to {far:0} yalms";
        if(o.Cascades is { } cascades) yield return cascades == 1 ? "Sun shadows in 1 step" : $"Sun shadows in {cascades} steps";
        if(o.Lights is { } lamps) yield return lamps == 0 ? "No shadows from lamps" : $"Lamp shadows at level {lamps}";
        if(o.Characters == CharacterShadows.Nobody) yield return "No character shadows";
        if(o.Characters == CharacterShadows.NearOnly) yield return $"Character shadows within {o.NearRange:0} yalms";
        if(o.PhysicsRange is { } near) yield return near < 0 ? "No hair and cloth physics" : near == 0 ? "Hair and cloth physics only on you" : $"Hair and cloth physics within {near:0} yalms";
        if(o.Visible is { } most) yield return $"At most {most} characters";
        if(o.Effects is { } effects) yield return effects == 0 ? "In houses: no furniture effects" : $"In houses: the {effects} nearest furniture effects";
    }
}
