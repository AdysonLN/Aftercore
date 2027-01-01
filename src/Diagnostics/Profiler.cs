using System.Diagnostics;
using System.Runtime.InteropServices;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.Graphics.Physics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using Task = System.Threading.Tasks.Task;

namespace Aftercore;

/// <summary>Waits feeds the scaler, Header keeps rolling numbers, Parts also times the phases.</summary>
public enum Detail { Off, Waits, Parts, Header }

/// <summary>Measures the frame on the game thread. Original game callbacks always run.</summary>
public sealed unsafe partial class Profiler : IDisposable {
    private const int Kept = 1200;
    private const uint LightViews = 24;     // RenderViews 0-23: six faces for each of four lights
    private const uint MainView = 30;

    private delegate void RenderDelegate(Manager* self);
    private delegate void RenderViewDelegate(Manager* self, byte enabled, uint view);
    private delegate void PhaseDelegate(TaskManager.RootTask* self, void* time);
    private delegate void CommandsDelegate(ImmediateContext* self, void* commands, uint count);
    private delegate void PresentDelegate(SwapChain* self);
    private delegate nint BonesDelegate(nint a, nint b, nint c, nint d);
    private delegate nint HandoverDelegate(nint device);
    private delegate void PrepareDelegate(BonePhysicsModule* self, BonePhysicsUpdater* updater);

    // DeviceDX11.PostTick, once a frame: waits for the render thread to finish the last picture, then shows it
    private const string HandoverSignature = "48 89 5C 24 10 48 89 6C 24 18 48 89 74 24 20 57 41 54 41 55 41 56 41 57 B8 30 43 00 00 E8 ?? ?? ?? ?? 48 2B E0";

    // Inside Manager.Render, and the only caller of the function that Customize+ and Slappy move bones in
    private const string BonesSignature = "48 89 5C 24 10 48 89 6C 24 18 48 89 74 24 20 57 48 83 EC 70 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 44 24 60 48 8B D9 48 8D 0D ?? ?? ?? ??";

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool QueryThreadCycleTime(nint thread, out ulong cycles);

    [LibraryImport("kernel32.dll")] internal static partial nint GetCurrentThread();

    private readonly IGameInteropProvider interop;
    private readonly IPluginLog log;
    private readonly Queue<FrameSample> recent = new(Kept);
    private double recentMs;
    private readonly Breakdown breakdown = new();
    private PhaseAllocations allocations;
    private bool inspecting;
    private volatile bool preparing;
    private long prepared;
    private int skeletons;
    // One atomic addition per worker completion. A frame boundary must never split the count from its ticks.
    // The low 20 bits allow over a million completions per frame. The upper 44 hold summed stopwatch ticks.
    private const int CountBits = 20;
    private const long CountMask = (1L << CountBits) - 1;
    private long workerPreparation;
    private Hook<RenderDelegate>? renderHook;
    private Hook<RenderViewDelegate>? viewHook;
    private Hook<PhaseDelegate>? phaseHook;
    private Hook<CommandsDelegate>? commandsHook;
    private Hook<PresentDelegate>? presentHook;
    private Hook<BonesDelegate>? bonesHook;
    private Hook<HandoverDelegate>? handoverHook;
    private Hook<PrepareDelegate>? prepareHook;
    private bool lastCounted, validSwitches = true;
    private Detail detail;                                   // (only changes between frames, never inside a hook)
    private long render, mainView, lightViews;                // (stopwatch ticks this frame)
    private int frameThread;
    private int boneCalls, lampViewCalls;
    private long lastAt;
    private ulong lastCycles;
    private TimeSpan lastPause;
    private double cyclesPerTick;
    private TimeSpan lastCpu;
    private long lastCpuAt, summedAt;

    /// <summary>Measurement detail for the next frame.</summary>
    public Detail Wanted { get; set; }
    /// <summary>Goes up whenever <see cref="Recent"/> is new.</summary>
    public int Summed { get; private set; }
    public bool CanSplit => phaseHook != null;
    private TimingGaps MissingHooks =>
        (presentHook == null ? TimingGaps.Present : 0) | (phaseHook == null ? TimingGaps.Phases : 0) |
        (renderHook == null ? TimingGaps.Render : 0) | (viewHook == null ? TimingGaps.Views : 0) |
        (bonesHook == null ? TimingGaps.Bones : 0) | (commandsHook == null ? TimingGaps.Commands : 0) |
        (handoverHook == null ? TimingGaps.RenderThread : 0);
    public Summary Recent { get; private set; }
    public float CoresUsed { get; private set; } = float.NaN;
    public float[] Graph { get; } = new float[240];

