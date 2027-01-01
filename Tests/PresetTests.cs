using Newtonsoft.Json;
using Xunit;

namespace Aftercore.Tests;

public class PresetTests {
    private static readonly Configuration Fresh = new();

    [Fact]
    public void Vanilla_changes_nothing() => Assert.Equal(Overrides.None, Presets.Of(Preset.Vanilla, Fresh));

    [Fact]
    public void A_stronger_preset_never_cuts_less() {
        foreach(var (weaker, stronger) in new[] { (Preset.Light, Preset.Balanced), (Preset.Balanced, Preset.Maximum), (Preset.Maximum, Preset.Experimental) }) {
            var (a, b) = (Presets.Of(weaker, Fresh), Presets.Of(stronger, Fresh));
            Assert.Equal(b with { NearRange = a.NearRange }, Overrides.Strictest(a, b));
        }
    }

    [Fact]
    public void Every_change_is_told() {
        Assert.Empty(Presets.Changes(Overrides.None));
        Assert.Equal(4, Presets.Changes(Presets.Of(Preset.Light, Fresh)).Count());
        Assert.Equal(4, Presets.Changes(Presets.Of(Preset.Balanced, Fresh)).Count());
        Assert.Equal(6, Presets.Changes(Presets.Of(Preset.Maximum, Fresh)).Count());
    }

    [Theory]
    [InlineData(Preset.Vanilla)]
    [InlineData(Preset.Light)]
    [InlineData(Preset.Balanced)]
    [InlineData(Preset.Maximum)]
    [InlineData(Preset.Experimental)]
    public void Custom_can_start_from_any_preset(Preset preset) {
        var config = new Configuration { UseCharacters = true, UseVisible = true, UseEffects = true, Physics = PhysicsFor.Nobody };
        config.CopyToCustom(Presets.Of(preset, config));
        Assert.Equal(Presets.Of(preset, config), Presets.Of(Preset.Custom, config));
    }

    [Fact]
    public void Experimental_is_Max_FPS_without_any_physics() {
        Assert.Equal(Presets.Of(Preset.Maximum, Fresh) with { PhysicsRange = Overrides.Nobody }, Presets.Of(Preset.Experimental, Fresh));
        Assert.Contains("No hair and cloth physics", Presets.Changes(Presets.Of(Preset.Experimental, Fresh)));
    }

    // They are saved as numbers, so a new preset must not move the others
    [Fact]
    public void Saved_presets_keep_their_numbers() {
        Assert.Equal([0, 1, 2, 3, 4, 5], new[] { Preset.Vanilla, Preset.Light, Preset.Balanced, Preset.Maximum, Preset.Custom, Preset.Experimental }.Select(p => (int)p));
        Assert.Equal(Enum.GetValues<Preset>().Order(), Presets.All.Order());
        Assert.Equal(Preset.Custom, JsonConvert.DeserializeObject<Configuration>("""{"Version": 3, "HousePreset": 4}""")!.HousePreset);
    }

    // Whoever stands at the edge of the limit loads again and again, with all their mods
    [Fact]
    public void No_preset_makes_characters_load_again() => Assert.All(Presets.All.Where(p => p != Preset.Custom), p => Assert.Null(Presets.Of(p, Fresh).Visible));

    [Fact]
    public void Max_FPS_cuts_at_least_what_was_fastest_in_game() {
        var fastest = new Overrides(Cascades: 1, Distance: 10, Lights: 0, Characters: CharacterShadows.Nobody, PhysicsRange: 10);
        var most = Presets.Of(Preset.Maximum, Fresh);
        Assert.Equal(most, Overrides.Strictest(most, fastest));
    }

    [Fact]
    public void Reset_gives_the_advanced_tab_of_a_fresh_install() {
        var config = new Configuration { Enabled = true, Usual = Preset.Light, CrowdFrom = 40, TestRounds = 9, Scale = true, TargetFps = 60, ScalePhysics = false, FewestCharacters = 77, Visible = 12, UseVisible = true, NearRange = 3 };
        config.CopyToCustom(Presets.Of(Preset.Maximum, config));
        config.ResetAdvanced();
        Assert.Equal(JsonConvert.SerializeObject(new Configuration { Enabled = true, Usual = Preset.Light, CrowdFrom = 40, TestRounds = 9 }), JsonConvert.SerializeObject(config));
    }

    [Fact]
    public void Strictest_takes_the_lower_of_both() {
        var both = Overrides.Strictest(new(Distance: 40, Visible: 60, PhysicsRange: Overrides.OnlyMe), new(Distance: 30, Lights: 0, Visible: 80, PhysicsRange: 10, Effects: 6));
        Assert.Equal(new Overrides(Distance: 30, Lights: 0, Visible: 60, Effects: 6, PhysicsRange: Overrides.OnlyMe), both);
        Assert.Equal(Overrides.Nobody, Overrides.Strictest(new(PhysicsRange: Overrides.OnlyMe), new(PhysicsRange: Overrides.Nobody)).PhysicsRange);
    }

    // As 0.3 saved it
    private static Configuration Old(string switches) {
        var config = JsonConvert.DeserializeObject<Configuration>("{" + switches + """ "Cascades": 1, "Distance": 10.0, "Characters": 1, "PhysicsRange": 10.0, "TargetFps": 90, "ScalePhysics": false, "TestRounds": 3, "GameVersion": "x", "Version": 1, "AnyOn": true}""")!;
        config.Migrate();
        return config;
    }

    [Fact]
    public void What_was_on_before_presets_goes_on_as_custom() {
        var config = Old("\"UseLights\": true, \"UseDistance\": true,");
        Assert.True(config.Enabled);
        Assert.Equal(Preset.Custom, config.Usual);
        Assert.Equal(new Overrides(Distance: 10, Lights: 0), Presets.Of(config.Usual, config));
        Assert.Equal(Configuration.Latest, config.Version);
    }

    [Fact]
    public void What_was_off_stays_off() {
        var config = Old("\"UseLights\": false,");
        Assert.False(config.Enabled);
        Assert.Equal((5, 10f), (config.TestRounds, config.Distance));
    }

    [Fact]
    public void Choices_survive_saving() {
        var config = new Configuration { Enabled = true, Usual = Preset.Light, HousePreset = Preset.Vanilla, PosePreset = null, CutscenePreset = Preset.Light, CrowdFrom = 18, Physics = PhysicsFor.OnlyMe, WelcomeSeen = true };
        var back = JsonConvert.DeserializeObject<Configuration>(JsonConvert.SerializeObject(config))!;
        back.Migrate();
        Assert.Equal(JsonConvert.SerializeObject(config), JsonConvert.SerializeObject(back));
        Assert.Null(back.PosePreset);
        Assert.Equal(Preset.Light, back.CutscenePreset);
    }

    [Fact]
    public void A_fresh_install_does_nothing_until_asked() => Assert.False(new Configuration().Enabled);
}
