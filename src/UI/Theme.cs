using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace Aftercore;

/// <summary>The window's own look: nearly black and flat, white for what's chosen, orange only for what's on.</summary>
internal static class Theme {
    public static readonly Vector4 Base = Rgb(0x0F0F12), Raised = Rgb(0x18181C), Field = Rgb(0x232328), Line = Rgb(0x303036);
    public static readonly Vector4 Text = Rgb(0xF2F1EE), Quiet = Rgb(0x9C9CA4), Accent = Rgb(0xF2603A);
    public static readonly Vector4 Good = Rgb(0x3FBF62), Warning = Rgb(0xF5B52E), Bad = Rgb(0xF0605F);
    /// <summary>In the order of <see cref="Breakdown.Groups"/>. Neighbours stay apart for colorblind eyes; waiting is no work, so grey.</summary>
    public static readonly Vector4[] Groups = { Rgb(0x199E70), Rgb(0x9085E9), Rgb(0xC98500), Rgb(0x3987E5), Rgb(0xD55181), Rgb(0x5C5C66) };

    private static readonly (ImGuiCol Part, Vector4 Color)[] Colors = {
        (ImGuiCol.WindowBg, Base), (ImGuiCol.TitleBg, Base), (ImGuiCol.TitleBgActive, Base), (ImGuiCol.TitleBgCollapsed, Base),
        (ImGuiCol.PopupBg, Raised), (ImGuiCol.Border, Line), (ImGuiCol.Separator, Line), (ImGuiCol.Text, Text), (ImGuiCol.TextDisabled, Quiet),
        (ImGuiCol.FrameBg, Field), (ImGuiCol.FrameBgHovered, Line), (ImGuiCol.FrameBgActive, Line), (ImGuiCol.CheckMark, Accent),
        (ImGuiCol.Header, Line), (ImGuiCol.HeaderHovered, Line), (ImGuiCol.HeaderActive, Line),
        (ImGuiCol.Button, Field), (ImGuiCol.ButtonHovered, Line), (ImGuiCol.ButtonActive, Line),
        (ImGuiCol.TableHeaderBg, Base), (ImGuiCol.TableRowBg, default), (ImGuiCol.TableRowBgAlt, default), (ImGuiCol.TableBorderLight, Alpha(Line, 0.6f)),
        (ImGuiCol.ScrollbarBg, default), (ImGuiCol.ScrollbarGrab, Rgb(0x5C5C66)), (ImGuiCol.ScrollbarGrabHovered, Quiet), (ImGuiCol.ScrollbarGrabActive, Quiet),
        (ImGuiCol.NavHighlight, Accent),
    };

    public static float Scale => ImGuiHelpers.GlobalScale;
    /// <summary>Dalamud's font of icons. One costs as much as one letter.</summary>
    public static ImFontPtr Icons { get; set; }
    /// <summary>Dalamud's "Reduce motions".</summary>
    public static bool Still { get; set; }

    // (by the mouse, or by the keyboard once it's been used to get around: a window that opens has a focus nobody asked for)
    private static bool Pointed() => ImGui.IsItemHovered() || ImGui.IsItemFocused() && ImGui.GetIO().NavVisible;

    // One value a control, on its way to where it belongs, by time and not by frames. Not drawn the frame before: it's there
    // at once, so nothing moves when a window opens.
    private static readonly Dictionary<uint, (float At, float Speed, int Frame)> moving = new();

    /// <summary>A spring that goes a little too far and settles within a third of a second.</summary>
    public static float Spring(uint id, float to) {
        var frame = ImGui.GetFrameCount();
        var (at, speed) = (to, 0f);
        if(!Still && moving.TryGetValue(id, out var was) && was.Frame >= frame - 1) {
            (at, speed) = Swing(was.At - to, was.Speed, MathF.Min(ImGui.GetIO().DeltaTime, 0.1f));
            (at, speed) = MathF.Abs(at) < 0.002f && MathF.Abs(speed) < 0.05f ? (to, 0) : (at + to, speed);
        }
        moving[id] = (at, speed, frame);
        return at;
    }

    /// <summary>Exactly solved, so it's the same at any frame rate.</summary>
    /// <param name="off">How far it is from where it belongs.</param>
    public static (float Off, float Speed) Swing(float off, float speed, float seconds) {
        const float pull = 22, slow = 0.78f * pull;
        var turn = pull * MathF.Sqrt(1 - 0.78f * 0.78f);
        var push = (speed + slow * off) / turn;
        var (sin, cos) = MathF.SinCos(turn * seconds);
        var fade = MathF.Exp(-slow * seconds);
        return (fade * (off * cos + push * sin), fade * ((push * turn - slow * off) * cos - (off * turn + slow * push) * sin));
    }

