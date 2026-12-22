using System.Text;
using RustTune.Core;

namespace RustTune.Core.Tests;

public class BindTests
{
    private const string Sample = "# my binds\r\nbind w +forward\r\nbind end buttons.forward;buttons.sprint\r\nbind 0 graphicssettings.globaltexturemipmaplimit 1\r\nbind [leftctrl+delete] kill\r\n";

    private static BindsFile File_(string s) => BindsFile.Parse(Encoding.UTF8.GetBytes(s));
    private static string Text(BindsFile f) => Encoding.UTF8.GetString(f.ToBytes());

    [Fact]
    public void File_roundtrips_and_reads_commands_with_spaces()
    {
        var f = File_(Sample);
        Assert.Equal(Sample, Text(f));
        Assert.Equal("graphicssettings.globaltexturemipmaplimit 1", f.Get("0"));
        Assert.Equal("kill", f.Get("[Delete+LeftControl]"));   // same combination, other spelling
        Assert.Null(f.Get("f3"));
    }

    [Fact]
    public void Set_and_remove_touch_one_line_only()
    {
        var f = File_(Sample);
        f.Set("f3", "craft.add -2072273936 3");
        Assert.Equal(Sample + "bind f3 craft.add -2072273936 3\r\n", Text(f));
        f.Set("end", "buttons.duck");
        Assert.Contains("bind end buttons.duck\r\n", Text(f));
        f.Set("end", "buttons.forward;buttons.sprint");
        f.Remove("f3");
        Assert.Equal(Sample, Text(f));
    }

    [Theory]
    [InlineData("f3\nbind w")] [InlineData("")] [InlineData("foo")] [InlineData("[leftctrl]x")] [InlineData("a b")]
    public void Bad_keys_are_refused(string key) => Assert.ThrowsAny<ArgumentException>(() => File_(Sample).Set(key, "kill"));

    [Fact]
    public void A_command_cannot_smuggle_in_another_line() =>
        Assert.Throws<ArgumentException>(() => File_(Sample).Set("f3", "kill\nbind w kill"));

    [Fact]
    public void Keys_have_one_spelling_and_readable_names()
    {
        Assert.Equal("[leftctrl+leftshift+x]", Keys.Join("x", "leftshift", "leftctrl"));
        Assert.Equal("Ctrl + X", Keys.Display("[x+leftcontrol]", true));
        Assert.Equal("Num 5", Keys.Display("numpad5", false));
        Assert.Equal(("End", "F12", "Tab"), (Keys.Display("end", true), Keys.Display("f12", true), Keys.Display("tab", true)));
    }

    [Fact]
    public void Ready_binds_are_valid_and_described()
    {
        Assert.Equal(BindCatalog.All.Count, BindCatalog.All.Select(b => b.Id).Distinct().Count());
        foreach (var b in BindCatalog.All)
        {
            Assert.True(Keys.IsValid(b.Suggested), b.Id);
            Assert.DoesNotMatch("[а-яА-Я]", b.Title.En + b.What.En + b.Command);
        }
    }

    [Fact]
    public void Commands_are_explained_and_essential_ones_recognised()
    {
        Assert.Equal("Автобег", BindCatalog.Explain("buttons.forward;buttons.sprint", true));
        Assert.Equal("Бег, привязка при стройке", BindCatalog.Explain("+sprint;+snapping", true));
        Assert.Null(BindCatalog.Explain("something.unknown", true));
        Assert.True(BindCatalog.IsEssential("+nextskin;+use"));
        Assert.False(BindCatalog.IsEssential("+map"));
    }

    private static (TempDir, Binder) Rig()
    {
        var d = new TempDir();
        File.WriteAllText(d.File("keys.cfg"), Sample);
        return (d, new Binder(d.File("keys.cfg"), new BackupService(d.File("b")), ChangeJournal.Load(d.File("keys.cfg"), d.File("j.json"))));
    }

    [Fact]
    public void Replacing_adding_and_undoing_gives_the_original_file_back()
    {
        var (d, b) = Rig();
        using (d)
        {
            b.Change(new Dictionary<string, string> { ["end"] = "buttons.duck", ["f3"] = "kill", ["[leftctrl+delete]"] = "" }, false);
            Assert.Equal("buttons.duck", b.Load().Get("end"));
            Assert.Null(b.Load().Get("[leftctrl+delete]"));
            b.Change(new Dictionary<string, string> { ["f3"] = "client.disconnect" }, false);
            b.Change(b.UndoAll(), false);
            Assert.Equal(Sample, File.ReadAllText(b.KeysPath));
            Assert.Empty(b.UndoAll());
            Assert.Contains(new BackupService(d.File("b")).List("keys.cfg"), e => e.Label == "original");
        }
    }

    [Fact]
    public void Undo_leaves_binds_the_player_changed_later()
    {
        var (d, b) = Rig();
        using (d)
        {
            b.Change(new Dictionary<string, string> { ["f3"] = "kill", ["f4"] = "kill" }, false);
            var f = b.Load(); f.Set("f3", "+map"); File.WriteAllBytes(b.KeysPath, f.ToBytes());
            b.Change(b.UndoAll(), false);
            Assert.Equal(("+map", null), (b.Load().Get("f3"), b.Load().Get("f4")));
        }
    }

    [Fact]
    public void While_the_game_runs_binds_wait_and_can_be_cancelled()
    {
        var (d, b) = Rig();
        using (d)
        {
            b.Change(new Dictionary<string, string> { ["f3"] = "kill", ["f4"] = "kill" }, true);
            Assert.Equal(Sample, File.ReadAllText(b.KeysPath));
            Assert.Equal("kill", b.Effective(b.Load(), "F3"));
            b.Change(new Dictionary<string, string> { ["f4"] = "" }, true);
            b.ApplyPending();
            Assert.Equal(("kill", null), (b.Load().Get("f3"), b.Load().Get("f4")));
            Assert.Empty(b.Journal.Pending);
        }
    }

    [Fact]
    public void Craft_items_come_from_the_installed_game()
    {
        using var d = new TempDir();
        Directory.CreateDirectory(Path.Combine(d.Path, "Bundles", "items"));
        File.WriteAllText(Path.Combine(d.Path, "Bundles", "items", "bandage.json"), "{\"itemid\":-2072273936,\"shortname\":\"bandage\",\"Name\":\"Bandage\"}");
        File.WriteAllText(Path.Combine(d.Path, "Bundles", "items", "torch.json"), "broken");
        var item = Assert.Single(CraftItems.Load(d.Path, true));
        Assert.Equal(("Бинт", "craft.add -2072273936 3"), (item.Name, item.Command(3)));
        Assert.Empty(CraftItems.Load(d.File("none"), true));
    }
}