    internal Profiler(IGameInteropProvider interop, IPluginLog log) {
        this.interop = interop;
        this.log = log;
    }

    internal void Initialize(NativeCode code) {
        Task.Run(Calibrate);
        Add(ref renderHook, (nint)Manager.MemberFunctionPointers.Render, Render);
        Add(ref viewHook, (nint)Manager.MemberFunctionPointers.RenderView, RenderView);
        Add(ref commandsHook, (nint)ImmediateContext.MemberFunctionPointers.ProcessCommands, Commands);
        Add(ref presentHook, (nint)SwapChain.MemberFunctionPointers.Present, Present);
        Add(ref bonesHook, code.Unique(BonesSignature), Bones);
        Add(ref handoverHook, code.Unique(HandoverSignature), HandOver);
        Add(ref prepareHook, (nint)BonePhysicsModule.MemberFunctionPointers.CreateJobData, Prepare);
        // (all 42 are the same class, whose second virtual function runs the tasks in its list)
        var framework = Framework.Instance();
        var phases = framework == null ? null : framework->TaskManager.TaskList;
        var table = phases == null ? null : *(nint**)phases;
        const int runTasks = 1;
        Add(ref phaseHook, table == null ? 0 : table[runTasks], Phase);

        void Add<T>(ref Hook<T>? field, nint address, T detour) where T : Delegate {
            try {
                if(!code.Contains(address)) throw new InvalidOperationException("Missing or outside game code.");
                Volatile.Write(ref field, interop.HookFromAddress(address, detour));
            } catch(Exception ex) {
                log.Warning(ex, $"Hook unavailable for {typeof(T).Name}, the rest still works.");
            }
        }
    }

    // (Dalamud can run a detour before HookFromAddress has returned)
    private static Hook<T> Ready<T>(ref Hook<T>? field) where T : Delegate {
        Hook<T>? hook;
        while((hook = Volatile.Read(ref field)) == null) Thread.Yield();
        return hook;
    }

    // How many cycles the thread counter runs for each stopwatch tick: the quickest of a few short spins.
    private void Calibrate() {
        var best = 0.0;
        for(var i = 0; i < 12; i++) {
            if(!QueryThreadCycleTime(GetCurrentThread(), out var from)) return;
            var start = Stopwatch.GetTimestamp();
            long now;
            do now = Stopwatch.GetTimestamp(); while(now - start < Stopwatch.Frequency / 2000);
            if(!QueryThreadCycleTime(GetCurrentThread(), out var to) || to < from) return;
            best = Math.Max(best, (to - from) / (double)(now - start));
        }
        Volatile.Write(ref cyclesPerTick, best);
    }

    private bool Splitting => detail != Detail.Off && Environment.CurrentManagedThreadId == frameThread;

    private int Switch(int part) {
        if(inspecting) allocations.Switch(part);
        if(!QueryThreadCycleTime(GetCurrentThread(), out var cycles)) validSwitches = false;
        return breakdown.Switch(part, Stopwatch.GetTimestamp(), cycles);
    }

    private void Phase(TaskManager.RootTask* self, void* time) {
        var hook = Ready(ref phaseHook);
        if(!Splitting || self->Next == null) {
            hook.OriginalDisposeSafe(self, time);
            return;
        }
        var index = self - Framework.Instance()->TaskManager.TaskList;
        Switch(index is >= 0 and < Breakdown.Phases ? (int)index : Breakdown.Finishing);
        hook.OriginalDisposeSafe(self, time);
        Switch(Breakdown.Finishing);
    }

    private void Commands(ImmediateContext* self, void* commands, uint count) {
        var hook = Ready(ref commandsHook);
        var split = Splitting;
        var before = split ? Switch(Breakdown.Commands) : 0;
        hook.OriginalDisposeSafe(self, commands, count);
        if(split) Switch(before);
    }

    private void Present(SwapChain* self) {
        var hook = Ready(ref presentHook);
        var split = Splitting;
        var before = split ? Switch(Breakdown.Present) : 0;
        hook.OriginalDisposeSafe(self);
        // (the rest of the hand-over belongs to the game, what follows without it is between frames)
        if(split) Switch(before == Breakdown.Handover ? before : Breakdown.Between);
    }

