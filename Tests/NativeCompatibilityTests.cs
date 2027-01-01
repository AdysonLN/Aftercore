using System.Diagnostics;
using Dalamud.Plugin.Services;
using Xunit;

namespace Aftercore.Tests;

public class NativeCompatibilityTests {
    [Fact]
    public void The_loaded_structures_have_the_verified_offsets() => Assert.True(NativeCode.LayoutMatches());

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("2027.01.01.0000.0000", false)]
    [InlineData(GameVersion.Built + ".1", false)]
    [InlineData(GameVersion.Built + "\r\n", true)]
    public void A_saved_version_is_not_permission_to_hook(string? current, bool allowed) {
        var config = new Configuration { GameVersion = current ?? "", Enabled = true };
        GameVersion.Check(config, current);
        Assert.Equal(allowed, GameVersion.Supports(current));
        if(!allowed) {
            Assert.Null(NativeCode.Verify(current ?? "", null!, null!, out var problem));
            Assert.Contains(GameVersion.Built, problem);
        }
    }

    [Fact]
    public void Only_one_match_in_the_real_code_section_is_usable() {
        using var process = Process.GetCurrentProcess();
        var module = process.MainModule!;
        var start = module.BaseAddress + 128;
        nint[] matches = [];
        var scanner = Stub.Of<ISigScanner>(("get_Module", () => module), ("get_TextSectionOffset", () => 128L),
            ("get_TextSectionSize", () => 256), ("ScanAllText", () => matches));
        var code = NativeCode.Verify(GameVersion.Built, scanner, Stub.Of<IPluginLog>(), out var problem);
        Assert.Null(problem);
        Assert.NotNull(code);
        Assert.Equal(0, code.Unique("AA BB"));
        matches = [start, start + 1];
        Assert.Equal(0, code.Unique("AA BB"));
        matches = [start - 1];
        Assert.Equal(0, code.Unique("AA BB"));
        matches = [start + 256];
        Assert.Equal(0, code.Unique("AA BB"));
        matches = [start + 255];
        Assert.Equal(start + 255, code.Unique("AA BB"));
        Assert.Equal(0, code.Unique("E8 ?? ?? ?? ??"));
    }
}
