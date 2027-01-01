using System.Runtime.InteropServices;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Physics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.System.Framework;

namespace Aftercore;

// Resolve once during initialization. A first match alone cannot identify a function.
internal sealed class NativeCode {
    private readonly ISigScanner scanner;
    private readonly IPluginLog log;
    // ScanAllText returns real addresses even when the scanner searches a copy.
    private readonly nint start;
    private readonly int size;

    private NativeCode(ISigScanner scanner, IPluginLog log) {
        this.scanner = scanner;
        this.log = log;
        start = scanner.Module.BaseAddress + checked((int)scanner.TextSectionOffset);
        size = scanner.TextSectionSize;
        if(start <= 0 || size <= 0) throw new InvalidOperationException("Missing game code section.");
    }

    internal static NativeCode? Verify(string version, ISigScanner scanner, IPluginLog log, out string? problem) {
        if(!GameVersion.Supports(version)) {
            problem = $"Game build {version}\nSupported build {GameVersion.Built}";
            return null;
        }
        try {
            if(!LayoutMatches()) {
                problem = "The loaded game structures differ from the supported layout.";
                return null;
            }
            problem = null;
            return new NativeCode(scanner, log);
        } catch(Exception ex) {
            problem = "Could not verify the game layout. See /xllog for details.";
            log.Warning(ex, problem);
            return null;
        }
    }

    internal bool Contains(nint address) => address >= start && address - start < size;

    internal nint Unique(string signature) {
        try {
            var matches = scanner.ScanAllText(signature);
            if(matches is [var address] && Contains(address)) {
                // ScanText resolves the target of an E8 call. ScanAllText establishes uniqueness first.
                if(!signature.StartsWith("E8 ", StringComparison.Ordinal)) return address;
                if(scanner.TryScanText(signature, out var target) && Contains(target)) return target;
            }
            log.Warning($"Expected one game code address, found {matches.Length} matches for {signature}.");
        } catch(Exception ex) {
            log.Warning(ex, $"Failed to scan for {signature}.");
        }
        return 0;
    }

    // Verify the loaded ClientStructs assembly before reading a native pointer. These offsets are for GameVersion.Built.
    internal static unsafe bool LayoutMatches() {
        static bool At<T>(string field, int offset) where T : unmanaged => Marshal.OffsetOf<T>(field) == offset;
        try {
            return sizeof(TaskManager.RootTask) == 0x78 && sizeof(BonePhysicsModule) == 0x590 &&
                At<Framework>(nameof(Framework.TaskManager), 0x1700) &&
                At<TaskManager>(nameof(TaskManager.TaskList), 0x58) &&
                At<TaskManager.RootTask>(nameof(TaskManager.RootTask.Next), 0x30) &&
                At<BonePhysicsModule>(nameof(BonePhysicsModule.Skeleton), 0x98) &&
                At<BonePhysicsModule>(nameof(BonePhysicsModule.BoneSimulators), 0xA0) &&
                At<GameObjectManager>(nameof(GameObjectManager.DrawLimitOverride), 0xC) &&
                At<GraphicsConfig>(nameof(GraphicsConfig.ShadowVisibilityTypeFlags), 0x34) &&
                At<GraphicsConfig>(nameof(GraphicsConfig.ShadowCascadeCountType), 0x37) &&
                At<GraphicsConfig>(nameof(GraphicsConfig.ShadowLightValidType), 0x41);
        } catch(ArgumentException) {
            return false;
        }
    }
}
