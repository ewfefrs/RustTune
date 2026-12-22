using System.Text;
using RustTune.Core;

namespace RustTune.Core.Tests;

public class ComfortAndBenchTests
{
    private static string StockCfg() => string.Concat(TweakCatalog.All.Concat(ComfortCatalog.All).SelectMany(t => t.Settings).Select(s => $"{s.Key} \"{s.Stock}\"\r\n"));

    private static (TempDir, Tuner) Rig(string? text = null)
    {
        var d = new TempDir();
        File.WriteAllText(d.File("client.cfg"), text ?? StockCfg());
        return (d, new Tuner(d.File("client.cfg"), new BackupService(d.File("b")), ChangeJournal.Load(d.File("client.cfg"), d.File("j.json"))));
    }

    [Fact]
    public void Comfort_settings_are_described_and_do_not_overlap_with_graphics()
    {
        var graphics = TweakCatalog.All.SelectMany(t => t.Settings).Select(s => s.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ids = TweakCatalog.All.Concat(ComfortCatalog.All).Select(t => t.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        foreach (var t in ComfortCatalog.All)
        {
            Assert.True(ComfortCatalog.Categories.ContainsKey(t.Category));
            Assert.DoesNotMatch("[а-яА-Я]", t.Title.En + t.What.En + t.Notice.En);
            Assert.All(t.Settings, s => { Assert.DoesNotContain(s.Key, graphics); Assert.True(s.IsOn(s.On)); Assert.False(s.IsOn(s.Stock)); });
        }
    }

    [Fact]
    public void Every_comfort_switch_goes_on_and_back_off()
    {
        var (d, t) = Rig();
        using (d)
            foreach (var x in ComfortCatalog.All)
            {
                t.Apply(t.SwitchChanges(CfgFile.Load(t.CfgPath), x, true), "t", false);
                Assert.True(t.IsOn(CfgFile.Load(t.CfgPath), x), x.Id);
                t.Apply(t.SwitchChanges(CfgFile.Load(t.CfgPath), x, false), "t", false);
                Assert.Equal(StockCfg(), File.ReadAllText(t.CfgPath));
            }
    }

    [Fact]
    public void A_menu_limit_of_144_is_not_the_60_we_promise()
    {
        var (d, t) = Rig("fps.limitinmenu \"True\"\r\nfps.menulimit \"144\"\r\n");
        using (d) Assert.False(t.IsOn(CfgFile.Load(t.CfgPath), ComfortCatalog.All.First(x => x.Id == "menu")));
    }

    [Fact]
    public void Presets_and_undo_of_one_page_leave_the_other_alone()
    {
        var (d, t) = Rig();
        using (d)
        {
            CfgFile Cfg() => CfgFile.Load(t.CfgPath);
            var body = ComfortCatalog.All.First(x => x.Id == "body");
            t.Apply(t.SwitchChanges(Cfg(), body, true), "t", false);
            t.Apply(t.PresetChanges(Cfg(), Preset.Maximum), "t", false);
            t.Apply(t.UndoAllChanges(Cfg()), "t", false);
            Assert.True(t.IsOn(Cfg(), body));
            Assert.All(TweakCatalog.All, x => Assert.False(t.IsOn(Cfg(), x)));
            t.Apply(t.UndoAllChanges(Cfg(), comfort: true), "t", false);
            Assert.Equal(StockCfg(), File.ReadAllText(t.CfgPath));
        }
    }

    [Fact]
    public void A_queued_preset_does_not_drop_queued_comfort_changes()
    {
        var (d, t) = Rig();
        using (d)
        {
            var cfg = CfgFile.Load(t.CfgPath);
            t.Queue(cfg, t.SwitchChanges(cfg, ComfortCatalog.All.First(x => x.Id == "tips"), true));
            t.Queue(cfg, t.PresetChanges(cfg, Preset.Maximum), replace: true);
            t.Queue(cfg, t.PresetChanges(cfg, Preset.Recommended), replace: true);
            Assert.Equal("False", t.Journal.Pending["gametip.showgametips"]);
            Assert.False(t.Journal.Pending.ContainsKey("graphics.drawdistance"));
            t.Queue(cfg, new Dictionary<string, string>(), replace: true, comfort: true);
            Assert.False(t.Journal.Pending.ContainsKey("gametip.showgametips"));
            Assert.True(t.Journal.Pending.ContainsKey("grass.quality"));
        }
    }

    // ---------------------------------------------------------------- benchmark

    private const string Head = "2026-12-22T15:00:00.000Z|0x4e84|Initialize engine\r\n";
    private const string Start = "2026-12-22T15:10:44.895Z|0x4e84|Opening Scene: BiomeBenchmark\r\n2026-12-22T15:10:48.718Z|0x4e84|[runtime-controlled] Starting\r\n";
    private const string Finish = "2026-12-22T15:16:45.298Z|0x4e84|[runtime-controlled] Average frame time: 8.54ms over 38965 frames (117 fps)\r\n2026-12-22T15:16:47.339Z|0x4e84|Benchmarks Done\r\n";

    [Fact]
    public void Result_is_read_while_the_game_is_still_writing()
    {
        using var d = new TempDir();
        string p = d.File("output_log.txt");
        var log = new BenchLog(p);
        Assert.Empty(log.Poll());                                   // no log yet
        using var game = new FileStream(p, FileMode.Create, FileAccess.Write, FileShare.Read);
        void Write(string s) { game.Write(Encoding.UTF8.GetBytes(s)); game.Flush(); }
        Write(Head + Start);
        Assert.Empty(log.Poll());
        Assert.NotNull(log.RunningSinceUtc);
        Write(Finish[..60]);                                        // a line cut in half
        Assert.Empty(log.Poll());
        Write(Finish[60..]);
        var (at, ms) = Assert.Single(log.Poll());
        Assert.Equal((new DateTime(2026, 12, 22, 15, 10, 44, 895, DateTimeKind.Utc), 8.54), (at, ms));
        Assert.Null(log.RunningSinceUtc);
        Assert.Empty(log.Poll());
    }

    [Fact]
    public void Other_scenes_and_unfinished_runs_do_not_count()
    {
        using var d = new TempDir();
        File.WriteAllText(d.File("l"), Head + Start.Replace("Biome", "Rain") + Finish + Start + "2026-12-22T15:12:00.000Z|0x1|Opening Scene: MainMenu\r\n" + Finish);
        Assert.Empty(new BenchLog(d.File("l")).Poll());
    }

    [Fact]
    public void A_new_game_launch_starts_the_log_over()
    {
        using var d = new TempDir();
        var log = new BenchLog(d.File("l"));
        File.WriteAllText(d.File("l"), Head + Start + Finish);
        Assert.Single(log.Poll());
        File.WriteAllText(d.File("l"), (Head + Start + Finish + "more\r\n").Replace("12-22T", "12-23T"));   // longer than before
        Assert.Equal(23, Assert.Single(log.Poll()).StartedUtc.Day);
    }

    [Fact]
    public void History_keeps_runs_once_and_does_not_bring_removed_ones_back()
    {
        using var d = new TempDir();
        var a = new BenchRun(new DateTime(2026, 12, 22, 15, 0, 0, DateTimeKind.Utc), 12, "", 0, 18);
        var b = new BenchRun(a.StartedUtc.AddHours(1), 8, "recommended", 14, 18);
        var h = BenchHistory.Load(d.File("b.json"));
        Assert.True(h.Add(b)); Assert.True(h.Add(a)); Assert.False(h.Add(a));
        h = BenchHistory.Load(d.File("b.json"));
        Assert.Equal([a, b], h.Runs);
        Assert.Equal(50, b.PercentVersus(a), 3);
        h.Remove(a);
        h = BenchHistory.Load(d.File("b.json"));
        Assert.False(h.Add(a));
        Assert.Equal([b], h.Runs);
        File.WriteAllText(d.File("b.json"), "broken");
        Assert.Empty(BenchHistory.Load(d.File("b.json")).Runs);
    }
}
