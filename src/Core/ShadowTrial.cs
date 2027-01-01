namespace Aftercore;

[Flags]
public enum ShadowStep { None = 0, Lamps = 1, Distance = 2, Both = Lamps | Distance, Global = 4 }

// A single setting changes between two pairs of windows. Low FPS extends each window.
// Work is the main thread's own, Load adds its wait for the render thread: fewer shadows shorten both.
internal readonly record struct ScaleWindow(float Work, float Load, float Median, float P95, int Frames, int Applied, int Population, float? LampMs) {
    public const int MinimumFrames = 10;
    public const float MinimumSaving = 0.15f;
    public bool ComparableTo(in ScaleWindow other) =>
        Math.Abs(Population - other.Population) <= Math.Max(2, Population / 10);

    public bool ImprovedBy(in ScaleWindow after, bool requireMedian) =>
        after.Applied * 2 >= after.Frames &&
        Load - after.Load >= Math.Max(MinimumSaving, Load * 0.015f) &&
        // A drop in busy fraction alone can make a stalled frame look cheaper.
        (!requireMedian && Load >= Median * 0.7f || Median - after.Median >= Median * 0.015f) &&
        after.P95 <= P95 + Math.Max(0.5f, P95 * 0.03f);

    public static ScaleWindow Pair(in ScaleWindow a, in ScaleWindow b) =>
        new((a.Work + b.Work) / 2, (a.Load + b.Load) / 2, (a.Median + b.Median) / 2, (a.P95 + b.P95) / 2,
            a.Frames + b.Frames, a.Applied + b.Applied, b.Population, (a.LampMs + b.LampMs) / 2);
}

internal enum ScaleStep { None, Lamps, Global, Distance, Physics, Characters }

internal sealed class ScaleTrial {
    private const double RetrySeconds = 60;
    private readonly double[] retry = new double[Enum.GetValues<ScaleStep>().Length];
    private ScaleWindow baseline;
    public ScaleStep Pending { get; private set; }

    public static ShadowStep Shadow(ScaleStep step) => step switch {
        ScaleStep.Lamps => ShadowStep.Lamps,
        ScaleStep.Global => ShadowStep.Global,
        ScaleStep.Distance => ShadowStep.Distance,
        _ => ShadowStep.None
    };

    public void Reset() {
        Pending = ScaleStep.None;
        Array.Clear(retry);
    }

    public void Start(ScaleStep step, in ScaleWindow before) => (Pending, baseline) = (step, before);

    public bool Ready(ScaleStep step, double now) => now >= retry[(int)step];

    /// <summary>What would be tried now: one that failed waits a minute first.</summary>
    public ScaleStep NextShadow(double now, ShadowStep allowed) =>
        (allowed & ShadowStep.Lamps) != 0 && Ready(ScaleStep.Lamps, now) ? ScaleStep.Lamps :
        (allowed & ShadowStep.Global) != 0 && Ready(ScaleStep.Global, now) ? ScaleStep.Global :
        (allowed & ShadowStep.Distance) != 0 && Ready(ScaleStep.Distance, now) ? ScaleStep.Distance : ScaleStep.None;

    public bool ComparableTo(in ScaleWindow window) => baseline.ComparableTo(window);

    public bool Accept(in ScaleWindow after) {
        if(after.Frames < 2 * ScaleWindow.MinimumFrames ||
           !baseline.ImprovedBy(after, Pending is ScaleStep.Physics or ScaleStep.Characters)) return false;
        Pending = ScaleStep.None;
        return true;
    }

    public void Abort(double now) {
        retry[(int)Pending] = now + RetrySeconds;
        Pending = ScaleStep.None;
    }
}
