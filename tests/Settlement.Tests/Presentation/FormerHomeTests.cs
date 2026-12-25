using Settlement.Presentation.Interface;

namespace Settlement.Tests.Presentation;

public sealed class FormerHomeTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("former").FullName;
    private string Old => Path.Combine(_root, "old");
    private string New => Path.Combine(_root, "new");

    public void Dispose() => Directory.Delete(_root, true);

    private static void Write(string folder, string name, string text)
    {
        var file = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    [Fact]
    public void Villages_and_settings_are_brought_once_and_the_old_ones_stay()
    {
        Write(Old, "saves/slot1.msave", "village");
        Write(Old, "settings.json", "{}");
        Directory.CreateDirectory(New); // the engine has made it already
        Assert.True(FormerHome.Bring(Old, New));
        Assert.Equal("village", File.ReadAllText(Path.Combine(New, "saves", "slot1.msave")));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(New, "settings.json")));
        Assert.True(File.Exists(Path.Combine(Old, "saves", "slot1.msave")));
        Assert.False(FormerHome.Bring(Old, New));
    }

    [Fact]
    public void What_the_player_has_under_the_new_name_is_never_replaced()
    {
        Write(Old, "saves/slot1.msave", "old");
        Write(New, "saves/slot1.msave", "new");
        Assert.False(FormerHome.Bring(Old, New));
        Assert.Equal("new", File.ReadAllText(Path.Combine(New, "saves", "slot1.msave")));
    }

    [Fact]
    public void A_copy_cut_short_is_done_again()
    {
        Write(Old, "saves/slot1.msave", "village");
        Write(New, "saves.part/slot1.msave", "vil");
        Assert.True(FormerHome.Bring(Old, New));
        Assert.Equal("village", File.ReadAllText(Path.Combine(New, "saves", "slot1.msave")));
    }

    [Fact]
    public void Nothing_to_bring_is_no_trouble()
    {
        Assert.False(FormerHome.Bring(Old, New));
        Directory.CreateDirectory(Old);
        Assert.False(FormerHome.Bring(Old, New));
    }
}
