using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace Aftercore;

// What other plugins cost. It only looks: which plugin is worth its time is for the player to say.
public sealed partial class MainWindow {
    private const long MuchMemory = 50_000;      // (bytes a frame: plugins that do little there stay far below)
    private const float MuchTime = 0.5f;
    private const int FewPlugins = 5;
    private static readonly (Inside Where, int Part, FontAwesomeIcon Icon, string Name, string Help)[] Insides = {
        (Inside.Physics, Breakdown.Physics, FontAwesomeIcon.Wind, "Hair and cloth physics", "The game moves hair and clothes here, and some plugins work on the bones of everyone around."),
        (Inside.Bones, Breakdown.Bones, FontAwesomeIcon.Bone, "Moving bones before drawing", "Body scaling and posing work here, for every character they know."),
        (Inside.Drawing, Breakdown.Drawing, FontAwesomeIcon.PaintBrush, "Drawing, without the views", "A large part of the game's own. Some plugins finish their bones here."),
    };
    private string trialOf = "";
    private bool allPlugins, detailedTrial;
    private (OtherPlugin[] Of, string[] Names) choices = ([], []);
    // (written once for each look around, every second or two, and not in every frame)
    private ((object, object?, object, float) Of, (string All, string Short)[] Here, string Elsewhere) names;
    private ((object?, object, float) Of, (string Name, string Short, string About)[] Rows) timeRows;
    private (TrialMetric[] Of, (string Name, string On, string Off, string Difference)[] Rows) detailRows;

