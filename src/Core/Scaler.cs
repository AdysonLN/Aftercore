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
/// room again. Each step has to earn its place. Time spent waiting (graphics card, frame limit) is no reason
/// to cut, because nothing here would make it shorter. Waiting for the game's render thread is a reason to try fewer shadows
/// and nothing else, since those take work off that thread too.
/// </summary>
public sealed class Scaler {
    private const double Look = 1, SettleSeconds = 2.5;
    private const float Room = 0.85f;        // (share of the target below which something is given back)
    private const int Patience = 4, LongestPatience = 64;

    private double began = double.NaN, quietUntil, returnedAt = double.NegativeInfinity, cutAt = double.NegativeInfinity;
    private readonly ScaleTrial trial = new();
    private readonly float[] workTimes = new float[512], loadTimes = new float[512], frameTimes = new float[512];
    private ScaleWindow previous;
    private int lampFrames;
    private float lampTime;
    private int? previousLimit;
    private int count, applied, over, under, patience = Patience;
    // Each cut hides at least a tenth. Reserve enough undo entries for a full object table.
    private readonly List<(ScaleStep Step, int? Limit)> accepted = new(48);

    public bool Physics { get; private set; }
    public ShadowStep ActiveShadows { get; private set; }
    public ShadowStep PendingShadow => ScaleTrial.Shadow(trial.Pending);
    public bool PendingPhysics => trial.Pending == ScaleStep.Physics;
    public bool PendingCharacters => trial.Pending == ScaleStep.Characters;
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
        count = applied = lampFrames = 0;
        lampTime = 0;
        (began, quietUntil, returnedAt, cutAt) = (double.NaN, 0, double.NegativeInfinity, double.NegativeInfinity);
        (over, under, patience) = (0, 0, Patience);
    }

    /// <summary>Once a frame.</summary>
    /// <param name="usable">Whether the frame says anything: not while loading or in the background.</param>
    /// <param name="shown">Characters drawn now.</param>
    /// <param name="total">Characters around, hidden ones too.</param>
    /// <param name="loadMs">The work, and the wait for the render thread on top. Null: not known, only the work counts.</param>
    public void Add(double now, float workMs, bool usable, in ScalerSettings settings, int shown, int total,
        ShadowStep acted = ShadowStep.Both, float? frameMs = null, float? loadMs = null,
        bool physicsActed = true, bool charactersActed = true, int? lampViewCalls = null, float? lampViewMs = null) {
        // (what it may no longer cut comes back right away)
        var lost = (ActiveShadows & ~settings.ShadowOptions) != 0 || Physics && !settings.Physics ||
            Characters is { } most && (!settings.Characters || most < settings.Fewest);
        if(!usable || lost || double.IsNaN(began)) {
            if(trial.Pending != ScaleStep.None) Reject(now);
            Physics &= settings.Physics;
            ActiveShadows &= settings.ShadowOptions;
            if(!settings.Characters || Characters < settings.Fewest) Characters = null;
            if(lost) {
                for(var i = accepted.Count - 1; i >= 0; i--) {
                    var step = accepted[i].Step;
                    if(step switch {
                        ScaleStep.Physics => !Physics,
                        ScaleStep.Characters => Characters == null,
                        _ => (ActiveShadows & ScaleTrial.Shadow(step)) == 0
                    }) accepted.RemoveAt(i);
                }
            }
            (began, count, applied, lampFrames, lampTime) = (now, 0, 0, 0, 0);
            over = under = 0;
            Exhausted = RenderBound = false;
            previous = default;
            return;
        }
        if(now < quietUntil) return;
        if(count < workTimes.Length) {
            workTimes[count] = workMs;
            loadTimes[count] = loadMs ?? workMs;
            frameTimes[count++] = frameMs ?? workMs;
            if(trial.Pending switch {
                ScaleStep.Physics => physicsActed,
                ScaleStep.Characters => charactersActed,
                _ => (acted & PendingShadow) != 0
            }) applied++;
            // Light timing is absent during lightweight sampling. Unknown must not look like zero.
            if(lampViewCalls == 0) lampFrames++;
            else if(lampViewCalls > 0 && lampViewMs is >= 0 and < float.PositiveInfinity) {
                lampFrames++;
                lampTime += lampViewMs.Value;
            }
        }
        if(now - began < Look) return;
        // Keep the quick physics response at very low FPS. Shadow trials always need two full windows.
        if(count < ScaleWindow.MinimumFrames && (trial.Pending != ScaleStep.None || !settings.Physics ||
           Physics || !trial.Ready(ScaleStep.Physics, now) || lampFrames > 0 || workMs <= settings.TargetMs)) return;
        var work = Percentile(workTimes.AsSpan(0, count), 0.5f);
        var load = Percentile(loadTimes.AsSpan(0, count), 0.5f);
        var frames = frameTimes.AsSpan(0, count);
        frames.Sort();
        var window = new ScaleWindow(work, load, Summary.Percentile(frames, 0.5f), Summary.Percentile(frames, 0.95f), count, applied, total,
            lampFrames * 2 >= count ? lampTime / lampFrames : null);
        (began, count, applied, lampFrames, lampTime) = (now, 0, 0, 0, 0);
        if(trial.Pending != ScaleStep.None) {
            if(!trial.ComparableTo(window)) {
                Reject(now);
                return;
            }
            if(previous.Frames == 0) {
                previous = window;
                return;
            }
            var pending = trial.Pending;
            if(trial.Accept(ScaleWindow.Pair(previous, window))) accepted.Add((pending, previousLimit));
            else Reject(now);
            previous = default;
            return;
        }
        var renderOnly = work <= settings.TargetMs && load > settings.TargetMs;
        var shadows = settings.ShadowOptions & ~ActiveShadows;
        // Even cheap lamp views can keep the render thread busy.
        var before = over > 0 ? ScaleWindow.Pair(previous, window) : window;
        if(before.LampMs == 0 || !renderOnly && before.LampMs < ScaleWindow.MinimumSaving) shadows &= ~ShadowStep.Lamps;
        RenderBound = renderOnly && trial.NextShadow(now, shadows) == ScaleStep.None;
        if(work > settings.TargetMs || renderOnly && !RenderBound) {
            under = 0;
            if(++over < 2 || !previous.ComparableTo(window)) {
                previous = window;
                return;
            }
            over = 0;
            // (what was just given back was too much: wait longer the next time instead of going back and forth)
            if(now - returnedAt < 15) patience = Math.Min(patience * 2, LongestPatience);
            Exhausted = !Cut(now, before, settings, shown, renderOnly, shadows);
            previous = default;
            cutAt = now;
            if(trial.Pending != ScaleStep.None) Settle(now);
            return;
        }
        over = 0;
        Exhausted = false;
        // (what comes back next: shadows only when the render thread has room as well)
        var returning = accepted.Count > 0 && ScaleTrial.Shadow(accepted[^1].Step) != ShadowStep.None ? load : work;
        if(!Cutting || returning > settings.TargetMs * Room) {
            under = 0;
            return;
        }
        if(++under < patience) return;
        under = 0;
        if(now - cutAt > 120) patience = Patience;
        var last = accepted[^1];
        Restore(last.Step, last.Limit);
        accepted.RemoveAt(accepted.Count - 1);
        returnedAt = now;
        quietUntil = began = now + 3 * Look;
    }

    private static float Percentile(Span<float> samples, float percentile) {
        samples.Sort();
        return Summary.Percentile(samples, percentile);
    }

    private void Settle(double now) => quietUntil = began = now + SettleSeconds;

    private void Reject(double now) {
        Restore(trial.Pending, previousLimit);
        trial.Abort(now);
        previous = default;
        Settle(now);
    }

    private bool Cut(double time, in ScaleWindow before, in ScalerSettings settings, int shown, bool shadowsOnly, ShadowStep shadows) {
        var step = before.Frames >= 2 * ScaleWindow.MinimumFrames ? trial.NextShadow(time, shadows) : ScaleStep.None;
        previousLimit = Characters;
        if(step != ScaleStep.Lamps && !shadowsOnly && settings.Physics && !Physics && trial.Ready(ScaleStep.Physics, time)) {
            step = ScaleStep.Physics;
            Physics = true;
        } else if(step != ScaleStep.None) {
            ActiveShadows |= ScaleTrial.Shadow(step);
        } else {
            if(!settings.Characters || shadowsOnly || !trial.Ready(ScaleStep.Characters, time)) return false;
            var now = Math.Min(Characters ?? int.MaxValue, shown);
            var next = Math.Max(settings.Fewest, (int)(now * Math.Clamp(settings.TargetMs / before.Work, 0.6f, 0.9f)));
            if(next >= now) return false;
            step = ScaleStep.Characters;
            Characters = next;
        }
        trial.Start(step, before);
        return true;
    }

    private void Restore(ScaleStep step, int? limit) {
        if(step == ScaleStep.Characters) Characters = limit;
        else if(step == ScaleStep.Physics) Physics = false;
        else ActiveShadows &= ~ScaleTrial.Shadow(step);
    }
}
