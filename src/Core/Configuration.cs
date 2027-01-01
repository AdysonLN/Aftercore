using Dalamud.Configuration;

namespace Aftercore;

public enum PhysicsFor { NearMe, OnlyMe, Nobody }

/// <summary>Only ever this plugin's own choices. Nothing of the game's is kept here or anywhere else on disk.</summary>
public sealed class Configuration : IPluginConfiguration {
    public const int Latest = 3;

    // (1: before there were presets. 2: up to 0.8.0, with three rounds a test)
    public int Version { get; set; } = Latest;
    public bool WelcomeSeen;

    /// <summary>Off: the game exactly as it is, wherever you are.</summary>
    public bool Enabled;
    public Preset Usual = Preset.Balanced;
    // (null: the same as usual)
    public Preset? PosePreset = Preset.Vanilla, CutscenePreset = Preset.Vanilla, DutyPreset, HousePreset, CrowdPreset = Preset.Maximum;
    /// <summary>This many living things around are a crowd.</summary>
    public int CrowdFrom = 25;

    // The Custom preset
    public bool UseCascades, UseDistance, UseLights, UseCharacters, UsePhysics, UseVisible, UseEffects;
    public int Cascades = 1;
    public float Distance = 40f;
    public int Lights;
    public CharacterShadows Characters = CharacterShadows.Nobody;
    public float NearRange = 15f;
    public PhysicsFor Physics;
    public float PhysicsRange = 10f;
    public int Visible = 60;
    public int Effects = 6;

    /// <summary>Try only the allowed changes when frame time exceeds the target.</summary>
    public bool Scale;
    public bool AlwaysProtectCharacters;
    public int TargetFps = 90;
    public bool ScalePhysics = true, ScaleShadows = true, ScaleCharacters = true;
    public bool ScaleGlobalShadows;
    public int FewestCharacters = 30;

    /// <summary>"On" or "Off" in the server info bar, next to the clock.</summary>
    public bool ShowInBar;

    public int TestRounds = 5;
    public int TestSeconds = 4;
    /// <summary>The game version it was last switched on in.</summary>
    public string GameVersion = string.Empty;

    public float PhysicsLimit => Physics switch { PhysicsFor.Nobody => Overrides.Nobody, PhysicsFor.OnlyMe => Overrides.OnlyMe, _ => PhysicsRange };

    public Overrides Custom() => new(UseCascades ? Cascades : null, UseDistance ? Distance : null, UseLights ? Lights : null,
        UseCharacters ? Characters : CharacterShadows.Game, NearRange,
        UsePhysics ? PhysicsLimit : null, UseVisible ? Visible : null, UseEffects ? Effects : null);

    /// <summary>Reset tuning without removing protection for an unrecognized sync client.</summary>
    public void ResetAdvanced() {
        var fresh = new Configuration();
        ScaleGlobalShadows = false;
        (UseCascades, UseDistance, UseLights, UseCharacters, UsePhysics, UseVisible, UseEffects) = (false, false, false, false, false, false, false);
        (Cascades, Distance, Lights, Characters, NearRange) = (fresh.Cascades, fresh.Distance, fresh.Lights, fresh.Characters, fresh.NearRange);
        (Physics, PhysicsRange, Visible, Effects) = (fresh.Physics, fresh.PhysicsRange, fresh.Visible, fresh.Effects);
        (Scale, TargetFps, ScalePhysics, ScaleShadows, ScaleCharacters, FewestCharacters) = (fresh.Scale, fresh.TargetFps, fresh.ScalePhysics, fresh.ScaleShadows, fresh.ScaleCharacters, fresh.FewestCharacters);
    }

    /// <summary>Fills the Custom preset with another one's values, to start from there.</summary>
    public void CopyToCustom(Overrides from) {
        (UseCascades, UseDistance, UseLights, UsePhysics, UseVisible, UseEffects) =
            (from.Cascades != null, from.Distance != null, from.Lights != null, from.PhysicsRange != null, from.Visible != null, from.Effects != null);
        UseCharacters = from.Characters != CharacterShadows.Game;
        Cascades = from.Cascades ?? Cascades;
        Distance = from.Distance ?? Distance;
        Lights = from.Lights ?? Lights;
        Visible = from.Visible ?? Visible;
        Effects = from.Effects ?? Effects;
        if(UseCharacters) (Characters, NearRange) = (from.Characters, from.NearRange);
        if(from.PhysicsRange is not { } range) return;
        Physics = range < 0 ? PhysicsFor.Nobody : range == 0 ? PhysicsFor.OnlyMe : PhysicsFor.NearMe;
        if(range > 0) PhysicsRange = range;
    }

    public ScalerSettings ScalerSettings() => new(1000f / TargetFps, ScalePhysics,
        (ScaleShadows ? ShadowStep.Both : ShadowStep.None) | (ScaleGlobalShadows ? ShadowStep.Global : ShadowStep.None),
        ScaleCharacters, FewestCharacters);

    // Only offer cuts that can change the effective preset. Custom can already be at every limit.
    internal ScalerSettings ScalerSettings(in Overrides preset, bool duty) => ScalerSettings() with {
        Physics = ScalePhysics && (preset.PhysicsRange == null || PhysicsLimit < preset.PhysicsRange),
        ShadowOptions =
            (ScaleShadows && (preset.Distance == null || Distance < preset.Distance) ? ShadowStep.Distance : ShadowStep.None) |
            (ScaleShadows && (preset.Lights == null || Lights < preset.Lights) ? ShadowStep.Lamps : ShadowStep.None) |
            (ScaleGlobalShadows && preset.Characters == CharacterShadows.Game ? ShadowStep.Global : ShadowStep.None),
        Characters = ScaleCharacters && !duty && (preset.Visible == null || FewestCharacters < preset.Visible)
    };

    /// <summary>A file of an older version. What was switched on before there were presets goes on as the Custom one.</summary>
    public void Migrate() {
        if(Version >= Latest) return;
        var before = Version;
        Version = Latest;
        // (three rounds were often too few to tell a gain from chance)
        TestRounds = Math.Max(TestRounds, new Configuration().TestRounds);
        if(before >= 2) return;
        if(!UseCascades && !UseDistance && !UseLights && !UseCharacters && !UsePhysics && !UseVisible && !Scale) return;
        (Enabled, Usual) = (true, Preset.Custom);
    }
}
