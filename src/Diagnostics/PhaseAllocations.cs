namespace Aftercore;

internal readonly record struct PhaseBytes(long Hud, long Animation, long Physics, long Bones);

// CPU Inspector only. Charge nested activity to the innermost observed phase, like Breakdown.
internal struct PhaseAllocations {
    private enum Area { Other, Hud, Animation, Physics, Bones }
    private Area current;
    private long start;
    private PhaseBytes bytes;

    public void Switch(int phase) {
        var next = phase switch {
            14 or 37 or 41 => Area.Hud,
            19 or 20 or 23 => Area.Animation,
            25 => Area.Physics,
            Breakdown.Bones => Area.Bones,
            _ => Area.Other
        };
        if(current == next) return;
        var now = GC.GetAllocatedBytesForCurrentThread();
        var delta = now - start;
        bytes = current switch {
            Area.Hud => bytes with { Hud = bytes.Hud + delta },
            Area.Animation => bytes with { Animation = bytes.Animation + delta },
            Area.Physics => bytes with { Physics = bytes.Physics + delta },
            Area.Bones => bytes with { Bones = bytes.Bones + delta },
            _ => bytes
        };
        current = next;
        start = now;
    }

    public PhaseBytes Finish() {
        Switch(Breakdown.Between);
        var result = bytes;
        this = default;
        return result;
    }
}
