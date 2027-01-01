using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Xunit;
using Xunit.Abstractions;

namespace Aftercore.Tests;

/// <summary>Answers what it was told to, and nothing for everything else.</summary>
public class Stub : DispatchProxy {
    private readonly Dictionary<string, Func<object?>> answers = new();
    protected override object? Invoke(MethodInfo? method, object?[]? arguments) =>
        answers.TryGetValue(method!.Name, out var answer) ? answer() : method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null;
    public static T Of<T>(params (string, Func<object?>)[] answers) where T : class {
        var stub = Create<T, Stub>();
        foreach(var (name, answer) in answers) ((Stub)(object)stub).answers[name] = answer;
        return stub;
    }
}

/// <summary>The plugin's real windows, drawn by the real ImGui without the game: made-up numbers, no graphics card.</summary>
public sealed unsafe class Stage : IDisposable {
    private sealed class Pop : IDisposable { public void Dispose() => ImGui.PopFont(); }

    private readonly ImGuiContextPtr context;
    private readonly byte* memory = (byte*)NativeMemory.AllocZeroed(256);
    private readonly Vector2 size;
    public readonly Plugin Plugin = (Plugin)RuntimeHelpers.GetUninitializedObject(typeof(Plugin));
    public readonly Configuration Config = new() { WelcomeSeen = true, Enabled = true };
    public readonly MainWindow Main;
    public readonly WelcomeWindow Welcome;
    public readonly Scaler Scaler = new();
    public readonly Profiler Profiler = Blank<Profiler>();
    public readonly CrowdControl Crowd = Blank<CrowdControl>();
    public readonly ShadowControl Shadows = Blank<ShadowControl>();
    public Vector2 Mouse = new(-1000);
    public bool Down, Still;

    private static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    public static void Set(object target, string name, object? value) {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        (target.GetType().GetField($"<{name}>k__BackingField", all) ?? target.GetType().GetField(name, all) ?? throw new MissingFieldException(name)).SetValue(target, value);
    }

