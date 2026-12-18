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

public class TweakValueTests
{
    [Theory]
    [InlineData("gc.buffer", Direction.HigherIsFaster)]
    [InlineData("tree.quality", Direction.LowerIsFaster)]
    [InlineData("graphics.drawdistance", Direction.LowerIsFaster)]
    [InlineData("graphics.lodbias", Direction.LowerIsFaster)]
    [InlineData("effects.maxgibs", Direction.LowerIsFaster)]
    [InlineData("graphics.hlod", Direction.Exact)]
    [InlineData("effects.ao", Direction.Exact)]
    public void Directions_are_derived_correctly(string key, Direction expected) =>
        Assert.Equal(expected, TweakCatalog.Find(key)!.Direction);

    [Fact]
    public void A_players_own_faster_value_counts_as_on()
    {
        var draw = TweakCatalog.Find("graphics.drawdistance")!;
        Assert.True(draw.IsOn("800", 32));     // faster than our 1000
        Assert.True(draw.IsOn("1000", 32));
        Assert.False(draw.IsOn("1370", 32));
        var gc = TweakCatalog.Find("gc.buffer")!;
        Assert.True(gc.IsOn("8192", 32));
        Assert.False(gc.IsOn("256", 32));
    }

    [Fact]
    public void Same_compares_numbers_and_booleans_sensibly()
    {
        Assert.True(Tweak.Same("1", "1.0"));
        Assert.True(Tweak.Same("0.5", "0.50"));
        Assert.True(Tweak.Same("True", "true"));
        Assert.False(Tweak.Same("1", "2"));
    }

