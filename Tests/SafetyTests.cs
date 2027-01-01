using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Aftercore.Tests;

/// <summary>The game's saved settings stay the player's.</summary>
public class SafetyTests {
    private static (HashSet<string> Types, HashSet<string> Members, HashSet<string> OfFile) Used() {
        using var file = new PEReader(File.OpenRead(typeof(Plugin).Assembly.Location));
        var read = file.GetMetadataReader();
        return (read.TypeReferences.Select(t => read.GetString(read.GetTypeReference(t).Name)).ToHashSet(),
            read.MemberReferences.Select(m => read.GetString(read.GetMemberReference(m).Name)).ToHashSet(),
            read.MemberReferences.Select(read.GetMemberReference).Where(m => m.Parent.Kind == HandleKind.TypeReference && read.GetString(read.GetTypeReference((TypeReferenceHandle)m.Parent).Name) == "File")
                .Select(m => read.GetString(m.Name)).ToHashSet());
    }

    [Fact]
    public void Nothing_that_can_write_the_games_settings_is_used() {
        var (types, members, _) = Used();
        Assert.Contains("GraphicsConfig", types);      // (the live copy in memory: so the names are read right)
        foreach(var type in new[] { "IGameConfig", "GameConfigSection", "ConfigBase", "ConfigEntry", "SystemConfig", "UIConfig", "UIControlConfig", "ConfigModule" }) Assert.DoesNotContain(type, types);
        foreach(var member in new[] { "SetValueUInt", "SetValueFloat", "SetValueString", "SetConfigOption", "SetValue", "SetOption" }) Assert.DoesNotContain(member, members);
    }

    [Fact]
    public void The_only_files_written_are_its_own() {
        var (types, members, file) = Used();
        foreach(var type in new[] { "FileStream", "StreamWriter", "FileInfo" }) Assert.DoesNotContain(type, types);
        Assert.Equal(new[] { "WriteAllText" }, file);      // (the test's report)
        Assert.Contains("SavePluginConfig", members);
    }

    [Fact]
    public void A_held_value_is_put_back() {
        byte field = 2;
        var held = new Held<byte>();
        held.Set(ref field, null);
        Assert.Equal(2, field);
        held.Set(ref field, 0);
        Assert.Equal((0, 2), (field, held.Own(field)));
        held.Set(ref field, 1);
        held.Set(ref field, null);
        Assert.Equal(2, field);
        Assert.False(held.Holding);
    }

    [Fact]
    public void What_the_player_changes_meanwhile_is_what_comes_back() {
        byte field = 2;
        var held = new Held<byte>();
        held.Set(ref field, 0);
        field = 1;
        Assert.Equal(1, held.Own(field));
        held.Set(ref field, 0);
        Assert.Equal(0, field);
        held.Set(ref field, null);
        Assert.Equal(1, field);
        held.Set(ref field, 0);
        field = 2;
        held.Set(ref field, null);
        Assert.Equal(2, field);
    }

    // The player can choose the very value that's held at that moment. That can't be told apart, so everything rests while
    // the settings window is open.
    [Fact]
    public void Resting_while_the_settings_are_open_keeps_every_choice() {
        var random = new Random(5);
        for(var run = 0; run < 200; run++) {
            var game = (byte)random.Next(3);
            var field = game;
            var held = new Held<byte>();
            for(var i = 0; i < 50; i++) {
                held.Set(ref field, random.Next(3) == 0 ? null : (byte)random.Next(3));
                if(random.Next(10) != 0) continue;
                held.Set(ref field, null);
                Assert.Equal(game, field);
                field = game = (byte)random.Next(3);
            }
            held.Set(ref field, null);
            Assert.Equal(game, field);
        }
    }
}
