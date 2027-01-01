using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Aftercore;

internal enum TrialStep { With, SwitchOff, Without, SwitchOn, WithAgain, Done }

/// <summary>Saved is what a frame gets shorter without the plugin. Margin also holds how far the two recordings with it are apart.</summary>
internal readonly record struct TrialResult(float With, float Without, float Saved, float Margin, double FpsWith, double FpsWithout, bool Crowd) {
    public TrialMetric[]? Details { get; init; }
    public bool Clear => !Crowd && MathF.Abs(Saved) > Margin && MathF.Abs(Saved) >= 0.05f;
}

/// <summary>
/// One plugin on, off and on again. The player switches it, since only they know what that does to their friends' looks. The
/// third recording shows whether the scene stayed the same meanwhile.
/// </summary>
internal sealed class PluginTrial(string id, string name, bool detailed = false) {
    public const int Seconds = 15;
    private const double Settle = 3, Block = 1000;

    private readonly List<float>[] blocks = { new(), new(), new() };
    private readonly double[] ms = new double[3], shown = new double[3];
    private readonly int[] frames = new int[3];
    private readonly List<float> block = new();
    private readonly TrialDetails? details = detailed ? new() : null;
    private TrialMetric[]? metrics;
    private double blockMs, settle = Settle, shownNow;

    public string Id => id;
    public string Name => name;
    public bool Detailed => details != null;
    public TrialStep Step { get; private set; }
    public bool Recording => Step is TrialStep.With or TrialStep.Without or TrialStep.WithAgain;
    private int Index => (int)Step / 2;
    public double SecondsLeft => Recording ? Math.Max(0, settle) + Seconds - blocks[Index].Count - blockMs / 1000 : 0;
    public float Progress => Step == TrialStep.Done ? 1 : ((int)Step + 1) / 2 / 3f + (Recording ? blocks[Index].Count / (3f * Seconds) : 0);

    /// <summary>The player has switched it.</summary>
    public void Continue() {
        if(Step is not (TrialStep.SwitchOff or TrialStep.SwitchOn)) return;
        Step++;
        Restart(Settle);
    }

    private void Restart(double seconds) {
        settle = seconds;
        block.Clear();
        (blockMs, shownNow) = (0, 0);
    }

    public void Add(in FrameSample frame, bool usable, int around) {
        if(!Recording) return;
        if(!usable) {
            details?.DiscardBlock();
            Restart(1);
            return;
        }
        if(settle > 0) {
            settle -= frame.Ms / 1000;
            return;
        }
        details?.Add(frame);
        block.Add(frame.Ms);
        blockMs += frame.Ms;
        shownNow += around;
        if(blockMs < Block) return;
        var i = Index;
        block.Sort();
        blocks[i].Add(Summary.Percentile(CollectionsMarshal.AsSpan(block), 0.5f));
        ms[i] += blockMs;
        frames[i] += block.Count;
        shown[i] += shownNow;
        Restart(0);
        details?.FinishBlock(i, blocks[i].Count == Seconds);
        if(blocks[i].Count >= Seconds) Step++;
    }

    public TrialResult Result() {
        if(Step != TrialStep.Done) throw new InvalidOperationException("The test isn't complete.");
        Span<double> mean = stackalloc double[3], error = stackalloc double[3];
        for(var i = 0; i < 3; i++) {
            var average = blocks[i].Average(b => (double)b);
            mean[i] = average;
            error[i] = Math.Sqrt(blocks[i].Sum(b => (b - average) * (b - average)) / (blocks[i].Count - 1) / blocks[i].Count);
        }
        var with = (mean[0] + mean[2]) / 2;
        var drift = (mean[0] - mean[2]) / 2;
        // (2.1: 95 % with this few values)
        var margin = Math.Sqrt(2.1 * 2.1 * (error[1] * error[1] + (error[0] * error[0] + error[2] * error[2]) / 4) + drift * drift);
        double Around(int i) => shown[i] / frames[i];
        var (least, most) = (Math.Min(Around(0), Math.Min(Around(1), Around(2))), Math.Max(Around(0), Math.Max(Around(1), Around(2))));
        return new((float)with, (float)mean[1], (float)(with - mean[1]), (float)margin, 1000 * (frames[0] + frames[2]) / (ms[0] + ms[2]), 1000 * frames[1] / ms[1],
            SceneCounts.Changed(least, most)) { Details = metrics ??= details?.Results() };
    }

    public string Report(ReportScene scene, int targetFps) {
        var (text, result) = (new StringBuilder(), Result());
        void Line(FormattableString line) => text.AppendLine(line.ToString(CultureInfo.InvariantCulture));
        TestReport.Header(text, scene, targetFps);
        Line($"Plugin test | {name} ({id}) | on, off and on again, {Seconds} s each, as told by the player");
        Line($"saved without it {result.Saved:F2} ms +- {result.Margin:F2} | {(!result.Clear ? "unclear" : result.Saved > 0 ? "costs time" : "faster with it")} | {result.FpsWith:F1} FPS with, {result.FpsWithout:F1} without");
        if(result.Crowd) text.AppendLine("The number of characters changed by more than a tenth in between.");
        text.AppendLine("step,ms,fps,characters,medians of each second");
        for(var i = 0; i < 3; i++)
            Line($"{(i == 1 ? "off" : "on")},{blocks[i].Average():F3},{1000 * frames[i] / ms[i]:F1},{shown[i] / frames[i]:F1},{string.Join(' ', blocks[i].Select(b => b.ToString("F2", CultureInfo.InvariantCulture)))}");
        if(result.Details is { } rows) {
            text.AppendLine("Whole phases include game and plugin work. Active time and main-thread managed KB per frame. GC pauses are process-wide.");
            text.AppendLine("On is the mean of both on runs. P95 and P99 use all frames per run. Frame times with and without a GC pause show overlap only.");
            text.AppendLine("metric,on1,off,on2,onMean,onMinusOff");
            static string Value(double? number) => number?.ToString("F3", CultureInfo.InvariantCulture) ?? "n/a";
            foreach(var row in rows)
                Line($"{row.Name},{Value(row.First)},{Value(row.Off)},{Value(row.Again)},{Value(row.On)},{Value(row.Saved)}");
        }
        return text.ToString();
    }
}
