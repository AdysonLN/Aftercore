using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Aftercore;

internal readonly record struct HotbarState(int Loaded, int Visible) {
    public int Hidden => Loaded - Visible;
}

internal readonly record struct CaptureContext(HotbarState Standard, HotbarState Cross,
    long AllocatedBytes, int Gen0, int Gen1, int Gen2) {
    private static readonly string[] StandardNames = ["_ActionBar", "_ActionBar01", "_ActionBar02", "_ActionBar03",
        "_ActionBar04", "_ActionBar05", "_ActionBar06", "_ActionBar07", "_ActionBar08", "_ActionBar09"];
    private static readonly string[] CrossNames = ["_ActionCross", "_ActionDoubleCrossL", "_ActionDoubleCrossR"];

    // Read only at capture boundaries on the framework thread. No addon pointer escapes this method.
    public static CaptureContext Read(IGameGui gui) => new(
        Count(gui, StandardNames), Count(gui, CrossNames),
        GC.GetTotalAllocatedBytes(), GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));

    private static unsafe HotbarState Count(IGameGui gui, string[] names) {
        int loaded = 0, visible = 0;
        foreach(var name in names) {
            var addon = gui.GetAddonByName<AtkUnitBase>(name);
            if(addon == null) continue;
            loaded++;
            if(addon->IsVisible) visible++;
        }
        return new(loaded, visible);
    }
}