    private static object? Hidden(object target, string name) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);

    public Stage(float width = 540, float height = 1000, float scale = 1) {
        size = new Vector2(width, height);
        context = ImGui.CreateContext();
        ImGui.SetCurrentContext(context);
        ImGui.GetStyle().WindowMenuButtonPosition = ImGuiDir.Right;
        var io = ImGui.GetIO();
        (io.DisplaySize, io.DeltaTime, io.FontGlobalScale) = (size, 1 / 60f, scale);
        io.Handle->IniFilename = null;
        io.Fonts.TexDesiredWidth = 4096;
        var font = Directory.GetDirectories(Environment.ExpandEnvironmentVariables(@"%APPDATA%\XIVLauncher\dalamudAssets")).Select(d => Path.Combine(d, "UIRes", "NotoSansCJKjp-Medium.otf")).First(File.Exists);
        var range = stackalloc ushort[] { 0x20, 0x24F, 0x2000, 0x206F, 0 };
        io.Fonts.AddFontFromFileTTF(font, 17 * scale, null, range).Scale = 1 / scale;
        var big = io.Fonts.AddFontFromFileTTF(font, 38 * scale, null, range);
        big.Scale = 1 / scale;
        var glyphs = stackalloc ushort[] { 0xE000, 0xF8FF, 0 };
        var icons = io.Fonts.AddFontFromFileTTF(Path.Combine(Path.GetDirectoryName(font)!, "FontAwesome710FreeSolid.otf"), 17 * scale, null, glyphs);
        io.Fonts.Build();

        Set(Crowd, "Shown", 71); Set(Crowd, "Total", 148); Set(Crowd, "Living", 23);
        *(int*)(memory + 0x1C) = 2; *(int*)(memory + 0x20) = 2; *(float*)(memory + 0x34) = 160;
        Set(Shadows, "manager", Pointer.Box(memory, typeof(ShadowControl).GetField("manager", BindingFlags.Instance | BindingFlags.NonPublic)!.FieldType));
        Set(Shadows, "SceneLimits", new Overrides(Distance: 160, Lights: 2));
        var hookType = typeof(Profiler).GetField("phaseHook", BindingFlags.Instance | BindingFlags.NonPublic)!.FieldType;
        var hook = RuntimeHelpers.GetUninitializedObject(hookType.Assembly.GetTypes().First(t => t is { IsGenericTypeDefinition: true, IsAbstract: false, BaseType.IsGenericType: true }
            && t.BaseType.GetGenericTypeDefinition() == hookType.GetGenericTypeDefinition()).MakeGenericType(hookType.GetGenericArguments()));
        GC.SuppressFinalize(hook);
        Set(Profiler, "phaseHook", hook);
        var random = new Random(4);
        Set(Profiler, "Graph", Enumerable.Range(0, 240).Select(i => 11.2f + random.NextSingle() * 1.6f + (i < 90 ? 3 - i / 45f : 0) + (i % 71 == 5 ? 9 : 0)).ToArray());
        var parts = new float[Breakdown.Count * 2];
        for(var i = 0; i < Breakdown.Count; i++) parts[i] = 0.02f + i * 7 % 11 * 0.011f;
        (parts[16], parts[Breakdown.Between], parts[Breakdown.Present], parts[Breakdown.MainView], parts[30], parts[Breakdown.Bones], parts[25], parts[37]) = (2.1f, 1.3f, 2.9f, 1.2f, 1.6f, 1.1f, 1.1f, 1.6f);
        (parts[Breakdown.Count + Breakdown.Present], parts[Breakdown.Count + 16]) = (0.9f, 0.3f);
        Numbers(parts);

        foreach(var (name, value) in new (string, object)[] { ("Config", Config), ("Crowd", Crowd), ("Shadows", Shadows), ("Profiler", Profiler), ("Scaler", Scaler), ("ResultNote", ""), ("skipped", new List<string>()),
            ("Live", new LiveFrameTiming()), ("UpdateCost", new Cost()), ("DrawCost", new Cost()), ("Active", (Preset.Balanced, Place.Usual)),
            ("plugin", Stub.Of<IDalamudPluginInterface>(("GetPluginConfigDirectory", () => @"C:\Example\pluginConfigs\Aftercore"), ("get_UiBuilder", () => Stub.Of<IUiBuilder>(("get_ShouldUseReducedMotion", () => Still), ("get_FontIcon", () => icons))))) }) Set(Plugin, name, value);
        Plugin.UpdateCost.Add(0.6);
        for(var i = 0; i < 1200; i++) Plugin.Live.Add(i == 25 ? 25 : 1000 / 85.4);
        Plugin.DrawCost.Add(6);
        var handle = Stub.Of<IFontHandle>(("Push", () => { ImGui.PushFont(big); return new Pop(); }), ("get_Available", () => true));
        Main = new MainWindow(Plugin, Stub.Of<IFontAtlas>(("NewDelegateFontHandle", () => handle))) { IsOpen = true };
        Welcome = new WelcomeWindow(Plugin);
        Set(Plugin, "window", Main);
        Set(Plugin, "welcome", Welcome);
    }

    /// <summary>Left edges in the title: Dalamud's menu button, the arrow (or none) and the X.</summary>
    public (float Menu, float Arrow, float Close) Buttons;
    public int MenuClicks { get; private set; }

    // The same as WindowHost.DrawTitleBarButtons in Dalamud 15.0.5
    private void DrawMenuButton(Window window) {
        var (style, tall, title) = (ImGui.GetStyle(), ImGui.GetFontSize(), context.Handle->CurrentWindow->TitleBarRect());
        var native = (window.ShowCloseButton ? 1 : 0) +
            (!window.Flags.HasFlag(ImGuiWindowFlags.NoCollapse) && style.WindowMenuButtonPosition == ImGuiDir.Right ? 1 : 0);
        var step = tall + style.ItemInnerSpacing.X;
        var left = title.Max.X - (native == 0 ? style.FramePadding.X : native * step) - tall;
        var close = title.Max.X - style.FramePadding.X - tall;
        var (menu, arrow) = (float.NaN, float.NaN);
        ImGui.PushClipRect(title.Min, title.Max, false);
        // (exactly like Dalamud: its menu button has the lowest number, and the subtraction can overflow)
        var menuButton = new TitleBarButton { Icon = FontAwesomeIcon.Bars, IconOffset = new(2.5f, 1), Priority = int.MinValue, Click = _ => MenuClicks++ };
        var buttons = window.TitleBarButtons.Append(menuButton).ToList();
        buttons.Sort(static (a, b) => unchecked(b.Priority - a.Priority));
        foreach(var button in buttons) {
            if(button == menuButton) menu = left;
            else if(button.Icon == FontAwesomeIcon.Times) close = left;
            else arrow = left;
            var at = new Vector2(left, title.Min.Y + style.FramePadding.Y);
            var rect = new ImRect(at, at + new Vector2(tall));
            if(Pressed(rect, $"##{button.Priority}")) button.Click?.Invoke(ImGuiMouseButton.Left);
            ImGui.GetWindowDrawList().AddText(Theme.Icons, tall * 0.8f, at + button.IconOffset * ImGui.GetIO().FontGlobalScale, ImGui.GetColorU32(ImGuiCol.Text), button.Icon.ToIconString());
            left -= step;
        }
        Buttons = (menu, arrow, close);
        ImGui.PopClipRect();

        static bool Pressed(ImRect rect, string name) {
            var id = ImGui.GetID(name);
            ImGuiP.ItemAdd(rect, id, null, ImGuiItemFlags.None);
            bool hovered, held;
            var pressed = ImGuiP.ButtonBehavior(rect, id, &hovered, &held, ImGuiButtonFlags.None);
            if(hovered || held) ImGui.GetWindowDrawList().AddCircleFilled((rect.Min + rect.Max) / 2 - new Vector2(0, 0.5f),
                ImGui.GetFontSize() / 2 + 1, ImGui.GetColorU32(held && hovered ? ImGuiCol.ButtonActive : hovered ? ImGuiCol.ButtonHovered : ImGuiCol.Button));
            return pressed;
        }
    }

    public bool Collapsed { get; private set; }

    public bool TooltipVisible {
        get {
            for(var i = 0; i < context.Handle->Windows.Size; i++) {
                var window = context.Handle->Windows[i].Handle;
                if(window->Active != 0 && (window->Flags & ImGuiWindowFlags.Tooltip) != 0) return true;
            }
            return false;
        }
    }

    /// <summary>What scrolls below the header.</summary>
    public ImGuiWindow* Body {
        get {
            for(var i = 0; i < context.Handle->Windows.Size; i++) {
                var one = context.Handle->Windows[i].Handle;
                if(one->WasActive != 0 && (one->Flags & ImGuiWindowFlags.ChildWindow) != 0) return one;
            }
            throw new InvalidOperationException("Nothing is drawn.");
        }
    }

    public void Numbers(float[]? parts) {
        Set(Profiler, "Recent", new Summary(400, 11.6f, 19.8f, 85.4f, 0.93f, 3, 2, 1, 0, parts));
        Set(Profiler, "Summed", Profiler.Summed + 1);
    }

    public void Draw(Window window, int frames = 1) {
        var io = ImGui.GetIO();
        for(var i = 0; i < frames; i++) {
            io.MousePos = Mouse;
            io.MouseDown[0] = Down;
            ImGui.NewFrame();
            var menuPosition = ImGui.GetStyle().WindowMenuButtonPosition;
            window.PreDraw();
            ImGui.SetNextWindowPos(window == Main ? Vector2.Zero : new Vector2(20));
            ImGui.SetNextWindowSize(window.SizeCondition == ImGuiCond.Always ? window.Size!.Value * io.FontGlobalScale : size);
            var open = true;
            var flags = window.Flags | ImGuiWindowFlags.NoSavedSettings;
            if(window.ShowCloseButton ? ImGui.Begin(window.WindowName, ref open, flags) : ImGui.Begin(window.WindowName, flags))
                window.Draw();
            DrawMenuButton(window);
            Collapsed = ImGui.IsWindowCollapsed();
            ImGui.End();
            window.PostDraw();
            Assert.Equal(menuPosition, ImGui.GetStyle().WindowMenuButtonPosition);
            // (what's left on a stack here would break every other plugin's windows)
            Assert.Equal((0, 0, 1), (context.Handle->ColorStack.Size, context.Handle->StyleVarStack.Size, context.Handle->CurrentWindowStack.Size));
            ImGui.Render();
        }
    }

    public void Open(string page) {
        Set(Main, "page", Array.IndexOf(new[] { "Home", "Advanced", "Stats", "Test" }, page));
        Draw(Main, 60);
    }

    public float Height => Main.Size!.Value.Y;

    public void Click(Vector2 at, Window window) {
        Mouse = at;
        Draw(window);
        Down = true;
        Draw(window);
        Down = false;
        Draw(window);
        Mouse = new(-1000);
        Draw(window, 2);
    }

    /// <summary>Saves what was drawn last, only when asked for by AFTERCORE_SHOTS.</summary>
    public void Shot(string name) {
        if(Environment.GetEnvironmentVariable("AFTERCORE_SHOTS") is { Length: > 0 } folder) Picture.Save(Path.Combine(folder, name + ".png"), (int)size.X, (int)size.Y);
    }

    public void Dispose() {
        ImGui.DestroyContext(context);
        NativeMemory.Free(memory);
    }
}

