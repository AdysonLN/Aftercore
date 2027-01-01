namespace Aftercore;

/// <summary>Where a preset of its own can apply, in the order they're asked. Usual is everywhere else.</summary>
public enum Place { Pose, Cutscene, Duty, House, Crowd, Usual }

/// <param name="Crowd">More living things around than the setting says.</param>
public readonly record struct Situation(bool Pose, bool Cutscene, bool Duty, bool House, bool Crowd) {
    /// <summary>Watching, not playing.</summary>
    public bool Staged => Pose || Cutscene;
}

public static class Places {
    /// <summary>The first place you're in that has a preset of its own, or the usual one.</summary>
    public static (Preset Preset, Place Place) Choose(Configuration config, in Situation now) {
        if(now.Pose && config.PosePreset is { } pose) return (pose, Place.Pose);
        if(now.Cutscene && config.CutscenePreset is { } cutscene) return (cutscene, Place.Cutscene);
        if(now.Duty && config.DutyPreset is { } duty) return (duty, Place.Duty);
        if(now.House && config.HousePreset is { } house) return (house, Place.House);
        if(now.Crowd && config.CrowdPreset is { } crowd) return (crowd, Place.Crowd);
        return (config.Usual, Place.Usual);
    }

    /// <summary>The preset a place has of its own. Null: it goes by the next one that fits.</summary>
    public static Preset? Own(Configuration config, Place place) => place switch {
        Place.Pose => config.PosePreset,
        Place.Cutscene => config.CutscenePreset,
        Place.Duty => config.DutyPreset,
        Place.House => config.HousePreset,
        Place.Crowd => config.CrowdPreset,
        _ => config.Usual,
    };

    public static void Give(Configuration config, Place place, Preset? preset) {
        switch(place) {
            case Place.Pose: config.PosePreset = preset; break;
            case Place.Cutscene: config.CutscenePreset = preset; break;
            case Place.Duty: config.DutyPreset = preset; break;
            case Place.House: config.HousePreset = preset; break;
            case Place.Crowd: config.CrowdPreset = preset; break;
            default: config.Usual = preset ?? config.Usual; break;
        }
    }
}

/// <summary>Whether it's crowded: at once when many are around, over only once it's been clearly emptier for a while.</summary>
public sealed class CrowdGate {
    private const double In = 1, Out = 5;
    private const float Emptier = 0.8f;
    private double since = double.NaN;

    public bool Crowded { get; private set; }

    public bool Update(double now, int living, int from) {
        if(Crowded ? living >= from * Emptier : living < from) {
            since = double.NaN;
            return Crowded;
        }
        if(double.IsNaN(since)) since = now;
        if(now - since < (Crowded ? Out : In)) return Crowded;
        since = double.NaN;
        return Crowded = !Crowded;
    }
}
