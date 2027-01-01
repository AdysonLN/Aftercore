namespace Aftercore;

/// <param name="TargetMs">How long the main thread may take for a frame.</param>
/// <param name="Fewest">Never fewer characters than this.</param>
public readonly record struct ScalerSettings(float TargetMs, bool Physics, ShadowStep ShadowOptions, bool Characters, int Fewest) {
    public ScalerSettings(float targetMs, bool physics, bool shadows, bool characters, int fewest)
        : this(targetMs, physics, shadows ? ShadowStep.Both : ShadowStep.None, characters, fewest) { }
    public bool Shadows => ShadowOptions != ShadowStep.None;
}

/// <summary>
/// Cuts one step more whenever the main thread takes longer than the target allows, and gives the last step back once there's
/// room again: far physics first, then shadows, then characters. Time spent waiting (graphics card, frame limit) is no reason
/// to cut, because nothing here would make it shorter. Waiting for the game's render thread is a reason to try fewer shadows
/// and nothing else, since those take work off that thread too.
/// </summary>
public sealed class Scaler {
    private const double Look = 1, ShadowSettleSeconds = 2.5;
    private const float Room = 0.85f;        // (share of the target below which something is given back)
    private const int Patience = 4, LongestPatience = 64;

    private double began = double.NaN, quietUntil, returnedAt = double.NegativeInfinity, cutAt = double.NegativeInfinity;
    private readonly ShadowTrial trial = new();
    private readonly float[] workTimes = new float[512], loadTimes = new float[512], frameTimes = new float[512];
    private ShadowWindow previous;
    private int count, applied, over, under, patience = Patience;
    private readonly List<ShadowStep> accepted = new(3);

    public bool Physics { get; private set; }
    public ShadowStep ActiveShadows { get; private set; }
    public ShadowStep PendingShadow => trial.Pending;
    public bool Shadows => ActiveShadows != ShadowStep.None;
    public int? Characters { get; private set; }
    /// <summary>Too slow, and there's nothing left it's allowed to cut.</summary>
    public bool Exhausted { get; private set; }
    /// <summary>The main thread is quick enough, but the render thread isn't, and no shadows are left to try.</summary>
    public bool RenderBound { get; private set; }
    public bool Cutting => Physics || Shadows || Characters != null;

    internal Overrides Limits(Configuration config) => new(
        Distance: (ActiveShadows & ShadowStep.Distance) != 0 ? config.Distance : null,
        Lights: (ActiveShadows & ShadowStep.Lamps) != 0 ? config.Lights : null,
        Characters: (ActiveShadows & ShadowStep.Global) != 0 ? CharacterShadows.Nobody : CharacterShadows.Game,
        PhysicsRange: Physics ? config.PhysicsLimit : null, Visible: Characters);

    public void Reset() {
        if(double.IsNaN(began) && !Cutting && !Exhausted && !RenderBound) return;
        (Physics, ActiveShadows, Characters, Exhausted, RenderBound) = (false, ShadowStep.None, null, false, false);
        accepted.Clear();
        trial.Reset();
        previous = default;
        count = applied = 0;
        (began, quietUntil, returnedAt, cutAt) = (double.NaN, 0, double.NegativeInfinity, double.NegativeInfinity);
        (over, under, patience) = (0, 0, Patience);
    }