    /// <summary>Goes there without going too far.</summary>
    public static float Ease(float at, float to) => Still || MathF.Abs(at - to) < 0.5f ? to : to + (at - to) * MathF.Exp(-20 * MathF.Min(ImGui.GetIO().DeltaTime, 0.1f));

    /// <summary>Always followed by <see cref="Pop"/>. What's inside the window also needs <see cref="Inside"/>.</summary>
    public static void Push(bool nativeClose) {
        // Dalamud accounts for the title inset separately only when it owns the whole button row.
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(Edge, 5) * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemInnerSpacing, new Vector2((nativeClose ? Edge : 0) + 15, 4) * Scale);
        foreach(var (part, color) in Colors) ImGui.PushStyleColor(part, color);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Edge, 14) * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 6) * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(0, 4) * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 8 * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 6 * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 6 * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 9 * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, 3 * Scale);
    }

    public static ImRaii.StyleDisposable Inside() => ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(10, 5) * Scale).Push(ImGuiStyleVar.ItemInnerSpacing, new Vector2(4) * Scale);

    /// <summary>The empty edge left and right of everything.</summary>
    public const float Edge = 18;

    public static void Pop() {
        ImGui.PopStyleVar(10);
        ImGui.PopStyleColor(Colors.Length);
    }

    public static Vector4 Alpha(Vector4 color, float alpha) => color with { W = alpha };
    public static uint U32(Vector4 color) => ImGui.GetColorU32(color);
    private static Vector4 Mix(Vector4 a, Vector4 b, float part) => Vector4.Lerp(a, b, Math.Clamp(part, 0, 1));

    private static Vector4 Rgb(uint hex) => new((hex >> 16 & 255) / 255f, (hex >> 8 & 255) / 255f, (hex & 255) / 255f, 1);

    /// <summary>Draws an icon around a point, by what's visible of it: the font's own spacing is different for every one.</summary>
    public static unsafe void Icon(FontAwesomeIcon icon, Vector2 middle, Vector4 color, float size = 15) {
        if(Icons.IsNull) return;
        var glyph = Icons.FindGlyph((ushort)icon);
        if(glyph == null) return;
        var tall = size * Scale;
        var part = tall / Icons.FontSize;
        var at = middle - new Vector2(glyph->X0 + glyph->X1, glyph->Y0 + glyph->Y1) * part / 2;
        ImGui.GetWindowDrawList().AddText(Icons, tall, new Vector2(MathF.Round(at.X), MathF.Round(at.Y)), U32(color), ((char)icon).ToString());
    }

    /// <summary>An icon in front of a line of text.</summary>
    public static void Mark(FontAwesomeIcon icon, Vector4 color) {
        var line = ImGui.GetTextLineHeight();
        Icon(icon, ImGui.GetCursorScreenPos() + new Vector2(9 * Scale, line / 2), color, 14);
        ImGui.Dummy(new Vector2(18 * Scale, line));
        ImGui.SameLine(0, 8 * Scale);
    }

    public static void Section(string title, string about = "") {
        ImGui.Dummy(new Vector2(0, 10 * Scale));
        ImGui.Text(title);
        if(about.Length > 0) Note(about);
        ImGui.Dummy(new Vector2(0, 0));
    }

    public static void Note(string text) {
        ImGui.PushStyleColor(ImGuiCol.Text, Quiet);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    /// <summary>How high a notice with one line below its title is.</summary>
    public static float NoticeHeight => 2 * ImGui.GetTextLineHeight() + (2 * NoticePad + 2) * Scale;
    private const float NoticePad = 9;

    /// <summary>
    /// Something to know before going on: an icon and a title in the color of what it means, on a ground of the same color,
    /// with the way out of it at the right. Returns whether that was pressed. It's one item, for a tooltip.
    /// </summary>
    public static bool Notice(FontAwesomeIcon icon, Vector4 color, string title, string about = "", string? action = null, ReadOnlySpan<(FontAwesomeIcon Icon, string Text)> lines = default) {
        var (at, wide, line) = (ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X, ImGui.GetTextLineHeight());
        var (pad, left) = (NoticePad * Scale, 38 * Scale);
        var button = action == null ? 0 : MathF.Max(150 * Scale, ImGui.CalcTextSize(action).X + 20 * Scale);
        var room = wide - left - pad - (action == null ? 0 : button + 10 * Scale);
        var tall = 2 * pad + ImGui.CalcTextSize(title, false, room).Y;
        var body = at.Y + tall - pad + 2 * Scale;
        if(about.Length > 0) tall += 2 * Scale + ImGui.CalcTextSize(about, false, room).Y;
        var list = at.Y + tall - pad + 6 * Scale;
        var step = line + 5 * Scale;
        if(lines.Length > 0) tall += 6 * Scale + lines.Length * step - 5 * Scale;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + new Vector2(wide, tall), U32(Mix(Base, color, 0.13f)), 8 * Scale);
        Icon(icon, at + new Vector2(20 * Scale, pad + line / 2), color, 16);
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), at + new Vector2(left, pad), U32(color), title, room);
        if(about.Length > 0) draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), new Vector2(at.X + left, body), U32(Text), about, room);
        for(var i = 0; i < lines.Length; i++) {
            Icon(lines[i].Icon, new Vector2(at.X + left + 8 * Scale, list + i * step + line / 2), color, 13);
            draw.AddText(new Vector2(at.X + left + 26 * Scale, list + i * step), U32(Text), lines[i].Text);
        }
        var pressed = false;
        if(action != null) {
            ImGui.SetCursorScreenPos(at + new Vector2(wide - pad - button, (tall - 26 * Scale) / 2));
            ImGui.PushStyleColor(ImGuiCol.Button, Mix(Base, color, 0.28f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Mix(Base, color, 0.42f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, Mix(Base, color, 0.5f));
            pressed = ImGui.Button(action, new Vector2(button, 26 * Scale));
            ImGui.PopStyleColor(3);
        }
        ImGui.SetCursorScreenPos(at);
        ImGui.Dummy(new Vector2(wide, tall));
        return pressed;
    }

    /// <summary>A thin line over the whole width, between two rows.</summary>
    public static void Rule() {
        var at = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(at, at + new Vector2(ImGui.GetContentRegionAvail().X, 0), U32(Alpha(Line, 0.6f)));
    }

    public static readonly Vector2 SwitchSize = new(36, 20);

    public static bool Switch(string id, ref bool on) {
        var size = SwitchSize * Scale;
        var at = ImGui.GetCursorScreenPos();
        var pressed = ImGui.InvisibleButton(id, size);
        if(pressed) on = !on;
        var draw = ImGui.GetWindowDrawList();
        var radius = size.Y / 2;
        var part = Spring(ImGui.GetID(id), on ? 1 : 0);
        draw.AddRectFilled(at, at + size, U32(Mix(Pointed() ? Quiet : Line, Accent, part)), radius);
        draw.AddCircleFilled(new Vector2(at.X + radius + (size.X - 2 * radius) * Math.Clamp(part, -0.1f, 1.1f), at.Y + radius), radius - 3 * Scale, U32(Text));
        return pressed;
    }

    /// <summary>One of a few, all in sight: a white pill slides to the chosen one.</summary>
    public static bool Segments(string id, ReadOnlySpan<string> names, ref int chosen, float width, ReadOnlySpan<FontAwesomeIcon> icons = default) {
        var tall = (icons.Length > 0 ? 32 : 26) * Scale;
        var at = ImGui.GetCursorScreenPos();
        var each = width / names.Length;
        var draw = ImGui.GetWindowDrawList();
        var round = 6 * Scale;
        draw.AddRectFilled(at, at + new Vector2(width, tall), U32(Field), round);
        var pill = at.X + Math.Clamp(Spring(ImGui.GetID(id), chosen), -0.05f, names.Length - 0.95f) * each;
        draw.AddRectFilled(new Vector2(pill + 3 * Scale, at.Y + 3 * Scale), new Vector2(pill + each - 3 * Scale, at.Y + tall - 3 * Scale), U32(Text), round - 2 * Scale);
        var pressed = false;
        ImGui.PushID(id);
        for(var i = 0; i < names.Length; i++) {
            ImGui.SetCursorScreenPos(at + new Vector2(each * i, 0));
            if(ImGui.InvisibleButton(names[i], new Vector2(each, tall)) && chosen != i) (chosen, pressed) = (i, true);
            var text = ImGui.CalcTextSize(names[i]);
            var room = icons.Length > 0 ? 22 * Scale : 0;
            var x = at.X + each * i + (each - text.X - room) / 2;
            // (written over by the pill while it passes)
            var under = 1 - MathF.Min(1, MathF.Abs(pill - at.X - each * i) / (each / 2));
            var color = Mix(Pointed() ? Text : Quiet, Base, under);
            if(room > 0) Icon(icons[i], new Vector2(x + 8 * Scale, at.Y + tall / 2), color, 13);
            draw.AddText(new Vector2(MathF.Round(x + room), MathF.Round(at.Y + (tall - text.Y) / 2)), U32(color), names[i]);
        }
        ImGui.PopID();
        return pressed;
    }

    /// <summary>A value on a line, with the number at its right end. Right click puts it back to what it was after installing.</summary>
    public static bool Slider(string id, ref float value, float min, float max, float usual, string unit, float width) {
        var tall = 26 * Scale;
        var at = ImGui.GetCursorScreenPos();
        var number = 74 * Scale;
        ImGui.InvisibleButton(id, new Vector2(width, tall));
        var (active, over) = (ImGui.IsItemActive(), Pointed());
        var knob = 7 * Scale;
        var (left, right) = (at.X + knob, at.X + width - number - knob);
        var before = value;
        if(active) value = MathF.Round(min + (max - min) * Math.Clamp((ImGui.GetIO().MousePos.X - left) / (right - left), 0, 1));
        if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) value = usual;
        var draw = ImGui.GetWindowDrawList();
        var y = at.Y + tall / 2;
        var x = left + (right - left) * Spring(ImGui.GetID(id), (value - min) / (max - min));
        x = Math.Clamp(x, left - 2 * Scale, right + 2 * Scale);
        draw.AddRectFilled(new Vector2(left - knob / 2, y - 1.5f * Scale), new Vector2(right + knob / 2, y + 1.5f * Scale), U32(Line), 1.5f * Scale);
        draw.AddRectFilled(new Vector2(left - knob / 2, y - 1.5f * Scale), new Vector2(x, y + 1.5f * Scale), U32(Accent), 1.5f * Scale);
        // (stops to be seen, where there are only a few)
        for(var stop = 0; max - min <= 4 && stop <= max - min; stop++)
            draw.AddCircleFilled(new Vector2(left + (right - left) * stop / (max - min), y), 3 * Scale, U32(stop <= value - min ? Accent : Quiet));
        draw.AddCircleFilled(new Vector2(x, y), knob + (active || over ? 1 * Scale : 0), U32(Text));
        var text = $"{value:0}{unit}";
        var size = ImGui.CalcTextSize(text);
        draw.AddText(new Vector2(MathF.Round(at.X + width - size.X), MathF.Round(y - size.Y / 2)), U32(Text), text);
        return value != before;
    }

    public static bool Slider(string id, ref int value, int min, int max, int usual, string unit, float width) {
        float exact = value;
        if(!Slider(id, ref exact, min, max, usual, unit, width)) return false;
        value = (int)exact;
        return true;
    }

    private static uint held, completedHold;
    private static float heldFor;
    private static double doneAt = double.NegativeInfinity;

    /// <summary>For what can't be taken back: has to be held down until it's full.</summary>
    public static bool Hold(string label, string? done, float width, FontAwesomeIcon icon = FontAwesomeIcon.UndoAlt) {
        const float seconds = 0.8f;
        var size = new Vector2(width, 26 * Scale);
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton(label, size);
        var id = ImGui.GetID(label);
        var fired = false;
        if(ImGui.IsItemActive()) {
            if(held != id || ImGui.IsItemActivated()) (held, heldFor) = (id, 0);
            var before = heldFor;
            heldFor += ImGui.GetIO().DeltaTime;
            fired = before < seconds && heldFor >= seconds;
            if(fired && done != null) (completedHold, doneAt) = (id, ImGui.GetTime());
            if(fired && done == null) held = 0;
        } else if(held == id) held = 0;
        var over = completedHold == id && ImGui.GetTime() - doneAt is >= 0 and < 1.5;
        var draw = ImGui.GetWindowDrawList();
        var round = 6 * Scale;
        draw.AddRectFilled(at, at + size, U32(Pointed() ? Line : Field), round);
        var part = over ? 1 : held == id ? MathF.Min(1, heldFor / seconds) : 0;
        if(part > 0) {
            draw.PushClipRect(at, at + new Vector2(size.X * part, size.Y), true);
            draw.AddRectFilled(at, at + size, U32(Accent), round);
            draw.PopClipRect();
        }
        var text = over && done != null ? done : label;
        var wide = ImGui.CalcTextSize(text);
        var x = at.X + (size.X - wide.X - 20 * Scale) / 2;
        var color = over ? Base : Text;
        Icon(over ? FontAwesomeIcon.Check : icon, new Vector2(x + 6 * Scale, at.Y + size.Y / 2), color, 12);
        draw.AddText(new Vector2(MathF.Round(x + 20 * Scale), MathF.Round(at.Y + (size.Y - wide.Y) / 2)), U32(color), text);
        return fired;
    }

    /// <summary>One of several to choose from: the chosen one is white.</summary>
    /// <param name="below">A second, smaller line, for a variant of the card with the same name.</param>
    public static bool Card(string name, FontAwesomeIcon icon, bool chosen, Vector2 size, string? below = null) {
        var at = ImGui.GetCursorScreenPos();
        var pressed = ImGui.InvisibleButton(below ?? name, size);
        var over = Pointed();
        var part = Spring(ImGui.GetID(below ?? name), chosen ? 1 : 0);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, U32(Mix(over ? Line : Raised, Text, part)), 8 * Scale);
        var color = Mix(over ? Text : Quiet, Base, part);
        var text = ImGui.CalcTextSize(name);
        var top = at.Y + (size.Y - 17 * Scale - 8 * Scale - text.Y) / 2;
        Icon(icon, new Vector2(at.X + size.X / 2, top + 8.5f * Scale), color, 17);
        draw.AddText(new Vector2(MathF.Round(at.X + (size.X - text.X) / 2), MathF.Round(top + 25 * Scale)), U32(Mix(Text, Base, part)), name);
        if(below != null) {
            var small = ImGui.GetFontSize() * 0.78f;
            var wide = ImGui.CalcTextSize(below).X * 0.78f;
            draw.AddText(ImGui.GetFont(), small, new Vector2(MathF.Round(at.X + (size.X - wide) / 2), MathF.Round(top + 25 * Scale + text.Y - 1 * Scale)), U32(color), below);
        }
        return pressed;
    }

    // A tooltip like Slappy's: nearly black, a thin light edge, a title, what it means, and what to do about it below a line.
    /// <summary>For the control before it. The rest is only put together while someone looks.</summary>
    public static bool BeginTip() {
        if(!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) return false;
        BeginTipAnyway();
        return true;
    }

    public static void BeginTipAnyway() {
        var font = ImGui.GetFontSize();
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(0.7f, 0.5f) * font);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, font * 0.4f);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0.5f, 0.32f) * font);
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, 1f);
        ImGui.PushStyleColor(ImGuiCol.PopupBg, new Vector4(0.085f, 0.085f, 0.09f, 0.98f));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(1f, 1f, 1f, 0.22f));
        ImGui.PushStyleColor(ImGuiCol.Separator, new Vector4(1f, 1f, 1f, 0.16f));
        ImGui.BeginTooltip();
    }

    public static void EndTip() {
        ImGui.EndTooltip();
        ImGui.PopStyleColor(3);
        ImGui.PopStyleVar(5);
    }

    public static void TipBody(string text) {
        ImGui.PushStyleColor(ImGuiCol.Text, Quiet);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 24 * ImGui.GetFontSize());
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    public static void Tip(string title, string about, string? hint = null) {
        if(!BeginTip()) return;
        ImGui.TextUnformatted(title);
        TipBody(about);
        if(hint != null) {
            ImGui.Separator();
            TipBody(hint);
        }
        EndTip();
    }

    public static bool Primary(string label, Vector2 size = default) {
        ImGui.PushStyleColor(ImGuiCol.Button, Text);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Mix(Text, Quiet, 0.25f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Mix(Text, Quiet, 0.5f));
        ImGui.PushStyleColor(ImGuiCol.Text, Base);
        var pressed = ImGui.Button(label, size);
        ImGui.PopStyleColor(4);
        return pressed;
    }

    /// <summary>The color of a part, in front of its name.</summary>
    public static void Key(Vector4 color) {
        var line = ImGui.GetTextLineHeight();
        var side = 10 * Scale;
        var at = ImGui.GetCursorScreenPos() + new Vector2(0, MathF.Round((line - side) / 2));
        ImGui.GetWindowDrawList().AddRectFilled(at, at + new Vector2(side), U32(color), 2 * Scale);
        ImGui.Dummy(new Vector2(side, line));
        ImGui.SameLine(0, 8 * Scale);
    }

    /// <summary>A table's header row: the first column to the left like its names, the others to the right like their numbers.</summary>
    public static void Headers(params string[] names) {
        ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
        ImGui.PushStyleColor(ImGuiCol.Text, Quiet);
        for(var i = 0; i < names.Length; i++) {
            ImGui.TableSetColumnIndex(i);
            if(i == 0) ImGui.Text(names[i]);
            else Right(names[i]);
        }
        ImGui.PopStyleColor();
    }

    public static void Right(string text) {
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X));
        ImGui.Text(text);
    }
}
