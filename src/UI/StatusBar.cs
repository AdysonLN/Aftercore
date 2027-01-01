using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text;
using Dalamud.Plugin.Services;

namespace Aftercore;

/// <summary>"On" or "Off" in the server info bar, next to the clock, for those who switched it on.</summary>
internal sealed class StatusBar(IDtrBar bar, Action open, Action toggle, IPluginLog log) : IDisposable {
    private IDtrBarEntry? entry;
    private (bool On, bool Paused, Preset Preset)? shown;
    private bool failed;

    /// <summary>Every frame, but the game only gets a new text when something changed.</summary>
    public void Update(bool wanted, bool on, bool paused, Preset preset) {
        if(!wanted) {
            Dispose();
            failed = false;
            return;
        }
        var now = (on, on && paused, on ? preset : default);
        if(failed || shown == now) return;
        try {
            if(entry == null) {
                entry = bar.Get("Aftercore");
                entry.OnClick = click => (click.ClickType == MouseClickType.Right ? toggle : open)();
            }
            entry.Text = Text(now.Item1, now.Item2);
            entry.Tooltip = Tip(now.Item1, now.Item2, preset);
            entry.Shown = true;
            shown = now;
        } catch(Exception ex) {
            // (another copy of the plugin has it already, for example)
            failed = true;
            log.Warning(ex, "The entry in the server info bar isn't available.");
        }
    }

    internal static string Text(bool on, bool paused) => $"{(char)SeIconChar.BoxedLetterA} {(!on ? "Off" : paused ? "Paused" : "On")}";

    internal static string Tip(bool on, bool paused, Preset preset) =>
        (!on ? "Aftercore is off" : paused ? "Aftercore is paused while the game's settings are open" : $"Aftercore is on, {Presets.Name(preset)} is used here") +
        $"\nLeft click opens it, right click switches it {(on ? "off" : "on")}";

    public void Dispose() {
        entry?.Remove();
        (entry, shown) = (null, null);
    }
}
