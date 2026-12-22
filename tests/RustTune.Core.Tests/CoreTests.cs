using System.Text;
using RustTune.Core;

namespace RustTune.Core.Tests;

/// <summary>Temp folder that cleans itself up.</summary>
internal sealed class TempDir : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("rusttune").FullName;
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose()
    {
        foreach (var f in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
            System.IO.File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(Path, true);
    }
}

public class CfgFileTests
{
    private const string Sample = "audio.master \"1\"\r\ngc.buffer \"256\"\r\ngraphics.hlod \"False\"\r\nfps.limit \"240\"\r\n";

    [Fact]
    public void Unchanged_file_roundtrips_byte_for_byte()
    {
        var bytes = Encoding.UTF8.GetBytes(Sample);
        Assert.Equal(bytes, CfgFile.Parse(bytes).ToBytes());
    }

    [Fact]
    public void Roundtrips_lf_files_without_trailing_newline_and_with_bom()
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("a.b \"1\"\nc.d \"2\"")).ToArray();
        Assert.Equal(bytes, CfgFile.Parse(bytes).ToBytes());
    }

    [Fact]
    public void Set_changes_only_that_value()
    {
        var cfg = CfgFile.Parse(Encoding.UTF8.GetBytes(Sample));
        Assert.True(cfg.Set("gc.buffer", "4096"));
        Assert.Equal(Sample.Replace("gc.buffer \"256\"", "gc.buffer \"4096\""), Encoding.UTF8.GetString(cfg.ToBytes()));
    }

    [Fact]
    public void Set_never_adds_missing_keys()
    {
        var cfg = CfgFile.Parse(Encoding.UTF8.GetBytes(Sample));
        Assert.False(cfg.Set("does.not.exist", "1"));
        Assert.Equal(Sample, Encoding.UTF8.GetString(cfg.ToBytes()));
    }

    [Fact]
    public void Rejects_values_that_would_break_the_file()
    {
        var cfg = CfgFile.Parse(Encoding.UTF8.GetBytes(Sample));
        Assert.Throws<ArgumentException>(() => cfg.Set("gc.buffer", "a\"b"));
        Assert.Throws<ArgumentException>(() => cfg.Set("gc.buffer", "a\nb"));
    }

    [Fact]
    public void Duplicate_keys_last_one_wins_like_the_game()
    {
        var cfg = CfgFile.Parse(Encoding.UTF8.GetBytes("gc.buffer \"256\"\ngc.buffer \"512\"\n"));
        Assert.True(cfg.TryGet("gc.buffer", out var v));
        Assert.Equal("512", v);
        cfg.Set("gc.buffer", "4096");
        Assert.Equal("gc.buffer \"256\"\ngc.buffer \"4096\"\n", Encoding.UTF8.GetString(cfg.ToBytes()));
    }

    [Fact]
    public void Non_utf8_file_is_refused_instead_of_silently_damaged()
    {
        var cp1251 = new byte[] { (byte)'a', (byte)' ', (byte)'"', 0xCF, 0xF0, 0xE8, (byte)'"', (byte)'\n' };
        Assert.Throws<InvalidDataException>(() => CfgFile.Parse(cp1251));
    }

    [Fact]
    public void Save_keeps_read_only_flag_and_leaves_no_temp_file()
    {
        using var d = new TempDir();
        string path = d.File("client.cfg");
        File.WriteAllText(path, Sample);
        File.SetAttributes(path, FileAttributes.ReadOnly);

        var cfg = CfgFile.Load(path);
        cfg.Set("fps.limit", "144");
        cfg.Save();

        Assert.Contains("fps.limit \"144\"", File.ReadAllText(path));
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
        Assert.Empty(Directory.GetFiles(d.Path, "*.tmp"));
    }

    [Fact]
    public void Can_read_while_another_program_holds_the_file_open()
    {
        using var d = new TempDir();
        string path = d.File("client.cfg");
        File.WriteAllText(path, Sample);
        using var other = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        Assert.True(CfgFile.Load(path).Contains("gc.buffer"));
    }
}