public class WindowTests(ITestOutputHelper output) {
    private static readonly string[] Tabs = { "Home", "Advanced", "Stats", "Test" };

    [Theory]
    [InlineData(540, 1000, 1)]
    [InlineData(540, 480, 1)]
    [InlineData(810, 1400, 1.5)]
    public void Every_tab_draws(float width, float height, float scale) {
        using var stage = new Stage(width, height, scale);
        foreach(var tab in Tabs) {
            stage.Open(tab);
            stage.Shot($"{tab}_{height}");
        }
    }

    public static TheoryData<string> States => new() { "off", "updated", "settings", "crowd", "gpose", "cutscene", "broken", "full", "testing", "results", "cutting", "protected", "capture" };

    [Theory]
    [MemberData(nameof(States))]
    public void Every_state_draws(string state) {
        using var stage = new Stage();
        var config = stage.Config;
        switch(state) {
            case "capture": stage.Plugin.StartCapture(); break;
            case "protected":
                Stage.Set(stage.Plugin, "Policy", new CharacterPolicy("LightlessSync", false, true));
                config.UseVisible = config.UsePhysics = config.UseCharacters = config.Scale = true;
                config.Characters = CharacterShadows.NearOnly;
                break;
            case "off": config.Enabled = false; break;
            case "updated": config.Enabled = false; Stage.Set(stage.Plugin, "Updated", true); break;
            case "settings": Stage.Set(stage.Plugin, "SettingsOpen", true); break;
            case "crowd": Stage.Set(stage.Plugin, "Active", (Preset.Maximum, Place.Crowd)); Stage.Set(stage.Crowd, "Living", 64); break;
            case "gpose": Stage.Set(stage.Plugin, "Active", (Preset.Vanilla, Place.Pose)); config.Scale = true; break;
            case "cutscene": Stage.Set(stage.Plugin, "Active", (Preset.Light, Place.Cutscene)); config.CutscenePreset = Preset.Light; break;
            case "broken":
                Stage.Set(stage.Crowd, "PhysicsProblem", "Not found in this game version.");
                Stage.Set(stage.Shadows, "Problem", "Not found in this game version.");
                Stage.Set(stage.Profiler, "phaseHook", null);
                stage.Numbers(null);
                break;
            case "testing": stage.Plugin.StartTest(TestOf.Presets); break;
            case "results":
                VariantResult R(string name, float ms, float saved, float margin, float acted = 1) => new(name, ms, ms * 1.5f, 0.9f, 3, saved, margin, null, acted) { Fps = 1000 / ms };
                Stage.Set(stage.Plugin, "Results", new[] { R("Vanilla", 14.05f, 0, 0), R("Cascades 1", 14.04f, 0, 0.5f, 0), R("Shadow lamps 0", 12.34f, 1.7f, 0.4f), R("No character shadows", 13.82f, 0.22f, 0.9f), R("No physics", 13.1f, 0.95f, 0.2f), R("At most 60 characters", 14.26f, -0.21f, 0.6f, 0) });
                Stage.Set(stage.Plugin, "SavedReport", @"C:\Example\pluginConfigs\Aftercore\reports\test_20261229_232543.txt");
                break;
            case "full":
                config.CopyToCustom(Presets.Of(Preset.Maximum, config));
                (config.UseVisible, config.Physics, config.Characters, config.Scale) = (true, PhysicsFor.NearMe, CharacterShadows.NearOnly, true);
                Stage.Set(stage.Main, "allParts", true);
                break;
            case "cutting":
                (config.Usual, config.Scale, config.UseLights, config.UseCharacters, config.Characters) = (Preset.Custom, true, true, true, CharacterShadows.NearOnly);
                Stage.Set(stage.Scaler, "Physics", true); Stage.Set(stage.Scaler, "ActiveShadows", ShadowStep.Both); Stage.Set(stage.Scaler, "Characters", 71);
                break;
        }
        foreach(var tab in Tabs) {
            stage.Open(tab);
            stage.Shot($"{state}_{tab}");
        }
    }

