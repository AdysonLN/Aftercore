using Xunit;

namespace Aftercore.Tests;

public class FurnitureTests {
    private static List<(nint, float)> At(params float[] distances) => distances.Select((d, i) => ((nint)(i + 1), d * d)).ToList();

    [Fact]
    public void Partial_selection_matches_a_full_sort_with_visibility_bias() {
        var random = new Random(42);
        for(var keep = 0; keep <= 32; keep++) {
            for(var size = 0; size <= 600; size += 13) {
                var effects = At(Enumerable.Range(0, size).Select(_ => random.NextSingle() * 900).ToArray());
                var hidden = effects.Where(_ => random.Next(2) == 0).Select(e => e.Item1).ToHashSet();
                var expected = effects.OrderBy(e => hidden.Contains(e.Item1) ? e.Item2 : e.Item2 * 0.7f)
                    .Skip(keep).Select(e => e.Item1).ToArray();
                Furniture.Choose(effects, keep, hidden);
                Assert.True(hidden.SetEquals(expected));
                Assert.Equal(size, effects.DistinctBy(e => e.Item1).Count());
            }
        }
    }

    [Fact]
    public void The_nearest_keep_their_effects() {
        var hidden = new HashSet<nint>();
        Furniture.Choose(At(9, 2, 30, 4, 1), 3, hidden);
        Assert.Equal(new nint[] { 1, 3 }, hidden.Order());
        Furniture.Choose(At(9, 2, 30, 4, 1), 0, hidden);
        Assert.Equal(5, hidden.Count);
    }

    [Fact]
    public void All_come_back_without_a_limit() {
        var hidden = new HashSet<nint> { 1, 2 };
        Furniture.Choose(At(5, 6, 7), int.MaxValue, hidden);
        Assert.Empty(hidden);
    }

    [Fact]
    public void Ones_that_are_gone_are_forgotten() {
        var hidden = new HashSet<nint> { 77 };
        Furniture.Choose(At(5, 6), 1, hidden);
        Assert.Equal(new nint[] { 2 }, hidden);
    }

    // Standing between two walls of waterfalls and swaying a little
    [Fact]
    public void Two_at_the_same_distance_dont_take_turns() {
        var hidden = new HashSet<nint>();
        var changes = 0;
        for(var i = 0; i < 100; i++) {
            var before = hidden.ToHashSet();
            Furniture.Choose(At(5 + i % 2 * 0.5f, 5.5f - i % 2 * 0.5f), 1, hidden);
            if(!before.SetEquals(hidden)) changes++;
        }
        Assert.Equal(1, changes);
        Furniture.Choose(At(12, 3), 1, hidden);
        Assert.Equal(new nint[] { 1 }, hidden);
    }
}
