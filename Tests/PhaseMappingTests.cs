using Xunit;

namespace Aftercore.Tests;

public class PhaseMappingTests {
    // Independent task list indices pin the observed game layout, including gaps in the character block.
    [Fact]
    public void Every_interval_keeps_its_report_group() {
        var expected = Enumerable.Repeat("Game", Breakdown.Count).ToArray();
        foreach(var slot in new[] { 18, 19, 20, 21, 22, 23, 24, 25, 27 }) expected[slot] = "Characters";
        foreach(var slot in new[] { 14, 37, 41 }) expected[slot] = "Game windows";
        foreach(var slot in new[] { 28, 30, Breakdown.Finishing, Breakdown.Commands, Breakdown.MainView, Breakdown.LightViews, Breakdown.Handover })
            expected[slot] = "Drawing";
        foreach(var slot in new[] { Breakdown.Between, Breakdown.Present, Breakdown.Bones }) expected[slot] = "Shared";
        for(var slot = 0; slot < expected.Length; slot++)
            Assert.Equal(expected[slot], Breakdown.Groups[Breakdown.Group(slot)]);
        Assert.Equal("Game task 21", Breakdown.Name(21));
        Assert.Equal("Hair and cloth physics", Breakdown.Name(25));
        Assert.Equal("Game", Breakdown.Groups[Breakdown.Group(-1)]);
        Assert.Equal("Game", Breakdown.Groups[Breakdown.Group(Breakdown.Count)]);
    }

    [Fact]
    public void The_physics_interval_charges_active_time_and_estimated_wait_separately() {
        var parts = new float[2 * Breakdown.Count];
        parts[25] = 8;
        parts[Breakdown.Count + 25] = 0.5f;
        var groups = Breakdown.GroupMs(parts);
        Assert.Equal(7.5f, groups[Array.IndexOf(Breakdown.Groups, "Characters")]);
        Assert.Equal(0.5f, groups[Array.IndexOf(Breakdown.Groups, "Waiting")]);
    }
}
