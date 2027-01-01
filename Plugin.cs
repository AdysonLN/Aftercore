using System.Diagnostics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace Aftercore;

public sealed class Plugin : IDalamudPlugin {
    private const string Command = "/aftercore";

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    private readonly IDalamudPluginInterface plugin;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly ICondition condition;
    private readonly IClientState client;
    private readonly IObjectTable objects;
    private readonly IPluginLog log;
    private readonly IDataManager data;
    private readonly IGameGui gui;
    private readonly WindowSystem windows = new("Aftercore");
    private readonly MainWindow window;
    private readonly WelcomeWindow welcome;
    private readonly NamePlates namePlates;
    private readonly StatusBar statusBar;
    private readonly CrowdGate crowd = new();
    private long lookedAt;
    private uint zone;
    private bool house, welcomed;
    private TestOf testing;
    private int reloads;
    private volatile bool checkPlugins = true;
    private string? detectedGuard = "Checking plugins";
    private long retryPluginsAt;
    internal CharacterPolicy Policy { get; private set; } = new("Checking plugins", false, false);

    public Configuration Config { get; }
    public ShadowControl Shadows { get; }
    public CrowdControl Crowd { get; }
    public Furniture Furniture { get; } = new();
    public Scaler Scaler { get; } = new();
    public Profiler Profiler { get; }
    internal LiveFrameTiming Live { get; } = new();
    /// <summary>What this plugin itself costs: every frame, and for its windows on top.</summary>
    public Cost UpdateCost { get; } = new();
    public Cost DrawCost { get; } = new();

    /// <summary>The game's version can't be read yet: nothing is changed until it can.</summary>
    public bool VersionUnknown { get; private set; }
    /// <summary>It was on, but for another version of the game: it stays off until it's switched on again.</summary>
    public bool Updated { get; private set; }
    /// <summary>The game's settings window is open: everything's the game's own meanwhile.</summary>
    public bool SettingsOpen { get; private set; }
    public Situation Situation { get; private set; }
    /// <summary>The preset that counts here, and why.</summary>
    public (Preset Preset, Place Place) Active { get; private set; }

    public AbTest? Test { get; private set; }
    internal BaselineCapture? Capture { get; private set; }
    private CaptureSettings? lastFrame;
    private (Overrides, ScalerSettings, float, int, float) scaleProfile;
    private readonly Func<CaptureContext> readContext;
    public VariantResult[]? Results { get; private set; }
    public string ResultNote { get; private set; } = string.Empty;
    internal string? SavedReport { get; private set; }
    private readonly List<string> skipped = new();
    public bool Still => plugin.UiBuilder.ShouldUseReducedMotion;
    public IFontHandle BigFont => window.Big;
    public ImFontPtr IconFont => plugin.UiBuilder.FontIcon;

    public Plugin(IDalamudPluginInterface plugin, ICommandManager commands, IFramework framework, ICondition condition, IClientState client,
        IObjectTable objects, IDataManager data, IGameGui gui, IDtrBar bar, ISigScanner scanner, IGameInteropProvider interop, IPluginLog log) {
        this.plugin = plugin;
        this.commands = commands;
        this.framework = framework;
        this.condition = condition;
        this.client = client;
        this.objects = objects;
        this.data = data;
        this.gui = gui;
        readContext = () => CaptureContext.Read(gui);
        this.log = log;
        Config = plugin.GetPluginConfig() as Configuration ?? new Configuration();
        Config.Migrate();
        CheckGameVersion();
        // (before anything can call into it, and not on the game's thread)
        var warming = Stopwatch.GetTimestamp();
        var ready = Warmup.Run();
        log.Debug($"{ready} methods compiled ahead in {Stopwatch.GetElapsedTime(warming).TotalMilliseconds:0} ms.");
        Shadows = new ShadowControl(scanner, interop, log);
        Crowd = new CrowdControl(scanner, interop);
        Profiler = new Profiler(scanner, interop, log);
        namePlates = new NamePlates(gui);
        window = new MainWindow(this, plugin.UiBuilder.FontAtlas);
        statusBar = new StatusBar(bar, window.Toggle, Toggle, log);
        welcome = new WelcomeWindow(this);
        windows.AddWindow(window);
        windows.AddWindow(welcome);
        plugin.UiBuilder.Draw += Draw;
        plugin.UiBuilder.OpenMainUi += Open;
        plugin.UiBuilder.OpenConfigUi += Open;
        plugin.ActivePluginsChanged += PluginsChanged;
        framework.Update += OnUpdate;
        commands.AddHandler(Command, new CommandInfo(OnCommand) { HelpMessage = "Opens Aftercore. \"/aftercore on\" and \"/aftercore off\" switch it, off is the game exactly as you set it up." });
    }

