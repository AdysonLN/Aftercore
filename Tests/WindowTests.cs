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
    internal readonly PluginWatch Watch = Blank<PluginWatch>();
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

        Set(Watch, "Times", Times);
        Watch.Show(Others, Hooked(["PoseTool", "StudioTool"], ["BodyTool", "EmoteTool"], ["StudioTool"]), [("ModTool", 41), ("EmoteTool", 23), ("OutfitTool", 12), ("StudioTool", 9), ("PoseTool", 4), ("MapTool", 3), ("ChatTool", 1)]);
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
        (parts[Breakdown.GameLogic], parts[Breakdown.Between], parts[Breakdown.Present], parts[Breakdown.MainView], parts[Breakdown.Drawing], parts[Breakdown.Bones], parts[Breakdown.Physics], parts[Breakdown.HudUpdate]) = (2.1f, 1.3f, 2.9f, 1.2f, 1.6f, 1.1f, 1.1f, 1.6f);
        (parts[Breakdown.Count + Breakdown.Present], parts[Breakdown.Count + Breakdown.GameLogic]) = (0.9f, 0.3f);
        Numbers(parts);

        foreach(var (name, value) in new (string, object)[] { ("Config", Config), ("Crowd", Crowd), ("Shadows", Shadows), ("Profiler", Profiler), ("Scaler", Scaler), ("Watch", Watch), ("ResultNote", ""), ("skipped", new List<string>()),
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

    internal static readonly OtherPlugin[] Others = { new("PoseTool", "Pose Tool", true), new("StudioTool", "Studio Tool", false), new("BodyTool", "Body Tool", true), new("EmoteTool", "Emote Tool", true), new("ModTool", "Mod Tool", true) };
    internal static Dictionary<Inside, string[]> Hooked(string[] physics, string[] bones, string[] drawing) =>
        new() { [Inside.Physics] = physics, [Inside.Bones] = bones, [Inside.Drawing] = drawing };
    private static readonly PluginTime[] Times = { new("EmoteTool", 1.12f, 0.21f), new("Aftercore", 0.03f, 0.55f), new("ModTool", 0.24f, 0), new("StudioTool", 0.11f, 0.02f), new("PoseTool", 0.09f, 0), new("BodyTool", 0.05f, 0), new("OutfitTool", 0.01f, 0) };

    public void Numbers(long physics) => Set(Profiler, "Recent", Profiler.Recent with { Allocations = new PhaseBytes(0, 0, physics, 0, 0) });

    public void Numbers(float[]? parts) {
        Set(Profiler, "Recent", new Summary(400, 11.6f, 19.8f, 85.4f, 0.93f, 3, 2, 1, 0, parts) { Allocations = parts == null ? null : new PhaseBytes(0, 0, 1_184_000, 31_000, 2_400) });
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
        Set(Main, "page", Array.IndexOf(new[] { "Home", "Advanced", "Stats", "Plugins", "Test" }, page));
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
    [Fact]
    public void Saving_settings_can_fail_without_aborting_unload() {
        using var stage = new Stage();
        var removed = 0;
        var host = Stub.Of<IDalamudPluginInterface>(("get_UiBuilder", () => Stub.Of<IUiBuilder>()),
            ("SavePluginConfig", () => throw new IOException("Storage unavailable")));
        var framework = Stub.Of<IFramework>(("get_IsFrameworkUnloading", () => true));
        var log = Stub.Of<IPluginLog>();
        Stage.Set(stage.Plugin, "log", log);
        Stage.Set(stage.Plugin, "plugin", host);
        Stage.Set(stage.Plugin, "framework", framework);
        Stage.Set(stage.Plugin, "Watch", new PluginWatch(host, framework, log));
        Stage.Set(stage.Profiler, "phaseHook", null);
        Stage.Set(stage.Plugin, "commands", Stub.Of<ICommandManager>(("RemoveHandler", () => { removed++; return true; })));
        Stage.Set(stage.Plugin, "windows", new WindowSystem("Unload test"));
        Stage.Set(stage.Plugin, "statusBar", new StatusBar(Stub.Of<IDtrBar>(), () => { }, () => { }, log));
        stage.Plugin.Dispose();
        Assert.Equal(1, removed);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5f)]
    public void An_unsupported_build_blocks_every_measurement(float scale) {
        using var stage = new Stage(540 * scale, 480 * scale, scale) { Still = true };
        Assert.Null(NativeCode.Verify("2027.01.01.0000.0000", null!, null!, out var problem));
        Stage.Set(stage.Plugin, "CompatibilityProblem", problem!);
        stage.Open("Plugins");
        stage.Shot($"unsupported_{scale * 100:0}");
        stage.Plugin.StartTrial(Stage.Others[0]);
        stage.Plugin.StartCapture();
        stage.Plugin.StartTest(TestOf.Aftercore);
        Assert.Null(stage.Plugin.Trial);
        Assert.Null(stage.Plugin.Capture);
        Assert.Null(stage.Plugin.Test);
    }

    [Fact]
    public void Off_allows_observation_but_no_active_test() {
        using var stage = new Stage();
        stage.Config.Enabled = false;
        stage.Plugin.StartTest(TestOf.Aftercore);
        Assert.Null(stage.Plugin.Test);
        stage.Plugin.StartCapture();
        Assert.NotNull(stage.Plugin.Capture);
    }

    private static readonly string[] Tabs = { "Home", "Advanced", "Stats", "Plugins", "Test" };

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

    public static TheoryData<string> PluginStates => new() { "livepose", "all", "one", "quiet", "unreadable", "unnamed", "reading", "with", "off", "without", "on", "costly", "unclear", "crowd", "faster", "elsewhere" };

    [Theory]
    [MemberData(nameof(PluginStates))]
    public void Every_state_of_the_plugins_tab_draws(string state) {
        foreach(var (width, height, scale) in new[] { (540f, 1000f, 1f), (810f, 1400f, 1.5f), (540f, 480f, 1f) }) {
            using var stage = new Stage(width, height, scale);
            void Trial(TrialStep step) {
                stage.Plugin.StartTrial(Stage.Others[0]);
                Stage.Set(stage.Plugin.Trial!, "Step", step);
            }
            void Tried(TrialResult result) {
                Stage.Set(stage.Plugin, "Tried", ((string, TrialResult)?)("Pose Tool", result));
                Stage.Set(stage.Plugin, "SavedReport", @"C:\Example\pluginConfigs\Aftercore\reports\plugin_20270101_232543.txt");
            }
            switch(state) {
                case "livepose":
                    Stage.Set(stage.Watch, "LivePoseOn", true);
                    stage.Open("Home");
                    stage.Shot($"home_livepose_{height}");
                    break;
                case "all": Stage.Set(stage.Main, "allPlugins", true); break;
                case "one": stage.Watch.Show(Stage.Others, Stage.Hooked(["PoseTool"], [], [])); break;
                case "quiet": stage.Numbers(0); break;
                case "unreadable": stage.Watch.Show(Stage.Others, null); Stage.Set(stage.Watch, "TimesProblem", true); break;
                case "unnamed": stage.Watch.Show([], Stage.Hooked([], [], [])); break;
                case "reading": Stage.Set(stage.Watch, "Ready", false); Stage.Set(stage.Watch, "Times", null); stage.Numbers(null); break;
                case "with": Trial(TrialStep.With); break;
                case "off": Trial(TrialStep.SwitchOff); break;
                case "without": Trial(TrialStep.Without); break;
                case "on": Trial(TrialStep.SwitchOn); stage.Watch.Show(Stage.Others[1..], null); break;
                case "costly": Tried(new(20.95f, 16.09f, 4.86f, 0.41f, 47.7, 62.2, false)); break;
                case "unclear": Tried(new(20.95f, 20.8f, 0.15f, 0.41f, 47.7, 48.1, false)); break;
                case "crowd": Tried(new(20.95f, 16.09f, 4.86f, 0.41f, 47.7, 62.2, true)); break;
                case "faster": Tried(new(16.1f, 17f, -0.9f, 0.3f, 62.1, 58.8, false)); break;
                case "elsewhere": stage.Plugin.StartCapture(); break;
            }
            stage.Open("Plugins");
            stage.Shot($"plugins_{state}_{height}");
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
        // (the second of the six cards: Light)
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
    public void Only_pages_that_show_it_request_a_full_breakdown() {
        using var stage = new Stage();
        foreach(var tab in Tabs) {
            stage.Open(tab);
            Assert.Equal(tab is "Stats" or "Plugins" ? Detail.Parts : Detail.Header, stage.Main.Measurement);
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
    public void Max_FPS_comparison_keeps_both_shadow_settings_and_ends_on_consent_loss() {
        using var stage = new Stage();
        var plugin = stage.Plugin;
        Stage.Set(plugin, "Policy", new CharacterPolicy("Penumbra", false, true));
        plugin.Choose(Preset.Experimental);
        plugin.StartPhysicsTest(true);
        Assert.Null(plugin.Test);
        plugin.SetPhysicsExperiment(Overrides.Nobody);
        stage.Open("Test");
        stage.Shot("max_comparison");
        stage.Click(new(427, 398), stage.Main);
        var test = Assert.IsType<AbTest>(plugin.Test);
        var seen = new HashSet<float?>();
        test.Add(0, default, true);
        for(var i = 1; i <= test.Steps; i++) {
            var actual = plugin.Wanted(Overrides.None);
            Assert.Equal(Presets.Maximum with { PhysicsRange = actual.PhysicsRange }, actual);
            seen.Add(actual.PhysicsRange);
            test.Add(i * 10, new(18, 1, 0, 0, 0, 0), true);
        }
        Assert.True(seen.SetEquals([null, Overrides.Nobody]));
        plugin.SetPhysicsExperiment(null);
        Assert.Null(plugin.Test);
    }

    [Theory]
    [InlineData(1, 1200)]
    [InlineData(1.5f, 950)]
    [InlineData(1, 480)]
    public void Memory_and_detailed_results_draw(float scale, int height) {
        using var stage = new Stage(540 * scale, height * scale, scale) { Still = true };
        var window = new MemoryWindow();
        window.Add(default, default(GcCounters));
        for(var i = 0; i < 50; i++) window.Add(new(20, 1, 0, 0, 0, i < 7 ? 1 : 0), new GcCounters(95_000_000, 6, 1, 0));
        Stage.Set(stage.Plugin, "memory", window);
        stage.Open("Stats");
        stage.Shot($"stats_memory_{height}");
        var data = new TrialDetails();
        for(var leg = 0; leg < 3; leg++) {
            var parts = new float[2 * Breakdown.Count];
            parts[Breakdown.Bones] = leg == 1 ? 2 : 5;
            data.Add(new FrameSample(leg == 1 ? 16 : 20, 1, 0, 0, 0, 0, parts) {
                Allocations = new PhaseBytes(325000, 0, 0, leg == 1 ? 54000 : 1225000)
            });
            data.FinishBlock(leg, true);
        }
        var result = new TrialResult(20, 16, 4, 0.4f, 50, 62.5, false) { Details = data.Results() };
        Stage.Set(stage.Plugin, "Tried", ((string, TrialResult)?)("Pose Tool", result));
        stage.Open("Plugins");
        stage.Shot($"plugins_detailed_{height}");
        stage.Mouse = new Vector2(90, 350) * scale;
        stage.Draw(stage.Main, 2);
        ImGui.GetIO().MouseWheel = -100;
        stage.Draw(stage.Main, 10);
        stage.Mouse = new(-1000);
        stage.Draw(stage.Main, 2);
        stage.Shot($"plugins_option_{height}");
    }

    [Fact]
    public void Experimental_physics_requires_custom_and_leaves_saved_settings_alone() {
        using var stage = new Stage();
        var plugin = stage.Plugin;
        Stage.Set(plugin, "Policy", new CharacterPolicy("PlayerSync", false, false));
        var saved = stage.Config.Custom();
        plugin.SetPhysicsExperiment(Overrides.Nobody);
        Assert.Null(plugin.ExperimentalPhysics);
        plugin.Choose(Preset.Custom);
        plugin.SetPhysicsExperiment(Overrides.OnlyMe);
        Assert.Equal(Overrides.OnlyMe, plugin.Wanted(saved).PhysicsRange);
        stage.Config.AlwaysProtectCharacters = true;
        Assert.Null(plugin.Wanted(saved).PhysicsRange);
        stage.Config.AlwaysProtectCharacters = false;
        plugin.StartPhysicsTest();
        Assert.Equal(2, plugin.Test!.Variants);
        var test = plugin.Test;
        var limits = new HashSet<float?>();
        var frame = new FrameSample(10, 1, 0, 0, 0, 0, null);
        test.Add(0, frame, true);
        for(var i = 1; i <= test.Steps; i++) {
            var actual = plugin.Wanted(new Overrides(Lights: 0, PhysicsRange: 25));
            Assert.Equal(test.Current.Overrides, actual);
            limits.Add(actual.PhysicsRange);
            test.Add(10 * i, frame, true);
        }
        Assert.True(limits.SetEquals([null, Overrides.OnlyMe]));
        plugin.SetPhysicsExperiment(null);
        Assert.Null(plugin.Test);
        plugin.SetPhysicsExperiment(5);
        plugin.StartTest(TestOf.Controls);
        Assert.Null(plugin.ExperimentalPhysics);
        Assert.Null(plugin.Wanted(saved).PhysicsRange);
        plugin.StopTest();
        plugin.SetPhysicsExperiment(7);
        plugin.Choose(Preset.Vanilla);
        Assert.Null(plugin.ExperimentalPhysics);
        Assert.Equal(saved, stage.Config.Custom());
    }

    [Theory]
    [InlineData(1, 1000)]
    [InlineData(1.5f, 480)]
    public void Experimental_physics_requires_a_hold(float scale, int height) {
        using var stage = new Stage(540 * scale, height * scale, scale) { Still = true };
        Stage.Set(stage.Plugin, "Policy", new CharacterPolicy("Penumbra", false, false));
        stage.Plugin.Choose(Preset.Custom);
        stage.Open("Advanced");
        stage.Shot($"experiment_lock_{height}");
        stage.Mouse = new Vector2(430, 408) * scale;
        stage.Draw(stage.Main);
        stage.Down = true;
        stage.Draw(stage.Main, 20);
        stage.Down = false;
        stage.Draw(stage.Main, 2);
        Assert.Null(stage.Plugin.ExperimentalPhysics);
        stage.Down = true;
        stage.Draw(stage.Main, 55);
        stage.Down = false;
        stage.Draw(stage.Main, 3);
        Assert.Equal(Overrides.OnlyMe, stage.Plugin.ExperimentalPhysics);
        stage.Shot($"experiment_active_{height}");
        if(height == 1000) {
            stage.Click(new(367, 431), stage.Main);
            Assert.Equal(10f, stage.Plugin.ExperimentalPhysics);
            stage.Shot("experiment_near");
            stage.Click(new(492, 431), stage.Main);
            Assert.Equal(Overrides.Nobody, stage.Plugin.ExperimentalPhysics);
        }
        stage.Open("Test");
        stage.Shot($"experiment_test_{height}");
        stage.Click(new Vector2(427, 352) * scale, stage.Main);
        Assert.NotNull(stage.Plugin.Test);
        stage.Click(new Vector2(427, 181) * scale, stage.Main);
        Assert.Null(stage.Plugin.Test);
        Assert.Null(stage.Plugin.ExperimentalPhysics);
    }

    [Theory]
    [InlineData("Penumbra", false, false, true)]
    [InlineData("LightlessSync", false, false, true)]
    [InlineData("PlayerSync", true, false, false)]
    [InlineData("PlayerSync", false, true, false)]
    [InlineData("Group pose or cutscene", false, false, false)]
    public void The_experimental_preset_alone_never_switches_protected_physics_off(string guard, bool duty, bool always, bool canUnlock) {
        using var stage = new Stage();
        var plugin = stage.Plugin;
        var preset = Presets.Of(Preset.Experimental, stage.Config);
        Stage.Set(plugin, "Policy", new CharacterPolicy(null, false, false));
        plugin.Choose(Preset.Experimental);
        Assert.Equal(Overrides.Nobody, plugin.Wanted(preset).PhysicsRange);
        Stage.Set(plugin, "Policy", new CharacterPolicy(guard, duty, false));
        stage.Config.AlwaysProtectCharacters = always;
        var locked = plugin.Wanted(preset);
        Assert.Null(locked.PhysicsRange);
        Assert.Equal((1, 10f, 0), (locked.Cascades, locked.Distance, locked.Lights));
        plugin.SetPhysicsExperiment(Overrides.Nobody);
        Assert.Equal(canUnlock ? Overrides.Nobody : null, plugin.Wanted(preset).PhysicsRange);
    }

    [Theory]
    [InlineData(Preset.Experimental, Preset.Custom)]
    [InlineData(Preset.Custom, Preset.Experimental)]
    [InlineData(Preset.Experimental, Preset.Maximum)]
    public void Unlocked_physics_never_goes_along_to_another_preset(Preset from, Preset to) {
        using var stage = new Stage();
        Stage.Set(stage.Plugin, "Policy", new CharacterPolicy("Penumbra", false, false));
        stage.Plugin.Choose(from);
        stage.Plugin.SetPhysicsExperiment(Overrides.Nobody);
        stage.Plugin.Choose(from);
        Assert.NotNull(stage.Plugin.ExperimentalPhysics);
        // (as when another place begins, without a click)
        typeof(Plugin).GetProperty("Active")!.GetSetMethod(true)!.Invoke(stage.Plugin, [(to, Place.Crowd)]);
        Assert.Null(stage.Plugin.ExperimentalPhysics);
    }

    [Theory]
    [InlineData(1, 1000)]
    [InlineData(1.5f, 1400)]
    [InlineData(1, 480)]
    public void The_experimental_preset_is_unlocked_below_the_cards(float scale, int height) {
        using var stage = new Stage(540 * scale, height, scale) { Still = true };
        stage.Open("Home");
        stage.Click(new Vector2(397, 255) * scale, stage.Main);
        Assert.Equal(Preset.Experimental, stage.Plugin.Active.Preset);
        stage.Shot($"experimental_free_{scale * 100:0}_{height}");
        Stage.Set(stage.Plugin, "Policy", new CharacterPolicy("Penumbra", false, false));
        stage.Open("Home");
        stage.Shot($"experimental_lock_{scale * 100:0}_{height}");
        stage.Mouse = new Vector2(430, 404) * scale;
        stage.Draw(stage.Main);
        stage.Down = true;
        stage.Draw(stage.Main, 20);
        stage.Down = false;
        stage.Draw(stage.Main, 2);
        Assert.Null(stage.Plugin.ExperimentalPhysics);
        stage.Down = true;
        stage.Draw(stage.Main, 55);
        stage.Down = false;
        stage.Draw(stage.Main, 3);
        Assert.Equal(Overrides.Nobody, stage.Plugin.ExperimentalPhysics);
        stage.Shot($"experimental_off_{scale * 100:0}_{height}");
        stage.Mouse = new Vector2(397, 325) * scale;
        stage.Draw(stage.Main, 2);
        stage.Shot($"experimental_tip_{scale * 100:0}_{height}");
        stage.Mouse = new(-1000);
        stage.Open("Advanced");
        stage.Shot($"experimental_advanced_{scale * 100:0}_{height}");
        stage.Config.AlwaysProtectCharacters = true;
        stage.Plugin.SetPhysicsExperiment(null);
        stage.Open("Home");
        stage.Shot($"experimental_stays_{scale * 100:0}_{height}");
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

    [Theory]
    [InlineData(1)]
    [InlineData(1.5f)]
    public void The_saved_report_can_be_shown_in_Explorer(float scale) {
        using var stage = new Stage(540 * scale, 1000 * scale, scale) { Still = true };
        var shown = new System.Collections.Concurrent.BlockingCollection<string>();
        Stage.Set(stage.Plugin, "reveal", (Action<string>)shown.Add);
        const string path = @"C:\Example\pluginConfigs\Aftercore\reports\baseline_20270101_185410.txt";
        Stage.Set(stage.Plugin, "SavedReport", path);
        Stage.Set(stage.Plugin, "ResultNote", "The main thread was busy for about 74% of the time. A frame cap, the graphics card or other threads may limit what can be gained.");
        stage.Open("Test");
        stage.Shot($"saved_{scale * 100:0}");
        stage.Click(new Vector2(440, stage.Height - 38) * scale, stage.Main);
        Assert.True(shown.TryTake(out var which, 5000));
        Assert.Equal(path, which);
    }

    [Fact]
    public async Task A_folder_that_cant_be_opened_is_reported() {
        using var stage = new Stage();
        Stage.Set(stage.Plugin, "log", Stub.Of<IPluginLog>());
        Stage.Set(stage.Plugin, "reveal", (Action<string>)(_ => throw new InvalidOperationException()));
        Stage.Set(stage.Plugin, "SavedReport", @"C:\Example\reports\test.txt");
        await stage.Plugin.ShowReport();
        Assert.Contains("could not be opened", stage.Plugin.ResultNote);
        Stage.Set(stage.Plugin, "reveal", (Action<string>)(_ => { }));
        await stage.Plugin.ShowReport();
        Assert.Empty(stage.Plugin.ResultNote);
    }

    [Fact]
    public async Task A_late_explorer_error_cannot_change_a_new_measurement() {
        using var stage = new Stage();
        using var finish = new ManualResetEventSlim();
        Stage.Set(stage.Plugin, "log", Stub.Of<IPluginLog>());
        Stage.Set(stage.Plugin, "reveal", (Action<string>)(_ => {
            finish.Wait(TimeSpan.FromSeconds(5));
            throw new IOException();
        }));
        Stage.Set(stage.Plugin, "SavedReport", @"C:\Example\reports\test.txt");
        var old = stage.Plugin.ShowReport();
        stage.Plugin.StartCapture();
        finish.Set();
        await old;
        Assert.Empty(stage.Plugin.ResultNote);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_window_is_cheap(bool manyPlugins) {
        using var stage = new Stage();
        if(manyPlugins) {
            var many = Enumerable.Range(0, 70).Select(i => new OtherPlugin($"Tool{i}", $"A plugin with the number {i}", true)).ToArray();
            stage.Watch.Show(many, Stage.Hooked(["Tool1"], ["Tool2"], ["Tool3"]), many.Select(p => (p.Id, 9)).ToArray());
            Stage.Set(stage.Watch, "Times", many.Select(p => new PluginTime(p.Id, 0.1f, 0.1f)).ToArray());
            Stage.Set(stage.Main, "allPlugins", true);
        }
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
            if(manyPlugins && tab == "Plugins") stage.Shot("plugins_many");
        }
    }
}
