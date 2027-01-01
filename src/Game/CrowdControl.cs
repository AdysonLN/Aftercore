using System.Diagnostics;
using System.Runtime.InteropServices;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Physics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Interop;
using FFXIVClientStructs.STD;
using ObjectType = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType;

namespace Aftercore;

/// <summary>
/// Fewer characters through the game's own limit, which ranks you, your target, your party and attackers before strangers.
/// And no hair and cloth physics for the ones far away.
/// </summary>
public sealed unsafe class CrowdControl : IDisposable {
    // The end of BonePhysicsModule, not in ClientStructs: how far it is between two steps of the simulation.
    [StructLayout(LayoutKind.Explicit)]
    private struct Steps {
        [FieldOffset(0x57C)] public uint Passed;
        [FieldOffset(0x580)] public byte State;
    }

    private delegate void QueuePhysicsDelegate(BonePhysicsModule* self);

    // Runs once a frame for every body and weapon, on any of the game's threads.
    private const string QueuePhysicsSignature = "40 53 55 56 48 83 EC 50 48 8B 2D ?? ?? ?? ?? 4C 8D 91 20 01 00 00";

    private nint queuePhysics;
    private readonly IGameInteropProvider interop;
    private volatile PhysicsRest? resting;
    private Hook<QueuePhysicsDelegate>? physicsHook;
    private Held<int> limit;
    private VisibilitySample[] seen = [];
    private long countedAt, limitedAt;

    public string? PhysicsProblem { get; private set; }
    /// <summary>Characters drawn, and around at all, as far as the game's limit counts them.</summary>
    public int Shown { get; private set; }
    public int Total { get; private set; }
    /// <summary>Players, creatures and townsfolk around, drawn or not.</summary>
    public int Living { get; private set; }
    /// <summary>Sampled hidden-to-drawn transitions for the same character.</summary>
    public int Reloads { get; private set; }
    /// <summary>Bodies and weapons whose physics rested in the last frame.</summary>
    public int Resting { get; private set; }

    internal CrowdControl(IGameInteropProvider interop) => this.interop = interop;

    internal void Initialize(NativeCode code) {
        queuePhysics = code.Unique(QueuePhysicsSignature);
        if(queuePhysics == 0 || !code.Contains((nint)BoneSimulator.MemberFunctionPointers.Reset))
            PhysicsProblem = "Could not identify the physics functions uniquely.";
    }

    private bool StartPhysics() {
        if(PhysicsProblem != null || queuePhysics == 0) return false;
        try {
            if(physicsHook == null)
                Volatile.Write(ref physicsHook, interop.HookFromAddress<QueuePhysicsDelegate>(queuePhysics, QueuePhysics));
            if(!physicsHook.IsEnabled) physicsHook.Enable();
            resting ??= new PhysicsRest();
            return true;
        } catch(Exception ex) {
            PhysicsProblem = $"Could not start physics control ({ex.GetType().Name}).";
            return false;
        }
    }

    private void StopPhysics() {
        resting = null;
        if(physicsHook is { IsEnabled: true }) physicsHook.Disable();
        Resting = 0;
    }

    internal void ResetScene() {
        StopPhysics();
        Array.Clear(seen);
        countedAt = 0;
    }

    private void QueuePhysics(BonePhysicsModule* self) {
        // (Dalamud can run a detour before HookFromAddress has returned)
        Hook<QueuePhysicsDelegate>? hook;
        while((hook = Volatile.Read(ref physicsHook)) == null) Thread.Yield();
        var session = resting;
        if(session != null) {
            var module = (nint)self;
            var skeleton = self->Skeleton;
            if(session.Limit is { } rule && skeleton != null &&
               rule.Rests(module, rule.Range > 0 ? skeleton->Transform.Position : default) &&
               ReferenceEquals(session, resting) && ReferenceEquals(rule, session.Limit)) {
                var steps = (Steps*)self;
                steps->Passed = 0;
                steps->State = (byte)(steps->State & 0xF3 | 2);
                session.Sleep(module, (nint)skeleton);
                return;
            }
            if(session.Wake(module, (nint)skeleton) && ReferenceEquals(session, resting)) Restart(self);
        }
        hook.OriginalDisposeSafe(self);
    }

