namespace Aftercore;

[Flags]
internal enum TimingGaps { None = 0, Cycles = 1, Present = 2, Phases = 4, Render = 8, Views = 16, Bones = 32, Commands = 64, RenderThread = 128 }

/// <summary>How many skeletons were prepared for hair and cloth physics and how long it took: on the main thread, and on all others together.</summary>
internal readonly record struct PhysicsPreparation(int Skeletons, float Ms, int OtherSkeletons = 0, float OtherMs = 0);

/// <summary>One frame. Busy is the share of it the main thread was running, or -1 when unknown.</summary>
public readonly record struct FrameSample(float Ms, float Busy, float RenderMs, float MainViewMs, float LightViewsMs, float GcMs, float[]? Parts = null, bool Acted = true, int Reloads = 0, float? PresentWait = null) {
    public int? BoneCalls { get; init; }
    public int? LampViewCalls { get; init; }
    /// <summary>The waiting part of the hand-over to the game's render thread, when the phases aren't measured.</summary>
    public float? RenderWait { get; init; }
    internal PhysicsPreparation? Preparation { get; init; }
    internal PhaseBytes? Allocations { get; init; }
    internal TimingGaps Missing { get; init; }

    /// <summary>Without the waiting for the graphics card and frame limits, which happens while the picture is shown.</summary>
    public float WorkMs {
        get {
            if((Missing & (TimingGaps.Cycles | TimingGaps.Present)) == 0) {
                if(Parts is { } parts) return Ms - parts[Breakdown.Count + Breakdown.Present];
                if(PresentWait is { } wait) return Ms - wait;
            }
            return Busy >= 0 ? Ms * Busy : Ms;
        }
    }

    // A limiter can also sleep outside Present. Allow 15% slack for imperfect cycle estimates and job waits.
    public float ScalingMs => Busy >= 0 ? Math.Min(WorkMs, Ms * Busy / 0.85f) : WorkMs;

    /// <summary>The wait for the render thread on top: no work here, but fewer shadows can make it shorter.</summary>
    public float LoadMs {
        get {
            if((Missing & (TimingGaps.Cycles | TimingGaps.RenderThread)) != 0) return ScalingMs;
            var wait = Parts is { } parts ? parts[Breakdown.Count + Breakdown.Handover] : RenderWait ?? 0;
            return Math.Min(WorkMs, ScalingMs + wait);
        }
    }
}

public readonly record struct Summary(int Frames, float MedianMs, float P99Ms, float Fps, float Busy, float RenderMs, float MainViewMs, float LightViewsMs, float GcMs, float[]? Parts, float Acted = 1, int Reloads = 0) {
    public float P95Ms { get; init; }
    public int OverBudget { get; init; }
    internal TimingGaps Missing { get; init; }
    /// <summary>Average of a frame, only while that is counted.</summary>
    internal PhaseBytes? Allocations { get; init; }

    public static Summary Of(IReadOnlyCollection<FrameSample> frames, float budgetMs = float.PositiveInfinity) {
        if(frames.Count == 0) return default;
        Span<float> ms = frames.Count <= 1200 ? stackalloc float[frames.Count] : new float[frames.Count];
        float[]? parts = null;
        var detailed = 0;
        int count = 0, known = 0, acted = 0, returns = 0, late = 0;
        double total = 0, busy = 0, render = 0, main = 0, lights = 0, gc = 0;
        var missing = TimingGaps.None;
        var (bytes, counted) = (default(PhaseBytes), 0);
        foreach(var frame in frames) {
            if(frame.Allocations is { } b) {
                bytes = new(bytes.Hud + b.Hud, bytes.Animation + b.Animation, bytes.Physics + b.Physics, bytes.Bones + b.Bones, bytes.Drawing + b.Drawing);
                counted++;
            }
            missing |= frame.Missing;
            if(frame.Parts is { } sample) {
                parts ??= new float[Breakdown.Count * 2];
                for(var i = 0; i < parts.Length; i++) parts[i] += sample[i];
                detailed++;
            }
            ms[count++] = frame.Ms;
            total += frame.Ms;
            if(frame.Ms > budgetMs) late++;
            if(frame.Busy >= 0) {
                busy += frame.Busy;
                known++;
            }
            render += frame.RenderMs;
            main += frame.MainViewMs;
            lights += frame.LightViewsMs;
            gc += frame.GcMs;
            if(frame.Acted) acted++;
            returns += frame.Reloads;
        }
        if(parts != null)
            for(var i = 0; i < parts.Length; i++) parts[i] /= detailed;
        ms.Sort();
        return new Summary(count, Percentile(ms, 0.5f), Percentile(ms, 0.99f), (float)(1000 * count / total),
            known == 0 ? -1 : (float)(busy / known), (float)(render / count), (float)(main / count),
            (float)(lights / count), (float)(gc / count), parts,
            acted / (float)count, returns) { P95Ms = Percentile(ms, 0.95f), OverBudget = late, Missing = missing,
            Allocations = counted == 0 ? null : new(bytes.Hud / counted, bytes.Animation / counted, bytes.Physics / counted, bytes.Bones / counted, bytes.Drawing / counted) };
    }

    public static float Percentile(ReadOnlySpan<float> sorted, float at) {
        var place = at * (sorted.Length - 1);
        var low = (int)place;
        var high = Math.Min(low + 1, sorted.Length - 1);
        return sorted[low] + (sorted[high] - sorted[low]) * (place - low);
    }
}