    private nint HandOver(nint device) {
        var hook = Ready(ref handoverHook);
        var split = Splitting;
        if(split) Switch(Breakdown.Handover);
        var result = hook.OriginalDisposeSafe(device);
        if(split) Switch(Breakdown.Between);
        return result;
    }

    // Runs for every skeleton with hair or cloth, so it only takes the time and leaves the phases alone.
    private void Prepare(BonePhysicsModule* self, BonePhysicsUpdater* updater) {
        var hook = Ready(ref prepareHook);
        if(!preparing) {
            hook.OriginalDisposeSafe(self, updater);
            return;
        }
        var start = Stopwatch.GetTimestamp();
        hook.OriginalDisposeSafe(self, updater);
        Prepared(Stopwatch.GetTimestamp() - start, Environment.CurrentManagedThreadId == frameThread);
    }

    internal void Prepared(long ticks, bool onFrameThread) {
        if(onFrameThread) {
            prepared += ticks;
            skeletons++;
            return;
        }
        Interlocked.Add(ref workerPreparation, (ticks << CountBits) | 1L);
    }

    internal PhysicsPreparation TakePreparation() {
        var workers = Interlocked.Exchange(ref workerPreparation, 0);
        var all = new PhysicsPreparation(skeletons, Ms(prepared), (int)(workers & CountMask), Ms(workers >>> CountBits));
        (skeletons, prepared) = (0, 0);
        return all;
    }

    private nint Bones(nint a, nint b, nint c, nint d) {
        var hook = Ready(ref bonesHook);
        var split = Splitting;
        var before = split ? Switch(Breakdown.Bones) : 0;
        var result = hook.OriginalDisposeSafe(a, b, c, d);
        if(split) {
            Switch(before);
            boneCalls++;
        }
        return result;
    }

    private void Render(Manager* self) {
        var hook = Ready(ref renderHook);
        var start = Stopwatch.GetTimestamp();
        hook.OriginalDisposeSafe(self);
        if(Environment.CurrentManagedThreadId == frameThread) render += Stopwatch.GetTimestamp() - start;
    }

    private void RenderView(Manager* self, byte enabled, uint view) {
        var hook = Ready(ref viewHook);
        if(!Splitting || view is >= LightViews and not MainView) {
            hook.OriginalDisposeSafe(self, enabled, view);
            return;
        }
        var before = Switch(view == MainView ? Breakdown.MainView : Breakdown.LightViews);
        var start = Stopwatch.GetTimestamp();
        hook.OriginalDisposeSafe(self, enabled, view);
        var took = Stopwatch.GetTimestamp() - start;
        Switch(before);
        if(view == MainView) mainView += took;
        else {
            lightViews += took;
            lampViewCalls++;
        }
    }

    private void Change(Detail to) {
        var changingPage = (detail is Detail.Header or Detail.Parts) && (to is Detail.Header or Detail.Parts);
        detail = to;
        lastAt = 0;
        recent.Clear();
        recentMs = 0;
        if(!changingPage) {
            lastCpuAt = 0;
            CoresUsed = float.NaN;
            Array.Clear(Graph);
            Recent = default;
        } else {
            Recent = Recent with { Parts = null };
        }
        Summed++;
        // (the first summary comes after a quarter of a second, the next ones every second)
        summedAt = Stopwatch.GetTimestamp() - Stopwatch.Frequency * 3 / 4;
        Set(presentHook, to != Detail.Off);
        Set(handoverHook, to != Detail.Off);
        Set(renderHook, to == Detail.Parts);
        Set(viewHook, to == Detail.Parts);
        Set(bonesHook, to == Detail.Parts);
        Set(phaseHook, to == Detail.Parts);
        Set(commandsHook, to == Detail.Parts);
    }


    private static void Set<T>(Hook<T>? hook, bool on) where T : Delegate {
        if(hook == null || hook.IsEnabled == on) return;
        if(on) hook.Enable();
        else hook.Disable();
    }

