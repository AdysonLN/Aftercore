using System.Reflection;
using Dalamud.Plugin;

namespace Aftercore;

/// <summary>
/// The only setting of another plugin that is known by name: Simple Heels brings LivePose along and has it on for everybody, so
/// most players don't know of it. Its tick is only read, in the running plugin, and only the player changes it.
/// </summary>
internal static class LivePose {
    public const string Plugin = "SimpleHeels", Title = "LivePose in Simple Heels is on",
        About = "It's on by default and works on everyone around you. In one test it took 4.9 ms a frame: 48 FPS with it, 62 without. If you don't pose with it, untick \"Enable LivePose\".";

    public static bool Ticked(IEnumerable<IExposedPlugin> plugins) =>
        plugins.FirstOrDefault(p => p.InternalName == Plugin && p.IsLoaded) is { } heels && Ticked(Instance(heels));

    internal static bool Ticked(object? heels) => PluginTimes.Of(PluginTimes.Of(heels, "Config"), "LivePoseEnabled") is true;

    // (a private field of the base class, which isn't found from a dev plugin's own)
    private static object? Instance(IExposedPlugin plugin) => PluginTimes.Local(plugin) is { } local
        ? local.Declared.GetField("instance", BindingFlags.Instance | BindingFlags.NonPublic) is { } field ? field.GetValue(local.Value) : throw new MissingFieldException(local.Declared.Name, "instance")
        : null;
}
