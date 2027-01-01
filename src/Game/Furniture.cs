using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Group;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Layer;

namespace Aftercore;

/// <summary>
/// Water, sparks and smoke of the furniture in a house: only the nearest keep theirs, the furniture itself stays. A Waterfall
/// Partition alone has 15 layers of particles, and houses have dozens of them.
/// </summary>
public sealed unsafe class Furniture {
    private const byte Visible = 1;          // (in DrawObject.Flags: the bit the game itself uses to switch an effect on and off)

    private readonly List<(nint Effect, float Distance)> found = new();
    private readonly HashSet<nint> hidden = new();
    private int? applied;
    private long scannedAt;

    /// <summary>Effects around as of the last look, and how many of them are hidden.</summary>
    public int Total { get; private set; }
    public int Hidden => hidden.Count;

    /// <summary>Once a frame, on the game's thread.</summary>
    public void Update(int? most) {
        if(most == null && hidden.Count == 0) {
            applied = null;
            return;
        }
        if(most == applied && Stopwatch.GetElapsedTime(scannedAt).TotalMilliseconds < 500) return;
        (applied, scannedAt) = (most, Stopwatch.GetTimestamp());
        found.Clear();
        var housing = HousingManager.Instance();
        var self = GameObjectManager.Instance()->Objects.IndexSorted[0].Value;
        // (nobody there while a house loads or goes: its effects go with it)
        if(housing != null && housing->IndoorTerritory != null && self != null) {
            ref var array = ref housing->IndoorTerritory->FurnitureManager.ObjectManager.ObjectArray;
            foreach(var each in array.Objects) Look(each.Value, self->Position);
            Look(array.TempObject, self->Position);      // (the one being moved)
        }
        Total = found.Count;
        Choose(found, most ?? int.MaxValue, hidden);
        foreach(var (effect, _) in found) Show((VfxLayoutInstance*)effect, !hidden.Contains(effect));
    }

    private void Look(GameObject* piece, Vector3 from) {
        if(piece != null && piece->SharedGroupLayoutInstance != null) Collect(piece->SharedGroupLayoutInstance, Vector3.DistanceSquared(piece->Position, from), 0);
    }

    private void Collect(SharedGroupLayoutInstance* group, float distance, int depth) {
        foreach(var each in group->Instances.Instances) {
            if(each.Value == null || each.Value->Instance == null) continue;
            var part = each.Value->Instance;
            if(part->Id.Type == InstanceType.SharedGroup && depth < 4) Collect((SharedGroupLayoutInstance*)part, distance, depth + 1);
            // (one that's switched off costs nothing and doesn't take a place)
            else if(part->Id.Type == InstanceType.Vfx && part->IsActive && ((VfxLayoutInstance*)part)->GraphicsObject != null) found.Add(((nint)part, distance));
        }
    }

    // What the game wants stays in IsActive, which isn't touched: so there's nothing to remember that could get lost.
    private static void Show(VfxLayoutInstance* effect, bool show) {
        ref var flags = ref effect->GraphicsObject->Flags;
        flags = (byte)(show ? flags | Visible : flags & ~Visible);
    }

    /// <summary>Leaves the farthest in <paramref name="hidden"/>, all but <paramref name="most"/>. Ones that are shown have a head start, so two at the same distance don't take turns.</summary>
    public static void Choose(List<(nint Effect, float Distance)> found, int most, HashSet<nint> hidden) {
        most = Math.Max(0, most);
        if(most > 0 && most < found.Count) {
            var effects = CollectionsMarshal.AsSpan(found);
            foreach(ref var one in effects) if(!hidden.Contains(one.Effect)) one.Distance *= 0.7f;
            SelectNearest(effects, most);
        }
        hidden.Clear();
        for(var i = most; i < found.Count; i++) hidden.Add(found[i].Effect);
    }

    // Only the visible prefix needs to be sorted. Most effects fail a single distance comparison.
    private static void SelectNearest(Span<(nint Effect, float Distance)> effects, int keep) {
        if(keep > 30) {
            effects.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
            return;
        }
        for(var i = 1; i < effects.Length; i++) {
            var next = effects[i];
            var pos = Math.Min(i, keep);
            if(next.Distance >= effects[pos - 1].Distance) continue;
            if(i >= keep) effects[i] = effects[--pos];
            while(pos > 0 && next.Distance < effects[pos - 1].Distance) {
                effects[pos] = effects[pos - 1];
                pos--;
            }
            effects[pos] = next;
        }
    }
}