    [Fact]
    public void Tooltips_draw_wherever_the_mouse_is() {
        using var stage = new Stage();
        foreach(var tab in Tabs) {
            stage.Open(tab);
            for(var y = 5; y < 960; y += 13)
                for(var x = 10; x < 540; x += 45) {
                    stage.Mouse = new(x, y);
                    stage.Draw(stage.Main);
                }
        }
        foreach(var (page, name, at) in new[] { ("Home", "card", new Vector2(390, 230)), ("Home", "busy", new Vector2(480, 92)), ("Home", "place", new Vector2(80, 504)), ("Stats", "waiting", new Vector2(420, 275)), ("Advanced", "row", new Vector2(100, 290)) }) {
            stage.Open(page);
            stage.Mouse = at;
            stage.Draw(stage.Main, 2);
            stage.Shot($"tip_{name}");
            stage.Mouse = new(-1000);
        }
    }

    // It once changed the preset of another place, and looked broken
    [Theory]
    [InlineData(Place.Usual)]
    [InlineData(Place.House)]
    [InlineData(Place.Crowd)]
    [InlineData(Place.Duty)]
    [InlineData(Place.Pose)]
    [InlineData(Place.Cutscene)]
    public void Clicking_a_card_changes_the_place_youre_in(Place place) {
        using var stage = new Stage();
        stage.Config.Enabled = false;
        Places.Give(stage.Config, place, Preset.Maximum);
        Stage.Set(stage.Plugin, "Active", (Preset.Maximum, place));
        stage.Open("Home");
        var others = Enum.GetValues<Place>().Where(p => p != place).Select(p => Places.Own(stage.Config, p)).ToArray();
        // (the second of the five cards: Light)
        stage.Click(new Vector2(170, 255), stage.Main);
        Assert.Equal((Preset.Light, place), stage.Plugin.Active);
        Assert.Equal(Preset.Light, Places.Own(stage.Config, place));
        Assert.True(stage.Config.Enabled);
        Assert.Equal(others, Enum.GetValues<Place>().Where(p => p != place).Select(p => Places.Own(stage.Config, p)));
    }