public class CatalogTests
{
    [Fact]
    public void Ids_and_keys_are_unique()
    {
        Assert.Equal(TweakCatalog.All.Count, TweakCatalog.All.Select(t => t.Id).Distinct().Count());
        var keys = TweakCatalog.All.SelectMany(t => t.Settings).Select(x => x.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Every_switch_really_changes_something_and_can_be_switched_off()
    {
        foreach (var t in TweakCatalog.All)
            foreach (var x in t.Settings)
            {
                Assert.True(x.IsOn(x.On), x.Key);
                Assert.False(x.IsOn(x.Stock), $"{x.Key}: the stock value must not count as on");
            }
    }

    [Fact]
    public void Every_switch_is_described_in_both_languages()
    {
        foreach (var t in TweakCatalog.All)
            foreach (var l in new[] { t.Title, t.What, t.Notice })
            {
                Assert.False(string.IsNullOrWhiteSpace(l.Ru), t.Id);
                Assert.False(string.IsNullOrWhiteSpace(l.En), t.Id);
                Assert.DoesNotMatch("[а-яА-Я]", l.En);
            }
    }

    [Theory]
    [InlineData("graphics.drawdistance", Direction.LowerIsFaster)]
    [InlineData("graphics.lodbias", Direction.LowerIsFaster)]
    [InlineData("effects.ao", Direction.Exact)]
    public void Directions_are_derived(string key, Direction expected) =>
        Assert.Equal(expected, TweakCatalog.All.SelectMany(t => t.Settings).Single(x => x.Key == key).Direction);

    [Fact]
    public void A_players_own_faster_value_counts_as_on()
    {
        var x = TweakCatalog.Get("distance").Settings[0];
        Assert.True(x.IsOn("800"));
        Assert.True(x.IsOn("1000.0"));
        Assert.False(x.IsOn("1370"));
    }

    [Fact]
    public void Values_compare_sensibly()
    {
        Assert.True(Values.Same("1", "1.0"));
        Assert.True(Values.Same("True", "true"));
        Assert.False(Values.Same("1", "2"));
    }
}

public class JournalTests
{
    [Fact]
    public void Record_keeps_the_original_before_and_forgets_when_restored()
    {
        var j = new ChangeJournal("c:\\x\\client.cfg", null);
        j.Record("tree.quality", "200", "100");
        j.Record("tree.quality", "100", "50");
        Assert.Equal("200", j.BeforeOf("tree.quality"));
        Assert.True(j.IsOurs("tree.quality", "50"));
        Assert.False(j.IsOurs("tree.quality", "100"));
        j.Record("tree.quality", "50", "200");
        Assert.Empty(j.Entries);
    }

    [Fact]
    public void Persists_entries_and_queue()
    {
        using var d = new TempDir();
        string cfg = d.File("client.cfg");
        var j = ChangeJournal.Load(cfg, d.File("j.json"));
        j.Record("gc.buffer", "256", "4096");
        j.Pending["tree.quality"] = "100";
        j.Save();

        var k = ChangeJournal.Load(cfg, d.File("j.json"));
        Assert.True(k.IsOurs("gc.buffer", "4096"));
        Assert.Equal("100", k.Pending["tree.quality"]);
    }

    [Fact]
    public void A_corrupt_journal_never_breaks_the_app()
    {
        using var d = new TempDir();
        File.WriteAllText(d.File("j.json"), "{ not json");
        var j = ChangeJournal.Load(d.File("client.cfg"), d.File("j.json"));
        Assert.True(j.WasCorrupt);
        Assert.Empty(j.Entries);
        Assert.True(File.Exists(d.File("j.json.corrupt")));
    }

    [Fact]
    public void A_journal_for_another_cfg_is_ignored()
    {
        using var d = new TempDir();
        var a = ChangeJournal.Load(d.File("a.cfg"), d.File("j.json"));
        a.Record("gc.buffer", "256", "4096");
        a.Save();
        Assert.Empty(ChangeJournal.Load(d.File("b.cfg"), d.File("j.json")).Entries);
    }
}

public class TunerTests
{
    private const string Base =
        "tree.quality \"200\"\ntree.meshes \"100\"\nmesh.quality \"150\"\ngraphics.drawdistance \"1370\"\n" +
        "effects.ao \"True\"\ngraphics.volumetric_clouds \"4\"\ngraphics.contactshadows \"True\"\n";

    private sealed class Rig : IDisposable
    {
        public TempDir Dir { get; } = new();
        public Tuner Tuner { get; }
        public Rig(string cfg)
        {
            string path = Dir.File("client.cfg");
            File.WriteAllText(path, cfg);
            Tuner = new Tuner(path, new BackupService(Dir.File("backups")), ChangeJournal.Load(path, Dir.File("journal.json")));
        }
        public CfgFile Cfg => CfgFile.Load(Tuner.CfgPath);
        public string this[string key] { get { Cfg.TryGet(key, out var v); return v; } }
        public void Preset(Preset p) => Tuner.Apply(Tuner.PresetChanges(Cfg, p), "p", true);
        public void Switch(string id, bool on) => Tuner.Apply(Tuner.SwitchChanges(Cfg, TweakCatalog.Get(id), on), "s", true);
        public bool IsOn(string id) => Tuner.IsOn(Cfg, TweakCatalog.Get(id));
        public void Dispose() => Dir.Dispose();
    }

    [Fact]
    public void One_switch_changes_all_its_settings_and_back()
    {
        using var r = new Rig(Base);
        r.Switch("trees", true);
        Assert.True(r.IsOn("trees"));
        Assert.Equal(("50", "40"), (r["tree.quality"], r["tree.meshes"]));
        r.Switch("trees", false);
        Assert.False(r.IsOn("trees"));
        Assert.Equal(("200", "100"), (r["tree.quality"], r["tree.meshes"]));   // the player's values, not the stock ones
    }

    [Fact]
    public void A_half_set_group_is_off_and_switching_on_keeps_the_stronger_half()
    {
        using var r = new Rig(Base.Replace("tree.quality \"200\"", "tree.quality \"10\""));
        Assert.False(r.IsOn("trees"));
        r.Switch("trees", true);
        Assert.Equal(("10", "40"), (r["tree.quality"], r["tree.meshes"]));
    }

    [Fact]
    public void Recommended_leaves_maximum_only_switches_alone()
    {
        using var r = new Rig(Base);
        r.Preset(Core.Preset.Recommended);
        Assert.Equal("1", r["graphics.volumetric_clouds"]);
        Assert.Equal("1370", r["graphics.drawdistance"]);
        Assert.Equal("True", r["effects.ao"]);
    }

    [Fact]
    public void Presets_never_make_a_players_own_faster_value_slower()
    {
        using var r = new Rig(Base.Replace("\"1370\"", "\"800\"").Replace("mesh.quality \"150\"", "mesh.quality \"30\"").Replace("effects.ao \"True\"", "effects.ao \"False\""));
        r.Preset(Core.Preset.Maximum);
        r.Preset(Core.Preset.Recommended);
        Assert.Equal(("800", "30", "False"), (r["graphics.drawdistance"], r["mesh.quality"], r["effects.ao"]));
    }

    [Fact]
    public void Going_from_maximum_to_recommended_undoes_only_what_RustTune_did()
    {
        using var r = new Rig(Base);
        r.Preset(Core.Preset.Maximum);
        Assert.Equal(("1000", "False"), (r["graphics.drawdistance"], r["effects.ao"]));
        r.Preset(Core.Preset.Recommended);
        Assert.Equal(("1370", "True"), (r["graphics.drawdistance"], r["effects.ao"]));
        Assert.Equal("50", r["tree.quality"]);
    }

    [Fact]
    public void Off_then_on_returns_to_the_players_own_fast_value()
    {
        using var r = new Rig(Base.Replace("\"1370\"", "\"800\""));
        r.Switch("distance", false);
        Assert.Equal("1600", r["graphics.drawdistance"]);
        r.Switch("distance", true);
        Assert.Equal("800", r["graphics.drawdistance"]);
    }

    [Fact]
    public void Undo_restores_only_values_the_player_has_not_touched_since()
    {
        using var r = new Rig(Base);
        r.Preset(Core.Preset.Recommended);
        var cfg = r.Cfg; cfg.Set("mesh.quality", "120"); cfg.Save();
        r.Tuner.Apply(r.Tuner.UndoAllChanges(r.Cfg), "undo", true);
        Assert.Equal(("200", "4", "120"), (r["tree.quality"], r["graphics.volumetric_clouds"], r["mesh.quality"]));
        Assert.Empty(r.Tuner.UndoAllChanges(r.Cfg));
    }

    [Fact]
    public void Settings_missing_from_this_game_version_are_skipped()
    {
        using var r = new Rig("tree.quality \"200\"\n");
        r.Switch("trees", true);
        Assert.True(r.IsOn("trees"));
        Assert.Empty(Tuner.Present(r.Cfg, TweakCatalog.Get("clouds")));
        Assert.False(r.IsOn("clouds"));
        Assert.Equal("tree.quality \"50\"\n", File.ReadAllText(r.Tuner.CfgPath));
    }

    [Fact]
    public void Queue_shows_the_future_state_cancels_and_survives_a_failed_write()
    {
        using var r = new Rig(Base);
        var t = TweakCatalog.Get("trees");
        Assert.Equal(2, r.Tuner.Queue(r.Cfg, r.Tuner.SwitchChanges(r.Cfg, t, true)));
        Assert.True(r.Tuner.IsOn(r.Cfg, t) && r.Tuner.IsPending(t));
        Assert.Equal("200", r["tree.quality"]);                       // the file is untouched while the game runs
        Assert.Equal(0, r.Tuner.Queue(r.Cfg, r.Tuner.SwitchChanges(r.Cfg, t, false)));

        r.Tuner.Queue(r.Cfg, r.Tuner.PresetChanges(r.Cfg, Core.Preset.Maximum));
        r.Tuner.Queue(r.Cfg, r.Tuner.PresetChanges(r.Cfg, Core.Preset.Recommended), replace: true);
        Assert.False(r.Tuner.Journal.Pending.ContainsKey("effects.ao")); // the later preset replaced the earlier one

        File.Move(r.Tuner.CfgPath, r.Tuner.CfgPath + ".away");
        Assert.ThrowsAny<IOException>(() => r.Tuner.ApplyPending());
        Assert.NotEmpty(r.Tuner.Journal.Pending);
        File.Move(r.Tuner.CfgPath + ".away", r.Tuner.CfgPath);
        r.Tuner.ApplyPending();
        Assert.Empty(r.Tuner.Journal.Pending);
        Assert.Equal("50", r["tree.quality"]);
    }
}

public class MeasurementTests
{
    [Fact]
    public void Gain_is_relative_to_the_reference_and_missing_runs_have_no_number()
    {
        var m = Measurements.Parse("""{"reference":{"fps":80,"gpuMs":12,"cpuMs":6},"runs":{"clouds":{"fps":84,"gpuMs":11,"cpuMs":6}}}""");
        Assert.Equal(5, m.GainPercent("clouds")!.Value, 3);
        Assert.Null(m.GainPercent("debris"));
    }
}

public class CfgEditorTests
{
    [Fact]
    public void Apply_backs_up_writes_verifies_and_skips_unknown_keys()
    {
        using var d = new TempDir();
        string path = d.File("client.cfg");
        File.WriteAllText(path, "gc.buffer \"256\"\naudio.master \"1\"\n");
        var r = CfgEditor.Apply(path, new Dictionary<string, string> { ["gc.buffer"] = "4096", ["nope.nope"] = "1" },
                                new BackupService(d.File("b")), "t");

        Assert.Equal(1, r.Changed);
        Assert.Contains("nope.nope", r.Skipped);
        Assert.Equal(new WrittenValue("gc.buffer", "256", "4096"), r.Written.Single());
        Assert.Equal("gc.buffer \"4096\"\naudio.master \"1\"\n", File.ReadAllText(path));
        Assert.Equal("gc.buffer \"256\"\naudio.master \"1\"\n", File.ReadAllText(r.BackupPath!));
    }

    [Fact]
    public void Nothing_to_change_means_no_backup_and_no_write()
    {
        using var d = new TempDir();
        string path = d.File("client.cfg");
        File.WriteAllText(path, "gc.buffer \"4096\"\n");
        var b = new BackupService(d.File("b"));
        var r = CfgEditor.Apply(path, new Dictionary<string, string> { ["gc.buffer"] = "4096.0" }, b, "t");
        Assert.Equal(0, r.Changed);
        Assert.False(Directory.Exists(b.Root));
    }
}

public class BackupServiceTests
{
    [Fact]
    public void Create_list_restore_and_keep_original()
    {
        using var d = new TempDir();
        string src = d.File("client.cfg");
        File.WriteAllText(src, "v1");
        var svc = new BackupService(d.File("backups"));
        svc.Create(src, "apply");
        File.WriteAllText(src, "v2");
        svc.Create(src, "apply");

        var list = svc.List("client.cfg");
        Assert.Equal(3, list.Count);
        Assert.Equal("original", list[^1].Label);     // original is listed last

        svc.Restore(list[^1], src);
        Assert.Equal("v1", File.ReadAllText(src));
        Assert.Contains(svc.List("client.cfg"), e => e.Label == "before-restore");
    }

    [Fact]
    public void Foreign_files_in_the_folder_are_ignored_not_fatal()
    {
        using var d = new TempDir();
        var svc = new BackupService(d.File("backups"));
        Directory.CreateDirectory(svc.Root);
        File.WriteAllText(Path.Combine(svc.Root, "a_b_c"), "x");
        File.WriteAllText(Path.Combine(svc.Root, "notes.txt"), "x");
        File.WriteAllText(Path.Combine(svc.Root, "2026XXXX-999999_l_client.cfg"), "x");
        Assert.Empty(svc.List());
    }

    [Fact]
    public void Old_backups_are_pruned_but_original_is_kept()
    {
        using var d = new TempDir();
        string src = d.File("client.cfg");
        File.WriteAllText(src, "v");
        var svc = new BackupService(d.File("backups"));
        for (int i = 0; i < BackupService.KeepPerFile + 5; i++) svc.Create(src, "x");
        var list = svc.List("client.cfg");
        Assert.Equal(BackupService.KeepPerFile + 1, list.Count);
        Assert.Contains(list, e => e.Label == "original");
    }
}

public class LaunchOptionsTests
{
    private const string Vdf =
        "\"UserLocalConfigStore\"\n{\n\t\"Software\"\n\t{\n\t\t\"Valve\"\n\t\t{\n\t\t\t\"Steam\"\n\t\t\t{\n\t\t\t\t\"apps\"\n\t\t\t\t{\n" +
        "\t\t\t\t\t\"252490\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"LastPlayed\"\t\t\"1\"\n\t\t\t\t\t}\n" +
        "\t\t\t\t\t\"730\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"LaunchOptions\"\t\t\"-novid\"\n\t\t\t\t\t}\n" +
        "\t\t\t\t}\n\t\t\t}\n\t\t}\n\t}\n}\n";

    [Fact]
    public void Get_reads_existing_and_missing_options()
    {
        Assert.Equal("-novid", LaunchOptions.Get(Vdf, "730"));
        Assert.Null(LaunchOptions.Get(Vdf, "252490"));
    }

    [Fact]
    public void Set_inserts_a_line_and_leaves_everything_else_untouched()
    {
        string result = LaunchOptions.Set(Vdf, "-high");
        Assert.Equal(Vdf.Replace("{\n\t\t\t\t\t\t\"LastPlayed\"", "{\n\t\t\t\t\t\t\"LaunchOptions\"\t\t\"-high\"\n\t\t\t\t\t\t\"LastPlayed\""), result);
    }

    [Fact]
    public void Set_replaces_and_creates_blocks()
    {
        Assert.Equal("-high", LaunchOptions.Get(LaunchOptions.Set(Vdf, "-high", "730"), "730"));
        Assert.Equal("-high", LaunchOptions.Get(LaunchOptions.Set(Vdf, "-high", "12345"), "12345"));
    }

    [Fact]
    public void Quotes_and_backslashes_survive()
    {
        string r = LaunchOptions.Set(Vdf, "+connect \"a b\" C:\\x");
        Assert.Equal("+connect \"a b\" C:\\x", LaunchOptions.Get(r));
    }

    [Fact]
    public void Garbage_or_unexpected_input_throws_instead_of_writing()
    {
        Assert.Throws<InvalidDataException>(() => LaunchOptions.Set("\"a\" {", "-high"));
        Assert.Throws<InvalidDataException>(() => LaunchOptions.Set("\"UserLocalConfigStore\"\n{\n}\n", "-high"));
        Assert.Throws<ArgumentException>(() => LaunchOptions.Set(Vdf, "-high\n-x"));
    }

    [Fact]
    public void Platform_conditionals_are_tolerated()
    {
        string v = Vdf.Replace("\"LastPlayed\"\t\t\"1\"", "\"LastPlayed\"\t\t\"1\" [$WIN32]");
        Assert.Equal("-high", LaunchOptions.Get(LaunchOptions.Set(v, "-high")));
    }

    [Theory]
    [InlineData(null, true, "-high")]
    [InlineData("", true, "-high")]
    [InlineData("-novid +fps_max 0", true, "-high -novid +fps_max 0")]
    [InlineData("-high -novid", false, "-novid")]
    [InlineData("-novid -HIGH", true, "-high -novid")]
    public void WithHigh_keeps_other_options(string? input, bool on, string expected) =>
        Assert.Equal(expected, LaunchOptions.WithHigh(input, on));

    [Fact]
    public void UpdateFile_backs_up_keeps_bom_and_reports_no_op()
    {
        using var d = new TempDir();
        string f = d.File("localconfig.vdf");
        File.WriteAllBytes(f, new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(Vdf)).ToArray());
        var b = new BackupService(d.File("b"));

        Assert.Equal("-high", LaunchOptions.UpdateFile(f, o => LaunchOptions.WithHigh(o, true), b));
        var bytes = File.ReadAllBytes(f);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal("-high", LaunchOptions.ReadFile(f));
        Assert.Null(LaunchOptions.UpdateFile(f, o => LaunchOptions.WithHigh(o, true), b));
        Assert.Contains(b.List("localconfig.vdf"), e => e.Label == "launch-options");
    }
}

public class SteamLocatorTests
{
    [Fact]
    public void Most_recent_account_from_flag_or_timestamp()
    {
        string withFlag = "\"users\"\n{\n\"76561198000000001\"\n{\n\"MostRecent\" \"0\"\n\"Timestamp\" \"200\"\n}\n\"76561198000000002\"\n{\n\"MostRecent\" \"1\"\n\"Timestamp\" \"100\"\n}\n}\n";
        Assert.Equal((76561198000000002 - 76561197960265728).ToString(), SteamLocator.MostRecentAccountIdFromText(withFlag));
        string noFlag = withFlag.Replace("\"MostRecent\" \"1\"", "").Replace("\"MostRecent\" \"0\"", "");
        Assert.Equal((76561198000000001 - 76561197960265728).ToString(), SteamLocator.MostRecentAccountIdFromText(noFlag));
    }

