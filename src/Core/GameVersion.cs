namespace Aftercore;

/// <summary>
/// The controls write to places found by hand in one version of the game. After a patch they stay off until someone switches
/// them on again, and nothing at all is changed while the version isn't known.
/// </summary>
internal static class GameVersion {
    /// <summary>The version everything here was found in.</summary>
    public const string Built = "2026.11.25.0000.0000";

    /// <returns>Null while the version can't be read. True when Aftercore was on for another version, and is off now.</returns>
    public static bool? Check(Configuration config, string? version) {
        version = version?.Trim();
        if(string.IsNullOrEmpty(version)) return null;
        // (0.8.0 and before could save an empty one: then only the version this was made for is known to be fine)
        var before = string.IsNullOrWhiteSpace(config.GameVersion) ? Built : config.GameVersion;
        config.GameVersion = version;
        if(before == version) return false;
        var was = config.Enabled;
        config.Enabled = false;
        return was;
    }
}
