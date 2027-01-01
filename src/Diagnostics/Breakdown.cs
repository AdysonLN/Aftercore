namespace Aftercore;

/// <summary>One part of the main thread's frame. Waiting is how much of Ms the thread was asleep.</summary>
public readonly record struct Part(string Name, float Ms, float Waiting, int Group);

/// <summary>
/// Splits the main thread's time into parts that never overlap: what runs inside another part counts only for itself, so the
/// parts always add up to the frame.
/// </summary>
public sealed class Breakdown {
    // TaskManager.TaskList indices for GameVersion.Built. Keep gaps, including the unnamed character tasks.
    internal const int HudInput = 14, GameLogic = 16, SceneObjects = 18, SkeletonAnimation = 19, SkeletonPositions = 20;
    internal const int BoneDrivers = 23, Physics = 25, SceneObjectsEnd = 27, PrepareViews = 28, Drawing = 30;
    internal const int HudUpdate = 37, HudDraw = 41;
    public const int Phases = 42;
    // Intervals measured separately from the game's task lists.
    public const int Between = Phases, Finishing = Phases + 1, Commands = Phases + 2, Present = Phases + 3, MainView = Phases + 4, LightViews = Phases + 5, Bones = Phases + 6, Handover = Phases + 7;
    public const int Count = Phases + 8;
    private const float Small = 0.03f;

    private static readonly Dictionary<int, string> Names = new() {
        [0] = "Frame start", [2] = "File streaming", [3] = "System checks", [7] = "Input devices", [9] = "Input devices, applied",
        [10] = "File loading", [11] = "Timelines: emotes, skills, cutscenes", [12] = "Collision", [13] = "Network messages",
        [HudInput] = "Game windows, input", [15] = "Collision, end", [GameLogic] = "Game logic: characters, actions, events", [17] = "Camera",
        [SceneObjects] = "Scene objects", [SkeletonAnimation] = "Skeleton animation", [SkeletonPositions] = "Skeleton positions", [22] = "Head and eye tracking",
        [BoneDrivers] = "Bone drivers", [Physics] = "Hair and cloth physics", [26] = "Timelines, end", [SceneObjectsEnd] = "Scene objects, end",
        [PrepareViews] = "Drawing: preparing views and shadows", [Drawing] = "Drawing: everything but the views", [32] = "Screenshots", [33] = "Housing",
        [34] = "World layout", [35] = "Loaded resources", [HudUpdate] = "Game windows, update", [39] = "Frame end", [HudDraw] = "Game windows, drawing",
        [Between] = "Between frames and plugin updates", [Handover] = "Hand-over to the render thread", [Finishing] = "Sorting draw commands, sound, the rest",
        [Commands] = "Sending draw commands to the driver", [Present] = "Plugin windows, showing the picture",
        [MainView] = "Drawing: main view and sun shadows", [LightViews] = "Drawing: lamp shadows",
        [Bones] = "Shared bone processing",
    };

    // Indices into Groups, GroupHelp and the corresponding UI colors.
    private enum Category { Game, Characters, Drawing, Hud, Shared, Waiting }

    /// <summary>The parts in a few groups, each with its working time only, and all the waiting as the last one.</summary>
    public static readonly string[] Groups = ["Game", "Characters", "Drawing", "Game windows", "Shared", "Waiting"];

    /// <summary>What a group is, and what would make it smaller.</summary>
    public static readonly (string About, string Hint)[] GroupHelp = [
        ("The game's own thinking: characters, actions, quests, the camera and what the server sends.", "Not much can be done about it. It grows with the number of characters around you."),
        ("Moving every character: animation, looking around, hair and cloth.", "Fewer characters and less physics make it smaller."),
        ("Preparing views, shadows and draw commands. Includes some work at frame end.", "Test lamp shadows and distance separately. Their impact varies by scene."),
        ("The game's HUD includes hotbars, chat, the party list and name plates. Plugin callbacks can run here too.", "Compare stable HUD layouts with CPU Inspector. Hidden elements may still update."),
        ("Shared intervals include game work, plugin callbacks, bone processing and presentation.", "Use /xlstats to investigate individual plugins."),
        ("Estimated time waiting for presentation, a frame limit, the render thread or other threads.", "A long wait for the render thread can come from shadows or the graphics card. Check frame limits before comparing results."),
    ];

