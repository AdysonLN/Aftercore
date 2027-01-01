using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using Xunit;

namespace Aftercore.Tests;

/// <summary>Works on memory of its own in place of the game's.</summary>
public sealed unsafe class ShadowControlTests : IDisposable {
    private const BindingFlags Own = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly nint address = GraphicsConfig.Addresses.Instance.Value;
    private readonly GraphicsConfig* config = (GraphicsConfig*)NativeMemory.AllocZeroed((nuint)sizeof(GraphicsConfig));
    private readonly GraphicsConfig** place = (GraphicsConfig**)NativeMemory.AllocZeroed((nuint)sizeof(nint));
    private readonly void* manager = NativeMemory.AllocZeroed(0x100);
    private readonly ShadowControl shadows = (ShadowControl)RuntimeHelpers.GetUninitializedObject(typeof(ShadowControl));

    public ShadowControlTests() {
        *place = config;
        GraphicsConfig.Addresses.Instance.Value = (nint)place;
        (config->ShadowLightValidType, config->ShadowVisibilityTypeFlags) = (2, 1);
        var field = typeof(ShadowControl).GetField("manager", Own)!;
        field.SetValue(shadows, Pointer.Box(manager, field.FieldType));
        foreach(var name in new[] { "hidden", "hiddenBefore" }) typeof(ShadowControl).GetField(name, Own)!.SetValue(shadows, new HashSet<ShadowOwner>());
    }

    public void Dispose() {
        GraphicsConfig.Addresses.Instance.Value = address;
        NativeMemory.Free(config);
        NativeMemory.Free(place);
        NativeMemory.Free(manager);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_problem_puts_the_shadows_back(bool unloading) {
        shadows.Wanted = new(Lights: 0, Characters: CharacterShadows.Nobody);
        shadows.Update();
        Assert.Equal((0, 0), (config->ShadowLightValidType, config->ShadowVisibilityTypeFlags));
        typeof(ShadowControl).GetProperty(nameof(ShadowControl.Problem))!.SetValue(shadows, "Not found");
        if(unloading) shadows.Restore();
        else shadows.Update();
        Assert.Equal((2, 1), (config->ShadowLightValidType, config->ShadowVisibilityTypeFlags));
        Assert.Equal(ShadowStep.None, shadows.Applied);
    }
}