    [Fact]
    public void Catalog_is_consistent()
    {
        Assert.Equal(TweakCatalog.All.Count, TweakCatalog.All.Select(t => t.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var t in TweakCatalog.All)
        {
            Assert.False(t.IsOn(t.Off, 32), $"{t.Key}: off value must not count as on");
            foreach (var lv in Enum.GetValues<Level>())
                Assert.DoesNotContain("\"", t.ValueFor(lv, 32) ?? "");
            Assert.False(string.IsNullOrWhiteSpace(t.TitleRu));
            Assert.True(t.En.Length > 30 && t.Ru.Length > 30);
            // stronger levels are never slower than milder ones
            string? safe = t.ValueFor(Level.Safe, 32), bal = t.ValueFor(Level.Balanced, 32), agg = t.ValueFor(Level.Aggressive, 32);
            if (bal is not null && agg is not null) Assert.True(t.AtLeastAsFast(agg, bal), t.Key);
            if (safe is not null && bal is not null) Assert.True(t.AtLeastAsFast(bal, safe), t.Key);
        }
    }

    [Theory]
    [InlineData("tree.quality", Level.Safe, "100")]        // found by the UI test: used to jump to 50
    [InlineData("tree.quality", Level.Balanced, "100")]
    [InlineData("tree.quality", Level.Aggressive, "50")]
    [InlineData("graphics.drawdistance", Level.Safe, "1000")]
    [InlineData("effects.maxgibs", Level.Balanced, "100")]
    [InlineData("effects.maxgibs", Level.Aggressive, "25")]
    public void A_switch_turned_on_uses_the_mildest_value_unless_in_max_mode(string key, Level mode, string expected) =>
        Assert.Equal(expected, TweakCatalog.Find(key)!.OnValue(mode, 32));

    [Theory]
    [InlineData(32, "4096")]
    [InlineData(16, "2048")]
    [InlineData(12, "1024")]
    [InlineData(8, "512")]
    public void Gc_buffer_scales_with_ram(int ramGb, string expected) =>
        Assert.Equal(expected, TweakCatalog.Find("gc.buffer")!.ValueFor(Level.Safe, ramGb));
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
    public void Persists_entries_pending_and_mode()
    {
        using var d = new TempDir();
        string cfg = d.File("client.cfg");
        var j = ChangeJournal.Load(cfg, d.File("j.json"));
        j.Record("gc.buffer", "256", "4096");
        j.Pending["tree.quality"] = "100";
        j.Mode = Level.Aggressive;
        j.Save();

        var k = ChangeJournal.Load(cfg, d.File("j.json"));
        Assert.True(k.IsOurs("gc.buffer", "4096"));
        Assert.Equal("100", k.Pending["tree.quality"]);
        Assert.Equal(Level.Aggressive, k.Mode);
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
        "gc.buffer \"256\"\ngraphics.hlod \"False\"\ntree.quality \"200\"\nmesh.quality \"200\"\n" +
        "graphics.drawdistance \"1370\"\neffects.ao \"True\"\nreflection.planarreflections \"True\"\n";

    private static (TempDir Dir, Tuner Tuner) Make(string cfgText)
    {
        var d = new TempDir();
        string cfg = d.File("client.cfg");
        File.WriteAllText(cfg, cfgText);
        var t = new Tuner(cfg, new BackupService(d.File("backups")), ChangeJournal.Load(cfg, d.File("journal.json")), 32);
        return (d, t);
    }

    private static string Get(Tuner t, string key) { CfgFile.Load(t.CfgPath).TryGet(key, out var v); return v; }
    private static void Preset(Tuner t, Level lv) => t.Apply(t.PresetChanges(CfgFile.Load(t.CfgPath), lv), "p", true);

    [Fact]
    public void Recommended_preset_applies_its_values()
    {
        var (d, t) = Make(Base);
        using (d)
        {
            Preset(t, Level.Balanced);
            Assert.Equal("4096", Get(t, "gc.buffer"));
            Assert.Equal("True", Get(t, "graphics.hlod"));
            Assert.Equal("100", Get(t, "tree.quality"));
            Assert.Equal("1370", Get(t, "graphics.drawdistance")); // not part of Recommended
            Assert.Equal("True", Get(t, "effects.ao"));
        }
    }

    [Fact]
    public void Presets_never_make_a_players_own_faster_value_slower()
    {
        var (d, t) = Make(Base.Replace("tree.quality \"200\"", "tree.quality \"30\"").Replace("graphics.drawdistance \"1370\"", "graphics.drawdistance \"800\""));
        using (d)
        {
            Preset(t, Level.Aggressive);
            Assert.Equal("30", Get(t, "tree.quality"));
            Assert.Equal("800", Get(t, "graphics.drawdistance"));
            Preset(t, Level.Safe);
            Assert.Equal("30", Get(t, "tree.quality"));
            Assert.Equal("800", Get(t, "graphics.drawdistance"));
        }
    }

    [Fact]
    public void Presets_never_switch_on_something_the_player_switched_off_themselves()
    {
        // The player turned ambient occlusion off on their own: "Recommended" must not turn it back on.
        var (d, t) = Make(Base.Replace("effects.ao \"True\"", "effects.ao \"False\""));
        using (d)
        {
            Preset(t, Level.Balanced);
            Assert.Equal("False", Get(t, "effects.ao"));
        }
    }

    [Fact]
    public void Going_from_max_back_to_safe_undoes_only_what_RustTune_did()
    {
        var (d, t) = Make(Base.Replace("mesh.quality \"200\"", "mesh.quality \"150\""));
        using (d)
        {
            Preset(t, Level.Aggressive);
            Assert.Equal("50", Get(t, "tree.quality"));
            Assert.Equal("1000", Get(t, "graphics.drawdistance"));
            Assert.Equal("False", Get(t, "effects.ao"));

            Preset(t, Level.Safe);
            Assert.Equal("200", Get(t, "tree.quality"));          // back to the player's value
            Assert.Equal("150", Get(t, "mesh.quality"));          // the player's own value, not the stock 200
            Assert.Equal("1370", Get(t, "graphics.drawdistance"));
            Assert.Equal("True", Get(t, "effects.ao"));
            Assert.Equal("4096", Get(t, "gc.buffer"));             // Safe keeps its own tweaks
        }
    }

    [Fact]
    public void Switch_off_restores_the_players_value_and_on_brings_ours_back()
    {
        var (d, t) = Make(Base);
        using (d)
        {
            var draw = TweakCatalog.Find("graphics.drawdistance")!;
            t.Apply(new Dictionary<string, string> { [draw.Key] = t.OnValueFor(draw, "1370") }, "s", true);
            Assert.Equal("1000", Get(t, draw.Key));
            t.Apply(new Dictionary<string, string> { [draw.Key] = t.OffValueFor(draw, "1000") }, "s", true);
            Assert.Equal("1370", Get(t, draw.Key));               // not the catalog's 2000
        }
    }

    [Fact]
    public void Switch_off_then_on_returns_to_the_players_own_fast_value()
    {
        var (d, t) = Make(Base.Replace("graphics.drawdistance \"1370\"", "graphics.drawdistance \"800\""));
        using (d)
        {
            var draw = TweakCatalog.Find("graphics.drawdistance")!;
            t.Apply(new Dictionary<string, string> { [draw.Key] = t.OffValueFor(draw, "800") }, "s", true);
            Assert.Equal(draw.Off, Get(t, draw.Key));
            t.Apply(new Dictionary<string, string> { [draw.Key] = t.OnValueFor(draw, draw.Off) }, "s", true);
            Assert.Equal("800", Get(t, draw.Key));
        }
    }

    [Fact]
    public void Undo_all_restores_only_values_the_player_has_not_touched_since()
    {
        var (d, t) = Make(Base);
        using (d)
        {
            Preset(t, Level.Balanced);
            // the player later changes tree quality in the game menu
            var cfg = CfgFile.Load(t.CfgPath);
            cfg.Set("tree.quality", "120");
            cfg.Save();

            t.Apply(t.UndoAllChanges(CfgFile.Load(t.CfgPath)), "undo", true);
            Assert.Equal("256", Get(t, "gc.buffer"));
            Assert.Equal("False", Get(t, "graphics.hlod"));
            Assert.Equal("120", Get(t, "tree.quality"));          // the player's later choice is kept
            Assert.Empty(t.UndoAllChanges(CfgFile.Load(t.CfgPath)));
        }
    }

    [Fact]
    public void Queue_cancels_when_switched_back_and_survives_a_failed_write()
    {
        var (d, t) = Make(Base);
        using (d)
        {
            var cfg = CfgFile.Load(t.CfgPath);
            Assert.Equal(1, t.Queue(cfg, new Dictionary<string, string> { ["tree.quality"] = "100" }));
            Assert.Equal(0, t.Queue(cfg, new Dictionary<string, string> { ["tree.quality"] = "200" })); // back to file value = cancel

            t.Queue(cfg, new Dictionary<string, string> { ["gc.buffer"] = "4096" });
            File.Move(t.CfgPath, t.CfgPath + ".away");               // simulate the file being unavailable
            Assert.ThrowsAny<IOException>(() => t.ApplyPending());
            Assert.Equal("4096", t.Journal.Pending["gc.buffer"]);    // queue kept

            File.Move(t.CfgPath + ".away", t.CfgPath);
            Assert.Equal(1, t.ApplyPending().Changed);
            Assert.Empty(t.Journal.Pending);
            Assert.Equal("4096", Get(t, "gc.buffer"));
        }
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