    // Hair and cloth would otherwise fly over from where they were left.
    private static void Restart(BonePhysicsModule* self) {
        var groups = (StdVector<Pointer<BoneSimulator>>*)&self->BoneSimulators;
        for(var group = 0; group < 5; group++) {
            for(var each = groups[group].First; each < groups[group].Last; each++) {
                var simulator = each->Value;
                if(simulator != null && simulator->IsSimulating && simulator->Skeleton != null) simulator->Reset();
            }
        }
    }

    /// <summary>Once a frame, on the game's thread, before the game updates its characters.</summary>
    public void Update(in Overrides wanted, bool protectCharacters, bool experimentalPhysics = false) {
        var manager = GameObjectManager.Instance();
        // (a few times a second is enough, and it's the most expensive thing here)
        if(Stopwatch.GetElapsedTime(countedAt).TotalMilliseconds > 250) {
            countedAt = Stopwatch.GetTimestamp();
            Count(manager);
        }
        Resting = resting?.TakeSkipped() ?? 0;

        // (back to the game's own first, to only ever lower it)
        limit.Set(ref manager->DrawLimitOverride, null);
        if(protectCharacters && (!experimentalPhysics || wanted.PhysicsRange == null)) {
            if(resting != null) StopPhysics();
            return;
        }
        if(!protectCharacters && wanted.Visible is { } most && most < manager->GetDrawLimit()) limit.Set(ref manager->DrawLimitOverride, most);

        if(wanted.PhysicsRange == null && resting == null) return;
        var self = manager->Objects.IndexSorted[ObjectSlot.You].Value;
        if(wanted.PhysicsRange is { } near && self != null && StartPhysics()) {
            resting!.Set(near, near > 0 ? self->Position : default,
                near == 0 ? Physics(self) : 0, near == 0 ? Physics(manager->Objects.IndexSorted[ObjectSlot.PosedYou].Value) : 0);
            limitedAt = Stopwatch.GetTimestamp();
        } else if(resting != null) {
            // Allow the same models to resume during a normal settings change.
            resting.Resume();
            if(self == null || Stopwatch.GetElapsedTime(limitedAt).TotalSeconds > 2) StopPhysics();
        }
    }

    private static nint Physics(GameObject* who) =>
        who != null && who->DrawObject != null && who->DrawObject->Object.GetObjectType() == ObjectType.CharacterBase ? (nint)((CharacterBase*)who->DrawObject)->BonePhysicsModule : 0;

    /// <summary>Whether any of these made a difference in the last frame.</summary>
    public bool Acting(in Overrides wanted) => wanted.PhysicsRange != null && Resting > 0 || limit.Holding && wanted.Visible < Total;

    private void Count(GameObjectManager* manager) {
        var objects = manager->Objects.IndexSorted;
        if(seen.Length != objects.Length) seen = new VisibilitySample[objects.Length];
        (Shown, Total, Living) = (0, 0, 0);
        for(var i = 0; i < objects.Length; i++) {
            if(i == ObjectSlot.UnlimitedFrom) i = ObjectSlot.UnlimitedTo;
            var obj = objects[i].Value;
            if(obj == null || !obj->IsCharacter()) {
                seen[i] = default;
                continue;
            }
            Total++;
            var shown = obj->DrawObject != null;
            if(shown) Shown++;
            var current = new VisibilitySample((nint)obj, obj->EntityId, shown);
            if(current.ReappearedAfter(seen[i])) Reloads++;
            seen[i] = current;
            if(obj->ObjectKind is ObjectKind.Pc or ObjectKind.BattleNpc or ObjectKind.EventNpc) Living++;
        }
    }

    public void Dispose() => physicsHook?.Dispose();
}
