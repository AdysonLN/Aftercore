namespace Aftercore;

internal readonly record struct GcCounters(long Bytes, int Gen0, int Gen1, int Gen2) {
    public static GcCounters Read() => new(GC.GetTotalAllocatedBytes(), GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
}

internal readonly record struct MemorySample(int Frames, double Ms, GcCounters Change, double PauseMs, int PausedFrames, double PausedFrameMs) {
    public double KiBPerFrame => Change.Bytes / 1024d / Frames;
    public double MiBPerSecond => Change.Bytes / 1048576d * 1000 / Ms;
    public double? WithPause => PausedFrames == 0 ? null : PausedFrameMs / PausedFrames;
    public double? WithoutPause => Frames == PausedFrames ? null : (Ms - PausedFrameMs) / (Frames - PausedFrames);
}

// Count process-wide allocations at window boundaries only. Frame durations already include GC pauses.
internal struct MemoryWindow {
    private GcCounters? start;
    private int frames, paused;
    private double ms, pausedMs, pauses;
    public readonly bool Started => start.HasValue;
    public MemorySample? Latest { get; private set; }

    public void Add(in FrameSample frame, GcCounters? counters = null) {
        if(start is not { } before) {
            start = counters ?? GcCounters.Read();
            return;
        }
        frames++;
        ms += frame.Ms;
        if(frame.GcMs > 0) {
            paused++;
            pausedMs += frame.Ms;
            pauses += frame.GcMs;
        }
        if(ms < 1000) return;
        var end = counters ?? GcCounters.Read();
        var change = new GcCounters(end.Bytes - before.Bytes, end.Gen0 - before.Gen0, end.Gen1 - before.Gen1, end.Gen2 - before.Gen2);
        Latest = new(frames, ms, change, pauses, paused, pausedMs);
        start = end;
        frames = paused = 0;
        ms = pausedMs = pauses = 0;
    }
}