    public static int Group(int part) => (int)(part switch {
        >= SceneObjects and <= Physics or SceneObjectsEnd => Category.Characters,
        PrepareViews or Drawing or Finishing or Commands or MainView or LightViews or Handover => Category.Drawing,
        HudInput or HudUpdate or HudDraw => Category.Hud,
        Between or Present or Bones => Category.Shared,
        _ => Category.Game,
    });

    public static float[] GroupMs(float[] parts) {
        var all = new float[Groups.Length];
        for(var i = 0; i < Count; i++) {
            all[Group(i)] += parts[i] - parts[Count + i];
            all[(int)Category.Waiting] += parts[Count + i];
        }
        return all;
    }

    private readonly long[] ticks = new long[Count], cycles = new long[Count];
    private int current = Between;
    private long since;
    private ulong sinceCycles;

    public void Restart(long now, ulong cycle) {
        Array.Clear(ticks);
        Array.Clear(cycles);
        (current, since, sinceCycles) = (Between, now, cycle);
    }

    /// <summary>From now on the time belongs to the next part. Returns the one it belonged to.</summary>
    public int Switch(int next, long now, ulong cycle) {
        ticks[current] += now - since;
        cycles[current] += (long)(cycle - sinceCycles);
        (since, sinceCycles) = (now, cycle);
        var before = current;
        current = next;
        return before;
    }

    // The scaler only needs these two. Keep the full per-phase arrays out of its frame loop.
    public (float Present, float Render) TakeWaits(long now, ulong cycle, double ticksPerMs, double cyclesPerTick) {
        Switch(Between, now, cycle);
        var waits = (Waiting(Present, ticksPerMs, cyclesPerTick), Waiting(Handover, ticksPerMs, cyclesPerTick));
        Restart(now, cycle);
        return waits;
    }

    private float Waiting(int part, double ticksPerMs, double rate) =>
        rate > 0 ? (float)(Math.Clamp(ticks[part] - cycles[part] / rate, 0, ticks[part]) / ticksPerMs) : 0;

    /// <summary>Ends the frame: milliseconds of every part, then how many of them it waited.</summary>
    public float[] Take(long now, ulong cycle, double ticksPerMs, double cyclesPerTick) {
        Switch(Between, now, cycle);
        var parts = new float[Count * 2];
        for(var i = 0; i < Count; i++) {
            parts[i] = (float)(ticks[i] / ticksPerMs);
            parts[Count + i] = Waiting(i, ticksPerMs, cyclesPerTick);
        }
        Restart(now, cycle);
        return parts;
    }

    public static float[]? Average(IEnumerable<float[]?> all) {
        float[]? sum = null;
        var count = 0;
        foreach(var parts in all) {
            if(parts == null) continue;
            sum ??= new float[Count * 2];
            for(var i = 0; i < sum.Length; i++) sum[i] += parts[i];
            count++;
        }
        for(var i = 0; i < (sum?.Length ?? 0); i++) sum![i] /= count;
        return sum;
    }

    public static string Name(int part) => Names.TryGetValue(part, out var name) ? name : $"Game task {part}";

    /// <summary>The biggest first, with the tiny ones added together at the end.</summary>
    public static Part[] Rows(float[] parts) {
        var all = Enumerable.Range(0, Count).Select(i => new Part(Name(i), parts[i], parts[Count + i], Group(i))).ToArray();
        var small = all.Where(p => p.Ms < Small).ToArray();
        return all.Where(p => p.Ms >= Small).OrderByDescending(p => p.Ms)
            .Append(new Part($"{small.Length} smaller ones", small.Sum(p => p.Ms), small.Sum(p => p.Waiting), (int)Category.Game)).ToArray();
    }
}