/// <param name="Measure">How closely it's measured meanwhile, to find out what the measuring costs.</param>
public readonly record struct Variant(string Name, Overrides Overrides, Detail Measure = Detail.Parts);

public readonly record struct SceneCounts(int Shown, int Total, int Resting) {
    internal static bool Changed(double least, double most) => most - least > Math.Max(3, 0.1 * most);
}

internal readonly record struct TestRun(int Round, int Index, Variant Variant, Summary Summary, float Saved,
    float Shown, float Total, float Resting);

/// <summary>Saved is milliseconds a frame against the same round's baseline (above 0: faster); Margin is its 95% range.</summary>
public readonly record struct VariantResult(string Name, float MedianMs, float P99Ms, float Busy, float RenderMs, float Saved, float Margin, float[]? Parts, float Acted = 1, int Reloads = 0) {
    public double Fps { get; init; }
    public float P95Ms { get; init; }
    public bool CrowdChanged { get; init; }
    public bool TailRegression { get; init; }
    /// <summary>There was hardly anything it could change, so it says nothing about the setting.</summary>
    public bool Idle => Acted < 0.5f;
    public bool Clear => !Idle && !CrowdChanged && !TailRegression && MathF.Abs(Saved) > Margin && MathF.Abs(Saved) >= 0.05f;
}

/// <summary>
/// Takes turns between the variants, every one once a round in a random order, and compares each with the baseline of its
/// own round. A crowd that grows or leaves during the test then hits all of them alike.
/// </summary>
public sealed class AbTest {
    // (the game slides the shadow distance at 100 units a second, and rebuilds the shadow maps when the cascades change)
    public const double SettleSeconds = 2.5;
    // (characters that were hidden load again first)
    private const double CrowdSettleSeconds = 6;

    private readonly Variant[] variants;
    private readonly int[] order;
    private readonly int rounds;
    private readonly double seconds;
    private readonly Summary[,] results;
    private readonly SceneCounts[] counts;
    private SceneCounts total;
    internal int TargetFps { get; }
    internal int Rounds => rounds;
    internal double Duration => seconds;
    private readonly List<FrameSample> frames = new();
    private int step;
    private double began = double.NaN;

