using System.Runtime.InteropServices;
using Xunit;

namespace Aftercore.Tests;

public class NativeInteropTests {
    [Fact]
    public void The_current_thread_has_a_cycle_counter() {
        var thread = Profiler.GetCurrentThread();
        Assert.True(Profiler.QueryThreadCycleTime(thread, out var before));
        Thread.SpinWait(10000);
        Assert.True(Profiler.QueryThreadCycleTime(thread, out var after));
        Assert.True(after > before);
        Assert.False(Profiler.QueryThreadCycleTime(0, out _));
    }

    [Fact]
    public unsafe void Display_device_matches_the_Windows_Unicode_layout() {
        Assert.Equal(840, sizeof(Hardware.DisplayDevice));
        Assert.Equal(68, Marshal.OffsetOf<Hardware.DisplayDevice>(nameof(Hardware.DisplayDevice.Description)).ToInt32());
        Assert.Equal(324, Marshal.OffsetOf<Hardware.DisplayDevice>(nameof(Hardware.DisplayDevice.State)).ToInt32());
    }
}
