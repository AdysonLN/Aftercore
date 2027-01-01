using System.Diagnostics;
using Xunit;

namespace Aftercore.Tests;

public class LiveFrameTimingTests {
    [Fact]
    public void A_new_number_comes_once_a_second_and_counts_every_frame_of_it() {
        var live = new LiveFrameTiming();
        live.Tick(0);
        // (the first one after a quarter of a second)
        for(var i = 1; i <= 24; i++) live.Tick(i * Stopwatch.Frequency / 100);
        Assert.Equal(0, live.Fps);
        live.Tick(Stopwatch.Frequency / 4);
        Assert.Equal(100, live.Fps, 4);
        Assert.Equal(10, live.FrameMs, 4);
        var updated = live.Updated;
        for(var i = 0; i < 49; i++) live.Add(20);
        Assert.Equal((updated, 100), (live.Updated, Math.Round(live.Fps)));
        live.Add(20);
        Assert.Equal((updated + 1, 50), (live.Updated, Math.Round(live.Fps)));
        // (a hitch counts in the second it's in)
        for(var i = 0; i < 50; i++) live.Add(10);
        live.Add(500);
        Assert.Equal(51, live.Fps, 4);
        live.Reset();
        live.Tick(Stopwatch.Frequency * 9);
        Assert.Equal(0, live.Count);
        Assert.Equal(0, live.Fps);
    }

    [Fact]
    public void Rare_dips_require_a_full_sample_and_expire_at_the_ring_boundary() {
        var live = new LiveFrameTiming();
        live.Add(80);
        live.Add(40);
        for(var i = 2; i < 999; i++) live.Add(10);
        Assert.Equal(0, live.LowFps);
        live.Add(10);
        Assert.Equal(12.5, live.LowFps, 4);
        for(var i = 1000; i < 1500; i++) live.Add(10);
        Assert.Equal(15, live.LowFps, 4);
        for(var i = 1500; i < 3000; i++) live.Add(10);
        Assert.Equal(3000d / 130, live.LowFps, 4);
        for(var i = 0; i < 100; i++) live.Add(10);
        Assert.Equal(3000, live.Count);
        Assert.Equal(100, live.LowFps, 4);
        live.Reset();
        live.Add(double.NaN);
        live.Add(-1);
        Assert.Equal(0, live.LowFps);
        Assert.Equal(0, live.Count);
    }

    [Fact]
    public void Sampling_allocates_nothing_after_initialization() {
        var live = new LiveFrameTiming();
        for(var i = 0; i < 4000; i++) live.Add(10);
        var start = GC.GetAllocatedBytesForCurrentThread();
        for(var i = 0; i < 10000; i++) live.Add(i % 13 + 1);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - start);
    }
}
