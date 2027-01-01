using System.Runtime.InteropServices;

namespace Aftercore;

internal readonly record struct TrialMetric(string Name, double? First, double? Off, double? Again) {
    public double? On => (First + Again) / 2;
    public double? Saved => On - Off;
}

// Keep only frame durations for percentiles. Holding the profiler's phase
// arrays for a whole recording would itself put pressure on the garbage collector.
internal sealed class TrialDetails {
    private struct Totals() {
        public double? Bones = 0, Physics = 0, Hud = 0, BoneBytes = 0, PhysicsBytes = 0, HudBytes = 0;
        public double Gc, WithPause, WithoutPause;
        public int Paused;

        public void Add(in FrameSample frame) {
            var parts = frame.Parts;
            double? Active(int part) => parts == null ? null : parts[part] - parts[part + Breakdown.Count];
            var gaps = frame.Missing;
            var bytes = (gaps & TimingGaps.Phases) == 0 ? frame.Allocations : null;
            // A missing phase or hook must never look like a measured zero.
            if((gaps & (TimingGaps.Phases | TimingGaps.Cycles)) != 0) parts = null;
            Bones += (gaps & TimingGaps.Bones) == 0 ? Active(Breakdown.Bones) : null;
            Physics += Active(Breakdown.Physics);
            Hud += Active(Breakdown.HudInput) + Active(Breakdown.HudUpdate) + Active(Breakdown.HudDraw);
            BoneBytes += (gaps & TimingGaps.Bones) == 0 ? bytes?.Bones : null;
            PhysicsBytes += bytes?.Physics;
            HudBytes += bytes?.Hud;
            Gc += frame.GcMs;
            if(frame.GcMs > 0) {
                Paused++;
                WithPause += frame.Ms;
            } else WithoutPause += frame.Ms;
        }
    }

    private readonly List<float> durations = new();
    private readonly Leg[] legs = new Leg[3];
    private Totals current = new(), accepted = new();
    private int committed;
    private readonly record struct Leg(Totals Sum, int Frames, float P95, float P99);

    public void Add(in FrameSample frame) {
        durations.Add(frame.Ms);
        current.Add(frame);
    }

    public void DiscardBlock() {
        durations.RemoveRange(committed, durations.Count - committed);
        current = accepted;
    }

    public void FinishBlock(int index, bool last) {
        accepted = current;
        committed = durations.Count;
        if(!last) return;
        var sorted = CollectionsMarshal.AsSpan(durations);
        sorted.Sort();
        legs[index] = new(current, committed, Summary.Percentile(sorted, 0.95f), Summary.Percentile(sorted, 0.99f));
        durations.Clear();
        committed = 0;
        accepted = current = new Totals();
    }

    public TrialMetric[] Results() {
        TrialMetric Row(string label, Func<Leg, double?> select) => new(label, select(legs[0]), select(legs[1]), select(legs[2]));
        return [
            Row("P95 (ms)", l => l.P95),
            Row("P99 (ms)", l => l.P99),
            Row("Bones (ms)", l => l.Sum.Bones / l.Frames),
            Row("Physics (ms)", l => l.Sum.Physics / l.Frames),
            Row("HUD (ms)", l => l.Sum.Hud / l.Frames),
            Row("Bones (KB)", l => l.Sum.BoneBytes / l.Frames / 1000),
            Row("Physics (KB)", l => l.Sum.PhysicsBytes / l.Frames / 1000),
            Row("HUD (KB)", l => l.Sum.HudBytes / l.Frames / 1000),
            Row("GC pause (ms)", l => l.Sum.Gc / l.Frames),
            Row("Frame with GC (ms)", l => l.Sum.Paused > 0 ? l.Sum.WithPause / l.Sum.Paused : null),
            Row("Frame without GC (ms)", l => l.Sum.Paused < l.Frames ? l.Sum.WithoutPause / (l.Frames - l.Sum.Paused) : null),
        ];
    }
}