    /// <summary>Once a frame.</summary>
    /// <param name="usable">Whether the frame says anything: not while loading or in the background.</param>
    /// <param name="shown">Characters drawn now.</param>
    /// <param name="total">Characters around, hidden ones too.</param>
    /// <param name="loadMs">The work, and the wait for the render thread on top. Null: not known, only the work counts.</param>
    public void Add(double now, float workMs, bool usable, in ScalerSettings settings, int shown, int total,
        ShadowStep acted = ShadowStep.Both, float? frameMs = null, float? loadMs = null) {
        // (what it may no longer cut comes back right away)
        Physics &= settings.Physics;
        var lostShadow = (ActiveShadows & ~settings.ShadowOptions) != 0;
        if(lostShadow) {
            ActiveShadows &= settings.ShadowOptions;
            for(var i = accepted.Count - 1; i >= 0; i--)
                if((ActiveShadows & accepted[i]) == 0) accepted.RemoveAt(i);
        }
        Characters = settings.Characters && Characters is { } most ? Math.Max(most, settings.Fewest) : null;
        if(!usable || lostShadow || double.IsNaN(began)) {
            if(trial.Pending != ShadowStep.None) Reject(now);
            (began, count, applied) = (now, 0, 0);
            over = under = 0;
            previous = default;
            return;
        }
        if(now < quietUntil) return;
        if(count < workTimes.Length) {
            workTimes[count] = workMs;
            loadTimes[count] = loadMs ?? workMs;
            frameTimes[count++] = frameMs ?? workMs;
            if((acted & trial.Pending) != 0) applied++;
        }
        if(now - began < Look) return;
        if(settings.Shadows && (!settings.Physics || Physics) &&
           count < ShadowWindow.MinimumFrames) return;
        var work = Percentile(workTimes.AsSpan(0, count), 0.5f);
        var load = Percentile(loadTimes.AsSpan(0, count), 0.5f);
        var frames = frameTimes.AsSpan(0, count);
        frames.Sort();
        var window = new ShadowWindow(work, load, Summary.Percentile(frames, 0.5f), Summary.Percentile(frames, 0.95f), count, applied, total);
        (began, count, applied) = (now, 0, 0);
        if(trial.Pending != ShadowStep.None) {
            if(!trial.ComparableTo(window)) {
                Reject(now);
                return;
            }
            if(previous.Frames == 0) {
                previous = window;
                return;
            }
            var pending = trial.Pending;
            if(trial.Finish(now, ShadowWindow.Pair(previous, window))) accepted.Add(pending);
            else {
                ActiveShadows &= ~pending;
                Settle(now);
            }
            previous = default;
            return;
        }
        var renderOnly = work <= settings.TargetMs && load > settings.TargetMs;
        RenderBound = renderOnly && trial.Next(now, settings.ShadowOptions & ~ActiveShadows) == ShadowStep.None;
        if(work > settings.TargetMs || renderOnly && !RenderBound) {
            under = 0;
            if(++over < 2 || !previous.ComparableTo(window)) {
                previous = window;
                return;
            }
            over = 0;
            // (what was just given back was too much: wait longer the next time instead of going back and forth)
            if(now - returnedAt < 15) patience = Math.Min(patience * 2, LongestPatience);
            Exhausted = !Cut(now, ShadowWindow.Pair(previous, window), settings, shown, renderOnly);
            previous = default;
            cutAt = now;
            if(trial.Pending != ShadowStep.None) Settle(now);
            return;
        }
        over = 0;
        Exhausted = false;
        // (what comes back next: shadows only when the render thread has room as well)
        var returning = Characters == null && accepted.Count > 0 ? load : work;
        if(!Cutting || returning > settings.TargetMs * Room) {
            under = 0;
            return;
        }
        if(++under < patience) return;
        under = 0;
        if(now - cutAt > 120) patience = Patience;
        Return(total);
        returnedAt = now;
        quietUntil = began = now + 3 * Look;
    }

    private static float Percentile(Span<float> samples, float percentile) {
        samples.Sort();
        return Summary.Percentile(samples, percentile);
    }

    private void Settle(double now) => quietUntil = began = now + ShadowSettleSeconds;

    private void Reject(double now) {
        ActiveShadows &= ~trial.Pending;
        trial.Abort(now);
        previous = default;
        Settle(now);
    }

    private bool Cut(double time, in ShadowWindow before, in ScalerSettings settings, int shown, bool shadowsOnly) {
        if(settings.Physics && !Physics && !shadowsOnly) return Physics = true;
        var nextShadow = trial.Start(time, settings.ShadowOptions & ~ActiveShadows, before);
        if(nextShadow != ShadowStep.None) {
            ActiveShadows |= nextShadow;
            return true;
        }
        if(!settings.Characters || shadowsOnly) return false;
        var now = Math.Min(Characters ?? int.MaxValue, shown);
        var next = Math.Max(settings.Fewest, (int)(now * Math.Clamp(settings.TargetMs / before.Work, 0.6f, 0.9f)));
        if(next >= now) return false;
        Characters = next;
        return true;
    }

    private void Return(int total) {
        if(Characters is { } most) {
            var next = (int)(most * 1.25f) + 1;
            Characters = next >= total ? null : next;
        } else if(accepted.Count > 0) {
            ActiveShadows &= ~accepted[^1];
            accepted.RemoveAt(accepted.Count - 1);
        }
        else Physics = false;
    }
}
