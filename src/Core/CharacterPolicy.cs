namespace Aftercore;

// DrawLimitOverride and the physics queue affect a whole scene. A list of currently
// synced addresses cannot protect a model between unbind, redraw and reattachment.
internal readonly record struct CharacterPolicy(string? Guard, bool Duty, bool House) {
    public bool Protected => Guard != null;

    public static CharacterPolicy For(string? detected, bool manual, bool loading, in Situation situation) =>
        new(loading ? "Loading" : situation.Staged ? "Group pose or cutscene" :
            detected ?? (manual ? "Always on" : null), situation.Duty, situation.House) { Manual = manual };

    private static readonly HashSet<string> Guards = new(StringComparer.OrdinalIgnoreCase) {
        "Penumbra", "LightlessSync", "MareSempiterne", "umbraeReSynchronos", "PlayerSync", "WTSync"
    };

    public static bool RequiresProtection(string name) => Guards.Contains(name);
    private bool Manual { get; init; }
    public bool CanExperiment => !Manual && !Duty && Guard != null && RequiresProtection(Guard);

    public Overrides Filter(in Overrides requested, float? experimentalPhysics = null) {
        var shadows = Protected && requested.Characters == CharacterShadows.NearOnly
            ? CharacterShadows.Game : requested.Characters;
        return requested with {
            Characters = shadows,
            NearRange = shadows == CharacterShadows.NearOnly ? requested.NearRange : Overrides.None.NearRange,
            PhysicsRange = !Protected ? requested.PhysicsRange : CanExperiment ? experimentalPhysics : null,
            Visible = Protected || Duty ? null : requested.Visible,
            Effects = House ? requested.Effects : null
        };
    }

    public ScalerSettings Filter(in ScalerSettings settings) => settings with {
        Physics = settings.Physics && !Protected,
        Characters = settings.Characters && !Protected && !Duty
    };

    public ScalerSettings Scaling(Configuration config, in Overrides preset, in Overrides scene, ShadowStep active, bool physicsAvailable) {
        // A missing sun pass can block a new distance cut without cancelling a running one.
        var effective = Overrides.Strictest(preset, scene with {
            Distance = (active & ShadowStep.Distance) != 0 ? null : scene.Distance
        });
        var settings = Filter(config.ScalerSettings(effective, Duty));
        return settings with { Physics = settings.Physics && physicsAvailable };
    }
}