    private void DrawPlugins() {
        if(plugin.Trial is { } trial) {
            DrawTrial(trial);
            return;
        }
        var watch = plugin.Watch;
        var busy = plugin.Test != null || plugin.Capture != null;
        var now = plugin.Profiler.Recent;
        float? Part(int part) => now.Parts is { } parts ? parts[part] - parts[Breakdown.Count + part] : null;
        long? Memory(Inside where) => now.Allocations is not { } taken ? null : where switch { Inside.Physics => taken.Physics, Inside.Bones => taken.Bones, _ => taken.Drawing };

        if(plugin.Tried is { } tried) DrawTried(tried.Name, tried.Result);
        // (or why there is no result)
        if(plugin.Tried != null || plugin.Results == null && plugin.SavedReport == null) DrawSaved();
        if(watch.LivePoseOn) LivePoseNotice();
        foreach(var (where, part, _, name, _) in Insides) {
            if(Memory(where) is not (>= MuchMemory and var bytes) || watch.Hooks?.GetValueOrDefault(where) is not { Length: > 0 } here) continue;
            var names = string.Join(", ", here.Select(watch.NameOf));
            var first = watch.Loaded.FirstOrDefault(p => p.Id == here[0]);
            var cost = Part(part) is { } time ? $"{time:0.0} ms" : "time unavailable";
            if(Theme.Notice(FontAwesomeIcon.ExclamationTriangle, Theme.Warning, $"{name} ({names})",
                $"The whole phase used {bytes / 1000} KB per frame ({cost}). Test each plugin separately to estimate its impact.",
                first == null || busy ? null : $"Test {first.Name}")) plugin.StartTrial(first!, detailedTrial);
        }

        Theme.Section("Time of each plugin", "Updates and windows per frame. Dalamud measures it while this tab is open.");
        if(watch.TimesProblem) Theme.Note("This Dalamud version doesn't give these times. /xlstats may show them.");
        else if(watch.Times is not { } times) Theme.Note(busy ? "Not while another measurement is running." : "Measuring, this takes a few seconds.");
        else {
            if(timeRows.Of != (times, watch.Loaded, Theme.Scale)) timeRows = ((times, watch.Loaded, Theme.Scale), times.Select(t => (watch.NameOf(t.Id), Fitted(watch.NameOf(t.Id)), $"Updates {t.UpdateMs:0.00} ms, windows {t.DrawMs:0.00} ms")).ToArray());
            for(var i = 0; i < (allPlugins ? times.Length : Math.Min(FewPlugins, times.Length)); i++) {
                // (scrolled out of sight)
                var tall = 2 * ImGui.GetTextLineHeight() + 12 * Theme.Scale;
                if(!ImGui.IsRectVisible(new Vector2(1, tall))) {
                    ImGui.SetCursorPosY(ImGui.GetCursorPosY() + tall);
                    continue;
                }
                InsideRow(FontAwesomeIcon.Plug, timeRows.Rows[i].Short, timeRows.Rows[i].About, times[i].Ms, null, times[i].Ms >= MuchTime);
                Theme.Tip(timeRows.Rows[i].Name, "Only its updates and windows. What it does inside the game's own work comes on top, see below. An open window counts as long as it's open, this one too.");
            }
            if(times.Length > FewPlugins && !allPlugins) InsideRow(FontAwesomeIcon.EllipsisH, "All others", $"{times.Length - FewPlugins} plugins together", times.Skip(FewPlugins).Sum(t => t.Ms), null, false);
            if(times.Length > FewPlugins && ImGui.Button(allPlugins ? "Show fewer plugins" : $"Show all {times.Length} plugins")) allPlugins = !allPlugins;
        }

        Theme.Section("Plugins inside the game's work", "Managed memory and CPU time per frame for the whole phase.");
        var elsewhere = watch.Elsewhere;
        if(names.Of != (watch.Loaded, watch.Hooks, elsewhere, Theme.Scale)) {
            names = ((watch.Loaded, watch.Hooks, elsewhere, Theme.Scale), Insides.Select(i => {
                var here = watch.Hooks?.GetValueOrDefault(i.Where);
                var who = !watch.Ready ? "Checking plugins" : here == null ? "Hook information unavailable" : here.Length == 0 ? "No plugin identified" : string.Join(", ", here.Select(watch.NameOf));
                return (who, Fitted(who));
            }).ToArray(), Fitted(string.Join(", ", elsewhere.Select(e => watch.NameOf(e.Id)))));
        }
        for(var i = 0; i < Insides.Length; i++) {
            var (where, part, icon, name, help) = Insides[i];
            var (who, shortened) = names.Here[i];
            var bytes = Memory(where);
            InsideRow(icon, name, shortened, Part(part), bytes, bytes >= MuchMemory);
            if(ImGui.IsItemHovered()) Theme.Tip(name, $"{help}\n\nFound here right now: {who}. That shows where a plugin can run, not what it costs. The totals include all work in this phase, including Dalamud and other plugins.");
        }
        if(elsewhere.Length > 0) {
            InsideRow(FontAwesomeIcon.PuzzlePiece, "Everywhere else in the game", names.Elsewhere, null, null, false, $"{elsewhere.Length} plugins");
            if(ImGui.IsItemHovered()) Theme.Tip("Everywhere else in the game", $"Each plugin that has code in the game right now, and in how many of its functions:\n\n{string.Join(", ", elsewhere.Select(e => $"{watch.NameOf(e.Id)} ({e.Functions})"))}.\n\nMany functions don't mean much time. A test shows what a plugin costs.");
        }

        Theme.Section("Test a plugin", $"On, off and on again, {PluginTrial.Seconds} seconds each. You switch it, Aftercore measures.");
        if(watch.Loaded is var loaded && choices.Of != loaded) choices = (loaded, loaded.Select(p => p.Name).ToArray());
        var chosen = Array.FindIndex(choices.Of, p => p.Id == trialOf);
        Row(FontAwesomeIcon.Plug, "Plugin", "The whole plugin, or one of its settings", () => {
            ImGui.SetNextItemWidth(ValueWidth);
            if(ImGui.Combo("##plugin", ref chosen, choices.Names, choices.Names.Length)) trialOf = choices.Of[chosen].Id;
            return false;
        });
        Theme.Tip("Plugin", "Stand somewhere busy. Switching off Penumbra or a sync client makes characters load again, and your friends may see you change.");
        using(ImRaii.Disabled(busy))
            Row(FontAwesomeIcon.Clock, "Detailed plugin tests", "Frame times, memory and GC pauses", () => {
                var at = ImGui.GetCursorScreenPos();
                var size = Theme.SwitchSize;
                ImGui.SetCursorScreenPos(at + new Vector2(ValueWidth - size.X * Theme.Scale, (26 - size.Y) * Theme.Scale / 2));
                Theme.Switch("##detailedTrial", ref detailedTrial);
                return false;
            }, detailedTrial);
        Theme.Tip("Detailed plugin tests", "Adds P95, P99 and shared phase measurements to all three runs. This extra profiling can slow the game.",
            "Applies to tests started on this tab until Aftercore unloads.");
        ImGui.Dummy(Vector2.Zero);
        using(ImRaii.Disabled(chosen < 0 || busy))
            if(ImGui.Button(chosen < 0 ? "Choose a plugin first" : $"Test {choices.Names[chosen]}###trial", new Vector2(0, 26 * Theme.Scale))) plugin.StartTrial(choices.Of[chosen], detailedTrial);
        if(busy) Theme.Note("Another measurement is running, see the Test tab.");
    }

