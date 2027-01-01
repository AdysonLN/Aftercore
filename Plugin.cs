using System.Diagnostics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using TerritoryType = Lumina.Excel.Sheets.TerritoryType;
using IntendedUse = FFXIVClientStructs.FFXIV.Client.Enums.TerritoryIntendedUse;

namespace Aftercore;

public sealed partial class Plugin : IDalamudPlugin {
    private const string Command = "/aftercore";

    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint window, out uint process);

    private readonly IDalamudPluginInterface plugin;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly ICondition condition;
    private readonly IClientState client;
    private readonly IObjectTable objects;
    private readonly IPluginLog log;
    private readonly IDataManager data;
    private readonly IGameGui gui;
    private readonly ISigScanner scanner;
    private readonly IGameInteropProvider interop;
    private readonly WindowSystem windows = new("Aftercore");
    private readonly MainWindow window;
    private readonly WelcomeWindow welcome;
    private readonly NamePlates namePlates;
    private readonly StatusBar statusBar;
    private readonly CrowdGate crowd = new();
    private long lookedAt;
    private uint zone;
    private bool house, welcomed;
    private bool testingOverhead;
    private int reloads;
    private volatile bool checkPlugins = true;
    private string? detectedGuard = "Checking plugins";
    private long retryPluginsAt;
    internal CharacterPolicy Policy { get; private set; } = new("Checking plugins", false, false);
    internal float? ExperimentalPhysics { get; private set; }
    internal bool CanExperiment => Config.Enabled && Active.Preset is Preset.Custom or Preset.Experimental && !Config.AlwaysProtectCharacters &&
        !SettingsOpen && !NativeBlocked && !checkPlugins && Policy.CanExperiment && Crowd.PhysicsProblem == null;

    internal void SetPhysicsExperiment(float? range) {
        if(range != null && (!CanExperiment || Measuring)) return;
        if(range == null && ExperimentalPhysics != null && Measuring) {
            StopTest();
            ResultNote = "Measurement stopped because experimental physics was switched off.";
        }
        ExperimentalPhysics = range;
    }

    public Configuration Config { get; }
    public ShadowControl Shadows { get; }
    public CrowdControl Crowd { get; }
    public Furniture Furniture { get; } = new();
    public Scaler Scaler { get; } = new();
    public Profiler Profiler { get; }
    internal LiveFrameTiming Live { get; } = new();
    internal PluginWatch Watch { get; }
    /// <summary>What this plugin itself costs: every frame, and for its windows on top.</summary>
    public Cost UpdateCost { get; } = new();
    public Cost DrawCost { get; } = new();
    private MemoryWindow memory;
    internal MemorySample? Memory => memory.Latest;

    /// <summary>The game's version can't be read yet: nothing is changed until it can.</summary>
    public bool VersionUnknown { get; private set; }
    internal string? CompatibilityProblem { get; private set; }
    internal bool NativeBlocked => VersionUnknown || CompatibilityProblem != null;
    /// <summary>It was on, but for another version of the game: it stays off until it's switched on again.</summary>
    public bool Updated { get; private set; }
    /// <summary>The game's settings window is open: everything's the game's own meanwhile.</summary>
    public bool SettingsOpen { get; private set; }
    public Situation Situation { get; private set; }
    /// <summary>The preset that counts here, and why.</summary>
    public (Preset Preset, Place Place) Active {
        get;
        private set {
            // (unlocked for the preset it was unlocked in, and for no other)
            if(value.Preset != field.Preset) SetPhysicsExperiment(null);
            field = value;
        }
    }

    public AbTest? Test { get; private set; }
    internal BaselineCapture? Capture { get; private set; }
    /// <summary>A test of another plugin, and what the last one showed.</summary>
    internal PluginTrial? Trial { get; private set; }
    private string? trialGuard;
    internal (string Name, TrialResult Result)? Tried { get; private set; }
    private bool Measuring => Test != null || Capture != null || Trial != null;
    private CaptureSettings? lastFrame;
    private (Overrides, ScalerSettings, float, int, float) scaleProfile;
    private readonly Func<CaptureContext> readContext;
    public VariantResult[]? Results { get; private set; }
    private Task<string?>? openingReport;
    public string ResultNote {
        get => openingReport is { IsCompletedSuccessfully: true } completed ? completed.Result ?? field : field;
        private set {
            openingReport = null;
            field = value;
        }
    } = string.Empty;
    internal string? SavedReport { get; private set; }
    private readonly Action<string> reveal = path => Process.Start("explorer.exe", $"/select,\"{path}\"")?.Dispose();
    private readonly List<string> skipped = [];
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
        this.scanner = scanner;
        this.interop = interop;
        readContext = () => CaptureContext.Read(gui);
        this.log = log;
        // (two copies would take each other's values for the game's own and put those back)
        if(!commands.AddHandler(Command, new CommandInfo(OnCommand) { HelpMessage = "Opens Aftercore. \"/aftercore on\" and \"/aftercore off\" switch it, off is the game exactly as you set it up." }))
            throw new InvalidOperationException("Another copy of Aftercore is already running. Disable one of them in /xlplugins.");
        Config = plugin.GetPluginConfig() as Configuration ?? new Configuration();
        Config.Migrate();
        // (before anything can call into it, and not on the game's thread)
        var warming = Stopwatch.GetTimestamp();
        var ready = Warmup.Run();
        log.Debug($"{ready} methods compiled ahead in {Stopwatch.GetElapsedTime(warming).TotalMilliseconds:0} ms.");
        Shadows = new ShadowControl(log);
        Crowd = new CrowdControl(interop);
        Profiler = new Profiler(interop, log);
        Watch = new PluginWatch(plugin, framework, log);
        CheckGameVersion();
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
    }

    private void PluginsChanged(IActivePluginsChangedEventArgs _) {
        checkPlugins = true;
        Watch.Changed();
    }

    private void RefreshPolicy() {
        if(checkPlugins || retryPluginsAt != 0 && Environment.TickCount64 >= retryPluginsAt) {
            SetPhysicsExperiment(null);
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
        var next = ChoosePolicy();
        if(next == Policy) return;
        Policy = next;
        SceneChanged();
    }

    // (switching a sync client off for a test must not switch limits on in between)
    private CharacterPolicy ChoosePolicy() => CharacterPolicy.For((Trial != null ? trialGuard : null) ?? detectedGuard, Config.AlwaysProtectCharacters,
        !client.IsLoggedIn || condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51], Situation);

    private void SceneChanged() {
        ExperimentalPhysics = null;
        Live.Reset();
        Scaler.Reset();
        Crowd.ResetScene();
        if(!Measuring) return;
        StopTest();
        ResultNote = "Measurement stopped because the area or protection changed. Start again in a stable scene.";
    }

    private void OnCommand(string command, string arguments) {
        if(window == null) return;   // (still loading)
        if(NativeBlocked) {
            Open();
            return;
        }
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
        if(!NativeBlocked) Watch.Draw();
        DrawCost.Since(start);
    }

    // Do not dereference Framework.Instance() to find out whether its layout can be trusted.
    private void CheckGameVersion() {
        var version = data.GameData.Repositories.TryGetValue("ffxiv", out var files) ? files.Version : null;
        var updated = GameVersion.Check(Config, version);
        (VersionUnknown, Updated) = (updated == null, updated == true);
        if(VersionUnknown) return;
        var code = NativeCode.Verify(Config.GameVersion, scanner, log, out var problem);
        CompatibilityProblem = problem;
        if(code == null) {
            Config.Enabled = false;
            log.Warning(problem!);
            return;
        }
        Shadows.Initialize(code, interop);
        Crowd.Initialize(code);
        Profiler.Initialize(code);
        Watch.Initialize(code);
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
        if(NativeBlocked) {
            if(VersionUnknown && Stopwatch.GetElapsedTime(lookedAt).TotalSeconds >= 1) {
                lookedAt = Stopwatch.GetTimestamp();
                CheckGameVersion();
                if(!NativeBlocked) lookedAt = 0;
            }
            return;
        }
        if(!Config.Enabled && Test != null) {
            StopTest();
            ResultNote = "Test stopped because Aftercore was switched off.";
        }
        var pose = client.IsGPosing;
        var cutscene = condition[ConditionFlag.OccupiedInCutSceneEvent] || condition[ConditionFlag.WatchingCutscene] || condition[ConditionFlag.WatchingCutscene78];
        var duty = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95];
        if(pose != Situation.Pose || cutscene != Situation.Cutscene || duty != Situation.Duty ||
           client.TerritoryType != zone || Stopwatch.GetElapsedTime(lookedAt).TotalMilliseconds > 100) {
            lookedAt = Stopwatch.GetTimestamp();
            LookAround(pose, cutscene, duty);
        }
        RefreshPolicy();
        if(ExperimentalPhysics != null && !CanExperiment) SetPhysicsExperiment(null);
        // ("Vanilla" is a promise: nothing cuts anything there)
        var preset = Config.Enabled ? Presets.Of(Active.Preset, Config) : Overrides.None;
        var settings = ScalingSettings(preset);
        var scaling = settings.Physics || settings.Shadows || settings.Characters;
        var detailed = Capture != null || Trial is { Detailed: true };
        Profiler.Wanted = Test?.Current.Measure ?? (detailed ? Detail.Parts : Trial != null ? Detail.Waits :
            window.Looking ? window.Measurement : scaling ? Detail.Waits : Detail.Off);
        var inspect = detailed || (Test != null && testingOverhead && Profiler.Wanted == Detail.Parts) || (!Measuring && window.LookingAtPlugins);
        var sample = Profiler.Frame(inspect: inspect, physics: Capture != null);
        if(!Measuring && window.LookingAtStats && sample is { } stats) memory.Add(stats);
        else if(memory.Started) memory = default;
        Watch.Update(Environment.TickCount64, window.LookingAtPlugins, !Measuring);
        if(window.Looking) Watch.Check(Environment.TickCount64);
        if(Measuring && sample is { } frame) Measure(frame);
        reloads = Crowd.Reloads;
        if(!scaling) Scaler.Reset();
        else if(sample is { } last) {
            var shown = Math.Min(Crowd.Shown, preset.Visible ?? int.MaxValue);
            Scaler.Add(Now, last.ScalingMs, last.Busy >= 0 && Comparable(), settings, shown,
                Math.Min(Crowd.Total, preset.Visible ?? int.MaxValue), Shadows.Applied, last.Ms, last.LoadMs,
                Crowd.Resting > 0, Crowd.Acting(new Overrides(Visible: Scaler.Characters)), last.LampViewCalls,
                float.IsFinite(last.LightViewsMs) ? last.LightViewsMs : null);
        }
        var wanted = Wanted(preset);
        if(Capture != null) lastFrame = new(Active.Preset, wanted, Config.TargetFps, Config.Enabled);
        Apply(wanted);
        statusBar.Update(Config.ShowInBar, Config.Enabled, SettingsOpen, Active.Preset);
    }

    private ScalerSettings ScalingSettings(in Overrides preset) {
        if(!Config.Enabled || !Config.Scale || Active.Preset == Preset.Vanilla || SettingsOpen || Test != null || Trial != null) return default;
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
            // Both Max FPS variants change shadows. Only a skipped physics call proves the difference was active.
            var acted = ExperimentalPhysics != null ? test.Current.Overrides.PhysicsRange != null && scene.Resting > 0
                : testingOverhead || Acting(test.Current.Overrides);
            test.Add(Now, frame with { Acted = acted }, Comparable(), scene);
            if(test.Done) Finish(test);
        } else if(Capture is { } capture && lastFrame is { } recorded) {
            capture.Add(Now, frame, Comparable(), recorded, scene, readContext);
            if(!capture.Done) return;
            Capture = null;
            SaveReport("baseline", capture.Report);
        } else if(Trial is { } trial) {
            trial.Add(frame, Comparable(), scene.Shown);
            if(trial.Step != TrialStep.Done) return;
            Tried = (trial.Name, trial.Result());
            SaveReport("plugin", report => trial.Report(report, Config.TargetFps));
            Trial = null;
        }
    }

    internal Overrides Wanted(in Overrides preset) {
        if(SettingsOpen || NativeBlocked || !Config.Enabled) return Overrides.None;
        var wanted = Test is { } test ? test.Current.Overrides
            : Scaler.Cutting ? Overrides.Strictest(preset, Scaler.Limits(Config)) : preset;
        // The game-physics half of the experiment must stay completely unmodified.
        var experiment = ExperimentalPhysics != null && CanExperiment
            ? Test == null ? ExperimentalPhysics : wanted.PhysicsRange
            : null;
        return Policy.Filter(wanted, experiment);
    }


    // The only place anything of the game's is changed from, and all of it is in memory only.
    private void Apply(in Overrides wanted) {
        Shadows.Wanted = wanted;
        Shadows.Update();
        Crowd.Update(wanted, Policy.Protected, ExperimentalPhysics != null && CanExperiment);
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
            house = data.GetExcelSheet<TerritoryType>().GetRowOrDefault(zone)?.TerritoryIntendedUse.RowId == (uint)IntendedUse.HousingIndoor;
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

    private bool StartMeasuring() {
        if(NativeBlocked || Measuring) return false;
        (SavedReport, Results, Tried, ResultNote) = (null, null, null, string.Empty);
        return true;
    }

    internal void StartTrial(OtherPlugin other, bool detailed = false) {
        if(!StartMeasuring()) return;
        ExperimentalPhysics = null;
        trialGuard = detectedGuard;
        Trial = new PluginTrial(other.Id, other.Name, detailed);
    }

    /// <summary>Where the player can switch it: its own settings, or Dalamud's list.</summary>
    internal void ShowPlugin(string id, bool settings) {
        try {
            if(settings && plugin.InstalledPlugins.FirstOrDefault(p => p.InternalName == id && p.IsLoaded && p.HasConfigUi) is { } other) other.OpenConfigUi();
            else plugin.OpenPluginInstallerTo(PluginInstallerOpenKind.InstalledPlugins, Watch.NameOf(id));
        } catch(Exception ex) {
            log.Error(ex, $"Opening the settings of {id} failed.");
        }
    }

    internal void StartCapture() {
        if(!StartMeasuring()) return;
        lastFrame = null;
        Capture = new BaselineCapture();
    }

    public void StartTest(TestOf what) {
        if(!Config.Enabled || !StartMeasuring()) return;
        ExperimentalPhysics = null;
        testingOverhead = what == TestOf.Aftercore;
        skipped.Clear();
        var test = NewTest(what, skipped);
        if(test.Variants > 1) Test = test;
        else ResultNote = "There is nothing to compare here: none of these settings can change anything in this place.";
    }

    internal void StartPhysicsTest(bool maxFps = false) {
        if(maxFps && (ExperimentalPhysics != Overrides.Nobody || !Shadows.Ready)) return;
        if(ExperimentalPhysics is not { } range || !CanExperiment || !StartMeasuring()) return;
        testingOverhead = false;
        skipped.Clear();
        Test = new AbTest(TestPlans.Physics(Policy, range, maxFps), Config.TestRounds, Config.TestSeconds, new Random(), Config.TargetFps);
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
        Trial = null;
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
        openingReport = null;
        SavedReport = null;
        try {
            var scene = new ReportScene(DateTime.Now, Config.GameVersion, client.TerritoryType, objects.PlayerObjects.Count(),
                ExperimentalPhysics is { } range ? $"{Policy.Guard} (experimental physics, range {range})" : Policy.Guard,
                Shadows.Sun, Profiler.CoresUsed, UpdateCost.Ms + DrawCost.Ms) {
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

    /// <summary>Shows the last report in Explorer, without holding up the game's frame.</summary>
    internal Task ShowReport() {
        if(SavedReport is not { } path) return Task.CompletedTask;
        if(openingReport is { IsCompleted: false }) return openingReport;
        openingReport = null;
        var note = ResultNote;
        return openingReport = Task.Run(() => {
            try {
                reveal(path);
                return null;
            } catch(Exception ex) {
                log.Error(ex, "Opening the reports folder failed.");
                return (note + "\nThe reports folder could not be opened. See /xllog for details.").TrimStart();
            }
        });
    }

    // A failed save or restore must not leave the other controls active.
    private void Cleanup(string operation, Action action) {
        try {
            action();
        } catch(Exception ex) {
            log.Error(ex, $"Failed to {operation} while unloading Aftercore.");
        }
    }

    private int hooksDisposed;
    private void DisposeHooks() {
        // A timed-out framework callback may still run after the fallback below.
        if(Interlocked.Exchange(ref hooksDisposed, 1) != 0) return;
        Cleanup("remove shadow hooks", Shadows.Dispose);
        Cleanup("remove character hooks", Crowd.Dispose);
        Cleanup("remove profiler hooks", Profiler.Dispose);
    }

    public void Dispose() {
        Cleanup("save settings", () => plugin.SavePluginConfig(Config));
        Cleanup("remove the command", () => commands.RemoveHandler(Command));
        framework.Update -= OnUpdate;
        plugin.ActivePluginsChanged -= PluginsChanged;
        plugin.UiBuilder.Draw -= Draw;
        Watch.Dispose();
        plugin.UiBuilder.OpenMainUi -= Open;
        plugin.UiBuilder.OpenConfigUi -= Open;
        windows.RemoveAllWindows();
        Cleanup("remove the status bar entry", statusBar.Dispose);
        // (closing the game: nothing left to put back, and its thread may not run again)
        if(!NativeBlocked && !framework.IsFrameworkUnloading) {
            try {
                // (there none of the hooks is running, so they can go as well)
                var gone = framework.RunOnFrameworkThread(() => {
                    Cleanup("restore shadows", Shadows.Restore);
                    Cleanup("restore character limits", () => Crowd.Update(Overrides.None, true));
                    Cleanup("restore furniture effects", () => Furniture.Update(null));
                    Cleanup("restore name plates", () => namePlates.Update(false));
                    DisposeHooks();
                });
                if(!gone.Wait(TimeSpan.FromSeconds(2))) log.Warning("Restoring game settings took longer than two seconds.");
            } catch(Exception ex) {
                log.Error(ex, "Restoring game settings failed.");
            }
        }
        DisposeHooks();
        window.Dispose();
    }
}