    private void PluginsChanged(IActivePluginsChangedEventArgs _) => checkPlugins = true;

    private void RefreshPolicy() {
        if(checkPlugins || retryPluginsAt != 0 && Environment.TickCount64 >= retryPluginsAt) {
            checkPlugins = false;
            try {
                detectedGuard = plugin.InstalledPlugins.FirstOrDefault(p => p.IsLoaded && CharacterPolicy.RequiresProtection(p.InternalName))?.InternalName;
                retryPluginsAt = 0;
            } catch(Exception ex) {
                detectedGuard = "Plugin list unavailable";
                if(retryPluginsAt == 0) log.Warning(ex, "Protecting characters until plugin detection succeeds.");
                retryPluginsAt = Environment.TickCount64 + 5000;
            }
        }
        var loading = !client.IsLoggedIn || condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51];
        var next = CharacterPolicy.For(detectedGuard, Config.AlwaysProtectCharacters, loading, Situation);
        if(next == Policy) return;
        Policy = next;
        SceneChanged();
    }

    private void SceneChanged() {
        Live.Reset();
        Scaler.Reset();
        Crowd.ResetScene();
        if(Test == null && Capture == null) return;
        StopTest();
        ResultNote = "Measurement stopped because the area or protection changed. Start again in a stable scene.";
    }

    private void OnCommand(string command, string arguments) {
        var word = arguments.Trim();
        if(word is "on" or "off") {
            Config.Enabled = word == "on";
            Save();
        } else window.Toggle();
    }

    private void Toggle() {
        Config.Enabled = !Config.Enabled;
        Save();
    }

    public void Open() => window.IsOpen = true;
    public void ShowWelcome() => welcome.IsOpen = true;

    private void Draw() {
        var start = Stopwatch.GetTimestamp();
        windows.Draw();
        DrawCost.Since(start);
    }

    // The controls write to places found by hand in one version. Turning them on unasked right after a patch could crash the
    // game at every start.
    private unsafe void CheckGameVersion() {
        // (the game only fills in its own copy once it's asked for it, some time after it started)
        var version = data.GameData.Repositories.TryGetValue("ffxiv", out var files) ? files.Version : null;
        if(string.IsNullOrWhiteSpace(version)) version = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance()->GameVersionString;
        var updated = GameVersion.Check(Config, version);
        (VersionUnknown, Updated) = (updated == null, updated == true);
    }

    public void Save() {
        Updated = false;
        plugin.SavePluginConfig(Config);
    }

    private void OnUpdate(IFramework _) {
        var start = Stopwatch.GetTimestamp();
        if(window.Looking) Live.Tick(start);
        else Live.Reset();
        Update();
        UpdateCost.Since(start);
    }

    private void Update() {
        var pose = client.IsGPosing;
        var cutscene = condition[ConditionFlag.OccupiedInCutSceneEvent] || condition[ConditionFlag.WatchingCutscene] || condition[ConditionFlag.WatchingCutscene78];
        var duty = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95];
        if(pose != Situation.Pose || cutscene != Situation.Cutscene || duty != Situation.Duty ||
           client.TerritoryType != zone || Stopwatch.GetElapsedTime(lookedAt).TotalMilliseconds > 100) {
            lookedAt = Stopwatch.GetTimestamp();
            if(VersionUnknown) CheckGameVersion();
            LookAround(pose, cutscene, duty);
        }
        RefreshPolicy();
        // ("Vanilla" is a promise: nothing cuts anything there)
        var preset = Config.Enabled ? Presets.Of(Active.Preset, Config) : Overrides.None;
        var settings = ScalingSettings(preset);
        var scaling = settings.Physics || settings.Shadows || settings.Characters;
        Profiler.Wanted = Test?.Current.Measure ?? (Capture != null ? Detail.Parts :
            window.Looking ? window.Measurement : scaling ? Detail.Waits : Detail.Off);
        var sample = Profiler.Frame(inspect: Capture != null);
        if((Test != null || Capture != null) && sample is { } frame) Measure(frame);
        reloads = Crowd.Reloads;
        if(!scaling) Scaler.Reset();
        else if(sample is { } last) {
            var shown = Math.Min(Crowd.Shown, preset.Visible ?? int.MaxValue);
            Scaler.Add(Now, last.ScalingMs, last.Busy >= 0 && Comparable(), settings, shown,
                Math.Min(Crowd.Total, preset.Visible ?? int.MaxValue), Shadows.Applied, last.Ms, last.LoadMs);
        }
        var wanted = Wanted(preset);
        if(Capture != null) lastFrame = new(Active.Preset, wanted, Config.TargetFps, Config.Enabled);
        Apply(wanted);
        statusBar.Update(Config.ShowInBar, Config.Enabled, SettingsOpen || VersionUnknown, Active.Preset);
    }

    private ScalerSettings ScalingSettings(in Overrides preset) {
        if(!Config.Enabled || !Config.Scale || Active.Preset == Preset.Vanilla || SettingsOpen || VersionUnknown || Test != null) return default;
        var profile = (preset, Config.ScalerSettings(), Config.Distance, Config.Lights, Config.PhysicsLimit);
        if(profile != scaleProfile) {
            Scaler.Reset();
            scaleProfile = profile;
        }
        return Policy.Scaling(Config, preset, Shadows.SceneLimits, Scaler.ActiveShadows, Crowd.PhysicsProblem == null);
    }

    private void Measure(FrameSample frame) {
        var scene = new SceneCounts(Crowd.Shown, Crowd.Total, Crowd.Resting);
        frame = frame with { Reloads = Crowd.Reloads - reloads };
        if(Test is { } test) {
            var acted = testing == TestOf.Aftercore || Acting(test.Current.Overrides);
            test.Add(Now, frame with { Acted = acted }, Comparable(), scene);
            if(test.Done) Finish(test);
        } else if(Capture is { } capture && lastFrame is { } recorded) {
            capture.Add(Now, frame, Comparable(), recorded, scene, readContext);
            if(!capture.Done) return;
            Capture = null;
            SaveReport("baseline", capture.Report);
        }
    }

    private Overrides Wanted(in Overrides preset) {
        if(SettingsOpen || VersionUnknown) return Overrides.None;
        var wanted = Test is { } test ? test.Current.Overrides
            : Scaler.Cutting ? Overrides.Strictest(preset, Scaler.Limits(Config)) : preset;
        return Policy.Filter(wanted);
    }


    // The only place anything of the game's is changed from, and all of it is in memory only.
    private void Apply(in Overrides wanted) {
        Shadows.Wanted = wanted;
        Shadows.Update();
        Crowd.Update(wanted, Policy.Protected);
        Furniture.Update(wanted.Effects);
        namePlates.Update(wanted.NoNamePlates);
    }

    private unsafe void LookAround(bool pose, bool cutscene, bool duty) {
        // (the game can keep it around after it was closed)
        var settings = gui.GetAddonByName<AtkUnitBase>("ConfigSystem"u8);
        SettingsOpen = settings != null && settings->IsVisible;
        if(client.TerritoryType != zone) {
            SceneChanged();
            zone = client.TerritoryType;
            // (inside of houses, apartments, chambers and workshops)
            house = data.GetExcelSheet<TerritoryType>().GetRowOrDefault(zone)?.TerritoryIntendedUse.RowId == 14;
        }
        Situation = new(pose, cutscene, duty, house, crowd.Update(Now, Crowd.Living, Config.CrowdFrom));
        var next = Places.Choose(Config, Situation);
        if(next != Active) Scaler.Reset();
        Active = next;
        if(welcomed || !client.IsLoggedIn || Situation.Staged || Situation.Duty) return;
        welcomed = true;
        if(!Config.WelcomeSeen) ShowWelcome();
    }

    private bool Acting(in Overrides wanted) => wanted.NoNamePlates && namePlates.Hidden || Shadows.Acting(wanted) || Crowd.Acting(wanted) || wanted.Effects != null && Furniture.Hidden > 0;

    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    // (the game may run slower when it isn't in front, and loading isn't playing)
    private bool Comparable() {
        GetWindowThreadProcessId(GetForegroundWindow(), out var process);
        return process == Environment.ProcessId && client.IsLoggedIn && !Situation.Staged && !SettingsOpen && !condition[ConditionFlag.BetweenAreas] && !condition[ConditionFlag.BetweenAreas51];
    }


    /// <summary>What there is to cut where you are now.</summary>
    internal TestScene Scene => new(Shadows.SceneLimits, Crowd.Total > Config.Visible);

    /// <param name="left">Gets the names of what couldn't change anything here and is left out.</param>
    public AbTest NewTest(TestOf what, List<string>? left = null) =>
        new(new TestPlans(Config).For(what, Policy, Scene, left), Config.TestRounds, Config.TestSeconds, new Random(), Config.TargetFps);

    internal void StartCapture() {
        if(Test != null || Capture != null) return;
        SavedReport = null;
        Results = null;
        ResultNote = string.Empty;
        lastFrame = null;
        Capture = new BaselineCapture();
    }

    public void StartTest(TestOf what) {
        if(Test != null || Capture != null) return;
        SavedReport = null;
        Results = null;
        ResultNote = string.Empty;
        testing = what;
        skipped.Clear();
        var test = NewTest(what, skipped);
        if(test.Variants > 1) Test = test;
        else ResultNote = "There is nothing to compare here: none of these settings can change anything in this place.";
    }

    /// <summary>For the place you're in, whatever it is, and at once: a choice that shows no effect looks broken.</summary>
    public void Choose(Preset preset) {
        if(Active.Preset != preset) Scaler.Reset();
        Places.Give(Config, Active.Place, preset);
        Config.Enabled = true;
        Active = (preset, Active.Place);
    }

    public void StopTest() {
        Test = null;
        Capture = null;
    }

    private void Finish(AbTest test) {
        Test = null;
        Results = test.Results();
        var busy = Results[0].Busy;
        ResultNote = busy is >= 0 and < 0.8f
            ? $"The main thread was busy for about {busy * 100:0}% of the time. A frame cap, the graphics card or other threads may limit what can be gained."
            : string.Empty;
        SaveReport("test", scene => TestReport.Format(test, Results, scene, ResultNote));
    }

    internal void SaveReport(string prefix, Func<ReportScene, string> format) {
        SavedReport = null;
        try {
            var scene = new ReportScene(DateTime.Now, Config.GameVersion, client.TerritoryType, objects.PlayerObjects.Count(),
                Policy.Guard, Shadows.Sun, Profiler.CoresUsed, UpdateCost.Ms + DrawCost.Ms) {
                Cpu = Hardware.Cpu, Gpu = Hardware.Gpu, Skipped = prefix == "test" ? skipped : null
            };
            var folder = Directory.CreateDirectory(Path.Combine(plugin.GetPluginConfigDirectory(), "reports"));
            var path = Path.Combine(folder.FullName, $"{prefix}_{scene.Time:yyyyMMdd_HHmmss}.txt");
            File.WriteAllText(path, format(scene));
            SavedReport = path;
        } catch(Exception ex) {
            ResultNote = (ResultNote + "\nReport could not be saved. See /xllog for details.").TrimStart();
            log.Error(ex, "Writing the report failed.");
        }
    }

    public void Dispose() {
        plugin.SavePluginConfig(Config);
        commands.RemoveHandler(Command);
        framework.Update -= OnUpdate;
        plugin.ActivePluginsChanged -= PluginsChanged;
        plugin.UiBuilder.Draw -= Draw;
        plugin.UiBuilder.OpenMainUi -= Open;
        plugin.UiBuilder.OpenConfigUi -= Open;
        windows.RemoveAllWindows();
        statusBar.Dispose();
        // (closing the game: nothing left to put back, and its thread may not run again)
        if(!framework.IsFrameworkUnloading) {
            try {
                // (there none of the hooks is running, so they can go as well)
                var gone = framework.RunOnFrameworkThread(() => {
                    Shadows.Restore();
                    Shadows.Dispose();
                    Crowd.Update(Overrides.None, true);
                    Furniture.Update(null);
                    namePlates.Update(false);
                    Crowd.Dispose();
                    Profiler.Dispose();
                });
                if(!gone.Wait(TimeSpan.FromSeconds(2))) log.Warning("The game's shadows weren't put back in time.");
            } catch(Exception ex) {
                log.Error(ex, "Putting the game's shadows back failed.");
            }
        }
        Shadows.Dispose();
        Crowd.Dispose();
        Profiler.Dispose();
        window.Dispose();
    }
}
