using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace Aftercore;

public sealed partial class MainWindow : Window, IDisposable {
    private static readonly (Place Place, FontAwesomeIcon Icon, string Name, string Short, string About)[] Rules = [
        (Place.Pose, FontAwesomeIcon.Camera, "Group pose", "While you take pictures", "Hair and shadows are on show there, so vanilla is a good choice."),
        (Place.Cutscene, FontAwesomeIcon.Film, "Cutscenes", "Story scenes, in duties too", "Vanilla shows them as they were made."),
        (Place.Duty, FontAwesomeIcon.Dungeon, "Duties", "Dungeons, trials and raids", "Everything you queue for. Characters are never hidden there, whatever the preset says, so you can't miss an enemy."),
        (Place.House, FontAwesomeIcon.Home, "Houses", "Apartments and workshops too", "Inside houses, apartments, private chambers and company workshops."),
        (Place.Crowd, FontAwesomeIcon.Users, "Crowds", "", "Players, creatures and townsfolk around you. Once it's crowded, it stays on until it's been clearly emptier for five seconds."),
    ];
    private static readonly Configuration Fresh = new();
    private static readonly string[] PresetNames = Presets.All.Select(Presets.Name).ToArray();
    private static readonly string[] RuleNames = PresetNames.Prepend("Same as elsewhere").ToArray();
    private static readonly string[] ShadowNames = ["Nobody", "Near me"], PhysicsNames = ["Near me", "Only me", "Nobody"];
    private static readonly string[] Pages = ["Home", "Advanced", "Stats", "Plugins", "Test"];
    private static readonly FontAwesomeIcon[] PageIcons = [FontAwesomeIcon.Home, FontAwesomeIcon.SlidersH, FontAwesomeIcon.ChartBar, FontAwesomeIcon.Plug, FontAwesomeIcon.Flask];
    private const float Width = 540, Shortest = 320;
    private const int FewParts = 8;
    private const int HomePage = 0, AdvancedPage = 1, StatsPage = 2, PluginsPage = 3;

    private readonly Plugin plugin;
    private readonly TitleBarButton closeButton, foldButton;
    private ImGuiDir menuPosition;
    private bool unsaved, allParts, scrolls;
    private int page;
    private float height = 560;
    private long drawnAt = long.MinValue / 2;
    // (put together again only when there are new numbers, twice a second)
    private int summed = -1;
    private string fps = "-", frameTime = "-", low = "-", median = "-", p99 = "-", activity = "-";
    private int shownLive = -1;
    private float[]? groups;
    private Part[]? rows;
    private (int, int, CharacterPolicy, Overrides, CharacterShadows, float, TestScene) testsFor;
    private readonly List<string> leftOut = [];
    private readonly string[] testLabels = new string[Enum.GetValues<TestOf>().Length];

    public IFontHandle Big { get; }
    /// <summary>Open, and not folded up or hidden with the game's interface.</summary>
    public bool Looking => IsOpen && Environment.TickCount64 - drawnAt < 500;
    internal Detail Measurement => page is StatsPage or PluginsPage ? Detail.Parts : Detail.Header;
    internal bool LookingAtPlugins => Looking && page == PluginsPage;
    internal bool LookingAtStats => Looking && page == StatsPage;

    public MainWindow(Plugin plugin, IFontAtlas fonts) : base("Aftercore", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse) {
        this.plugin = plugin;
        // (Dalamud subtracts priorities and its own menu button has the lowest number there is: with anything above -1 that
        // overflows and the menu ends up outside of the X)
        closeButton = new() { Icon = FontAwesomeIcon.Times, IconOffset = new(3, 1), Priority = -1, Click = _ => IsOpen = false };
        foldButton = new() { Icon = FontAwesomeIcon.ChevronDown, IconOffset = new(2, 1), Priority = -2, Click = _ => ToggleFold() };
        Big = fonts.NewDelegateFontHandle(build => build.OnPreBuild(kit => kit.AddDalamudDefaultFont(38, new ushort[] { 0x20, 0x7E, 0 })));
        Size = new Vector2(Width, height);
        SizeCondition = ImGuiCond.Always;
    }

    public override void PreDraw() {
        (Theme.Still, Theme.Icons) = (plugin.Still, plugin.IconFont);
        Size = new Vector2(Width, height);
        // ImGui places adjacent native buttons edge to edge. Let Dalamud space the complete right-hand row.
        var style = ImGui.GetStyle();
        menuPosition = style.WindowMenuButtonPosition;
        var right = menuPosition == ImGuiDir.Right;
        if(right && ShowCloseButton) {
            TitleBarButtons.Add(closeButton);
            TitleBarButtons.Add(foldButton);
            ShowCloseButton = false;
        } else if(!right && !ShowCloseButton) {
            TitleBarButtons.Remove(closeButton);
            TitleBarButtons.Remove(foldButton);
            ShowCloseButton = true;
        }
        Theme.Push(nativeClose: !right);
        if(right) style.WindowMenuButtonPosition = ImGuiDir.None;
    }

    private void ToggleFold() {
        var collapse = !ImGui.IsWindowCollapsed();
        ImGui.SetWindowCollapsed(collapse);
        foldButton.Icon = collapse ? FontAwesomeIcon.ChevronRight : FontAwesomeIcon.ChevronDown;
        foldButton.IconOffset = new(collapse ? 4 : 2, 1);
    }

    public override void PostDraw() {
        var style = ImGui.GetStyle();
        style.WindowMenuButtonPosition = menuPosition;
        Theme.Pop();
    }
    public void Dispose() => Big.Dispose();

