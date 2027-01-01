namespace Aftercore;

internal readonly record struct PhaseBytes(long Hud, long Animation, long Physics, long Bones, long Drawing = 0);

// CPU Inspector and Plugins. Charge nested activity to the innermost observed phase, like Breakdown.
internal struct PhaseAllocations {
    private enum Area { Other, Hud, Animation, Physics, Bones, Drawing }
    private Area current;
    private long start;
    private PhaseBytes bytes;

    public void Switch(int phase) {
        var next = phase switch {
            Breakdown.HudInput or Breakdown.HudUpdate or Breakdown.HudDraw => Area.Hud,
            Breakdown.SkeletonAnimation or Breakdown.SkeletonPositions or Breakdown.BoneDrivers => Area.Animation,
            Breakdown.Physics => Area.Physics,
            Breakdown.Bones => Area.Bones,
            Breakdown.Drawing => Area.Drawing,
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
            Area.Drawing => bytes with { Drawing = bytes.Drawing + delta },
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
