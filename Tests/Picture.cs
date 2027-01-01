using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace Aftercore.Tests;

/// <summary>A small software renderer, to look at the windows without the game.</summary>
internal static unsafe class Picture {
    /// <summary>What ImGui wants drawn right now, as a PNG.</summary>
    public static void Save(string file, int w, int h) {
        byte* pixels;
        int wide, high, each;
        ImGui.GetTexDataAsRGBA32(ImGui.GetIO().Fonts, 0, &pixels, &wide, &high, &each);
        var (tex, tw, th) = ((nint)pixels, wide, high);
        var data = ImGui.GetDrawData(); var img = new float[w * h * 3];
        for(var i = 0; i < img.Length; i++) img[i] = 0.35f;
        for(var l = 0; l < data.CmdListsCount; l++) {
            ref var list = ref *data.CmdLists[l];
            for(var c = 0; c < list.CmdBuffer.Size; c++) {
                var cmd = list.CmdBuffer[c]; var clip = cmd.ClipRect;
                for(var e = 0; e < cmd.ElemCount; e += 3) {
                    var vb = list.VtxBuffer; var ib = list.IdxBuffer; ImDrawVert V(int k) => vb[(int)(cmd.VtxOffset + ib[(int)(cmd.IdxOffset + e + k)])];
                    var (a, b, d) = (V(0), V(1), V(2));
                    float Edge(Vector2 p, Vector2 q, Vector2 r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
                    var area = Edge(a.Pos, b.Pos, d.Pos); if(MathF.Abs(area) < 1e-6f) continue;
                    if(area < 0) { (b, d) = (d, b); area = -area; }
                    bool TopLeft(Vector2 p, Vector2 q) => q.Y < p.Y || q.Y == p.Y && q.X > p.X;
                    var x0 = Math.Max(0, (int)MathF.Max(clip.X, MathF.Min(a.Pos.X, MathF.Min(b.Pos.X, d.Pos.X)) - 1)); var x1 = Math.Min(w, (int)MathF.Min(clip.Z, MathF.Max(a.Pos.X, MathF.Max(b.Pos.X, d.Pos.X)) + 2));
                    var y0 = Math.Max(0, (int)MathF.Max(clip.Y, MathF.Min(a.Pos.Y, MathF.Min(b.Pos.Y, d.Pos.Y)) - 1)); var y1 = Math.Min(h, (int)MathF.Min(clip.W, MathF.Max(a.Pos.Y, MathF.Max(b.Pos.Y, d.Pos.Y)) + 2));
                    for(var y = y0; y < y1; y++) for(var x = x0; x < x1; x++) {
                        var p = new Vector2(x + 0.5f, y + 0.5f);
                        float wa = Edge(b.Pos, d.Pos, p), wb = Edge(d.Pos, a.Pos, p), wd = Edge(a.Pos, b.Pos, p);
                        if(wa < 0 || wb < 0 || wd < 0 || wa == 0 && !TopLeft(b.Pos, d.Pos) || wb == 0 && !TopLeft(d.Pos, a.Pos) || wd == 0 && !TopLeft(a.Pos, b.Pos)) continue;
                        wa /= area; wb /= area; wd /= area;
                        var uv = a.Uv * wa + b.Uv * wb + d.Uv * wd;
                        float Tex(int ch) { var u = Math.Clamp(uv.X * tw - 0.5f, 0, tw - 1.001f); var v = Math.Clamp(uv.Y * th - 0.5f, 0, th - 1.001f); int ui = (int)u, vi = (int)v; float fu = u - ui, fv = v - vi;
                            float T(int xx, int yy) => ((byte*)tex)[(yy * tw + xx) * 4 + ch] / 255f; return (T(ui, vi) * (1 - fu) + T(ui + 1, vi) * fu) * (1 - fv) + (T(ui, vi + 1) * (1 - fu) + T(ui + 1, vi + 1) * fu) * fv; }
                        float Col(int s) => ((a.Col >> s & 255) * wa + (b.Col >> s & 255) * wb + (d.Col >> s & 255) * wd) / 255f;
                        var alpha = Col(24) * Tex(3); var at = (y * w + x) * 3;
                        for(var ch = 0; ch < 3; ch++) img[at + ch] = img[at + ch] * (1 - alpha) + Col(ch * 8) * alpha;
                    }
                }
            }
        }
        using var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        for(var y = 0; y < h; y++) for(var x = 0; x < w; x++) { var at = (y * w + x) * 3; bmp.SetPixel(x, y, Color.FromArgb((int)(img[at] * 255), (int)(img[at + 1] * 255), (int)(img[at + 2] * 255))); }
        bmp.Save(file, ImageFormat.Png);
    }
}