    [Fact]
    public void The_advanced_tab_can_be_put_to_use_where_you_are() {
        using var stage = new Stage();
        stage.Config.HousePreset = Preset.Maximum;
        Stage.Set(stage.Plugin, "Active", (Preset.Maximum, Place.House));
        stage.Open("Advanced");
        stage.Click(new Vector2(430, 228), stage.Main);
        Assert.Equal(Preset.Custom, stage.Config.HousePreset);
        Assert.Equal((Preset.Custom, Place.House), stage.Plugin.Active);
        stage.Draw(stage.Main, 30);
        stage.Shot("in_use");
    }

    [Fact]
    public void Only_stats_requests_a_full_breakdown() {
        using var stage = new Stage();
        foreach(var tab in Tabs) {
            stage.Open(tab);
            Assert.Equal(tab == "Stats" ? Detail.Parts : Detail.Header, stage.Main.Measurement);
        }
    }

    [Fact]
    public void The_window_is_as_high_as_whats_in_it() {
        using var stage = new Stage(540, 1200);
        stage.Open("Test");
        var few = stage.Height;
        stage.Open("Advanced");
        var closed = stage.Height;
        (stage.Config.UsePhysics, stage.Config.UseCharacters, stage.Config.Characters, stage.Config.Scale) = (true, true, CharacterShadows.NearOnly, true);
        stage.Draw(stage.Main, 60);
        Assert.True(few < closed && closed + 100 < stage.Height, $"{few}, {closed}, {stage.Height}");
        output.WriteLine($"Test {few}, Advanced {closed}, with everything open {stage.Height}");
        // (and it gets there step by step)
        stage.Config.Scale = false;
        var before = stage.Height;
        stage.Draw(stage.Main, 3);
        Assert.InRange(stage.Height, before - 140, before - 5);
    }