    /// <summary>Once a frame, always from the same place on the game's thread and outside every hook here. Null while off, and for the first one.</summary>
    /// <param name="inspect">Also counts what the phases allocate.</param>
    /// <param name="physics">And how long physics takes to prepare.</param>
    public FrameSample? Frame(bool inspect = false, bool physics = false) {
        var allocated = inspecting ? allocations.Finish() : default(PhaseBytes?);
        var all = preparing || physics ? TakePreparation() : default;
        var preparation = preparing && prepareHook is { IsEnabled: true } ? all : default(PhysicsPreparation?);
        inspecting = inspect && Wanted == Detail.Parts && CanSplit;
        preparing = inspecting && physics;
        Set(prepareHook, preparing);
        frameThread = Environment.CurrentManagedThreadId;
        if(Wanted != detail) Change(Wanted);
        if(detail == Detail.Off) return null;
        var now = Stopwatch.GetTimestamp();
        var pause = GC.GetTotalPauseDuration();
        var counted = QueryThreadCycleTime(GetCurrentThread(), out var cycles);
        FrameSample? sample = null;
        if(lastAt != 0) {
            var ticks = now - lastAt;
            var rate = counted && lastCounted && cycles >= lastCycles && validSwitches ? Volatile.Read(ref cyclesPerTick) : 0;
            var ticksPerMs = Stopwatch.Frequency / 1000.0;
            var detailed = detail == Detail.Parts;
            var parts = detailed && CanSplit && rate > 0 ? breakdown.Take(now, cycles, ticksPerMs, rate) : null;
            (float Present, float Render)? waits = parts == null && rate > 0 ? breakdown.TakeWaits(now, cycles, ticksPerMs, rate) : null;
            if(parts == null && waits == null) breakdown.Restart(now, cycles);
            sample = new FrameSample(Ms(ticks), rate > 0 ? (float)Math.Min(1, (cycles - lastCycles) / (rate * ticks)) : -1f,
                detailed && renderHook != null ? Ms(render) : float.NaN,
                detailed && viewHook != null ? Ms(mainView) : float.NaN,
                detailed && viewHook != null ? Ms(lightViews) : float.NaN,
                (float)(pause - lastPause).TotalMilliseconds, parts, PresentWait: presentHook != null ? waits?.Present : null) {
                RenderWait = handoverHook != null ? waits?.Render : null,
                Preparation = preparation,
                Missing = (detailed ? MissingHooks : MissingHooks & (TimingGaps.Present | TimingGaps.RenderThread)) | (rate > 0 ? 0 : TimingGaps.Cycles),
                BoneCalls = detailed && bonesHook != null ? boneCalls : null,
                Allocations = detailed ? allocated : null,
                LampViewCalls = detailed && viewHook != null ? lampViewCalls : null
            };
            if(detail is Detail.Parts or Detail.Header) Keep(sample.Value, now);
        }
        lastCounted = counted;
        validSwitches = true;
        lastAt = now;
        lastCycles = cycles;
        lastPause = pause;
        render = mainView = lightViews = 0;
        boneCalls = lampViewCalls = 0;
        if(sample == null) breakdown.Restart(now, cycles);
        return sample;
    }

    private static float Ms(long ticks) => (float)(ticks * 1000.0 / Stopwatch.Frequency);

    private void Keep(in FrameSample sample, long now) {
        // Keep the window bounded in place instead of copying and reversing it twice a second.
        recentMs += sample.Ms;
        while(recent.Count > 0 && (recent.Count == Kept || recentMs >= 5000))
            recentMs -= recent.Dequeue().Ms;
        recent.Enqueue(sample);
        Array.Copy(Graph, 1, Graph, 0, Graph.Length - 1);
        Graph[^1] = sample.Ms;
        if(now - summedAt < Stopwatch.Frequency) return;
        summedAt = now;
        Summed++;
        Recent = Summary.Of(recent);
        if(now - lastCpuAt < Stopwatch.Frequency) return;
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        if(lastCpuAt != 0) CoresUsed = (float)((cpu - lastCpu).TotalSeconds / Stopwatch.GetElapsedTime(lastCpuAt, now).TotalSeconds);
        lastCpu = cpu;
        lastCpuAt = now;
    }

    public void Dispose() {
        Release(phaseHook);
        Release(commandsHook);
        Release(presentHook);
        Release(viewHook);
        Release(renderHook);
        Release(bonesHook);
        Release(handoverHook);
        Release(prepareHook);

        void Release<T>(Hook<T>? hook) where T : Delegate {
            try {
                hook?.Dispose();
            } catch(Exception ex) {
                log.Error(ex, $"Failed to remove {typeof(T).Name}.");
            }
        }
    }
}
