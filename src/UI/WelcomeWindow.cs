using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace Aftercore;

/// <summary>Shown once: where this helps and where it can't, and the one choice it needs.</summary>
public sealed class WelcomeWindow : Window {
    private static readonly Preset[] Offered = { Preset.Light, Preset.Balanced, Preset.Maximum };
    // The picture isn't a measurement: five parts of a frame, of which two get smaller
    private static readonly (float Before, float After)[] Bar = { (0.2f, 0.2f), (0.18f, 0.1f), (0.34f, 0.16f), (0.12f, 0.12f), (0.16f, 0.16f) };

    private static readonly (FontAwesomeIcon, string)[] Good = {
        (FontAwesomeIcon.Users, "Crowded venues, parties and cities"),
        (FontAwesomeIcon.Lightbulb, "Houses full of lamps and furniture effects"),
        (FontAwesomeIcon.Dragon, "Hunts and other scenes with many players at once"),
    };
    private static readonly (FontAwesomeIcon, string)[] Useless = {
        (FontAwesomeIcon.UserFriends, "Few characters or lamps around: there is little to cut"),
        (FontAwesomeIcon.Stopwatch, "A frame limit or VSync already holds your FPS"),
        (FontAwesomeIcon.Desktop, "The graphics card is the limit: only fewer shadows may help"),
        (FontAwesomeIcon.PuzzlePiece, "Other plugins take most of the frame"),
        (FontAwesomeIcon.ShieldAlt, "With Penumbra or a sync client, characters are left alone"),
    };
    private const float Wide = 540, High = 604, Below = 128;

    private readonly Plugin plugin;
    private double openedAt = double.NaN;
    private Preset chosen = Preset.Balanced;

    public WelcomeWindow(Plugin plugin) : base("Welcome###AftercoreWelcome", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoSavedSettings) {
        this.plugin = plugin;
        Size = new Vector2(Wide, High);
        SizeCondition = ImGuiCond.Always;
    }

    public override void OnOpen() => openedAt = double.NaN;
    public override void OnClose() {
        if(plugin.Config.WelcomeSeen) return;
        plugin.Config.WelcomeSeen = true;
        plugin.Save();
    }

    public override void PreDraw() {
        (Theme.Still, Theme.Icons) = (plugin.Still, plugin.IconFont);
        Theme.Push(nativeClose: true);
        var screen = ImGui.GetMainViewport();
        // (on a small screen the upper part scrolls, and the buttons stay in sight)
        Size = new Vector2(Wide, MathF.Min(High, screen.Size.Y / Theme.Scale - 40));
        ImGui.SetNextWindowPos(screen.Pos + screen.Size / 2, ImGuiCond.Appearing, new Vector2(0.5f));
    }
    public override void PostDraw() => Theme.Pop();

    // From 0 to 1 between two moments, slowing down towards the end
    private float Part(double from, double to) {
        if(Theme.Still) return 1;
        var t = (float)Math.Clamp((ImGui.GetTime() - openedAt - from) / (to - from), 0, 1);
        return 1 - (1 - t) * (1 - t) * (1 - t);
    }

    public override void Draw() {
        using var inside = Theme.Inside();
        if(double.IsNaN(openedAt)) openedAt = ImGui.GetTime();
        var edge = Theme.Edge * Theme.Scale;
        var room = ImGui.GetContentRegionAvail();
        // (the scrollbar goes into the window's edge, like in the main window)
        using(var upper = ImRaii.Child("about", new Vector2(room.X + edge / 2, room.Y - Below * Theme.Scale))) {
            if(upper) {
                using var column = ImRaii.Table("column", 1, ImGuiTableFlags.NoClip);
                if(column) {
                    ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, room.X);
                    ImGui.TableNextColumn();
                    DrawAbout();
                }
            }
        }
        using(Fade(1.9, 2.4)) DrawChoice();
    }

    private void DrawAbout() {
        using(Fade(0, 0.5))
        using(plugin.BigFont.Push()) ImGui.Text("Aftercore");
        using(Fade(0.15, 0.65)) Theme.Note("Takes work off the CPU in busy scenes. Your saved game settings are never changed.");
        ImGui.Dummy(new Vector2(0, 2 * Theme.Scale));
        DrawBar();
        ImGui.Dummy(new Vector2(0, 2 * Theme.Scale));
        using(Fade(1.1, 1.5)) Theme.Notice(FontAwesomeIcon.Check, Theme.Good, "Made for crowds and heavy scenes", lines: Good);
        using(Fade(1.4, 1.8)) Theme.Notice(FontAwesomeIcon.ExclamationTriangle, Theme.Warning, "It can't help everywhere",
            "Little or no gain is normal in these cases. It can cost a little, too. Use the Test tab to see what it does for you.", lines: Useless);
    }

    private ImRaii.StyleDisposable Fade(double from, double to) => ImRaii.PushStyle(ImGuiStyleVar.Alpha, MathF.Max(0.01f, Part(from, to)));

    private void DrawBar() {
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 22 * Theme.Scale);
        var at = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var (grown, cut) = (Part(0.3, 1.0), Part(1.3, 2.2));
        draw.AddRectFilled(at, at + size, Theme.U32(Theme.Raised), 4 * Theme.Scale);
        var x = at.X;
        for(var i = 0; i < Bar.Length; i++) {
            var width = size.X * grown * (Bar[i].Before + (Bar[i].After - Bar[i].Before) * cut);
            if(width > 3 * Theme.Scale) draw.AddRectFilled(new Vector2(x, at.Y), new Vector2(x + width - 2 * Theme.Scale, at.Y + size.Y), Theme.U32(Theme.Groups[i]), 4 * Theme.Scale);
            x += width;
        }
        const string free = "example gain";
        var text = ImGui.CalcTextSize(free);
        if(cut > 0 && at.X + size.X - x >= text.X + 8 * Theme.Scale)
            draw.AddText(new Vector2((x + at.X + size.X - text.X) / 2, at.Y + (size.Y - text.Y) / 2), Theme.U32(Theme.Alpha(Theme.Quiet, cut)), free);
        ImGui.Dummy(size);
    }

    private void DrawChoice() {
        Theme.Note("Choose a preset to start with. Group pose and cutscenes stay vanilla.");
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var card = new Vector2((ImGui.GetContentRegionAvail().X - 2 * gap) / 3, 62 * Theme.Scale);
        for(var i = 0; i < Offered.Length; i++) {
            if(i > 0) ImGui.SameLine();
            if(Theme.Card(Presets.Name(Offered[i]), Presets.Icon(Offered[i]), chosen == Offered[i], card)) chosen = Offered[i];
            MainWindow.PresetTip(Offered[i], plugin);
        }
        ImGui.Dummy(Vector2.Zero);
        if(Theme.Primary("Enable Aftercore", new Vector2(card.X, 30 * Theme.Scale))) {
            (plugin.Config.Enabled, plugin.Config.Usual, plugin.Config.WelcomeSeen) = (true, chosen, true);
            plugin.Save();
            plugin.Open();
            IsOpen = false;
        }
        ImGui.SameLine();
        if(ImGui.Button("Not now", new Vector2(card.X, 30 * Theme.Scale))) IsOpen = false;
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled("/aftercore opens it");
    }
}