    [Fact]
    public void The_window_never_leaves_the_screen() {
        using var stage = new Stage(540, 500);
        foreach(var tab in Tabs) {
            stage.Open(tab);
            Assert.True(stage.Height <= 500, $"{tab}: {stage.Height}");
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    public void Title_buttons_leave_fifteen_logical_pixels_between_hit_areas(float scale) {
        using var stage = new Stage(540 * scale, 1000 * scale, scale);
        stage.Draw(stage.Main, 2);
        var (menu, arrow, close) = stage.Buttons;
        // (above -1 the difference to Dalamud's menu button doesn't fit into an int, and the menu takes the place of the X)
        Assert.All(stage.Main.TitleBarButtons, b => Assert.True(b.Priority <= -1));
        Assert.True(menu < arrow && arrow < close);
        Assert.Equal(32 * scale, close - arrow, 0.01f);
        Assert.Equal(32 * scale, arrow - menu, 0.01f);
        Assert.Equal(505 * scale, close, 0.01f);
        stage.Draw(stage.Welcome, 2);
        Assert.Equal(32 * scale, stage.Buttons.Close - stage.Buttons.Menu, 0.01f);
        ImGui.GetStyle().WindowMenuButtonPosition = ImGuiDir.Left;
        stage.Draw(stage.Main, 2);
        Assert.Equal(32 * scale, stage.Buttons.Close - stage.Buttons.Menu, 0.01f);
        Assert.True(stage.Main.ShowCloseButton);
        Assert.Empty(stage.Main.TitleBarButtons);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    public void Header_buttons_toggle_fold_and_close_only_inside_their_own_bounds(float scale) {
        using var stage = new Stage(540 * scale, 1000 * scale, scale);
        stage.Open("Home");
        var (menu, arrow, close) = stage.Buttons;
        void Click(float x) => stage.Click(new Vector2(x, 13 * scale), stage.Main);
        foreach(var x in new[] { 18, 24, 30 }) {
            Click(menu + x * scale);
            Click(arrow + x * scale);
            Assert.False(stage.Collapsed);
            Assert.True(stage.Main.IsOpen);
        }
        Assert.Equal(0, stage.MenuClicks);
        Click(menu + 8 * scale);
        Assert.Equal(1, stage.MenuClicks);
        Assert.True(stage.Main.IsOpen);
        Assert.False(stage.Collapsed);
        Click(arrow + 8 * scale);
        stage.Draw(stage.Main, 4);
        Assert.True(stage.Collapsed);
        stage.Shot($"folded_{scale * 100:0}");
        Click(arrow + 8 * scale);
        stage.Draw(stage.Main, 4);
        Assert.False(stage.Collapsed);
        Click(close + 8 * scale);
        Assert.False(stage.Main.IsOpen);
        Assert.Equal(1, stage.MenuClicks);
    }

    [Fact]
    public unsafe void What_doesnt_fit_can_be_scrolled_to() {
        using var stage = new Stage(540, 500);
        stage.Open("Advanced");
        stage.Mouse = new Vector2(100, 400);
        stage.Draw(stage.Main, 2);
        var body = stage.Body;
        Assert.True(body->ScrollbarY != 0, $"no scrollbar: size {body->Size}, content {body->ContentSize}, flags {body->Flags}, max {body->ScrollMax}");
        // (it once was there, but in the part of the edge that ImGui cuts off)
        Assert.Equal(body->Pos.X + body->Size.X, body->OuterRectClipped.Max.X);
        ImGui.GetIO().MouseWheel = -100;
        stage.Draw(stage.Main, 10);
        Assert.True(body->Scroll.Y > 300 && body->Scroll.Y == body->ScrollMax.Y, $"{body->Scroll.Y} of {body->ScrollMax.Y}");
        stage.Shot("scrolled");
    }

    [Fact]
    public void Reset_has_to_be_held() {
        using var stage = new Stage();
        stage.Config.CopyToCustom(Presets.Of(Preset.Maximum, stage.Config));
        stage.Config.HousePreset = Preset.Light;
        stage.Config.AlwaysProtectCharacters = true;
        stage.Open("Advanced");
        stage.Mouse = new Vector2(430, 181);
        stage.Draw(stage.Main);
        stage.Down = true;
        stage.Draw(stage.Main, 20);
        stage.Shot("holding");
        stage.Down = false;
        stage.Draw(stage.Main, 2);
        Assert.True(stage.Config.UseLights);
        stage.Down = true;
        stage.Draw(stage.Main, 60);
        stage.Down = false;
        stage.Draw(stage.Main, 2);
        Assert.False(stage.Config.UseLights);
        Assert.True(stage.Config.AlwaysProtectCharacters);
        Assert.Equal(Preset.Light, stage.Config.HousePreset);
        stage.Shot("reset");
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(240)]
    public void Motion_is_the_same_at_any_frame_rate(int fps) {
        var (off, speed, far) = (-1f, 0f, 0f);
        for(var i = 0; i < fps / 10; i++) (off, speed) = Theme.Swing(off, speed, 1f / fps);
        Assert.Equal(Theme.Swing(-1, 0, 0.1f).Off, off, 0.001f);
        for(var i = 0; i < fps; i++) far = MathF.Max(far, ((off, speed) = Theme.Swing(off, speed, 1f / fps)).off);
        Assert.InRange(far, 0.005f, 0.05f);
        Assert.Equal(0, off, 0.001f);
    }

    [Fact]
    public void The_welcome_plays_and_starts_the_chosen_preset() {
        using var stage = new Stage(580, 700);
        (stage.Config.Enabled, stage.Config.WelcomeSeen) = (false, false);
        stage.Main.IsOpen = false;
        stage.Welcome.IsOpen = true;
        for(var i = 0; i <= 160; i++) {
            stage.Draw(stage.Welcome);
            if(i is 20 or 60 or 105 or 160) stage.Shot($"welcome_{i:000}");
        }
        Assert.False(stage.Config.Enabled);
        // (the card in the middle of the three is Balanced, chosen already; the last is Max FPS)
        stage.Click(new Vector2(460, 542), stage.Welcome);
        stage.Shot("welcome_chosen");
        stage.Click(new Vector2(110, 600), stage.Welcome);
        Assert.True(stage.Config is { Enabled: true, WelcomeSeen: true, Usual: Preset.Maximum });
        Assert.True(stage.Main.IsOpen);
        Assert.False(stage.Welcome.IsOpen);
    }

    [Fact]
    public void Reduced_motion_shows_the_welcome_at_once() {
        using var stage = new Stage(580, 700) { Still = true };
        stage.Draw(stage.Welcome, 2);
        stage.Shot("welcome_still");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    public unsafe void The_introduction_scrolls_on_a_small_screen_and_keeps_its_buttons(float scale) {
        using var stage = new Stage(580 * scale, 480 * scale, scale) { Still = true };
        stage.Welcome.IsOpen = true;
        stage.Draw(stage.Welcome, 2);
        stage.Mouse = new Vector2(200, 200) * scale;
        stage.Draw(stage.Welcome, 2);
        var body = stage.Body;
        Assert.True(body->ScrollMax.Y > 50);
        ImGui.GetIO().MouseWheel = -100;
        stage.Draw(stage.Welcome, 10);
        Assert.InRange(body->Scroll.Y, body->ScrollMax.Y - 1, body->ScrollMax.Y);
        stage.Shot($"welcome_short_{scale * 100:0}");
        var bottom = 20 + stage.Welcome.Size!.Value.Y * scale;
        Assert.True(bottom <= 480 * scale);
        stage.Click(new Vector2(110 * scale, bottom - 24 * scale), stage.Welcome);
        Assert.True(stage.Config.Enabled);
    }

    [Theory]
    [InlineData("vanilla")]
    [InlineData("target")]
    [InlineData("render")]
    [InlineData("version")]
    [InlineData("left out")]
    public void Scaling_says_when_it_cant_help(string why) {
        using var stage = new Stage(540, 1400) { Still = true };
        stage.Config.Scale = true;
        if(why == "vanilla") Stage.Set(stage.Plugin, "Active", (Preset.Vanilla, Place.Usual));
        if(why == "target") Stage.Set(stage.Scaler, "Exhausted", true);
        if(why == "render") Stage.Set(stage.Scaler, "RenderBound", true);
        if(why == "version") Stage.Set(stage.Plugin, "VersionUnknown", true);
        if(why == "left out") Stage.Set(stage.Shadows, "SceneLimits", new Overrides(Distance: 0, Lights: 0, Characters: CharacterShadows.Nobody));
        foreach(var tab in Tabs) {
            stage.Open(tab);
            stage.Shot($"why_{why}_{tab}");
        }
        if(why == "left out") {
            stage.Mouse = new(80, 339);
            stage.Draw(stage.Main, 2);
            Assert.True(stage.TooltipVisible);
            stage.Shot("why_left out_tip");
            stage.Plugin.StartTest(TestOf.Shadows);
            Assert.Null(stage.Plugin.Test);
            Assert.Contains("nothing to compare", stage.Plugin.ResultNote);
            stage.Open("Test");
            stage.Shot("why_nothing");
        }
        if(why != "vanilla") return;
        stage.Open("Advanced");
        stage.Click(new Vector2(435, 825), stage.Main);
        Assert.Equal((Preset.Balanced, Place.Usual), stage.Plugin.Active);
    }

    // Generous against a slow moment of this PC, but far below anything that could be felt
    [Fact]
    public void Reports_only_acknowledge_written_files_and_keep_the_measurement_note() {
        using var stage = new Stage();
        var root = Directory.CreateTempSubdirectory("AftercoreTest-");
        try {
            var folder = root.FullName;
            Stage.Set(stage.Plugin, "plugin", Stub.Of<IDalamudPluginInterface>(("GetPluginConfigDirectory", () => folder)));
            Stage.Set(stage.Plugin, "client", Stub.Of<IClientState>());
            Stage.Set(stage.Plugin, "objects", Stub.Of<IObjectTable>(("get_PlayerObjects", () => Array.Empty<Dalamud.Game.ClientState.Objects.Types.IBattleChara>())));
            Stage.Set(stage.Plugin, "log", Stub.Of<IPluginLog>());
            stage.Plugin.SaveReport("test", _ => "sample");
            Assert.True(File.Exists(stage.Plugin.SavedReport), stage.Plugin.ResultNote);
            Assert.Equal("sample", File.ReadAllText(stage.Plugin.SavedReport));
            folder = stage.Plugin.SavedReport;
            Stage.Set(stage.Plugin, "ResultNote", "Low activity.");
            stage.Plugin.SaveReport("test", _ => "blocked");
            Assert.Null(stage.Plugin.SavedReport);
            Assert.Contains("Low activity.", stage.Plugin.ResultNote);
            Assert.Contains("could not be saved", stage.Plugin.ResultNote);
            Stage.Set(stage.Plugin, "SavedReport", folder);
            stage.Plugin.StartCapture();
            Assert.Null(stage.Plugin.SavedReport);
            Assert.Empty(stage.Plugin.ResultNote);
        } finally {
            root.Delete(true);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    public void Header_and_test_states_at_venue_load(float scale) {
        using var stage = new Stage(540 * scale, 500 * scale, scale) { Still = true };
        stage.Draw(stage.Welcome, 2);
        stage.Shot($"intro_{scale * 100:0}");
        stage.Plugin.Live.Reset();
        Stage.Set(stage.Profiler, "Recent", default(Summary));
        Stage.Set(stage.Profiler, "Summed", stage.Profiler.Summed + 1);
        stage.Open("Home");
        stage.Shot($"missing_{scale * 100:0}");
        for(var i = 0; i < 1000; i++) stage.Plugin.Live.Add(i == 0 ? 313 : 245.25);
        Stage.Set(stage.Profiler, "Recent", new Summary(20, 245.25f, 271.33f, 4.08f, 0.24f, 23.88f, 3.5f, 7.1f, 0, null));
        Stage.Set(stage.Profiler, "Summed", stage.Profiler.Summed + 1);
        stage.Mouse = new(stage.Buttons.Arrow + 8 * scale, 13 * scale);
        stage.Draw(stage.Main, 2);
        stage.Shot($"venue_{scale * 100:0}");
        stage.Mouse = new(-1000);
        stage.Config.TestRounds = 10;
        stage.Config.TestSeconds = 15;
        stage.Open("Test");
        stage.Shot($"long_{scale * 100:0}");
        stage.Click(new Vector2(430, 379) * scale, stage.Main);
        Assert.NotNull(stage.Plugin.Test);
        stage.Plugin.StopTest();
        stage.Plugin.StartTest(TestOf.Shadows);
        var test = stage.Plugin.Test!;
        test.Add(0, default, true);
        var duration = test.SecondsLeft;
        test.Add(1, default, true);
        Assert.Equal(duration - 1, test.SecondsLeft);
        Assert.True(test.Progress > 0);
        test.Add(2, default, false);
        Assert.Equal(duration, test.SecondsLeft);
        Assert.Equal(0, test.Progress);
        stage.Plugin.StopTest();
        Assert.Null(stage.Plugin.Test);
    }

    [Fact]
    public void Global_shadow_trial_is_independent_of_protected_physics() {
        using var stage = new Stage(540, 1300) { Still = true };
        Stage.Set(stage.Plugin, "Policy", new CharacterPolicy("Penumbra", false, true));
        stage.Config.Scale = true;
        stage.Open("Advanced");
        stage.Shot("scaling_idle");
        Assert.False(stage.Config.ScaleGlobalShadows);
        stage.Click(new(504, 939), stage.Main);
        Assert.True(stage.Config.ScaleGlobalShadows);
        Assert.True(stage.Config.ScalePhysics);
        var settings = new ScalerSettings(12, false, ShadowStep.Global, false, 30);
        for(var i = 0; i < 180; i++) stage.Scaler.Add(i / 60d, 25, true, settings, 100, 100);
        Assert.Equal(ShadowStep.Global, stage.Scaler.PendingShadow);
        stage.Draw(stage.Main, 2);
        stage.Shot("scaling_pending");
        stage.Click(new(504, 939), stage.Main);
        Assert.False(stage.Config.ScaleGlobalShadows);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    public void Scaling_is_reachable_in_short_viewports(float scale) {
        using var stage = new Stage(540 * scale, 480 * scale, scale) { Still = true };
        Stage.Set(stage.Plugin, "Policy", new CharacterPolicy("Penumbra", false, true));
        stage.Config.Scale = stage.Config.ScaleGlobalShadows = true;
        stage.Open("Advanced");
        stage.Mouse = new Vector2(90, 350) * scale;
        stage.Draw(stage.Main, 2);
        ImGui.GetIO().MouseWheel = -100;
        stage.Draw(stage.Main, 10);
        stage.Shot($"scaling_short_{scale * 100:0}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    public void All_header_metrics_explain_their_units_and_warmup(float scale) {
        using var stage = new Stage(540 * scale, 480 * scale, scale) { Still = true };
        stage.Open("Home");
        foreach(var (name, x, y) in new[] { ("fps", 50, 56), ("time", 213, 66), ("median", 70, 91), ("p99", 170, 91),
            ("low", 289, 91), ("thread", 462, 91), ("warmup", 289, 91) }) {
            if(name == "warmup") stage.Plugin.Live.Reset();
            stage.Mouse = new Vector2(x, y) * scale;
            stage.Draw(stage.Main, 4);
            Assert.True(stage.TooltipVisible, name);
            stage.Shot($"metric_{name}_{scale * 100:0}");
            stage.Mouse = new(-1000);
            stage.Draw(stage.Main, 2);
            Assert.False(stage.TooltipVisible);
        }
    }

    [Fact]
    public void Venue_results_survive_a_write_error() {
        using var stage = new Stage();
        Stage.Set(stage.Plugin, "Results", new VariantResult[] {
            new("Vanilla", 245.25f, 271.33f, 0.24f, 23.88f, 0, 0, null) { Fps = 4 },
            new("Max FPS", 40.39f, 50.92f, 0.93f, 8.31f, 204.85f, 27.18f, null) { Fps = 24 }
        });
        Stage.Set(stage.Plugin, "ResultNote", "Report could not be saved. See /xllog for details.");
        stage.Open("Test");
        stage.Shot("venue_failed");
    }

    [Fact]
    public void The_window_is_cheap() {
        using var stage = new Stage();
        foreach(var tab in Tabs) {
            stage.Open(tab);
            stage.Draw(stage.Main, 300);
            var times = new double[400];
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            for(var i = 0; i < times.Length; i++) {
                if(i % 30 == 0) stage.Numbers(stage.Profiler.Recent.Parts);
                var start = Stopwatch.GetTimestamp();
                stage.Draw(stage.Main);
                times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            bytes = (GC.GetAllocatedBytesForCurrentThread() - bytes) / times.Length;
            Array.Sort(times);
            output.WriteLine($"{tab}: {times[200]:0.000} ms a frame, slowest 1% {times[396]:0.000} ms, {bytes / 1024.0:0.0} KB garbage, all of ImGui's own frame included");
            Assert.True(times[200] < 0.4, $"{tab}: {times[200]:0.000} ms");
            Assert.True(bytes < 12 * 1024, $"{tab}: {bytes} bytes a frame");
        }
    }
}
