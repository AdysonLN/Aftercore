using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Aftercore;

/// <summary>Hides all name plates at once, for the test: how much drawing them costs. The game goes on working out what's on them.</summary>
public sealed unsafe class NamePlates(IGameGui gui) {
    private bool hidden;
    public bool Hidden => hidden;

    /// <summary>Once a frame, on the game's thread.</summary>
    public void Update(bool hide) {
        if(!hide && !hidden) return;
        var addon = gui.GetAddonByName<AtkUnitBase>("NamePlate"u8);
        if(addon == null || addon->RootNode == null) hidden = false;
        else if(hide && addon->RootNode->IsVisible()) {
            addon->RootNode->ToggleVisibility(false);
            hidden = true;
        } else if(!hide) {
            addon->RootNode->ToggleVisibility(true);
            hidden = false;
        }
    }
}