    private void LivePoseNotice() {
        if(Theme.Notice(FontAwesomeIcon.ExclamationTriangle, Theme.Warning, LivePose.Title, LivePose.About, "Open its settings")) plugin.ShowPlugin(LivePose.Plugin, true);
    }

    private static string Fitted(string text) {
        var room = ImGui.GetContentRegionAvail().X - ValueWidth - 32 * Theme.Scale;
        if(ImGui.CalcTextSize(text).X <= room) return text;
        var (fits, tooLong) = (1, text.Length);
        while(tooLong - fits > 1) {
            var half = (fits + tooLong) / 2;
            if(ImGui.CalcTextSize(text[..half] + "...").X > room) tooLong = half;
            else fits = half;
        }
        return text[..fits].TrimEnd(' ', ',') + "...";
    }

    private void InsideRow(FontAwesomeIcon icon, string name, string about, float? ms, long? bytes, bool much, string? count = null) => Row(icon, name, about, () => {
        var at = ImGui.GetCursorScreenPos() + new Vector2(0, (26 * Theme.Scale - ImGui.GetTextLineHeight()) / 2);
        void Put(string text, float right, Vector4 color) =>
            ImGui.GetWindowDrawList().AddText(new Vector2(MathF.Round(at.X + right - ImGui.CalcTextSize(text).X), MathF.Round(at.Y)), Theme.U32(color), text);
        Put(count ?? (ms is { } time ? $"{time:0.00} ms" : "-"), ValueWidth, much && bytes == null ? Theme.Warning : Theme.Text);
        if(bytes is { } taken) Put($"{taken / 1000} KB", ValueWidth - 78 * Theme.Scale, much ? Theme.Warning : Theme.Quiet);
        if(much) Theme.Icon(FontAwesomeIcon.ExclamationTriangle, new Vector2(at.X + ValueWidth - (bytes == null ? 74 : 152) * Theme.Scale, at.Y + ImGui.GetTextLineHeight() / 2), Theme.Warning, 13);
        ImGui.Dummy(new Vector2(ValueWidth, 26 * Theme.Scale));
        return false;
    });

