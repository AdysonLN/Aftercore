using System.Runtime.InteropServices;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using ObjectType = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType;

namespace Aftercore;

/// <summary>
/// Changes shadows in memory only. Initialized after the game build has been verified.
/// </summary>
public sealed unsafe class ShadowControl : IDisposable {
    // Client::Graphics::Render::ShadowManager, not in ClientStructs
    [StructLayout(LayoutKind.Explicit)]
    private struct ShadowManager {
        [FieldOffset(0x18)] public int TextureSizeType;   // 0-2: 512, 1024, 2048
        [FieldOffset(0x1C)] public int ActiveCascades;    // this frame's, never more than Cascades
        [FieldOffset(0x20)] public int Cascades;          // the settings give 2, 3 or 4
        [FieldOffset(0x30)] public float ZoneDistance;
        [FieldOffset(0x34)] public float Distance;        // slides towards ZoneDistance
        [FieldOffset(0x5C)] public bool Rebuild;          // shadow maps made anew on the next setup
    }

    private delegate void SetupCascadesDelegate(ShadowManager* self, float cameraDistance);

    private const string SetupCascadesSignature = "4C 8B DC 49 89 5B 10 49 89 73 18 55 57 41 56 49 8D 6B A1 48 81 EC D0 00 00 00";
    private const string ApplySettingsSignature = "48 89 5C 24 08 57 48 83 EC 20 48 8B 05 ?? ?? ?? ?? 48 8B D9 33 FF";

    private readonly IPluginLog log;
    private delegate* unmanaged<ShadowManager*, void> applySettings;
    private Hook<SetupCascadesDelegate>? setupHook;
    private ShadowManager* manager;
    private bool cascadesForced;
    private volatile bool sun, capped;                    // (seen since the last update)
    private Held<byte> lights, characters;
    private HashSet<ShadowOwner> hidden = [], hiddenBefore = [];

    public Overrides Wanted { get; set; } = Overrides.None;
    public string? Problem { get; private set; }
    public bool Ready => manager != null && Problem == null;
    /// <summary>Whether the sun or moon cast shadows in the last frame. Hardly ever inside.</summary>
    public bool Sun { get; private set; }
    internal ShadowStep Applied => !Ready ? ShadowStep.None :
        (lights.Holding ? ShadowStep.Lamps : ShadowStep.None) |
        (characters.Holding ? ShadowStep.Global : ShadowStep.None) |
        (Sun && distanceCut ? ShadowStep.Distance : ShadowStep.None);
    private static readonly Overrides Unavailable = new(Distance: 0, Lights: 0, Characters: CharacterShadows.Nobody);
    internal Overrides SceneLimits { get; private set; } = Unavailable;
    private bool distanceCut;

    internal ShadowControl(IPluginLog log) => this.log = log;

    internal void Initialize(NativeCode code, IGameInteropProvider interop) {
        var setup = code.Unique(SetupCascadesSignature);
        var apply = code.Unique(ApplySettingsSignature);
        if(setup == 0 || apply == 0 || setup == apply) {
            Problem = "Could not identify the shadow functions uniquely.";
            return;
        }
        try {
            applySettings = (delegate* unmanaged<ShadowManager*, void>)apply;
            var hook = interop.HookFromAddress<SetupCascadesDelegate>(setup, SetupCascades);
            Volatile.Write(ref setupHook, hook);
            hook.Enable();
        } catch(Exception ex) {
            Problem = "Could not start shadow control. See /xllog for details.";
            log.Error(ex, Problem);
        }
    }

    private static bool Plausible(ShadowManager* self) =>
        self->Cascades is >= 1 and <= 4 && self->TextureSizeType is >= 0 and <= 2 && self->ZoneDistance is > 0f and < 10_000f;

    private void SetupCascades(ShadowManager* self, float cameraDistance) {
        // (Dalamud can run a detour before HookFromAddress has returned)
        Hook<SetupCascadesDelegate>? hook;
        while((hook = Volatile.Read(ref setupHook)) == null) Thread.Yield();

        var zone = 0f;
        try {
            // (0 until the game has applied its settings for the first time, while it starts)
            var started = self->Cascades != 0;
            if(Problem == null && started && !Plausible(self)) Problem = "This game version isn't supported yet: the shadow values don't look right.";
            if(Problem == null && started) {
                manager = self;
                sun = true;
                UpdateCascades(self);
                // (put back right after: the zone writes this one, and it may do so every frame)
                if(Wanted.Distance is { } limit && self->ZoneDistance > limit) {
                    zone = self->ZoneDistance;
                    self->ZoneDistance = limit;
                    capped = true;
                }
            }
        } catch(Exception ex) {
            Problem = "Changing the shadows failed, see /xllog.";
            log.Error(ex, "Changing the shadows failed.");
        }
        hook.OriginalDisposeSafe(self, cameraDistance);
        if(zone > 0f) self->ZoneDistance = zone;
    }

