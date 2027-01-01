using System.Globalization;
using System.Text;

namespace Aftercore;

internal readonly record struct CaptureSettings(Preset Preset, Overrides Applied, int TargetFps, bool Enabled);

// This collector observes completed frames. It never supplies settings to the game.
internal sealed class BaselineCapture {
    public const int Seconds = 20;
    private readonly List<FrameSample> frames = new(2400);
    private CaptureSettings settings;
    private double began = double.NaN;
    private SceneCounts totals;
    private CaptureContext? start, end;
    public double Elapsed { get; private set; }
    public bool Done => Elapsed >= Seconds;

    public void Add(double now, in FrameSample frame, bool usable, in CaptureSettings current, SceneCounts scene,
        Func<CaptureContext>? readContext = null) {
        if(Done) return;
        if(!usable || double.IsNaN(began) || settings != current) {
            began = usable ? now : double.NaN;
            start = usable ? readContext?.Invoke() : null;
            settings = current;
            frames.Clear();
            totals = default;
            Elapsed = 0;
            return;
        }
        frames.Add(frame);
        totals = new(totals.Shown + scene.Shown, totals.Total + scene.Total, totals.Resting + scene.Resting);
        Elapsed = now - began;
        if(Done) end = readContext?.Invoke();
    }

    public string Report(ReportScene scene) {
        if(!Done) throw new InvalidOperationException("The capture is incomplete.");
        var text = new StringBuilder();
        void Line(FormattableString value) => text.AppendLine(value.ToString(CultureInfo.InvariantCulture));
        TestReport.Header(text, scene, settings.TargetFps);
        var summary = Summary.Of(frames, 1000f / settings.TargetFps);
        TestReport.AppendGaps(text, summary.Missing);
        var count = (float)frames.Count;
        Line($"Passive baseline | {Elapsed:F2} s | {frames.Count} frames | preset {settings.Preset} | enabled {settings.Enabled}");
        Line($"Requested after protection and scaling | {settings.Applied}");
        Line($"Mean shown {totals.Shown / count:F1} of {totals.Total / count:F1} | skipped physics callbacks per frame {totals.Resting / count:F1} | observed returns {summary.Reloads}");
        Line($"FPS {summary.Fps:F2} | median {summary.MedianMs:F3} ms | p95 {summary.P95Ms:F3} ms | p99 {summary.P99Ms:F3} ms");
        Line($"Over budget {summary.OverBudget} frames | estimated busy fraction {summary.Busy:F3} (-1 unknown) | total GC pauses {summary.GcMs * count:F3} ms");
        if(start is { } first && end is { } last) {
            Line($"Hotbars at start | standard visible {first.Standard.Visible}, hidden {first.Standard.Hidden} | cross visible {first.Cross.Visible}, hidden {first.Cross.Hidden}");
            Line($"Hotbars at end | standard visible {last.Standard.Visible}, hidden {last.Standard.Hidden} | cross visible {last.Cross.Visible}, hidden {last.Cross.Hidden}");
            Line($"Approximate process-wide managed allocations {(last.AllocatedBytes - first.AllocatedBytes) / 1048576d:F2} MiB | GC counts by generation {last.Gen0 - first.Gen0}, {last.Gen1 - first.Gen1}, {last.Gen2 - first.Gen2}");
        }
        if(frames.Count < 20 || frames.Any(f => f.Parts == null || f.Busy < 0)) {
            text.AppendLine("Phase comparison unavailable. Requires at least 20 frames with detailed timing and cycle estimates.");
            return text.ToString();
        }

        frames.Sort(static (a, b) => a.Ms.CompareTo(b.Ms));
        var slowCount = (int)Math.Ceiling(count * 0.05);
        var split = frames.Count - slowCount;
        var typical = Breakdown.Average(frames.Take(split).Select(f => f.Parts))!;
        var slow = Breakdown.Average(frames.Skip(split).Select(f => f.Parts))!;
        Line($"Typical {split} frames | slowest 5% {slowCount} frames | mean times in ms | ordered by extra active time");
        AppendAllocations(text, split, summary.Missing);
        AppendCalls(text, "Shared bone processing", Breakdown.Bones, split, f => f.BoneCalls);
        AppendCalls(text, "Lamp views", Breakdown.LightViews, split, f => f.LampViewCalls);
        AppendPreparation(text, split);
        text.AppendLine("Active is time the processor worked, which includes checking again and again whether another thread is done. Wait is time it slept.");
        text.AppendLine("phase,typicalActive,slowActive,activeDelta,typicalWait,slowWait");
        static float Active(float[] parts, int i) => parts[i] - parts[i + Breakdown.Count];
        foreach(var i in Enumerable.Range(0, Breakdown.Count).OrderByDescending(i => Active(slow, i) - Active(typical, i))) {
            if(Math.Max(typical[i], slow[i]) < 0.005f) continue;
            var a = Active(typical, i);
            var b = Active(slow, i);
            Line($"\"{Breakdown.Name(i)}\",{a:F3},{b:F3},{b - a:F3},{typical[i + Breakdown.Count]:F3},{slow[i + Breakdown.Count]:F3}");
        }
        return text.ToString();
    }

