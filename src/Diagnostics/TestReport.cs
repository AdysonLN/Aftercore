using System.Globalization;
using System.Text;

namespace Aftercore;

internal readonly record struct ReportScene(DateTime Time, string Game, uint Zone, int Players,
    string? Guard, bool Sun, float Cores, double OverheadMs) {
    public string? Cpu { get; init; }
    public string? Gpu { get; init; }
    /// <summary>What a test left out, since it couldn't change anything there.</summary>
    public IReadOnlyList<string>? Skipped { get; init; }
}

internal static class TestReport {
    internal static void AppendGaps(StringBuilder text, TimingGaps missing) {
        if(missing == TimingGaps.None) return;
        text.AppendLine($"Unavailable for some or all frames | {missing}");
        text.AppendLine("Unobserved callbacks may be included in enclosing phases. Phase averages exclude frames without cycle estimates.");
    }

    private static string Time(float ms, string format) =>
        float.IsFinite(ms) ? ms.ToString(format, CultureInfo.InvariantCulture) : "n/a";

    internal static void Header(StringBuilder text, ReportScene scene, int targetFps) {
        void Line(FormattableString line) => text.AppendLine(line.ToString(CultureInfo.InvariantCulture));
        var version = typeof(Plugin).Assembly.GetName().Version;
        Line($"Aftercore {version} | {scene.Time:yyyy-MM-dd HH:mm} | zone {scene.Zone} | game {(string.IsNullOrWhiteSpace(scene.Game) ? "unknown" : scene.Game)}");
        Line($"CPU {scene.Cpu ?? "unknown"} | GPU {scene.Gpu ?? "unknown"}");
        Line($"Character protection = {scene.Guard ?? "off"} | target {targetFps} FPS ({1000d / targetFps:0.00} ms)");
        Line($"End snapshot | {scene.Players} players | sun shadows {(scene.Sun ? "on" : "off")} | {Time(scene.Cores, "F1")} cores | Update + Draw {scene.OverheadMs:0.000} ms");
    }

    public static string Format(AbTest test, VariantResult[] results, ReportScene scene, string note) {
        var text = new StringBuilder();
        void Line(FormattableString line) => text.AppendLine(line.ToString(CultureInfo.InvariantCulture));
        Header(text, scene, test.TargetFps);
        AppendGaps(text, test.Runs().Aggregate(TimingGaps.None, (gaps, run) => gaps | run.Summary.Missing));
        Line($"{test.Rounds} rounds of {test.Duration:F1} seconds per condition");
        if(scene.Skipped is { Count: > 0 } skipped) text.AppendLine($"Left out, nothing for them to change here | {string.Join(", ", skipped)}");
        Line($"{"variant",-26}{"ms",8}{"p99 ms",8}{"busy",7}{"render",8}{"saved",8}{"+-",7}{"returns",9}  result");
        for(var i = 0; i < results.Length; i++) {
            var r = results[i];
            var verdict = i == 0 ? "baseline" : r.CrowdChanged ? "unclear (crowd changed)" : r.Idle ? "rarely active" :
                r.TailRegression ? "unclear (p95 or p99 increased)" : !r.Clear ? "unclear" : r.Saved > 0 ? "faster" : "slower";
            Line($"{r.Name,-26}{r.MedianMs,8:0.00}{r.P99Ms,8:0.00}{r.Busy,7:0.00}{Time(r.RenderMs, "F2"),8}{r.Saved,8:0.00}{r.Margin,7:0.00}{r.Reloads,9}  {verdict}");
        }
        if(note.Length > 0) text.AppendLine(note);
        text.AppendLine("Returns count observed draw object reappearances. Busy is estimated, -1 means unknown.");
        text.AppendLine("Execution order | saved compares medians within each round | times in ms | late counts frames above target");
        text.AppendLine("round,id,variant,detail,frames,median,p95,p99,saved,late,busy,render,mainView,lampViews,gcTotal,activeFraction,shown,total,resting,returns");
        foreach(var run in test.Runs()) {
            var s = run.Summary;
            var name = run.Variant.Name.Replace("\"", "\"\"");
            Line($"{run.Round},{run.Index},\"{name}\",{run.Variant.Measure},{s.Frames},{s.MedianMs:F3},{s.P95Ms:F3},{s.P99Ms:F3},{run.Saved:F3},{s.OverBudget},{s.Busy:F3},{Time(s.RenderMs, "F3")},{Time(s.MainViewMs, "F3")},{Time(s.LightViewsMs, "F3")},{s.GcMs * s.Frames:F3},{s.Acted:F3},{run.Shown:F1},{run.Total:F1},{run.Resting:F1},{s.Reloads}");
        }
        text.AppendLine("View and render timings require Parts detail. Counts are frame averages. Resting counts skipped physics callbacks.");
        text.AppendLine("Budget and waits by variant. FPS uses all measured frames. Finishing includes multiple tasks and cannot identify the cause of a wait. Render is the part of the hand-over to the render thread in which the main thread slept. Time it was busy there isn't included.");
        text.AppendLine("id,frames,fps,overBudget,latePercent,finishingWaitMs,presentWaitMs,gcMsPerFrame,renderWaitMs");
        foreach(var group in test.Runs().GroupBy(r => r.Index).OrderBy(g => g.Key)) {
            var count = group.Sum(r => r.Summary.Frames);
            var late = group.Sum(r => r.Summary.OverBudget);
            var gc = group.Sum(r => r.Summary.GcMs * r.Summary.Frames) / count;
            string Wait(int phase, TimingGaps gap) =>
                group.Any(r => r.Summary.Parts == null || (r.Summary.Missing & (gap | TimingGaps.Cycles | TimingGaps.Phases)) != 0)
                    ? "n/a"
                    : Time(group.Sum(r => r.Summary.Parts![Breakdown.Count + phase] * r.Summary.Frames) / count, "F3");
            Line($"{group.Key},{count},{results[group.Key - 1].Fps:F2},{late},{100d * late / count:F1},{Wait(Breakdown.Finishing, TimingGaps.None)},{Wait(Breakdown.Present, TimingGaps.Present)},{gc:F3},{Wait(Breakdown.Handover, TimingGaps.RenderThread)}");
        }
        if(results.Any(r => r.Parts != null)) AppendParts(text, results);
        return text.ToString();
    }

    private static void AppendParts(StringBuilder text, VariantResult[] results) {
        text.AppendLine("Main thread phase averages in ms by variant ID. Shared intervals include game and plugin work.");
        text.AppendLine("id,phase,elapsed,waiting,active");
        for(var v = 0; v < results.Length; v++) {
            if(results[v].Parts is not { } parts) continue;
            foreach(var i in Enumerable.Range(0, Breakdown.Count).OrderByDescending(i => parts[i])) {
                var wait = parts[Breakdown.Count + i];
                if(parts[i] < 0.005f) continue;
                text.AppendLine(FormattableString.Invariant($"{v + 1},\"{Breakdown.Name(i)}\",{parts[i]:F3},{wait:F3},{parts[i] - wait:F3}"));
            }
        }
    }
}
