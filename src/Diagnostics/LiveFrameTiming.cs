namespace Aftercore;

// Counts frames and shows a new number once a second, so it can be read. Independent of the phase summary.
internal sealed class LiveFrameTiming {
    public const int MinimumLowFrames = 1000;
    private const int Capacity = 3 * MinimumLowFrames;
    private readonly double[] times = new double[Capacity];
    // The first number comes sooner, so a window that opens isn't empty for a second.
    private const double Interval = 1000, First = 250;
    private int next, recent;
    private double recentMs, sinceLow;
    private long? previous;

    public int Count { get; private set; }
    /// <summary>Goes up whenever there are new numbers.</summary>
    public int Updated { get; private set; }
    public double FrameMs { get; private set; }
    public double Fps => FrameMs > 0 ? 1000 / FrameMs : 0;
    public double LowFps { get; private set; }

    public void Reset() {
        if(previous == null && Count == 0) return;
        previous = null;
        next = recent = Count = 0;
        recentMs = sinceLow = LowFps = FrameMs = 0;
        Updated++;
    }

    public void Tick(long timestamp) {
        var start = previous;
        previous = timestamp;
        if(start.HasValue && timestamp > start.Value)
            Add(System.Diagnostics.Stopwatch.GetElapsedTime(start.Value, timestamp).TotalMilliseconds);
    }

    internal void Add(double ms) {
        if(!double.IsFinite(ms) || ms <= 0) return;
        recentMs += ms;
        recent++;
        if(recentMs >= (FrameMs > 0 ? Interval : First)) {
            FrameMs = recentMs / recent;
            (recentMs, recent) = (0, 0);
            Updated++;
        }
        times[next] = ms;
        next = (next + 1) % Capacity;
        Count = Math.Min(Count + 1, Capacity);
        sinceLow += ms;
        if(Count < MinimumLowFrames || (LowFps > 0 && sinceLow < Interval)) return;
        sinceLow = 0;

        // Average the slowest 0.1% of durations, weighting a fractional boundary frame.
        double first = 0, second = 0, third = 0;
        foreach(var time in times.AsSpan(0, Count)) {
            if(time >= first) (first, second, third) = (time, first, second);
            else if(time >= second) (second, third) = (time, second);
            else if(time > third) third = time;
        }
        var tail = Count / (double)MinimumLowFrames;
        var duration = first + Math.Min(1, tail - 1) * second + Math.Max(0, tail - 2) * third;
        LowFps = 1000 * tail / duration;
    }
}
