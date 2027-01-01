using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Aftercore;

/// <summary>What the numbers in a report were measured on. Only ever written into that file.</summary>
internal static unsafe partial class Hardware {
    // DISPLAY_DEVICEW stores all four UTF-16 strings inline.
    [StructLayout(LayoutKind.Sequential)]
    internal struct DisplayDevice {
        public const int DescriptionLength = 128;
        public uint Size;
        public fixed ushort Name[32];
        public fixed ushort Description[DescriptionLength];
        public uint State;
        public fixed ushort Id[128];
        public fixed ushort Key[128];
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayDevicesW(string? device, uint index, ref DisplayDevice found, uint flags);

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
        const uint primary = 4;
        var device = new DisplayDevice { Size = (uint)sizeof(DisplayDevice) };
        for(uint i = 0; EnumDisplayDevicesW(null, i, ref device, 0); i++) {
            if((device.State & primary) == 0) continue;
            var description = new ReadOnlySpan<char>(device.Description, DisplayDevice.DescriptionLength);
            var end = description.IndexOf('\0');
            return (end < 0 ? description : description[..end]).ToString();
        }
        return "unknown";
    }
}