    private void DrawTrial(PluginTrial trial) {
        Theme.Section($"Testing {trial.Name}", trial.Detailed ? "Detailed test. Keep the camera and the place the same." : "On, off and on again. Keep the camera and the place the same.");
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 4 * Theme.Scale);
        var at = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, Theme.U32(Theme.Line), 2 * Theme.Scale);
        if(trial.Progress > 0) draw.AddRectFilled(at, at + size with { X = size.X * trial.Progress }, Theme.U32(Theme.Accent), 2 * Theme.Scale);
        ImGui.Dummy(size);
        if(trial.Recording) {
            ImGui.Text(trial.Step == TrialStep.Without ? "2 of 3: recording without it" : trial.Step == TrialStep.With ? "1 of 3: recording with it" : "3 of 3: recording with it again");
            ImGui.SameLine();
            Theme.Right($"{Math.Ceiling(trial.SecondsLeft):0} s left");
            if(Theme.Notice(FontAwesomeIcon.Video, Theme.Quiet, "Stay in the game", "Only time with the game in front counts. You can close this window.", "Stop the test")) plugin.StopTest();
            return;
        }
        var off = trial.Step == TrialStep.SwitchOff;
        var loaded = plugin.Watch.Loaded.FirstOrDefault(p => p.Id == trial.Id);
        Theme.Notice(FontAwesomeIcon.HandPointer, Theme.Warning, off ? $"Now switch {trial.Name} off" : $"Now switch {trial.Name} on again",
            (off ? "The whole plugin, or only the setting you want to test." : "The same thing you switched off.") + $" The plugin is {(loaded != null ? "loaded" : "not loaded")} right now.");
        var tall = new Vector2(0, 26 * Theme.Scale);
        if(Theme.Primary(off ? "It's off, continue" : "It's on again, continue", tall)) trial.Continue();
        ImGui.SameLine();
        if(ImGui.Button("Show in plugin list", tall)) plugin.ShowPlugin(trial.Id, false);
        if(loaded is { HasSettings: true }) {
            ImGui.SameLine();
            if(ImGui.Button("Open its settings", tall)) plugin.ShowPlugin(trial.Id, true);
        }
        ImGui.SameLine();
        if(ImGui.Button("Stop the test", tall)) plugin.StopTest();
    }

    private void DrawTried(string name, in TrialResult result) {
        Theme.Section("Result of the plugin test");
        var numbers = $"{MathF.Abs(result.Saved):0.00} ms \u00B1 {result.Margin:0.00} a frame. {result.FpsWith:0} FPS with it, {result.FpsWithout:0} without it.";
        var crowd = result.Crowd ? " The number of characters changed meanwhile, so test again." : "";
        if(!result.Clear) Theme.Notice(FontAwesomeIcon.Question, Theme.Quiet, $"{name}: no clear difference", $"{numbers}{crowd}");
        else if(result.Saved > 0) Theme.Notice(FontAwesomeIcon.ExclamationTriangle, Theme.Warning, $"{name} costs time here", $"{numbers}{crowd}");
        else Theme.Notice(FontAwesomeIcon.Check, Theme.Good, $"Faster with {name}", numbers);
        if(result.Details is not { } rows) return;
        if(detailRows.Of != rows) detailRows = (rows, rows.Select(row => (row.Name, row.On?.ToString("0.00") ?? "-",
            row.Off?.ToString("0.00") ?? "-", row.Saved?.ToString("+0.00;-0.00;0.00") ?? "-")).ToArray());
        Theme.Section("Detailed comparison", "The On column averages both runs with the plugin. Shared phases include the game and other plugins.");
        using var table = ImRaii.Table("pluginDetails", 4, ImGuiTableFlags.BordersInnerH);
        if(!table) return;
        ImGui.TableSetupColumn("Per frame", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("On", ImGuiTableColumnFlags.WidthFixed, 78 * Theme.Scale);
        ImGui.TableSetupColumn("Off", ImGuiTableColumnFlags.WidthFixed, 78 * Theme.Scale);
        ImGui.TableSetupColumn("On - off", ImGuiTableColumnFlags.WidthFixed, 86 * Theme.Scale);
        Theme.Headers("Per frame", "On", "Off", "On - off");
        foreach(var row in detailRows.Rows) {
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(row.Name);
            if(ImGui.IsItemHovered()) Theme.Tip("Detailed comparison", "Phases show active time and managed allocations on the main thread. Frame times with and without a GC pause show overlap, not its cause.",
                "A dash means missing data or no matching frames. A positive difference means a higher value with the plugin.");
            ImGui.TableNextColumn(); Theme.Right(row.On);
            ImGui.TableNextColumn(); Theme.Right(row.Off);
            ImGui.TableNextColumn(); Theme.Right(row.Difference);
        }
    }
}