    // Also puts the count back in place when the game has applied its own settings in between.
    private void UpdateCascades(ShadowManager* self) {
        var config = GraphicsConfig.Instance();
        // (only ever fewer than the game's own setting, which is 0 for two of them)
        if(Wanted.Cascades is { } count && count < config->ShadowCascadeCountType + 2) {
            if(self->Cascades == count) return;
            var menu = config->ShadowCascadeCountType;
            try {
                config->ShadowCascadeCountType = (byte)Math.Max(0, count - 2);
                self->Cascades = -1;   // (so the game sees a change and tells everything that depends on it)
                applySettings(self);
            } finally {
                config->ShadowCascadeCountType = menu;
            }
            if(count == 1) {
                self->Cascades = 1;
                self->Rebuild = true;
            }
            cascadesForced = true;
        } else if(cascadesForced) {
            applySettings(self);
            cascadesForced = false;
        }
    }

    /// <summary>Once a frame, on the game's thread.</summary>
    public void Update() {
        var config = GraphicsConfig.Instance();
        if(config == null || !Ready) {
            SceneLimits = Unavailable;
            if(config == null) return;
            Wanted = Overrides.None;
            lights.Set(ref config->ShadowLightValidType, null);
            characters.Set(ref config->ShadowVisibilityTypeFlags, null);
            if(hidden.Count > 0) HideFarCharacters();
            return;
        }
        (Sun, distanceCut) = (sun && manager->ActiveCascades > 0, capped);
        sun = capped = false;
        SceneLimits = new(Distance: Sun ? manager->ZoneDistance : 0, Lights: lights.Own(config->ShadowLightValidType),
            Characters: characters.Own(config->ShadowVisibilityTypeFlags) == 0 ? CharacterShadows.Nobody : CharacterShadows.Game);
        lights.Set(ref config->ShadowLightValidType, Wanted.Lights is { } count && count < SceneLimits.Lights ? (byte)count : null);
        characters.Set(ref config->ShadowVisibilityTypeFlags, Wanted.Characters switch {
            CharacterShadows.Nobody when SceneLimits.Characters == CharacterShadows.Game => 0,
            _ => null,
        });
        if(Wanted.Characters == CharacterShadows.NearOnly || hidden.Count > 0) HideFarCharacters();
    }

    /// <summary>Whether any of these made a difference in the last frame.</summary>
    public bool Acting(in Overrides wanted) =>
        Sun && (wanted.Distance != null && distanceCut || wanted.Cascades != null && cascadesForced) ||
        wanted.Lights != null && lights.Holding || wanted.Characters == CharacterShadows.Nobody && characters.Holding ||
        wanted.Characters == CharacterShadows.NearOnly && hidden.Count > 0;

    // Only flags set here are cleared here. An address is only touched while an object in the game's list still has it.
    private void HideFarCharacters() {
        var objects = GameObjectManager.Instance()->Objects.IndexSorted;
        var self = objects[ObjectSlot.You].Value;
        var on = Wanted.Characters == CharacterShadows.NearOnly && self != null;
        (hidden, hiddenBefore) = (hiddenBefore, hidden);
        hidden.Clear();
        for(var i = 0; i < objects.Length; i++) {
            var obj = objects[i].Value;
            if(obj == null || obj->DrawObject == null) continue;
            var far = on && i != ObjectSlot.You && System.Numerics.Vector3.DistanceSquared(obj->Position, self->Position) > Wanted.NearRange * Wanted.NearRange;
            if(!obj->IsCharacter()) continue;
            Hide(obj, obj->DrawObject, far);
            foreach(ref var weapon in ((Character*)obj)->DrawData.WeaponData) Hide(obj, weapon.DrawData.DrawObject, far);
        }
    }

    private void Hide(GameObject* actor, DrawObject* draw, bool hide) {
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return;
        var body = (CharacterBase*)draw;
        if(body->Skeleton == null) return;
        var key = new ShadowOwner((nint)actor, actor->EntityId, (nint)draw, (nint)body->Skeleton);
        var ours = hiddenBefore.Contains(key);
        if(hide) {
            if(!ours && body->StateFlags.HasFlag(CharacterBase.StateFlag.ShadowsDisabled)) return;   // (the game's own doing)
            body->StateFlags |= CharacterBase.StateFlag.ShadowsDisabled;
            hidden.Add(key);
        } else if(ours) body->StateFlags &= ~CharacterBase.StateFlag.ShadowsDisabled;
    }

    /// <summary>Everything back to the game's own, on the game's thread.</summary>
    public void Restore() {
        Wanted = Overrides.None;
        Update();
        if(manager != null && cascadesForced) {
            applySettings(manager);
            cascadesForced = false;
        }
    }

    public void Dispose() => setupHook?.Dispose();
}
