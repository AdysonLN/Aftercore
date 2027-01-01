namespace Aftercore;

[Flags]
public enum ShadowStep { None = 0, Lamps = 1, Distance = 2, Both = Lamps | Distance, Global = 4 }

// A single setting changes between two pairs of windows. Low FPS extends each window.
// Work is the main thread's own, Load adds its wait for the render thread: fewer shadows shorten both.
internal readonly record struct ShadowWindow(float Work, float Load, float Median, float P95, int Frames, int Applied, int Population) {
    public const int MinimumFrames = 10;
    public bool ComparableTo(in ShadowWindow other) =>
        Math.Abs(Population - other.Population) <= Math.Max(2, Population / 10);

    public bool ImprovedBy(in ShadowWindow after) =>
        after.Applied * 2 >= after.Frames &&
        Load - after.Load >= Math.Max(0.15f, Load * 0.015f) &&
        // A drop in busy fraction alone can make a stalled frame look cheaper.
        (Load >= Median * 0.7f || Median - after.Median >= Median * 0.015f) &&
        after.P95 <= P95 + Math.Max(0.5f, P95 * 0.03f);

    public static ShadowWindow Pair(in ShadowWindow a, in ShadowWindow b) =>
        new((a.Work + b.Work) / 2, (a.Load + b.Load) / 2, (a.Median + b.Median) / 2, (a.P95 + b.P95) / 2, a.Frames + b.Frames, a.Applied + b.Applied, b.Population);
}

internal sealed class ShadowTrial {
    private const double RetrySeconds = 60;
    private double lampsRetry, distanceRetry, globalRetry;
    private ShadowWindow baseline;
    public ShadowStep Pending { get; private set; }

    public void Reset() {
        Pending = ShadowStep.None;
        lampsRetry = distanceRetry = globalRetry = 0;
    }

    public ShadowStep Start(double now, ShadowStep allowed, in ShadowWindow before) {
        if(before.Frames < 2 * ShadowWindow.MinimumFrames) return ShadowStep.None;
        baseline = before;
        return Pending = Next(now, allowed);
    }

    /// <summary>What would be tried now: one that failed waits a minute first.</summary>
    public ShadowStep Next(double now, ShadowStep allowed) =>
        (allowed & ShadowStep.Lamps) != 0 && now >= lampsRetry ? ShadowStep.Lamps :
        (allowed & ShadowStep.Global) != 0 && now >= globalRetry ? ShadowStep.Global :
        (allowed & ShadowStep.Distance) != 0 && now >= distanceRetry ? ShadowStep.Distance : ShadowStep.None;

    public bool ComparableTo(in ShadowWindow window) => baseline.ComparableTo(window);

    public bool Finish(double now, in ShadowWindow after) {
        if(after.Frames < 2 * ShadowWindow.MinimumFrames || !baseline.ImprovedBy(after)) {
            Abort(now);
            return false;
        }
        Pending = ShadowStep.None;
        return true;
    }

    public void Abort(double now) {
        if(Pending == ShadowStep.Lamps) lampsRetry = now + RetrySeconds;
        if(Pending == ShadowStep.Distance) distanceRetry = now + RetrySeconds;
        if(Pending == ShadowStep.Global) globalRetry = now + RetrySeconds;
        Pending = ShadowStep.None;
    }
}
