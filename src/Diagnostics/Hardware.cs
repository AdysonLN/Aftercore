using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Aftercore;

/// <summary>What the numbers in a report were measured on. Only ever written into that file.</summary>
internal static class Hardware {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public int State;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevicesW(string? device, uint index, ref DisplayDevice found, uint flags);

    public static string Cpu { get; } = ReadCpu();
    /// <summary>The one the main screen is connected to.</summary>
    public static string Gpu { get; } = ReadGpu();

    private static string ReadCpu() {
        string? name = null;
        try {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            name = key?.GetValue("ProcessorNameString") as string;
        } catch(Exception) {
            // (a report without it is still a report)
        }
        return $"{(string.IsNullOrWhiteSpace(name) ? "unknown" : name.Trim())}, {Environment.ProcessorCount} threads";
    }

    private static string ReadGpu() {
        const int primary = 4;
        var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        for(uint i = 0; EnumDisplayDevicesW(null, i, ref device, 0); i++)
            if((device.State & primary) != 0) return device.Description;
        return "unknown";
    }
}
