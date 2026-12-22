using RustTune.Core;

namespace RustTune.Core.Tests;

public class OriginalsTests
{
    private sealed class FakeOutside : IOutsideSettings
    {
        public string? LaunchOptions { get; set; } = "-window-mode exclusive";
        public string? PowerPlan { get; set; } = "381b4222-f694-41f0-9685-ff5bb260df2e";
        public string GpuPreference { get; set; } = "";
        public bool CanWriteLaunchOptions => true;
        public void SetLaunchOptions(string v) => LaunchOptions = v;
        public void SetPowerPlan(string g) => PowerPlan = g;
        public void SetGpuPreference(string v) => GpuPreference = v;
    }

    private const string Client = "grass.quality \"70\"\r\nmesh.quality \"140\"\r\n", Binds = "bind w +forward\r\nbind end kill\r\n", Fav = "servers \"a\"\n";

    private static TempDir Game()
    {
        var d = new TempDir();
        Directory.CreateDirectory(d.File("cfg"));
        File.WriteAllText(d.File("cfg/client.cfg"), Client);
        File.WriteAllText(d.File("cfg/keys.cfg"), Binds);
        File.WriteAllText(d.File("cfg/favorites.cfg"), Fav);
        File.WriteAllText(d.File("cfg/keys_default.cfg"), "game's own");
        return d;
    }

    private static Originals Open(TempDir d, IOutsideSettings o) => Originals.LoadOrTake(d.Path, new BackupService(d.File("b")), o, d.File("orig"));

    [Fact]
    public void Everything_comes_back_exactly()
    {
        using var d = Game();
        var pc = new FakeOutside();
        Assert.All(Open(d, pc).Compare(), p => Assert.False(p.Changed));

        File.WriteAllText(d.File("cfg/client.cfg"), "mesh.quality \"50\"\ngrass.quality \"70.0\"\nnew.after.update \"1\"\n");
        File.WriteAllText(d.File("cfg/keys.cfg"), "bind w +forward\r\nbind f3 +map\r\n");
        File.Delete(d.File("cfg/favorites.cfg"));
        (pc.LaunchOptions, pc.PowerPlan, pc.GpuPreference) = ("-high -window-mode exclusive", "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", "GpuPreference=2;");

        var o = Open(d, pc);                                        // a later start must not take a new snapshot
        var parts = o.Compare();
        Assert.Equal(6, parts.Count);
        Assert.All(parts, p => Assert.True(p.Changed, p.Kind.ToString()));
        Assert.Equal(["mesh.quality: 50 → 140"], parts.First(p => p.Kind == OriginalKind.Graphics).Differences);
        Assert.Equal(["end: — → kill", "f3: +map → —"], parts.First(p => p.Kind == OriginalKind.Binds).Differences);

        foreach (var p in parts) o.Restore(p);
        Assert.Equal((Client, Binds, Fav), (File.ReadAllText(d.File("cfg/client.cfg")), File.ReadAllText(d.File("cfg/keys.cfg")), File.ReadAllText(d.File("cfg/favorites.cfg"))));
        Assert.Equal(("-window-mode exclusive", "381b4222-f694-41f0-9685-ff5bb260df2e", ""), (pc.LaunchOptions, pc.PowerPlan, pc.GpuPreference));
        Assert.All(o.Compare(), p => Assert.False(p.Changed));
        Assert.Contains(new BackupService(d.File("b")).List("client.cfg"), b => b.Label == "before-original");
    }

    [Fact]
    public void A_setting_added_by_a_game_update_is_not_a_change()
    {
        using var d = Game();
        var o = Open(d, new FakeOutside());
        File.AppendAllText(d.File("cfg/client.cfg"), "new.after.update \"1\"\r\n");
        Assert.False(o.Compare().First(p => p.Kind == OriginalKind.Graphics).Changed);
    }

    [Fact]
    public void The_oldest_known_copy_wins_over_the_current_file()
    {
        using var d = Game();
        Directory.CreateDirectory(d.File("b"));
        File.WriteAllText(d.File("b/original_client.cfg"), "mesh.quality \"100\"\r\n");
        File.WriteAllText(d.File("b/original_keys.cfg"), "bind w +old\r\n");
        File.WriteAllText(d.File("cfg/client.cfg.before_optimize.bak"), "mesh.quality \"200\"\r\n");
        var day = new DateTime(2026, 12, 18, 19, 40, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(d.File("cfg/client.cfg.before_optimize.bak"), day);
        var o = Open(d, new FakeOutside());
        Assert.Equal(day.ToLocalTime(), o.Compare().First(p => p.Kind == OriginalKind.Graphics).Saved);
        foreach (var p in o.Compare().Where(p => p.Changed)) o.Restore(p);
        Assert.Equal(("mesh.quality \"200\"\r\n", "bind w +old\r\n"), (File.ReadAllText(d.File("cfg/client.cfg")), File.ReadAllText(d.File("cfg/keys.cfg"))));
    }

    [Fact]
    public void An_interrupted_or_damaged_snapshot_keeps_the_older_copies()
    {
        using var d = Game();
        var o = Open(d, new FakeOutside());
        File.WriteAllText(Path.Combine(o.Folder, "original.json"), "broken");
        File.WriteAllText(d.File("cfg/client.cfg"), "mesh.quality \"50\"\r\n");
        var again = Open(d, new FakeOutside());
        again.Restore(again.Compare().First(p => p.Kind == OriginalKind.Graphics));
        Assert.Equal(Client, File.ReadAllText(d.File("cfg/client.cfg")));
    }

    [Fact]
    public void Without_steam_the_launch_options_are_simply_not_offered()
    {
        using var d = Game();
        Assert.DoesNotContain(Open(d, new FakeOutside { LaunchOptions = null }).Compare(), p => p.Kind == OriginalKind.LaunchOptions);
    }
}