    [Fact]
    public void Libraries_in_new_and_old_formats()
    {
        using var d = new TempDir();
        string steam = Directory.CreateDirectory(d.File("Steam")).FullName;
        string lib1 = Directory.CreateDirectory(d.File("Lib1")).FullName;
        string lib2 = Directory.CreateDirectory(d.File("Lib2")).FullName;
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        string esc(string p) => p.Replace("\\", "\\\\");
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
            $"\"libraryfolders\"\n{{\n\"0\"\n{{\n\"path\" \"{esc(lib1)}\"\n}}\n\"1\" \"{esc(lib2)}\"\n\"2\"\n{{\n\"path\" \"Z:\\\\nope\"\n}}\n}}\n");
        var libs = SteamLocator.FindLibraries(steam);
        Assert.Equal(new[] { steam, lib1, lib2 }, libs);
    }
}

public class SystemInspectorTests
{
    [Theory]
    [InlineData(null, "GpuPreference=2;")]
    [InlineData("GpuPreference=1;", "GpuPreference=2;")]
    [InlineData("SwapEffectUpgradeEnable=1;", "SwapEffectUpgradeEnable=1;GpuPreference=2;")]
    [InlineData("GpuPreference=0;AutoHDREnable=1;", "AutoHDREnable=1;GpuPreference=2;")]
    public void Gpu_preference_merge_keeps_other_settings(string? existing, string expected) =>
        Assert.Equal(expected, SystemInspector.MergeGpuPreference(existing));