    /// <param name="variants">The first is the baseline.</param>
    public AbTest(Variant[] variants, int rounds, double seconds, Random random, int targetFps = 90) {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetFps);
        TargetFps = targetFps;
        this.variants = variants;
        this.rounds = rounds;
        this.seconds = seconds;
        results = new Summary[rounds, variants.Length];
        order = new int[rounds * variants.Length];
        counts = new SceneCounts[order.Length];
        for(var round = 0; round < rounds; round++) {
            var turn = Enumerable.Range(0, variants.Length).ToArray();
            random.Shuffle(turn);
            turn.CopyTo(order, round * variants.Length);
        }
    }

    public bool Done => step >= order.Length;
    public Variant Current => variants[Done ? 0 : order[step]];
    public int Step => step;
    public int Steps => order.Length;
    public int Variants => variants.Length;
    private double elapsed;
    public double SecondsLeft {
        get {
            double left = -elapsed;
            for(var i = step; i < order.Length; i++) left += Settle(i) + seconds;
            return left;
        }
    }
    public float Progress => Done ? 1 : (float)((step + elapsed / (Settle(step) + seconds)) / Steps);

    private double Settle(int at) => Crowded(at) || at > 0 && Crowded(at - 1) ? CrowdSettleSeconds : SettleSeconds;
    private bool Crowded(int at) => variants[order[at]].Overrides.Visible != null;

    /// <summary>Keep paired comparisons within uninterrupted rounds. Finished rounds remain valid.</summary>
    public void Add(double now, in FrameSample frame, bool usable, SceneCounts scene = default) {
        if(Done) return;
        if(!usable || double.IsNaN(began)) {
            if(!usable) step -= step % variants.Length;
            began = usable ? now : double.NaN;
            elapsed = 0;
            frames.Clear();
            total = default;
            return;
        }
        elapsed = now - began;
        var settle = Settle(step);
        if(elapsed < settle) return;
        frames.Add(frame);
        total = new(total.Shown + scene.Shown, total.Total + scene.Total, total.Resting + scene.Resting);
        if(elapsed < settle + seconds) return;
        results[step / variants.Length, order[step]] = Summary.Of(frames, 1000f / TargetFps);
        counts[step] = total;
        total = default;
        frames.Clear();
        began = now;
        elapsed = 0;
        step++;
    }

    internal IEnumerable<TestRun> Runs() {
        if(!Done) throw new InvalidOperationException("Finish all rounds before comparing paired measurements.");
        for(var i = 0; i < order.Length; i++) {
            var round = i / variants.Length;
            var v = order[i];
            var run = results[round, v];
            var n = (float)run.Frames;
            yield return new(round + 1, v + 1, variants[v], run, results[round, 0].MedianMs - run.MedianMs,
                counts[i].Shown / n, counts[i].Total / n, counts[i].Resting / n);
        }
    }

    public VariantResult[] Results() {
        var all = new VariantResult[variants.Length];
        for(var v = 0; v < variants.Length; v++) {
            var runs = Enumerable.Range(0, rounds).Select(r => results[r, v]).ToArray();
            var saved = Enumerable.Range(0, rounds).Select(r => results[r, 0].MedianMs - results[r, v].MedianMs).ToArray();
            var busy = runs.Where(r => r.Busy >= 0).Select(r => r.Busy).DefaultIfEmpty(-1).Average();
            all[v] = new(variants[v].Name, runs.Average(r => r.MedianMs), runs.Average(r => r.P99Ms), busy,
                runs.Average(r => r.RenderMs), saved.Average(), v == 0 ? 0 : Margin(saved), Breakdown.Average(runs.Select(r => r.Parts)), runs.Average(r => r.Acted), runs.Sum(r => r.Reloads)) {
                Fps = runs.Sum(r => r.Frames) / runs.Sum(r => r.Frames / (double)r.Fps),
                P95Ms = runs.Average(r => r.P95Ms),
                CrowdChanged = v != 0 && PopulationChanged(v),
                TailRegression = v != 0 && saved.Average() > 0 &&
                    (Regressed(v, static s => s.P95Ms) || Regressed(v, static s => s.P99Ms))
            };
        }
        return all;
    }

    private bool PopulationChanged(int variant) {
        // A draw limit intentionally changes Shown. Total still describes the scene.
        var useTotal = variants[0].Overrides.Visible != null || variants[variant].Overrides.Visible != null;
        double Population(int i) => (useTotal ? counts[i].Total : counts[i].Shown) / (double)results[i / variants.Length, order[i]].Frames;
        for(var start = 0; start < order.Length; start += variants.Length) {
            var a = Population(Array.IndexOf(order, 0, start, variants.Length));
            var b = Population(Array.IndexOf(order, variant, start, variants.Length));
            if(SceneCounts.Changed(Math.Min(a, b), Math.Max(a, b))) return true;
        }
        return false;
    }

    // A single outlier should not veto an otherwise repeatable gain.
    private bool Regressed(int variant, Func<Summary, float> percentile) {
        var changes = new float[rounds];
        for(var i = 0; i < rounds; i++)
            changes[i] = percentile(results[i, variant]) - percentile(results[i, 0]);
        return changes.Average() > Margin(changes);
    }

    // Student's t, 95% two-sided, by degrees of freedom from 1
    private static readonly float[] T95 = { 12.71f, 4.30f, 3.18f, 2.78f, 2.57f, 2.45f, 2.36f, 2.31f, 2.26f };

    private static float Margin(float[] values) {
        if(values.Length < 2) return float.PositiveInfinity;
        var mean = values.Average();
        var deviation = MathF.Sqrt(values.Sum(x => (x - mean) * (x - mean)) / (values.Length - 1));
        return T95[Math.Min(values.Length - 1, T95.Length) - 1] * deviation / MathF.Sqrt(values.Length);
    }
}