    private void AppendAllocations(StringBuilder text, int split, TimingGaps missing) {
        if(frames.Any(f => !f.Allocations.HasValue)) {
            text.AppendLine("Main thread managed allocation breakdown unavailable.");
            return;
        }
        text.AppendLine("Main thread managed bytes per frame in observed intervals. Includes plugin callbacks. Excludes native allocations and worker threads.");
        text.AppendLine("Hotbar visibility does not establish whether hidden addons were updated.");
        text.AppendLine("interval,typicalBytes,slowBytes,deltaBytes");
        Row("HUD input, update and drawing", b => b.Hud);
        Row("Skeleton animation, positions and drivers", b => b.Animation);
        Row("Hair and cloth physics", b => b.Physics);
        Row("Drawing, everything but the views and bones", b => b.Drawing);
        if((missing & TimingGaps.Bones) == 0) Row("Shared bone processing", b => b.Bones);

        void Row(string name, Func<PhaseBytes, long> select) {
            double typical = 0, slow = 0;
            for(var i = 0; i < frames.Count; i++) {
                var bytes = select(frames[i].Allocations.GetValueOrDefault());
                if(i < split) typical += bytes;
                else slow += bytes;
            }
            typical /= split;
            slow /= frames.Count - split;
            text.AppendLine(FormattableString.Invariant($"\"{name}\",{typical:F1},{slow:F1},{slow - typical:F1}"));
        }
    }

    // The jobs, the waiting for them and other plugins' work around it are the rest of that phase.
    private void AppendPreparation(StringBuilder text, int split) {
        if(frames.Any(f => f.Preparation == null)) {
            text.AppendLine("Physics preparation | unavailable");
            return;
        }
        string Group(int from, int to, bool main) {
            double skeletons = 0, prepared = 0, rest = 0, others = 0, elsewhere = 0;
            for(var i = from; i < to; i++) {
                var work = frames[i].Preparation.GetValueOrDefault();
                skeletons += work.Skeletons;
                prepared += work.Ms;
                rest += frames[i].Parts![Breakdown.Physics] - work.Ms;
                others += work.OtherSkeletons;
                elsewhere += work.OtherMs;
            }
            var n = (double)(to - from);
            return main
                ? FormattableString.Invariant($"{skeletons / n:F1} skeletons/frame, {prepared / n:F3} ms preparing, {rest / n:F3} ms for the rest of the phase")
                : FormattableString.Invariant($"{others / n:F1} skeletons/frame, {elsewhere / n:F3} ms added up over all threads");
        }
        if(frames.All(f => f.Preparation is { Skeletons: 0, OtherSkeletons: 0 })) {
            text.AppendLine("Physics preparation | the watched function never ran, so its share of the phase is unknown");
            return;
        }
        text.AppendLine($"Physics preparation on the main thread | typical {Group(0, split, true)} | slow {Group(split, frames.Count, true)}");
        text.AppendLine($"Physics preparation on other threads | typical {Group(0, split, false)} | slow {Group(split, frames.Count, false)}");
    }

    private void AppendCalls(StringBuilder text, string label, int phase, int split, Func<FrameSample, int?> calls) {
        if(frames.Any(f => calls(f) == null)) {
            text.AppendLine($"{label} | call counts unavailable");
            return;
        }
        string Group(int from, int to) {
            long count = 0;
            double active = 0;
            for(var i = from; i < to; i++) {
                var frame = frames[i];
                count += calls(frame).GetValueOrDefault();
                active += frame.Parts![phase] - frame.Parts[phase + Breakdown.Count];
            }
            return count == 0 ? "no calls" : FormattableString.Invariant($"{(double)count / (to - from):F2} calls/frame, {1000 * active / count:F2} active us/call");
        }
        text.AppendLine($"{label} | typical {Group(0, split)} | slow {Group(split, frames.Count)}");
    }
}