    public override void Draw() {
        foldButton.Icon = FontAwesomeIcon.ChevronDown;
        foldButton.IconOffset = new(2, 1);
        using var inside = Theme.Inside();
        if(plugin.NativeBlocked) {
            if(plugin.CompatibilityProblem is { } problem)
                Theme.Notice(FontAwesomeIcon.ExclamationTriangle, Theme.Warning, "Aftercore is paused", $"{problem}\nCheck for updates in /xlplugins.");
            else
                Theme.Notice(FontAwesomeIcon.HourglassHalf, Theme.Quiet, "Checking the game version", "Aftercore will stay paused until it can verify this version.");
            height = MathF.Ceiling(ImGui.GetCursorPosY() / Theme.Scale) + 8;
            return;
        }
        drawnAt = Environment.TickCount64;
        if(summed != plugin.Profiler.Summed) {
            summed = plugin.Profiler.Summed;
            var sample = plugin.Profiler.Recent;
            median = sample.Frames > 0 ? $"{sample.MedianMs:0.0} ms" : "-";
            p99 = sample.Frames > 0 ? $"{sample.P99Ms:0.0} ms" : "-";
            activity = sample.Frames > 0 && sample.Busy >= 0 ? $"{sample.Busy * 100:0}%" : "-";
            var parts = sample.Parts;
            (groups, rows) = (parts == null ? null : Breakdown.GroupMs(parts), null);
        }
        DrawHeader();
        Theme.Segments("pages", Pages, ref page, ImGui.GetContentRegionAvail().X, PageIcons);
        ImGui.Dummy(Vector2.Zero);
        // (the scrollbar goes into the inner half of the window's edge, so nothing moves when it shows; ImGui cuts off the outer half)
        var (top, edge, content) = (ImGui.GetCursorPosY(), Theme.Edge * Theme.Scale, 0f);
        using(var body = ImRaii.Child(Pages[page], new Vector2(ImGui.GetContentRegionAvail().X + edge / 2, 0), false, scrolls ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoScrollbar)) {
            if(body) {
                using(var column = ImRaii.Table("column", 1, ImGuiTableFlags.NoClip)) {
                    if(column) {
                        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, Width * Theme.Scale - 2 * edge);
                        ImGui.TableNextColumn();
                        DrawPage();
                    }
                }
                content = ImGui.GetCursorPosY();
            }
        }
        if(content > 0) Fit((top + content + 3 * Theme.Scale) / Theme.Scale);
        // (once a slider is let go, not at every step of it)
        if(!unsaved || ImGui.IsAnyItemActive()) return;
        unsaved = false;
        plugin.Save();
    }

    // As high as what's in it, down to the end of the screen. It scrolls from there on.
    private void Fit(float wanted) {
        var screen = ImGui.GetMainViewport();
        var room = MathF.Max(Shortest, (screen.Pos.Y + screen.Size.Y - ImGui.GetWindowPos().Y) / Theme.Scale - 12);
        scrolls = wanted > room + 1;
        height = MathF.Round(Theme.Ease(height, MathF.Max(Shortest, MathF.Min(wanted, room))));
    }

    public override void OnOpen() => plugin.DrawCost.Forget();

    private void DrawPage() {
        if(plugin.ExperimentalPhysics != null) {
            if(Theme.Notice(FontAwesomeIcon.ExclamationTriangle, Theme.Warning, "Experimental physics may cause crashes",
                $"Physics calls skipped last frame: {plugin.Crowd.Resting}", "End experiment"))
                plugin.SetPhysicsExperiment(null);
        } else if(plugin.Policy.Guard is { } reason && page is not (StatsPage or PluginsPage)) {
            Theme.Notice(FontAwesomeIcon.ShieldAlt, Theme.Quiet, $"Character protection is on: {reason}");
            Theme.Tip("Character protection", "Physics limits, character limits and nearby-only shadows are paused. Your choices stay saved. Global shadows remain available.");
        }
        switch(page) {
            case HomePage: DrawHome(); break;
            case AdvancedPage: DrawAdvanced(); break;
            case StatsPage: DrawStats(); break;
            case PluginsPage:
                DrawPlugins();
                ImGui.Dummy(new Vector2(0, 2 * Theme.Scale));
                break;
            default: DrawTest(); break;
        }
    }

    private void DrawHeader() {
        var live = plugin.Live;
        if(shownLive != live.Updated) {
            shownLive = live.Updated;
            fps = Whole(live.Fps);
            frameTime = live.FrameMs > 0 ? $"{live.FrameMs:0.0} ms" : "-";
            low = live.LowFps > 0 ? $"{Whole(live.LowFps)} FPS" : "-";
        }
        var at = ImGui.GetCursorPos();
        var wide = ImGui.GetContentRegionAvail().X;
        float tall;
        using(ImRaii.Group()) {
            using(Big.Push()) {
                ImGui.Text(fps);
                tall = ImGui.GetItemRectSize().Y;
            }
            ImGui.SameLine();
            ImGui.SetCursorPosY(at.Y + (tall - ImGui.GetTextLineHeight()) * 0.8f);
            ImGui.TextDisabled("FPS");
        }
        Theme.Tip("Frames per second", "Frames drawn in the last second. Higher is smoother.");
        ImGui.SameLine(at.X + 132 * Theme.Scale);
        ImGui.SetCursorPosY(at.Y + tall * 0.8f - ImGui.GetTextLineHeight() * 0.8f);
        Metric("Frame time", frameTime);
        Theme.Tip("Frame time", "Average time per frame over the last second. At 60 FPS each frame takes 16.7 ms.");
        var on = plugin.Config.Enabled ? "On" : "Off";
        var middle = at.Y + tall / 2;
        ImGui.SetCursorPos(new Vector2(at.X + wide - Theme.SwitchSize.X * Theme.Scale - 10 * Theme.Scale - ImGui.CalcTextSize(on).X, middle - ImGui.GetTextLineHeight() / 2));
        ImGui.TextDisabled(on);
        ImGui.SetCursorPos(new Vector2(at.X + wide - Theme.SwitchSize.X * Theme.Scale, middle - Theme.SwitchSize.Y * Theme.Scale / 2));
        unsaved |= Theme.Switch("##on", ref plugin.Config.Enabled);
        Theme.Tip(plugin.Config.Enabled ? "Aftercore is on" : "Aftercore is off", "Off is the game exactly as you set it up, everywhere.",
            "Your saved game settings are never changed: all of this happens in memory only.");
        ImGui.SetCursorPos(new Vector2(at.X, at.Y + tall + 2 * Theme.Scale));
        Metric("Median", median);
        Theme.Tip("Median frame time", "Half the frames took this long or less over the last few seconds. Lower is better.");
        ImGui.SameLine(at.X + 132 * Theme.Scale);
        Metric("P99", p99);
        Theme.Tip("99th percentile", "About 1% of recent frames took longer. A large gap above the median can indicate stutter.");
        ImGui.SameLine(at.X + 242 * Theme.Scale);
        Metric("0.1% Low", low);
        if(Theme.BeginTip()) {
            ImGui.TextUnformatted("0.1% Low");
            Theme.TipBody("FPS based on the slowest 0.1% of up to 3,000 recent frames. Higher means milder dips.");
            if(live.Count < LiveFrameTiming.MinimumLowFrames)
                Theme.TipBody($"Collecting frames. {live.Count} of {LiveFrameTiming.MinimumLowFrames} needed.");
            Theme.EndTip();
        }
        var threadWidth = ImGui.CalcTextSize("Main thread").X + 10 * Theme.Scale + ImGui.CalcTextSize("100%").X;
        ImGui.SameLine(at.X + wide - threadWidth);
        Metric("Main thread", activity, threadWidth);
        Theme.Tip("Main thread activity", "Estimated time the game thread spent working. Low activity can mean a frame cap or a wait for other work.");
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 3 * Theme.Scale);
    }

    private static string Whole(double rate) => rate > 0 ? $"{Math.Max(1, Math.Round(rate, MidpointRounding.AwayFromZero)):0}" : "-";

    private static void Metric(string label, string value, float width = 0) {
        var at = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var digits = ImGui.CalcTextSize(value).X;
        if(width == 0) width = ImGui.CalcTextSize(label).X + 10 * Theme.Scale + digits;
        var left = width - digits;
        draw.AddText(at, Theme.U32(Theme.Quiet), label);
        draw.AddText(at + new Vector2(left, 0), Theme.U32(Theme.Text), value);
        ImGui.Dummy(new Vector2(width, ImGui.GetTextLineHeight()));
    }

    private void DrawHome() {
        var config = plugin.Config;
        var (icon, color, title, about) = Here();
        ImGui.Dummy(new Vector2(0, 4 * Theme.Scale));
        if(color == Theme.Accent) {
            // (as high as the notice, so the cards stay where they are when one of them is clicked)
            var top = ImGui.GetCursorPos();
            ImGui.SetCursorPosY(top.Y + (Theme.NoticeHeight - 2 * ImGui.GetTextLineHeight()) / 2 - 2 * Theme.Scale);
            Theme.Mark(icon, color);
            ImGui.Text(title);
            Theme.Note(about);
            ImGui.SetCursorPos(top);
            ImGui.Dummy(new Vector2(0, Theme.NoticeHeight));
        } else Theme.Notice(icon, color, title, about);
        ImGui.Dummy(new Vector2(0, 2 * Theme.Scale));
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var card = new Vector2((ImGui.GetContentRegionAvail().X - gap * (Presets.All.Length - 1)) / Presets.All.Length, 78 * Theme.Scale);
        using var testing = ImRaii.Disabled(plugin.Test != null);
        foreach(var preset in Presets.All) {
            if(preset != Preset.Vanilla) ImGui.SameLine();
            var experimental = preset == Preset.Experimental;
            if(Theme.Card(Presets.Name(experimental ? Preset.Maximum : preset), Presets.Icon(preset), config.Enabled && plugin.Active.Preset == preset, card, experimental ? "Experimental" : null)) {
                plugin.Choose(preset);
                unsaved = true;
            }
            PresetTip(preset, plugin);
        }
        if(config.Enabled) Theme.Note(Presets.About(plugin.Active.Preset));
        DrawPhysicsUnlock();
        if((plugin.Crowd.PhysicsProblem ?? plugin.Shadows.Problem) != null) {
            ImGui.Dummy(new Vector2(0, 2 * Theme.Scale));
            if(Theme.Notice(FontAwesomeIcon.ExclamationTriangle, Theme.Bad, "Part of it doesn't work", "Not found in this version of the game.", "Show which")) page = AdvancedPage;
        }

        if(plugin.Watch.LivePoseOn) {
            ImGui.Dummy(new Vector2(0, 2 * Theme.Scale));
            LivePoseNotice();
        }

        Theme.Section("Presets by place", "It switches by itself. If more than one fits, the upper one counts.");
        foreach(var rule in Rules) PlaceRow(rule.Place, rule.Icon, rule.Name, rule.Place == Place.Crowd ? $"{plugin.Crowd.Living} around you now" : rule.Short, rule.About);
        Row(null, "", "Counts as a crowd from", () => Theme.Slider("##from", ref config.CrowdFrom, 5, 100, 25, "", ValueWidth));
        Theme.Tip("What counts as a crowd", "This many players, creatures and townsfolk around you, or more.", "15 to 30 suits most places. A big city can have more than that standing around at any time.");
        PlaceRow(Place.Usual, FontAwesomeIcon.Globe, "Everywhere else", "Where nothing above fits", "The preset for every place that has none of its own.");
    }

    // A preset can't switch physics off next to mods or a sync client. Only the player can, and only for this area.
    private void DrawPhysicsUnlock() {
        if(!plugin.Config.Enabled || plugin.Active.Preset != Preset.Experimental || !plugin.Policy.Protected || plugin.Crowd.PhysicsProblem != null) return;
        using var unavailable = ImRaii.Disabled(plugin.Capture != null || plugin.Trial != null);
        var off = plugin.ExperimentalPhysics != null;
        Row(FontAwesomeIcon.Wind, "Hair and cloth physics", off ? "Off until you leave the area" : plugin.CanExperiment ? "Still on. Redraws may crash the game" : "Stays on here",
            off || !plugin.CanExperiment ? null : () => {
                if(Theme.Hold("Hold to switch off", null, ValueWidth, FontAwesomeIcon.LockOpen)) plugin.SetPhysicsExperiment(Overrides.Nobody);
                return false;
            }, off);
        Theme.Tip("Hair and cloth physics", "Penumbra or a sync client is loaded, so physics stays on until you switch it off yourself. It counts for everyone here, also synced players, NPCs and weapons. Redraws may cause a crash.",
            "It's back when you leave the area, choose another preset or change loaded plugins. In duties and with \"Always protect characters\" it always stays on.");
    }

    // Where you are, and what the cards below it change.
    private (FontAwesomeIcon, Vector4, string, string) Here() {
        if(plugin.Updated) return (FontAwesomeIcon.ExclamationTriangle, Theme.Warning, "The game was updated", "Aftercore is off. If the game runs well, choose a preset to go on.");
        if(plugin.Test != null) return (FontAwesomeIcon.Flask, Theme.Warning, "A test is running", "It decides for itself what's cut until it's done.");
        if(!plugin.Config.Enabled) return (FontAwesomeIcon.PowerOff, Theme.Warning, "Aftercore is off", "The game runs exactly as you set it up. Choose a preset to switch it on.");
        if(plugin.SettingsOpen) return (FontAwesomeIcon.Pause, Theme.Warning, "Paused", "The game's settings are open, so you see and save your own.");
        return plugin.Active.Place switch {
            Place.Pose => (FontAwesomeIcon.Camera, Theme.Accent, "You're in group pose", "The preset you choose here is used every time you pose."),
            Place.Cutscene => (FontAwesomeIcon.Film, Theme.Accent, "You're in a cutscene", "The preset you choose here is used in all cutscenes."),
            Place.Duty => (FontAwesomeIcon.Dungeon, Theme.Accent, "You're in a duty", "The preset you choose here is used in all duties."),
            Place.House => (FontAwesomeIcon.Home, Theme.Accent, "You're in a house", "The preset you choose here is used in all houses."),
            Place.Crowd => (FontAwesomeIcon.Users, Theme.Accent, "You're in a crowd", "The preset you choose here is used in all crowds."),
            _ => (FontAwesomeIcon.Globe, Theme.Accent, "You're out and about", "The preset you choose here is used wherever no other place below fits."),
        };
    }

    private void PlaceRow(Place place, FontAwesomeIcon icon, string name, string about, string help) {
        var config = plugin.Config;
        var here = config.Enabled && plugin.Active.Place == place;
        Row(icon, name, here ? "You're here" : about, () => {
            var own = Places.Own(config, place);
            // (everywhere else has to have one)
            var first = place == Place.Usual ? 1 : 0;
            var chosen = (own is { } set ? Array.IndexOf(Presets.All, set) + 1 : 0) - first;
            ImGui.SetNextItemWidth(ValueWidth);
            var changed = ImGui.Combo($"##{name}", ref chosen, first == 1 ? PresetNames : RuleNames, RuleNames.Length - first);
            if(changed) Places.Give(config, place, chosen + first == 0 ? null : Presets.All[chosen + first - 1]);
            if(own is { } shown) PresetTip(shown, plugin);
            else Theme.Tip("Same as elsewhere", "It has no preset of its own. The next line that fits counts, down to everywhere else.");
            return changed;
        }, here);
        Theme.Tip(name, help);
    }

    public static void PresetTip(Preset preset, Plugin plugin) {
        if(!Theme.BeginTip()) return;
        ImGui.Text(Presets.Name(preset));
        Theme.TipBody(Presets.About(preset));
        var first = true;
        var unlocked = preset == plugin.Active.Preset ? plugin.ExperimentalPhysics : null;
        foreach(var change in Presets.Changes(plugin.Policy.Filter(Presets.Of(preset, plugin.Config), unlocked))) {
            if(first) ImGui.Separator();
            first = false;
            ImGui.Text(change);
        }
        if(preset == Preset.Experimental && plugin.Policy.Protected && unlocked == null) {
            ImGui.Separator();
            Theme.TipBody("Characters are protected here, so physics stays on. Where it's allowed, you can switch it off below the cards.");
        }
        if(first && preset == Preset.Custom) {
            ImGui.Separator();
            Theme.TipBody("No custom changes apply in this scene.");
        }
        Theme.EndTip();
    }

    private static float ValueWidth => 186 * Theme.Scale;

    private void Row(FontAwesomeIcon? icon, string name, string about, Func<bool>? value, bool lit = false) {
        var none = false;
        Row(icon, name, about, ref none, value, lit, false);
    }

    // One more value for the line above, right below its own.
    private void Below(string about, Func<bool> value) {
        var none = false;
        Row(null, "", about, ref none, value, false, false, true);
    }

    // Every line of settings in the window: an icon, a name with what it means below, and what can be done about it at the
    // right, the switch always last. Its value only shows while it's on. The name is the last item, for a tooltip.
    private void Row(FontAwesomeIcon? icon, string name, string about, ref bool on, Func<bool>? value, bool lit = false, bool toggle = true, bool below = false) {
        var line = ImGui.GetTextLineHeight();
        var pad = 6 * Theme.Scale;
        var full = icon != null;
        var tall = full ? line * 2 + 2 * pad : 26 * Theme.Scale + pad;
        if(full) Theme.Rule();
        var at = ImGui.GetCursorScreenPos();
        var right = at.X + ImGui.GetContentRegionAvail().X;
        if(toggle) {
            right -= Theme.SwitchSize.X * Theme.Scale;
            ImGui.SetCursorScreenPos(new Vector2(right, at.Y + (tall - Theme.SwitchSize.Y * Theme.Scale) / 2));
            unsaved |= Theme.Switch(name, ref on);
        } else if(below) right -= Theme.SwitchSize.X * Theme.Scale;
        if(toggle || below) right -= 14 * Theme.Scale;
        if(value != null && (on || !toggle)) {
            ImGui.SetCursorScreenPos(new Vector2(right - ValueWidth, at.Y + (full ? tall - 26 * Theme.Scale : 0) / 2));
            unsaved |= value();
        }
        if(icon is { } mark) Theme.Icon(mark, at + new Vector2(10 * Theme.Scale, tall / 2), lit || toggle && on ? Theme.Accent : Theme.Quiet, 16);
        var text = at + new Vector2(32 * Theme.Scale, full ? pad - 1 * Theme.Scale : (26 * Theme.Scale - line) / 2);
        ImGui.SetCursorScreenPos(text);
        using(ImRaii.Group()) {
            if(full) {
                ImGui.Text(name);
                ImGui.SetCursorScreenPos(text + new Vector2(0, line + 2 * Theme.Scale));
            }
            ImGui.TextColored(lit ? Theme.Accent : Theme.Quiet, about);
        }
        ImGui.SetCursorScreenPos(at + new Vector2(0, tall));
    }

    private void DrawAdvanced() {
        var config = plugin.Config;
        using(ImRaii.Disabled(plugin.Test != null)) {
            Theme.Section("Custom preset");
            var end = ImGui.GetCursorPos();
            var wide = ImGui.GetContentRegionAvail().X;
            ImGui.SetCursorPos(new Vector2(end.X + wide - ValueWidth, end.Y - ImGui.GetTextLineHeight() - 14 * Theme.Scale));
            if(Theme.Hold("Hold to reset this tab", "Reset", ValueWidth)) {
                plugin.SetPhysicsExperiment(null);
                config.ResetAdvanced();
                unsaved = true;
            }
            Theme.Tip("Reset this tab", "Restore Custom and scaling defaults. Location presets and character protection stay unchanged.");
            ImGui.SetCursorPos(end);
            InUse();
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled("Copy from");
            foreach(var preset in new[] { Preset.Light, Preset.Balanced, Preset.Maximum }) {
                ImGui.SameLine();
                if(ImGui.Button(Presets.Name(preset))) {
                    config.CopyToCustom(Presets.Of(preset, config));
                    unsaved = true;
                }
                PresetTip(preset, plugin);
            }
            ImGui.Dummy(new Vector2(0, 2 * Theme.Scale));
            DrawManual();
            DrawScaling();
        }
        Theme.Section("Server info bar");
        Row(FontAwesomeIcon.InfoCircle, "Show if Aftercore is on", "Next to the clock", ref config.ShowInBar, null);
        Theme.Tip("Server info bar", "An A with \"On\" or \"Off\" in the bar with the time and the server's name.", "Left click opens this window, right click switches Aftercore on or off.");
        Theme.Section("Your game settings", "Aftercore only changes the game in memory and never saves over your settings. They're back as soon as you switch it off, open the game's settings or remove the plugin.");
        if(ImGui.Button("Go back to vanilla")) {
            config.Enabled = false;
            unsaved = true;
        }
        ImGui.SameLine();
        if(ImGui.Button("Show the introduction")) plugin.ShowWelcome();
        if(plugin.UpdateCost.Ms > 0) Theme.Note($"Update {plugin.UpdateCost.Ms:0.000} ms, window {plugin.DrawCost.Ms:0.000} ms per frame, {plugin.DrawCost.Slowest:0.0} ms at its slowest since it was opened. Hook time excluded.");
    }


    // Changing something here shows nothing while another preset is in use, so say so and offer to change that.
    private void InUse() {
        var active = plugin.Active;
        if(plugin.Config.Enabled && active.Preset == Preset.Custom) {
            Theme.Notice(FontAwesomeIcon.Check, Theme.Good, "Custom is used here", "Every change shows at once.");
            return;
        }
        var off = !plugin.Config.Enabled;
        if(Theme.Notice(off ? FontAwesomeIcon.PowerOff : FontAwesomeIcon.ExclamationTriangle, Theme.Warning,
            off ? "Aftercore is off" : $"{Presets.Name(active.Preset)} is used here", "Changes below show nothing yet.", "Use Custom here")) {
            plugin.Choose(Preset.Custom);
            unsaved = true;
        }
        Theme.Tip("Use Custom here", "Makes Custom the preset for the place you're in, the same as choosing it on the Home tab.");
    }

    private void DrawManual() {
        var (config, usual) = (plugin.Config, Fresh);
        Row(FontAwesomeIcon.ShieldAlt, "Always protect characters", "Applies to all presets and tests", ref config.AlwaysProtectCharacters, null);
        Theme.Tip("Always protect characters", "Also protects unrecognized sync clients and blocks experimental physics.");
        DrawCharacterLimits();
        DrawEnvironment();
    }

    private void DrawCharacterLimits() {
        var (config, usual) = (plugin.Config, Fresh);
        if(plugin.Crowd.PhysicsProblem is { } problem) Problem(FontAwesomeIcon.Wind, "Hair and cloth physics", problem);
        else if(plugin.Policy.CanExperiment && !config.AlwaysProtectCharacters) DrawPhysicsExperiment();
        else {
            using var paused = ImRaii.Disabled(plugin.Policy.Protected);
            Row(FontAwesomeIcon.Wind, "Hair and cloth physics", "Who keeps it", ref config.UsePhysics, PhysicsChoice);
            Theme.Tip("Hair and cloth physics", "Hair, skirts and capes of everyone else hang still.");
            if(config is { UsePhysics: true, Physics: PhysicsFor.NearMe }) Below("Near means up to", () => Theme.Slider("##physics", ref config.PhysicsRange, 3, 50, usual.PhysicsRange, " yalms", ValueWidth));
        }
        using var locked = ImRaii.Disabled(plugin.Policy.Protected);
        Row(FontAwesomeIcon.Users, "Characters shown", $"{plugin.Crowd.Shown} of {plugin.Crowd.Total} now", ref config.UseVisible, () => Theme.Slider("##visible", ref config.Visible, 10, 200, usual.Visible, "", ValueWidth));
        Theme.Tip("Characters shown", "At most this many. You, your target and your party always come first, and it never applies in duties.",
            "People at the edge of the limit load again whenever they come nearer. With LightlessSync or PlayerSync that can cost more than it saves, so no preset uses it.");
    }

    private void DrawPhysicsExperiment() {
        var custom = plugin.Active.Preset == Preset.Custom;
        using var unavailable = ImRaii.Disabled(!custom || !plugin.CanExperiment || plugin.Capture != null || plugin.Trial != null);
        if(!custom || plugin.ExperimentalPhysics is not { } range) {
            Row(FontAwesomeIcon.Wind, "Experimental physics", custom
                ? "Redraws may crash the game" : "Requires active Custom", () => {
                if(Theme.Hold("Hold to unlock", null, ValueWidth, FontAwesomeIcon.LockOpen))
                    plugin.SetPhysicsExperiment(Overrides.OnlyMe);
                return false;
            });
            Theme.Tip("Experimental physics", "Pauses hair and cloth physics on other models, including synced players, NPCs and weapons. Redraws may cause a crash.",
                "Only in this area. Character limits and individual shadows stay protected.");
            return;
        }
        Row(FontAwesomeIcon.Wind, "Hair and cloth physics", "Who keeps it in this area", () => {
            var mode = range switch { Overrides.OnlyMe => PhysicsFor.OnlyMe, Overrides.Nobody => PhysicsFor.Nobody, _ => PhysicsFor.NearMe };
            var chosen = (int)mode;
            if(Theme.Segments("##experimental", PhysicsNames, ref chosen, ValueWidth))
                plugin.SetPhysicsExperiment((PhysicsFor)chosen switch {
                    PhysicsFor.OnlyMe => Overrides.OnlyMe, PhysicsFor.Nobody => Overrides.Nobody, _ => Fresh.PhysicsRange
                });
            return false;
        }, true);
        if(range > 0) Row(null, "", "Near means up to", () => {
            if(Theme.Slider("##experimentRange", ref range, 3, 50, Fresh.PhysicsRange, " yalms", ValueWidth))
                plugin.SetPhysicsExperiment(range);
            return false;
        });
    }

    private void DrawEnvironment() {
        var (config, usual) = (plugin.Config, Fresh);
        Row(FontAwesomeIcon.Water, "Furniture effects", "In houses, nearest stay", ref config.UseEffects, () => Theme.Slider("##effects", ref config.Effects, 0, 30, usual.Effects, "", ValueWidth));
        Theme.Tip("Furniture effects", "Water, sparks, smoke and glitter on furniture. The furniture itself always stays.", "A Waterfall Partition has 15 layers of particles. A room full of them is what this is for.");
        if(plugin.Shadows.Problem is { } broken) {
            Problem(FontAwesomeIcon.Sun, "Shadows", broken);
            return;
        }
        Row(FontAwesomeIcon.Sun, "Sun shadows", "How far they reach", ref config.UseDistance, () => Theme.Slider("##distance", ref config.Distance, 10, 200, usual.Distance, " yalms", ValueWidth));
        Theme.Tip("Sun shadows", "Limits how far from the camera the sun and moon cast shadows. Only affects scenes with an active shadow pass.");
        Row(FontAwesomeIcon.LayerGroup, "Shadow cascades", "Fewer reach less far", ref config.UseCascades, () => Theme.Slider("##cascades", ref config.Cascades, 1, 3, usual.Cascades, "", ValueWidth));
        Theme.Tip("Shadow cascades", "The game draws the sun's shadows in up to four rings, one after another. Every ring less halves how far they reach.");
        Row(FontAwesomeIcon.Lightbulb, "Shadow lamps", "Lamps that cast shadows", ref config.UseLights, () => Theme.Slider("##lights", ref config.Lights, 0, 2, usual.Lights, "", ValueWidth));
        Theme.Tip("Shadow lamps", "Limits shadows from nearby light sources. The lights stay on.", "Use Test shadows to measure the effect in this scene.");
        Row(FontAwesomeIcon.Male, "Character shadows", "Who casts one", ref config.UseCharacters, CharacterShadowChoice);
        if(config is { UseCharacters: true, Characters: CharacterShadows.NearOnly }) {
            if(plugin.Policy.Protected) Theme.Note("Nearby shadows paused by character protection.");
            else Below("Near means up to", () => Theme.Slider("##near", ref config.NearRange, 2, 50, usual.NearRange, " yalms", ValueWidth));
            Theme.Tip("Near me", "Keeps your existing shadow settings within this range.");
        }
    }

    private bool PhysicsChoice() {
        var chosen = (int)plugin.Config.Physics;
        if(!Theme.Segments("##physicsfor", PhysicsNames, ref chosen, ValueWidth)) return false;
        plugin.Config.Physics = (PhysicsFor)chosen;
        return true;
    }

    private bool CharacterShadowChoice() {
        var config = plugin.Config;
        var chosen = config.Characters == CharacterShadows.NearOnly ? 1 : 0;
        if(!Theme.Segments("##who", ShadowNames, ref chosen, ValueWidth)) return false;
        config.Characters = chosen == 1 ? CharacterShadows.NearOnly : CharacterShadows.Nobody;
        return true;
    }

    private static void Problem(FontAwesomeIcon icon, string name, string problem) {
        ImGui.Dummy(Vector2.Zero);
        Theme.Notice(icon, Theme.Bad, $"{name} can't be changed", problem);
    }

    private void DrawScaling() {
        var (config, usual) = (plugin.Config, Fresh);
        Theme.Section("Adaptive scaling", "Choose which changes to try when frame time exceeds your target.");
        Row(FontAwesomeIcon.TachometerAlt, "Target FPS", config.Scale ? ScalingState() : "Off", ref config.Scale, () => Theme.Slider("##target", ref config.TargetFps, 30, 165, usual.TargetFps, " FPS", ValueWidth));
        if(!config.Scale) return;
        ScalingNotice();
        using(ImRaii.Disabled(plugin.Policy.Protected))
            Row(FontAwesomeIcon.Wind, "Limit physics", "Use the physics range above", ref config.ScalePhysics, null);
        Row(FontAwesomeIcon.Sun, "Reduce lamp and sun shadows", "Use the lamp and distance limits above", ref config.ScaleShadows, null);
        Theme.Tip("Automatic shadows", "Tests one change at a time. Restores it if CPU time barely improves or slow frames get worse. Waits a minute before retrying.");
        Row(FontAwesomeIcon.User, "Disable character shadows", "All characters, including you", ref config.ScaleGlobalShadows, null);
        Theme.Tip("Global shadow setting", "Tests the game's global shadow switch after lamps and before distance. Character protection allows this setting.",
            "Leaves models, physics and visibility unchanged. Keeps the change only if the trial shows a gain.");
        using(ImRaii.Disabled(plugin.Policy.Protected || plugin.Policy.Duty))
            Row(FontAwesomeIcon.Users, "Limit visible characters", "Keep at least", ref config.ScaleCharacters, () => Theme.Slider("##fewest", ref config.FewestCharacters, 10, 100, usual.FewestCharacters, "", ValueWidth));
    }

    // When it can't do what it was switched on for.
    private void ScalingNotice() {
        var (config, scaler) = (plugin.Config, plugin.Scaler);
        if(!config.Enabled || plugin.Test != null || plugin.SettingsOpen) return;
        var vanilla = plugin.Active.Preset == Preset.Vanilla;
        var beyond = scaler.Exhausted && plugin.Profiler.Recent.MedianMs > 1000f / config.TargetFps;
        if(!vanilla && !scaler.RenderBound && !beyond) return;
        ImGui.Dummy(Vector2.Zero);
        if(vanilla) {
            if(Theme.Notice(FontAwesomeIcon.Pause, Theme.Warning, "It does nothing here", "Vanilla is set for this place and never cut.", "Use Balanced here")) {
                plugin.Choose(Preset.Balanced);
                unsaved = true;
            }
        } else if(scaler.RenderBound)
            Theme.Notice(FontAwesomeIcon.ExclamationTriangle, Theme.Warning, "The render thread sets the pace here", "The main thread is quick enough. Only fewer shadows could help, and none are left to try.");
        else
            Theme.Notice(FontAwesomeIcon.ExclamationTriangle, Theme.Warning, $"{config.TargetFps} FPS is out of reach here",
                $"A frame takes {plugin.Profiler.Recent.MedianMs:0.0} ms, the target allows {1000f / config.TargetFps:0.0} ms. Nothing you allow is left to cut.");
    }

    private string ScalingState() {
        var scaler = plugin.Scaler;
        if(!plugin.Config.Enabled) return "Aftercore is off";
        if(plugin.Test != null || plugin.Trial != null) return "Paused during test";
        if(plugin.SettingsOpen) return "Game settings open";
        if(plugin.Active.Preset == Preset.Vanilla) return "Resting, vanilla is set here";
        if(scaler.PendingPhysics) return "Testing physics range";
        if(scaler.PendingCharacters) return "Testing character limit";
        if(scaler.PendingShadow == ShadowStep.Lamps) return "Testing lamp shadows";
        if(scaler.PendingShadow == ShadowStep.Global) return "Testing character shadows";
        if(scaler.PendingShadow == ShadowStep.Distance) return "Testing shadow distance";
        if(!scaler.Cutting) return scaler.Exhausted || scaler.RenderBound ? "No further cuts available" : "No extra cuts";
        if(scaler.Characters is { } limit) return $"Character limit {limit}" + (limit == plugin.Config.FewestCharacters ? " (minimum)" : "");
        if(scaler.Physics) return scaler.Shadows ? "Physics and shadows" : "Physics";
        return scaler.ActiveShadows switch {
            ShadowStep.Lamps => "Lamp shadows",
            ShadowStep.Distance => "Shadow distance",
            ShadowStep.Both => "Lamps and distance",
            ShadowStep.Global => "Character shadows off",
            _ => "Multiple shadow limits"
        };
    }

    private void DrawStats() {
        Theme.Section("Where a frame goes", "Up to five seconds of samples. Point at a part to see what it includes.");
        var gaps = plugin.Profiler.Recent.Missing;
        if(gaps != TimingGaps.None)
            Theme.Notice(FontAwesomeIcon.ExclamationTriangle, Theme.Warning, "Some times are missing", $"Not measured in this game version: {gaps}.");
        DrawGroups();
        Theme.Section("Every frame", "Up to 240 recent frames. Peaks show longer frame times.");
        DrawGraph(plugin.Profiler.Recent);
        DrawMemory();
        if(plugin.Profiler.Recent.Parts is not { } parts) return;
        Theme.Section("Part by part", $"Everything the main thread does, {parts.Take(Breakdown.Count).Sum():0.0} ms in all. Grey is waiting. What other plugins change inside the game counts for the part it happens in.");
        rows ??= Breakdown.Rows(parts);
        var longest = rows.Max(r => r.Ms);
        using(var table = ImRaii.Table("parts", 3, ImGuiTableFlags.BordersInnerH)) {
            if(!table) return;
            ImGui.TableSetupColumn("Part", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 150 * Theme.Scale);
            ImGui.TableSetupColumn("ms", ImGuiTableColumnFlags.WidthFixed, 58 * Theme.Scale);
            foreach(var part in allParts ? rows : rows.AsSpan(0, Math.Min(FewParts, rows.Length))) {
                ImGui.TableNextColumn();
                Theme.Key(Theme.Groups[part.Group]);
                ImGui.Text(part.Name);
                ImGui.TableNextColumn();
                Bar(part.Ms - part.Waiting, part.Waiting, longest, Theme.Groups[part.Group]);
                ImGui.TableNextColumn();
                Theme.Right($"{part.Ms:0.00} ms");
            }
        }
        if(rows.Length > FewParts && ImGui.Button(allParts ? "Show fewer" : $"Show all {rows.Length}")) allParts = !allParts;
    }

    private void DrawMemory() {
        Theme.Section("Managed memory", "Whole game process, last complete sample of about one second.");
        if(plugin.Memory is not { } sample) {
            Theme.Note(plugin.Test != null || plugin.Capture != null || plugin.Trial != null
                ? "Live memory stats pause during measurements." : "Collecting one second of frames...");
            return;
        }
        static string Time(double? ms) => ms.HasValue ? $"{ms:0.00} ms" : "n/a";
        static void Line(string label, string value) {
            ImGui.TextDisabled(label);
            ImGui.SameLine();
            Theme.Right(value);
        }
        Line("Process allocations", $"~{sample.KiBPerFrame:0.0} KiB/frame    {sample.MiBPerSecond:0.0} MiB/s");
        Theme.Tip("Approximate allocations", "All managed code in the game process, including plugins and background threads. This is allocation traffic, not memory held.");
        Line("Collections (Gen 0 / 1 / 2)", $"{sample.Change.Gen0} / {sample.Change.Gen1} / {sample.Change.Gen2}");
        Theme.Tip("Garbage collections", "Counts by generation. A collection of older objects also includes younger generations.");
        Line("GC pauses", $"{sample.PauseMs:0.00} ms in {sample.PausedFrames} of {sample.Frames} frames");
        Theme.Tip("Time paused", $"Total time the runtime paused managed code over {sample.Ms / 1000:0.00} seconds.");
        Line("Frames with / without pauses", $"{Time(sample.WithPause)} / {Time(sample.WithoutPause)}");
        Theme.Tip("Mean frame time", "A longer frame can overlap a pause for several reasons. This comparison does not establish a cause. A group with no samples shows n/a.");
    }

    private void DrawGraph(in Summary now) {
        var values = plugin.Profiler.Graph;
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 64 * Theme.Scale);
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("graph", size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var target = plugin.Config is { Enabled: true, Scale: true } ? 1000f / plugin.Config.TargetFps : 0;
        var top = MathF.Max(MathF.Max(now.P99Ms, target) * 1.35f, 10);
        Vector2 Point(int i) => at + new Vector2(size.X * i / (values.Length - 1), size.Y * (1 - MathF.Min(values[i] / top, 1)));
        draw.PushClipRect(at, at + size, true);
        draw.AddRectFilled(at, at + size, Theme.U32(Theme.Raised), 5 * Theme.Scale);
        var wash = Theme.U32(Theme.Alpha(Theme.Accent, 0.1f));
        for(var i = 1; i < values.Length; i++) {
            var (a, b) = (Point(i - 1), Point(i));
            draw.AddQuadFilled(a, b, new Vector2(b.X, at.Y + size.Y), new Vector2(a.X, at.Y + size.Y), wash);
        }
        if(target > 0) {
            var y = at.Y + size.Y * (1 - target / top);
            for(var x = at.X; x < at.X + size.X; x += 10 * Theme.Scale) draw.AddLine(new Vector2(x, y), new Vector2(x + 6 * Theme.Scale, y), Theme.U32(Theme.Quiet), 1.5f * Theme.Scale);
        }
        for(var i = 0; i < values.Length; i++) draw.PathLineTo(Point(i));
        draw.PathStroke(Theme.U32(Theme.Accent), ImDrawFlags.None, 1.5f * Theme.Scale);
        if(target > 0) {
            // (on the side of the target the frames aren't on)
            var label = $"Target {plugin.Config.TargetFps} FPS";
            var y = at.Y + size.Y * (1 - target / top) + (now.MedianMs > target ? 3 * Theme.Scale : -ImGui.GetTextLineHeight() - 3 * Theme.Scale);
            draw.AddText(new Vector2(at.X + 8 * Theme.Scale, y), Theme.U32(Theme.Text), label);
        }
        if(hovered) {
            var i = (int)Math.Clamp((ImGui.GetMousePos().X - at.X) / size.X * (values.Length - 1) + 0.5f, 0, values.Length - 1);
            draw.AddLine(new Vector2(Point(i).X, at.Y), new Vector2(Point(i).X, at.Y + size.Y), Theme.U32(Theme.Quiet));
            draw.AddCircleFilled(Point(i), 4 * Theme.Scale, Theme.U32(Theme.Accent));
            Theme.BeginTipAnyway();
            ImGui.Text(values[i] > 0 ? $"{values[i]:0.0} ms, {1000 / values[i]:0} FPS" : "No frame yet");
            Theme.EndTip();
        }
        draw.PopClipRect();
    }

    // The whole frame as one bar.
    private void DrawGroups() {
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 14 * Theme.Scale);
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("groups", size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        if(groups == null) {
            draw.AddRectFilled(at, at + size, Theme.U32(Theme.Raised), 4 * Theme.Scale);
            ImGui.TextDisabled(Unmeasured);
            return;
        }
        var total = groups.Sum();
        var gap = 2 * Theme.Scale;
        var x = at.X;
        for(var i = 0; i < groups.Length; i++) {
            var width = size.X * groups[i] / total;
            if(width > gap) draw.AddRectFilled(new Vector2(x, at.Y), new Vector2(x + width - (i < groups.Length - 1 ? gap : 0), at.Y + size.Y), Theme.U32(Theme.Groups[i]), 2 * Theme.Scale);
            if(hovered && ImGui.GetMousePos().X >= x && ImGui.GetMousePos().X < x + width) GroupTip(i, groups[i], total);
            x += width;
        }
        using var table = ImRaii.Table("legend", 3);
        if(!table) return;
        for(var i = 0; i < groups.Length; i++) {
            ImGui.TableNextColumn();
            using(ImRaii.Group()) {
                Theme.Key(Theme.Groups[i]);
                ImGui.TextDisabled(Breakdown.Groups[i]);
                ImGui.SameLine();
                ImGui.Text($"{groups[i]:0.0} ms");
            }
            if(ImGui.IsItemHovered()) GroupTip(i, groups[i], total);
        }
    }

    private static void GroupTip(int group, float ms, float total) {
        Theme.BeginTipAnyway();
        Theme.Key(Theme.Groups[group]);
        ImGui.Text($"{Breakdown.Groups[group]}   {ms:0.0} ms, {ms / total * 100:0}% of the frame");
        Theme.TipBody(Breakdown.GroupHelp[group].About);
        ImGui.Separator();
        Theme.TipBody(Breakdown.GroupHelp[group].Hint);
        Theme.EndTip();
    }

    private string Unmeasured => plugin.Profiler.CanSplit ? "Measuring where the time goes" : "Where the time goes can't be measured in this game version.";

    private static void Bar(float work, float waiting, float longest, Vector4 color) {
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 8 * Theme.Scale);
        var at = ImGui.GetCursorScreenPos() + new Vector2(0, (ImGui.GetTextLineHeight() - size.Y) / 2);
        var draw = ImGui.GetWindowDrawList();
        var middle = at.X + size.X * work / longest;
        draw.AddRectFilled(at, new Vector2(MathF.Max(middle, at.X + 1), at.Y + size.Y), Theme.U32(color), 2 * Theme.Scale);
        var end = middle + size.X * waiting / longest;
        if(end - middle > 3 * Theme.Scale) draw.AddRectFilled(new Vector2(middle + 2 * Theme.Scale, at.Y), new Vector2(end, at.Y + size.Y), Theme.U32(Theme.Groups[^1]), 2 * Theme.Scale);
    }

    private void DrawTest() {
        var (config, usual) = (plugin.Config, Fresh);
        Theme.Section("Does it help?", "Measured on your PC. Best somewhere busy and without a frame limit.");
        if(plugin.Trial is { } trial) {
            if(Theme.Notice(FontAwesomeIcon.Plug, Theme.Quiet, $"{trial.Name} is being tested", "Only one measurement runs at a time.", "Show the plugin test")) page = PluginsPage;
            return;
        }
        if(plugin.Capture is { } capture) {
            ImGui.Text("Recording current scene");
            ImGui.SameLine();
            Theme.Right($"{Math.Ceiling(BaselineCapture.Seconds - capture.Elapsed):0} s left");
            if(Theme.Notice(FontAwesomeIcon.Video, Theme.Quiet, "Stay in this scene", "It starts again after focus loss or a settings change. You can close this window.", "Stop recording")) plugin.StopTest();
            return;
        }
        if(plugin.Test is { } test) {
            var size = new Vector2(ImGui.GetContentRegionAvail().X, 4 * Theme.Scale);
            var at = ImGui.GetCursorScreenPos();
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(at, at + size, Theme.U32(Theme.Line), 2 * Theme.Scale);
            if(test.Progress > 0) draw.AddRectFilled(at, at + size with { X = size.X * test.Progress }, Theme.U32(Theme.Accent), 2 * Theme.Scale);
            ImGui.Dummy(size);
            ImGui.Text(test.Current.Name);
            ImGui.SameLine();
            Theme.Right($"{Math.Ceiling(test.SecondsLeft):0} s left");
            if(Theme.Notice(FontAwesomeIcon.Video, Theme.Quiet, "Keep the camera still", "Losing focus restarts the current round.", "Stop the test")) plugin.StopTest();
            return;
        }
        Row(FontAwesomeIcon.Stopwatch, "CPU Inspector", "Current scene and slow frames", () => {
            if(ImGui.Button($"Record {BaselineCapture.Seconds} seconds", new Vector2(ValueWidth, 26 * Theme.Scale))) plugin.StartCapture();
            return false;
        });
        Theme.Tip("CPU Inspector", "Compares the slowest 5% of frames with the rest, including main thread waits and managed allocations. Your preset and scaler stay active.");
        var key = (config.TestRounds, config.TestSeconds, plugin.Policy, config.Custom(), config.Characters, config.Distance, plugin.Scene);
        if(testsFor != key) {
            testsFor = key;
            leftOut.Clear();
            foreach(var kind in Enum.GetValues<TestOf>()) {
                var minutes = Math.Max(1, plugin.NewTest(kind, kind == TestOf.Controls ? leftOut : null).SecondsLeft / 60);
                var subject = kind == TestOf.Aftercore ? "overhead" : kind.ToString().ToLowerInvariant();
                testLabels[(int)kind] = $"Test {subject} (~{minutes:0} min)###test{kind}";
            }
        }
        if(!config.Enabled) Theme.Note("Switch Aftercore on to run tests that change game effects.");
        if(plugin.ExperimentalPhysics != null) {
            var seconds = 2 * config.TestRounds * (config.TestSeconds + AbTest.SettleSeconds);
            Row(FontAwesomeIcon.Wind, "Experimental physics", "Game vs. selected limit", () => {
                if(ImGui.Button($"Test physics (~{seconds:0} s)", new Vector2(ValueWidth, 26 * Theme.Scale))) plugin.StartPhysicsTest();
                return false;
            });
            Theme.Tip("Test physics", "Compares game physics with your limit. Both runs use game defaults for other controls. Starting another A/B test ends the experiment.");
            if(plugin.ExperimentalPhysics == Overrides.Nobody) {
                using var disabled = ImRaii.Disabled(!plugin.Shadows.Ready);
                Row(FontAwesomeIcon.Bolt, "Max FPS vs. Experimental", "Only physics changes", () => {
                    if(ImGui.Button($"Compare presets (~{seconds:0} s)", new Vector2(ValueWidth, 26 * Theme.Scale))) plugin.StartPhysicsTest(true);
                    return false;
                });
                Theme.Tip("Compare Max FPS presets", "Both runs use the same shadows and furniture settings. Experimental pauses physics for everyone. Try 8 rounds of 10 seconds with a steady camera.");
            }
        }
        using(ImRaii.Disabled(!config.Enabled || !plugin.Shadows.Ready)) {
            Start(TestOf.Presets, FontAwesomeIcon.BalanceScale, "The presets", "Which one is worth it here", "Every preset against vanilla.");
            Start(TestOf.Controls, FontAwesomeIcon.SlidersH, "Every control", "What each one saves alone", "Uses the values from the Advanced tab, switched on or not. Also measures what name plates cost.", leftOut);
            Start(TestOf.Shadows, FontAwesomeIcon.Lightbulb, "Shadow costs", "Lamp shadows and distance", "Compares vanilla, zero shadow lamps, your Advanced distance and both changes together.");
            Start(TestOf.Aftercore, FontAwesomeIcon.Bolt, "Aftercore itself", "What the plugin costs you", "Compares ordinary controls and detailed phase and allocation tracking with lightweight timing.");
        }
        Row(FontAwesomeIcon.UndoAlt, "Rounds", "More tell small gains apart", () => Theme.Slider("##rounds", ref config.TestRounds, 3, 10, usual.TestRounds, "", ValueWidth));
        Theme.Tip("Rounds", "Everything is measured once a round, in a different order each time.");
        Row(FontAwesomeIcon.Clock, "Time for each", "In every round", () => Theme.Slider("##seconds", ref config.TestSeconds, 2, 15, usual.TestSeconds, " s", ValueWidth));
        if(plugin.Results is { } results) DrawResults(results);
        DrawSaved();
    }

    // What there is to say about the last measurement, and where its report is.
    private void DrawSaved() {
        if(plugin.ResultNote.Length > 0 || plugin.SavedReport != null) ImGui.Dummy(new Vector2(0, 4 * Theme.Scale));
        if(plugin.ResultNote.Length > 0) Theme.Notice(FontAwesomeIcon.ExclamationTriangle, Theme.Warning, "About this measurement", plugin.ResultNote);
        if(plugin.SavedReport is not { } path) return;
        if(Theme.Notice(FontAwesomeIcon.Check, Theme.Good, "Report saved", Path.GetFileName(path), "Open reports folder")) plugin.ShowReport();
        Theme.Tip("Report saved", path);
    }

    private void Start(TestOf what, FontAwesomeIcon icon, string name, string about, string help, List<string>? without = null) {
        Row(icon, name, about, () => {
            if(ImGui.Button(testLabels[(int)what], new Vector2(ValueWidth, 26 * Theme.Scale))) plugin.StartTest(what);
            return false;
        });
        if(!Theme.BeginTip()) return;
        ImGui.TextUnformatted(name);
        Theme.TipBody(help);
        if(without is { Count: > 0 }) {
            ImGui.Separator();
            Theme.TipBody($"Left out, since they can't change anything here: {string.Join(", ", without)}.");
        }
        Theme.EndTip();
    }

    private static void DrawResults(VariantResult[] results) {
        Theme.Section("Results", "Compared with the first row.");
        var reloads = results.Any(r => r.Reloads > 0);
        using(var table = ImRaii.Table("results", 5, ImGuiTableFlags.BordersInnerH)) {
            if(table) {
                ImGui.TableSetupColumn("Setting", ImGuiTableColumnFlags.WidthStretch);
                foreach(var (name, width) in new[] { ("ms", 48), ("FPS", 44), ("saved", 104), ("", 110) }) ImGui.TableSetupColumn(name, ImGuiTableColumnFlags.WidthFixed, width * Theme.Scale);
                Theme.Headers("Setting", "ms", "FPS", "saved ms", "");
                foreach(var r in results) {
                    var baseline = r.Name == results[0].Name;
                    ImGui.TableNextColumn(); ImGui.Text(r.Name);
                    if(r.Reloads > 0) Theme.Tip($"{r.Reloads} observed reappearances", "A sampled character regained a draw object. A redraw or visibility change can cause this. Mod reloads are not measured.");
                    ImGui.TableNextColumn(); Theme.Right($"{r.MedianMs:0.00}");
                    if(Theme.BeginTip()) {
                        ImGui.TextUnformatted("Frame time");
                        Theme.TipBody($"Round averages of median {r.MedianMs:0.00} ms, P95 {r.P95Ms:0.00} ms and P99 {r.P99Ms:0.00} ms. FPS uses all measured frames.");
                        Theme.EndTip();
                    }
                    ImGui.TableNextColumn(); Theme.Right(r.Fps > 0 ? $"{r.Fps:0}" : "-");
                    ImGui.TableNextColumn(); Theme.Right(baseline ? string.Empty : $"{r.Saved:+0.00;-0.00;0.00} ± {r.Margin:0.00}");
                    ImGui.TableNextColumn();
                    if(baseline) RightIn("baseline", Theme.Quiet);
                    else if(r.CrowdChanged) {
                        RightIn("crowd changed", Theme.Warning);
                        Theme.Tip("Inconclusive", "The number of characters changed within a round. Repeat in a stable crowd.");
                    }
                    else if(r.Idle) {
                        RightIn("nothing to cut", Theme.Quiet);
                        Theme.Tip("Nothing to cut here", "This place had nothing it could leave out: no sun inside a house, or too few characters. It says nothing about other places.");
                    } else if(r.TailRegression) {
                        RightIn("slower peaks", Theme.Warning);
                        Theme.Tip("Mixed result", "The median fell, but P95 or P99 rose consistently across rounds.");
                    } else if(!r.Clear) {
                        RightIn("unclear", Theme.Quiet);
                        Theme.Tip("Inconclusive", "The test could not reliably distinguish a gain from a loss.");
                    } else RightIn(r.Saved > 0 ? "faster" : "slower", r.Saved > 0 ? Theme.Good : Theme.Bad);
                }
            }
        }
        if(reloads) Theme.Notice(FontAwesomeIcon.Users, Theme.Warning, "Characters reappeared during the test", "Point at a setting to see how often.");
        static void RightIn(string text, Vector4 color) {
            using(ImRaii.PushColor(ImGuiCol.Text, color)) Theme.Right(text);
        }
    }
}