    [Theory]
    [InlineData("AMD Radeon(TM) Graphics", true)]
    [InlineData("Intel(R) UHD Graphics 770", true)]
    [InlineData("Intel(R) Iris(R) Xe Graphics", true)]
    [InlineData("NVIDIA GeForce RTX 3060", false)]
    [InlineData("AMD Radeon RX 6700 XT", false)]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", false)]
    public void Integrated_graphics_are_recognised(string name, bool integrated) =>
        Assert.Equal(integrated, SystemInspector.IsIntegrated(name));

    [Fact]
    public void Renderer_is_read_from_the_game_log()
    {
        using var d = new TempDir();
        File.WriteAllText(d.File("output_log.txt"), "x\n2026-12-21T17:20:36.624Z|0x5fe0|    Renderer: NVIDIA GeForce RTX 3060 (ID=0x2487)\n");
        Assert.Equal("NVIDIA GeForce RTX 3060", SystemInspector.LastRenderer(d.File("output_log.txt")));
        Assert.Null(SystemInspector.LastRenderer(d.File("none.txt")));
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 3060", true)]
    [InlineData("AMD Radeon(TM) Graphics", true)]
    [InlineData("Parsec Virtual Display Adapter", false)]
    [InlineData("Microsoft Basic Display Adapter", false)]
    [InlineData("Virtual Display Driver", false)]
    public void Virtual_adapters_are_not_gpus(string name, bool real) =>
        Assert.Equal(real, SystemInspector.IsRealGpu(name));
}

public class ProcessGuardTests
{
    [Fact]
    public async Task Waits_again_if_the_game_is_restarted_during_the_settle_pause()
    {
        var states = new Queue<bool>(new[] { true, false, true, true, false, false });
        int calls = 0;
        bool Running() { calls++; return states.Count > 0 ? states.Dequeue() : false; }
        await ProcessGuard.WaitForRustExitAsync(CancellationToken.None, settleMs: 10, isRunning: Running, pollMs: 10);
        Assert.Equal(6, calls);
    }
}
