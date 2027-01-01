using Xunit;

namespace Aftercore.Tests;

public class PlacesTests {
    private static Configuration Every() => new() {
        Usual = Preset.Light, PosePreset = Preset.Vanilla, CutscenePreset = Preset.Light, DutyPreset = Preset.Custom, HousePreset = Preset.Balanced, CrowdPreset = Preset.Maximum,
    };

    [Theory]
    [InlineData(false, false, false, false, false, Preset.Light, Place.Usual)]
    [InlineData(false, false, false, false, true, Preset.Maximum, Place.Crowd)]
    [InlineData(false, false, false, true, true, Preset.Balanced, Place.House)]
    [InlineData(false, false, true, false, true, Preset.Custom, Place.Duty)]
    [InlineData(false, true, true, false, true, Preset.Light, Place.Cutscene)]
    [InlineData(false, true, false, false, false, Preset.Light, Place.Cutscene)]
    [InlineData(true, false, false, true, true, Preset.Vanilla, Place.Pose)]
    [InlineData(true, true, true, true, true, Preset.Vanilla, Place.Pose)]
    public void The_first_place_that_fits_counts(bool pose, bool cutscene, bool duty, bool house, bool crowd, Preset preset, Place place) =>
        Assert.Equal((preset, place), Places.Choose(Every(), new(pose, cutscene, duty, house, crowd)));

    [Fact]
    public void Same_as_usual_goes_on_to_the_next_place() {
        var config = Every();
        config.HousePreset = null;
        Assert.Equal((Preset.Maximum, Place.Crowd), Places.Choose(config, new(false, false, false, true, true)));
        Assert.Equal((Preset.Light, Place.Usual), Places.Choose(config, new(false, false, false, true, false)));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Group_pose_and_cutscenes_are_vanilla_unless_told_otherwise(bool pose, bool cutscene) =>
        Assert.Equal(Preset.Vanilla, Places.Choose(new() { Usual = Preset.Maximum }, new(pose, cutscene, false, false, true)).Preset);

    // How often it changes while the number of living things goes up and down
    private static (int Changes, bool Crowded) Play(Func<double, int> living, double seconds, int from = 25) {
        var gate = new CrowdGate();
        var (changes, was) = (0, false);
        for(var t = 0.0; t < seconds; t += 0.1) {
            var now = gate.Update(t, living(t), from);
            if(now != was) changes++;
            was = now;
        }
        return (changes, was);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(25)]
    [InlineData(30)]
    public void A_crowd_starts_at_the_number_that_was_set(int from) {
        Assert.False(Play(_ => from - 1, 60, from).Crowded);
        Assert.True(Play(_ => from, 60, from).Crowded);
    }

    [Fact]
    public void Someone_coming_and_going_at_the_edge_changes_it_once() => Assert.Equal((1, true), Play(t => 24 + (int)(t / 2) % 2 * 2, 300));

    [Fact]
    public void A_moment_of_many_is_no_crowd() => Assert.Equal((0, false), Play(t => t is > 10 and < 10.8 ? 60 : 5, 30));

    [Fact]
    public void It_ends_five_seconds_after_the_crowd_left() {
        Assert.True(Play(t => t < 20 ? 60 : 5, 24.5).Crowded);
        Assert.False(Play(t => t < 20 ? 60 : 5, 26).Crowded);
    }
}
