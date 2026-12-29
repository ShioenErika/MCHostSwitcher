using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using MCHostSwitcher.Core;
using MCHostSwitcher.UI;

internal static class Phase1RegressionTests
{
    private const string Legacy = "legacy_split_1165", Special = "special_names_and_mw";
    private const string Guest = "Multiplayer_192.0.2.10", Multi = "Multiplayer_198.51.100.20";
    private static readonly XaeroConversionService Service = new XaeroConversionService();
    private static readonly BackupRestoreService Backups = new BackupRestoreService();
    private static string fixtures, game, temp;
    private static WorkspaceContext ctx;
    private static int failed;

    [STAThread]
    private static int Main(string[] args)
    {
        fixtures = args.Length > 0 ? args[0] : string.Empty;
        if (!string.IsNullOrEmpty(fixtures) && Directory.Exists(fixtures))
        {
            Console.WriteLine("Phase 0 templates (read-only copies)");
            return RunAll();
        }
        // A standalone checkout has no sibling Phase 0 workspace.
        Console.WriteLine("Standalone checkout: using synthetic templates");
        fixtures = Path.Combine(Path.GetTempPath(), "X1_templates_" + Guid.NewGuid().ToString("N"));
        try
        {
            CreateStandaloneTemplates();
            return RunAll();
        }
        finally { if (Directory.Exists(fixtures)) Directory.Delete(fixtures, true); }
    }

    private static int RunAll()
    {
        Run("T01 layouts and drops", Legacy, Layouts);
        Run("T02 split copy, move, share, caves and restore", Legacy, Split);
        Run("T03 mixed conflict and explicit WinForms selection", "mixed_conflict", Mixed);
        Run("T04 native verification, CRC and passthrough", "newer_format_passthrough", Regions);
        Run("T05 world name codec and save lookup", Special, Names);
        Run("T06 nonnumeric IDs and waypoints", Special, Ids);
        Run("T07 per-dimension multiworld selection", Special, Choices);
        Run("T08 dynamic caches, temp isolation, legacy Schema 2", "cache_versions", Caches);
        Run("T09 missing configs, old waypoints and special servers", Legacy, Config);
        Console.WriteLine("Phase1RegressionTests -> Passed: {0}, Failed: {1}", 9 - failed, failed);
        return failed;
    }

    internal static byte[] Tile(byte major)
    {
        var region = new ScannedRegion(0, 0, false);
        region.Tiles[0, 0] = new ScannedTile(0, 0);
        if (major == 7 || major == 8)
        {
            var block = BlockStateEntry.CreateSimple(major == 7 ? "minecraft:creaking_heart" : "minecraft:oak_planks");
            for (int x = 0; x < 16; x++)
                for (int z = 0; z < 16; z++)
                    region.Tiles[0, 0].Pixels[x, z] = new ScannedPixel { State = block };
        }
        region.LoadedTileCount = 1;
        int? fmt = major == 4 ? XaeroRegionWriter.LegacyFormatVersion
            : major == 7 ? XaeroRegionWriter.V7FormatVersion
            : major == 8 ? XaeroRegionWriter.V8FormatVersion
            : (int?)null;
        byte[] data = XaeroRegionWriter.EncodeRegionBytes(region, new XaeroRegionWriteResult(), fmt);
        if (!fmt.HasValue) data[2] = major;
        return data;
    }

    internal static void Zip(string file, byte[] data, string name = "region.xaero", bool extra = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        {
            using (var s = zip.CreateEntry(name).Open()) s.Write(data, 0, data.Length);
            if (extra) zip.CreateEntry("extra");
        }
    }

    private static void CreateStandaloneTemplates()
    {
        string legacy = Path.Combine(fixtures, Legacy);
        string guest = Path.Combine(legacy, "XaeroWorldMap", Guest, @"null\mw$100001");
        Zip(Path.Combine(guest, "1_0.zip"), Tile(4));
        File.WriteAllBytes(Path.Combine(guest, "0_0.xaero"), Tile(4));
        Zip(Path.Combine(legacy, @"XaeroWorldMap\LegacySPWorld\null\cm$converted\0_0.zip"), Tile(4));
        string wp = Path.Combine(legacy, "XaeroWaypoints", Guest);
        Put(Path.Combine(wp, @"dim%0\mw$100001_1.txt"), "wp");
        foreach (string d in new[] { "DIM-1", "DIM1" }) Put(Path.Combine(wp, d, "waypoints.txt"), "wp");
        Put(Path.Combine(legacy, @"XaeroWaypoints_BACKUP240807\W\config.txt"), "backup");

        string mixed = Path.Combine(fixtures, "mixed_conflict");
        foreach (string key in new[] { @"xaero\world-map", "XaeroWorldMap" })
            Zip(Path.Combine(mixed, key, @"ConflictWorld\null\cm$converted\0_0.zip"), Tile(6));

        string newer = Path.Combine(fixtures, "newer_format_passthrough");
        for (int i = 0; i < 3; i++)
            Zip(Path.Combine(newer, @"xaero\world-map\NewFormatWorld\null\cm$converted", i + "_0.zip"), Tile((byte)(7+i)));
        string bad = Path.Combine(newer, "invalid_cases");
        Put(Path.Combine(bad, "corrupt.zip"), "bad");
        Zip(Path.Combine(bad, "magic.zip"), new byte[] { 254,0,8,0,8,1 });
        Zip(Path.Combine(bad, "wrong.zip"), Tile(8), "other");
        Zip(Path.Combine(bad, "extra.zip"), Tile(8), "region.xaero", true);
        Zip(Path.Combine(bad, "empty.zip"), new byte[0]);

        string special = Path.Combine(fixtures, Special);
        string wm = Path.Combine(special, @"xaero\world-map"), mm = Path.Combine(special, @"xaero\minimap");
        int id = -1001;
        foreach (string name in new[] { "my_world", "[测试]存档", "Multiplayer_LocalTest" })
        {
            Put(Path.Combine(special, "saves", name, "xaeromap.txt"), "id:" + id--);
            string key = XaeroNameCodec.EncodeWorldFolderName(name);
            string mmKey = XaeroNameCodec.EncodeMinimapWorldName(name);
            Zip(Path.Combine(wm, key, @"null\cm$converted\0_0.zip"), Tile(6));
            Put(Path.Combine(mm, mmKey, @"dim%0\waypoints.txt"), "wp");
        }
        foreach (string name in new[] { Multi, "Multiplayer_Any Address", "Realms_Test_1" })
        {
            Zip(Path.Combine(wm, name, @"null\mw$default\0_0.zip"), Tile(6));
            Put(Path.Combine(mm, name, @"dim%0\mw$default_1.txt"), "wp");
        }
        Directory.CreateDirectory(Path.Combine(wm, Multi, @"DIM-1\mw$default"));
        foreach (string d in new[] { @"DIM-1\mw$200001", @"DIM1\mw$200001", @"DIM1\mw$200002" })
            Zip(Path.Combine(wm, Multi, d, "0_0.zip"), Tile(6));

        string dim = Path.Combine(fixtures, @"cache_versions\xaero\world-map\SampleCacheWorld\null");
        Zip(Path.Combine(dim, @"cm$converted\0_0.zip"), Tile(6));
        foreach (string d in new[] { "cache", "cache_1", "cache_2", @"caves\0\cache_2" })
            Put(Path.Combine(dim, d, "0_0.xwmc"), "cache");
        Put(Path.Combine(dim, @"cm$converted\0_0.zip.temp"), "partial");
        Put(Path.Combine(dim, @"cache_2\0_0.xwmc.temp"), "partial");
    }

    private static void Run(string title, string template, Action test)
    {
        temp = Path.Combine(Path.GetTempPath(), "X1_" + Guid.NewGuid().ToString("N").Substring(0, 12));
        game = Path.Combine(temp, "game");
        try
        {
            Clone(Path.Combine(fixtures, template), game);
            ctx = WorkspaceLocator.Resolve(game);
            test();
            Console.WriteLine("PASS " + title);
        }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL " + title + " " + ex); }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }

    internal static void Clone(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (string dir in Directory.GetDirectories(from)) Clone(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    private static string W(string rel) { return Path.Combine(ctx.Layout.WorldMapRoot, rel); }
    private static string M(string rel) { return Path.Combine(ctx.Layout.MinimapRoot, rel); }
    private static void Put(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, text);
    }
    private static void Check(bool ok, string msg) { if (!ok) throw new Exception(msg); }
    private static ConversionOptions Options(string name, ConversionDirection dir = ConversionDirection.HostToGuest)
    {
        return new ConversionOptions { XaeroRoot = ctx.XaeroRoot, Direction = dir, SaveName = name,
            ServerAddress = "new.example", TargetWorldName = "Local_world", WorldId = dir == ConversionDirection.HostToGuest ? "123" : "",
            OutputMode = ConversionOutputMode.CopyPreserveSource };
    }
    private static ConversionResult Execute(ConversionOptions o)
    {
        var r = Service.Execute(o, null);
        Check(r.Success, string.Join(" | ", r.Log));
        return r;
    }
    private static BackupRecord Record(ConversionResult r)
    {
        return Backups.ListRecentBackups(ctx).Single(b => b.BackupDir == r.BackupPath);
    }
    private static void Undo(ConversionResult r)
    {
        var result = Backups.RestoreBackup(Record(r));
        Check(result.Success, result.Message);
    }

    private static void Layouts()
    {
        foreach (string p in new[] { game, W(""), M("") })
        {
            var x = WorkspaceLocator.Resolve(p);
            Check(x.Layout.Kind == XaeroLayoutKind.LegacySplit && x.Layout.WorldMapRoot == W("").TrimEnd('\\') &&
                x.Layout.MinimapRoot == M("").TrimEnd('\\'), "split pairing");
        }
        Check(XaeroTemplateScanner.ScanMultiplayerTemplates(game, null).Single().ZipCount == 2, "raw + ZIP");
        string modern = Path.Combine(temp, "modern");
        Put(Path.Combine(modern, @"xaero\world-map\W\server_config.txt"), "x");
        Put(Path.Combine(modern, @"XaeroWorldMap_BACKUP1\W\config.txt"), "x");
        Put(Path.Combine(modern, @"XaeroWaypoints_BACKUP240807\W\config.txt"), "x");
        Directory.CreateDirectory(Path.Combine(modern, @"XaeroWaypoints\Empty"));
        Check(XaeroLayout.Detect(modern).Kind == XaeroLayoutKind.UnifiedModern, "backup false positive");
        string ancient = Path.Combine(temp, "old");
        string file = Path.Combine(ancient, @"config\xaerowaypoints.txt");
        string dir = Path.Combine(ancient, @"mods\XaeroWorldMap");
        Put(file, "old");
        Directory.CreateDirectory(dir);
        foreach (string p in new[] { file, dir, ancient })
        {
            var x = WorkspaceLocator.Resolve(p);
            Check(!x.HasXaero && x.XaeroNotice.Contains("只读"), "ancient is read-only");
        }
    }

    private static void Split()
    {
        string mw = W(Guest + @"\null\mw$100001");
        string raw = Path.Combine(mw, "0_0.xaero");
        var vr = XaeroRegionVerifier.VerifyNative(raw);
        Check(vr.IsValid && vr.Level == RegionVerificationLevel.FullDecode && vr.MajorVersion == 4 &&
            vr.MinorVersion == 8 && vr.LoadedTileCount > 0, vr.ErrorMessage);
        string cave = Path.Combine(mw, @"caves\-2147483648");
        Put(Path.Combine(cave, @"cache_3\0_0.xwmc"), "cache");
        File.Copy(raw, Path.Combine(cave, "0_0.xaero"));
        string before = BackupPaths.Tree(W("")) + BackupPaths.Tree(M(""));
        var host = Options(Guest, ConversionDirection.GuestToHost);
        var h = Execute(host);
        Check(!Directory.GetFiles(W(h.TargetSaveName), "*", SearchOption.AllDirectories).Any(p =>
            p.EndsWith(".xaero") || p.EndsWith(".zip")), "old guest regions leaked");
        Check(File.Exists(W(h.TargetSaveName + @"\null\caves\-2147483648\cache_3\0_0.xwmc")), "layer cache lost");
        Undo(h);
        var move = Options(Guest, ConversionDirection.GuestToGuest);
        move.WorldId = "default";
        move.OutputMode = ConversionOutputMode.InPlaceMove;
        var m = Execute(move);
        Check(File.Exists(W(m.TargetSaveName + @"\null\mw$default\caves\-2147483648\0_0.xaero")), "lost cave");
        Check(Record(m).GetFirst("Layout") == "LegacySplit", "layout");
        Undo(m);
        Check(before == BackupPaths.Tree(W("")) + BackupPaths.Tree(M("")), "move undo hash");
        string save = Path.Combine(game, @"saves\Local_world");
        Put(Path.Combine(save, "level.dat"), "test");
        Put(Path.Combine(save, "xaeromap.txt"), "id:100001");
        byte[] mca = new byte[12288]; mca[2] = 2; mca[3] = 1;
        Directory.CreateDirectory(Path.Combine(save, "region"));
        File.WriteAllBytes(Path.Combine(save, @"region\r.0.0.mca"), mca);
        host.OutputMode = ConversionOutputMode.InPlaceMove;
        var archived = Execute(host);
        Check(File.Exists(Path.Combine(archived.BackupPath, @"XaeroWorldMap\" + Guest +
            @"\null\mw$100001\caves\-2147483648\0_0.xaero")), "raw cave archive");
        string archivedRaw = Path.Combine(archived.BackupPath, @"XaeroWorldMap\" + Guest + @"\null\mw$100001\0_0.xaero");
        byte[] original = File.ReadAllBytes(archivedRaw);
        File.AppendAllText(archivedRaw, "tamper");
        Check(!Backups.RestoreBackup(Record(archived)).Success, "tampered split backup");
        File.WriteAllBytes(archivedRaw, original);
        Undo(archived);
        Check(before == BackupPaths.Tree(W("")) + BackupPaths.Tree(M("")), "guest undo hash");
        Put(M(@"LegacySPWorld\DIM1\waypoints.txt"), "wp");
        var guest = Options("LegacySPWorld");
        guest.ServerAddress = "192.0.2.10";
        guest.ReplaceExistingTarget = true;
        var g = Execute(guest);
        Check(File.Exists(M(Guest + @"\dim%1\mw$123_1.txt")), "legacy waypoint rename");
        Undo(g);
        Check(File.Exists(raw), "replaced target restore");
        guest.CustomExportXaeroRoot = Path.Combine(temp, "share");
        var export = Execute(guest);
        Check(File.Exists(Path.Combine(export.ExportPackageRoot, @"XaeroWorldMap\" + Guest + @"\null\mw$123\0_0.zip"))
            && Directory.Exists(Path.Combine(export.ExportPackageRoot, "XaeroWaypoints")) &&
            !Directory.Exists(Path.Combine(export.ExportPackageRoot, "xaero")), "split share");
        MapPolicy.CheckPackage(export.ExportPackageRoot, game, true);
    }

    private static void Mixed()
    {
        var o = Options("ConflictWorld");
        string before = BackupPaths.Tree(game);
        Check(ctx.Layout.Kind == XaeroLayoutKind.MixedConflict && Service.Validate(o).HasErrors &&
            !Service.Execute(o, null).Success && BackupPaths.Tree(game) == before, "implicit mixed write");
        o.XaeroRoot = Path.Combine(game, "xaero");
        Check(Service.Validate(o).HasErrors, "modern bypass");
        using (var view = new XaeroConvertView(Service, null, null, null))
        {
            view.LoadWorkspace(ctx, null, Service.GetSaveNames(game), null);
            Check(view.SaveCombo.Items.Count == 0, "implicit UI selection");
            view.LayoutChoice.SelectedIndex = 2;
            Check(view.SaveCombo.Text == "ConflictWorld", "legacy UI");
            view.LayoutChoice.SelectedIndex = 1;
            Check(view.SaveCombo.Text == "ConflictWorld", "modern UI");
        }
        foreach (var kind in new[] { XaeroLayoutKind.LegacySplit, XaeroLayoutKind.UnifiedModern })
        {
            o.TargetLayout = kind;
            string own = XaeroLayout.Resolve(game, kind).WorldMapRoot;
            string other = kind == XaeroLayoutKind.LegacySplit ? Path.Combine(game, @"xaero\world-map") : Path.Combine(game, "XaeroWorldMap");
            string hash = BackupPaths.Tree(other);
            var r = Execute(o);
            Check(Directory.Exists(Path.Combine(own, r.TargetSaveName)) && BackupPaths.Tree(other) == hash, "cross layout");
            Undo(r);
        }
    }

    private static void Regions()
    {
        string folder = W(@"NewFormatWorld\null\cm$converted");
        // v0.1: one TileChunk, one 16x16 tile with zero flags, 15 empty sentinels.
        string raw = Path.Combine(temp, "0_0.xaero");
        File.WriteAllBytes(raw, new byte[] { 255,0,0,0,1,0 }.Concat(new byte[1024])
            .Concat(Enumerable.Repeat((byte)255, 60)).ToArray());
        var early = XaeroRegionVerifier.VerifyNative(raw);
        Check(early.IsValid && early.LoadedTileCount == 1 && early.Level == RegionVerificationLevel.FullDecode, "v0.1");
        var o = Options("NewFormatWorld");
        var v = Service.Validate(o);
        Check(!v.HasErrors, string.Join("|", v.Errors));
        var r = Execute(o);
        for (int i = 0; i < 3; i++)
        {
            string path = Path.Combine(folder, i + "_0.zip");
            var vr = XaeroRegionVerifier.VerifyNative(path);
            Check(vr.IsValid && vr.RawVersion == ((7 + i) << 16 | 8), "version " + i);
            if (i < 2)
                Check(vr.Level == RegionVerificationLevel.FullDecode && vr.LoadedTileCount > 0 &&
                    vr.SampleBlocks.Contains(i == 0 ? "minecraft:creaking_heart" : "minecraft:oak_planks") &&
                    XaeroRegionVerifier.VerifyZip(path).IsValid, "full decode " + i);
            else
                Check(vr.Level == RegionVerificationLevel.PassthroughNewerVersion &&
                    !XaeroRegionVerifier.VerifyZip(path).IsValid && v.Details.Contains("region.xaero v9.8（原生透传）"), "level");
            Check(BackupPaths.Digest(path) == BackupPaths.Digest(W(r.TargetSaveName + @"\null\mw$123\" + i + "_0.zip")), "rewritten");
        }
        var guest = Options(r.TargetSaveName, ConversionDirection.GuestToGuest);
        guest.ServerAddress = "next.example";
        Check(Service.Validate(guest).Details.Any(d => d.Contains("v9.8")), "mw passthrough");
        string bad = Path.Combine(folder, "3_0.zip");
        byte[] wrongKey = Tile(7);
        wrongKey[2] = 8;
        Zip(bad, wrongKey);
        var wrong = XaeroRegionVerifier.VerifyNative(bad);
        Check(!wrong.IsValid && wrong.ErrorMessage.Contains("缺少 id") && Service.Validate(o).HasErrors, "v8 Name");
        var cases = Directory.GetFiles(Path.Combine(game, "invalid_cases"), "*.zip");
        Check(cases.Length == 5, "invalid samples");
        foreach (string path in cases)
        {
            File.Copy(path, bad, true);
            Check(!XaeroRegionVerifier.VerifyNative(bad).IsValid && Service.Validate(o).HasErrors, Path.GetFileName(path));
        }
        byte[] corrupt = File.ReadAllBytes(Path.Combine(folder, "0_0.zip"));
        int cd = BitConverter.ToInt32(corrupt, corrupt.Length - 6);
        // Simulate a streaming Java writer with bit 3 and an explicit data descriptor.
        byte[] streamZip = corrupt.Take(cd).Concat(new byte[] { 80,75,7,8 })
            .Concat(corrupt.Skip(14).Take(12)).Concat(corrupt.Skip(cd)).ToArray();
        streamZip[6] |= 8;
        streamZip[cd + 16 + 8] |= 8;
        Array.Clear(streamZip, 14, 12);
        BitConverter.GetBytes(cd + 16).CopyTo(streamZip, streamZip.Length - 6);
        File.WriteAllBytes(bad, streamZip);
        Check(XaeroRegionVerifier.VerifyNative(bad).IsValid, "data descriptor");
        streamZip[cd + 4] ^= 1;
        File.WriteAllBytes(bad, streamZip);
        Check(!XaeroRegionVerifier.VerifyNative(bad).IsValid, "descriptor CRC");
        corrupt[14] ^= 1;
        corrupt[cd + 16] ^= 1;
        File.WriteAllBytes(bad, corrupt);
        Check(Service.Validate(o).Errors.Any(e => e.Contains("CRC")), "CRC mismatch");
        File.WriteAllBytes(W(guest.SaveName + @"\null\mw$123\3_0.zip"), corrupt);
        Check(Service.Validate(guest).HasErrors, "bad mw");
        foreach (var payload in new[] { new byte[] {255,0,8,0,8}, new byte[] {255,0,6,0,8,1}, new byte[] {255,0,6,0,9,1} })
        {
            File.Delete(bad);
            using (var zip = ZipFile.Open(bad, ZipArchiveMode.Create))
            using (var stream = zip.CreateEntry("region.xaero").Open()) stream.Write(payload, 0, payload.Length);
            Check(XaeroRegionVerifier.VerifyNative(bad).IsValid == (payload[4] == 9), "header-only, bad v6 or newer minor");
            File.WriteAllBytes(Path.Combine(temp, "0_0.xaero"), payload);
            Check(!XaeroRegionVerifier.VerifyNative(Path.Combine(temp, "0_0.xaero")).IsValid, "raw bypass");
        }
    }

    private static void Names()
    {
        var plain = new[] { "my_world", "[测试]存档", "Multiplayer_LocalTest" };
        var encoded = new[] { "my^us^world", "%lb%测试%rb%存档", "Multiplayer^us^LocalTest" };
        var mmEncoded = new[] { "my%us%world", "%lb%测试%rb%存档", "Multiplayer%us%LocalTest" };
        for (int i = 0; i < plain.Length; i++)
        {
            Check(XaeroNameCodec.EncodeWorldFolderName(plain[i]) == encoded[i] &&
                XaeroNameCodec.EncodeMinimapWorldName(plain[i]) == mmEncoded[i] &&
                XaeroNameCodec.DecodeWorldFolderName(encoded[i]) == plain[i], "codec");
            var o = Options(encoded[i]);
            o.WorldId = "";
            var v = Service.Validate(o);
            Check(!v.HasErrors && v.EffectiveWorldId == (-1001-i).ToString() &&
                Path.GetFileName(v.ResolvedWorldSaveDir) == plain[i], "save lookup");
            var back = Options("Multiplayer_Any Address", ConversionDirection.GuestToHost);
            back.TargetWorldName = plain[i];
            back.ReplaceExistingTarget = true;
            Check(Service.Validate(back).Details.Any(d => d.Contains(encoded[i])), "preview");
            var r = Execute(back);
            Check(r.TargetSaveName == encoded[i] && File.Exists(M(mmEncoded[i] + @"\dim%0\waypoints.txt")), "encoded minimap write");
            Undo(r);
        }
        // Real Xaero Minimap uses %us% while WorldMap uses ^us%: verify preference, H2G InPlaceMove, G2G _ server, and Undo.
        Put(M(@"my%us%world\dim%0\waypoints.txt"), "real-minimap-wp");
        string wmBefore = BackupPaths.Tree(W("my^us^world")), mmBefore = BackupPaths.Tree(M("my%us%world"));
        var h2g = Options("my^us^world");
        h2g.ServerAddress = "my_srv.example";
        h2g.OutputMode = ConversionOutputMode.InPlaceMove;
        var h2gRes = Execute(h2g);
        Check(h2gRes.TargetSaveName == "Multiplayer_my_srv.example" &&
            File.ReadAllText(M(@"Multiplayer_my%us%srv.example\dim%0\mw$123_1.txt")) == "real-minimap-wp", "minimap %us% H2G");
        Undo(h2gRes);
        Check(BackupPaths.Tree(W("my^us^world")) == wmBefore && BackupPaths.Tree(M("my%us%world")) == mmBefore, "minimap %us% undo");
        Put(Path.Combine(game, @"saves\my^us^world\xaeromap.txt"), "id:77");
        Check(Service.Validate(Options(encoded[0])).AutoDetectedSaveWorldId == "77", "literal precedence");
        Check(XaeroTemplateScanner.FormatXaeroServerSuffix("[::1]:25565") == "..1" &&
            XaeroTemplateScanner.FormatXaeroServerSuffix("[2001:db8::]:25565") == "2001.db8,," &&
            XaeroTemplateScanner.FormatXaeroServerSuffix("test..") == "test", "address v5");
    }

    private static void Ids()
    {
        var o = Options("my^us^world");
        o.WorldId = "default";
        var guest = Execute(o);
        string dim = @"\dim%0\";
        Check(File.Exists(M(guest.TargetSaveName + dim + "mw$default_1.txt")), "default");
        var change = Options(guest.TargetSaveName, ConversionDirection.GuestToGuest);
        change.ServerAddress = "other.example";
        change.WorldId = "aB,1$-";
        var g = Execute(change);
        Check(File.Exists(M(g.TargetSaveName + dim + "mw$aB,1$-_1.txt")), "non-integer");
        var h = Execute(Options(g.TargetSaveName, ConversionDirection.GuestToHost));
        Check(h.TargetSaveName == "Local^us^world" && h.TargetMinimapSaveName == "Local%us%world" &&
            File.Exists(M(h.TargetMinimapSaveName + dim + "waypoints.txt")), "restored waypoint");
        o.WorldId = change.WorldId;
        o.CustomExportXaeroRoot = Path.Combine(temp, "export");
        Execute(o);
        o.WorldId = "../bad";
        o.CustomExportXaeroRoot = null;
        o.ServerAddress = "bad.example";
        Check(Service.Validate(o).HasErrors, "unsafe ID");
    }

    private static void Choices()
    {
        var o = Options(Multi, ConversionDirection.GuestToGuest);
        var v = Service.Validate(o);
        Check(v.HasErrors && v.Multiworlds["DIM-1"] == "200001" && v.Warnings.Any(w => w.Contains("自动锁定")) &&
            v.Choices["DIM1"].Length == 2 && !Service.Execute(o, null).Success, "ambiguity");
        using (var view = new XaeroConvertView(Service, null, null, null))
        {
            view.LoadWorkspace(ctx, null, new[] { Multi }, null);
            view.SetDirectionForTest(ConversionDirection.GuestToHost);
            view.TargetCombo.Text = "Local";
            view.RunPreflightSyncForTest();
            Check(view.MwChoices["DIM1"].Items.Count == 3, "choices UI");
            view.MwChoices["DIM1"].SelectedIndex = 2;
            view.RunPreflightSyncForTest();
            Check(view.MwChoices["DIM1"].Text == "mw$200002", "selection retained");
        }
        o.SelectedMultiworlds["DIM1"] = "200002";
        o.PreviewFingerprint = Service.Validate(o).Fingerprint;
        o.SelectedMultiworlds["DIM1"] = "200001";
        Check(Service.Validate(o).HasErrors, "changed selection");
        o.PreviewFingerprint = null;
        o.SelectedMultiworlds["DIM1"] = "200002";
        Put(M(Multi + @"\dim%1\mw$200002_1.txt"), "end");
        Put(M(Multi + @"\dim%1\mw$200001_1.txt"), "other");
        Put(M(Multi + @"\config.txt"), "defaultMultiworldId:mw$default\nconnection:dim%0/mw$default:dim%1/mw$200001\nconnection:dim%0/mw$default:dim%1/mw$200002\n");
        Put(W(Multi + @"\DIM1\mw$200002\cache_9\0_0.xwmc"), "selected");
        o.WorldId = "new";
        foreach (var mode in new[] { ConversionOutputMode.CopyPreserveSource, ConversionOutputMode.InPlaceMove })
        {
            o.OutputMode = mode;
            string hash = BackupPaths.Tree(W(Multi));
            var r = Execute(o);
            Check(!File.Exists(M(r.TargetSaveName + @"\dim%1\mw$200001_1.txt")) &&
                File.ReadAllText(M(r.TargetSaveName + @"\config.txt")) == "defaultMultiworldId:mw$new\nconnection:dim%0/mw$new:dim%1/mw$new\n", "unselected waypoint, defaultMultiworldId or link");
            Check(File.Exists(W(r.TargetSaveName + @"\DIM1\mw$new\cache_9\0_0.xwmc")) &&
                !Directory.Exists(W(r.TargetSaveName + @"\DIM1\mw$200001")) &&
                File.Exists(M(r.TargetSaveName + @"\dim%1\mw$new_1.txt")), "selected world and waypoint");
            Undo(r);
            Check(hash == BackupPaths.Tree(W(Multi)) && File.ReadAllText(M(Multi + @"\dim%1\mw$200001_1.txt")) == "other", "unselected world restore");
        }
        o.Direction = ConversionDirection.GuestToHost;
        o.OutputMode = ConversionOutputMode.CopyPreserveSource;
        var host = Execute(o);
        Check(File.ReadAllText(M(host.TargetMinimapSaveName + @"\dim%1\waypoints.txt")) == "end", "selected waypoint");
    }

    private static void Caches()
    {
        var o = Options("SampleCacheWorld");
        string before = BackupPaths.Tree(W(o.SaveName));
        o.CustomExportXaeroRoot = Path.Combine(temp, "share");
        var share = Execute(o);
        MapPolicy.CheckPackage(share.ExportPackageRoot, ctx.XaeroRoot, false);
        string mw = Path.Combine(share.OutputXaeroRoot, "world-map", share.TargetSaveName, "null", "mw$123");
        foreach (string key in new[] { "cache", "cache_1", "cache_2", @"caves\0\cache_2" })
            Check(File.Exists(Path.Combine(mw, key, "0_0.xwmc")), key);
        Check(Directory.GetFiles(mw, "*.temp", SearchOption.AllDirectories).Length == 0, "temp leak");
        File.AppendAllText(Path.Combine(share.OutputXaeroRoot, "world-map", share.TargetSaveName, "server_config.txt"), ctx.XaeroRoot);
        bool blocked = false;
        try { MapPolicy.CheckPackage(share.ExportPackageRoot, ctx.XaeroRoot, false); }
        catch (IOException) { blocked = true; }
        Check(blocked, "local path");
        o.CustomExportXaeroRoot = null;
        o.OutputMode = ConversionOutputMode.InPlaceMove;
        var r = Execute(o);
        Check(File.Exists(W(r.TargetSaveName + @"\null\mw$123\cache_2\0_0.xwmc")) &&
            !Directory.GetFiles(W(r.TargetSaveName), "*.temp", SearchOption.AllDirectories).Any(), "move");
        Undo(r);
        Check(before == BackupPaths.Tree(W(o.SaveName)), "temp restore");
        // Recreate the exact pre-layout Schema 2 seal and verify it with the normal reader.
        o.OutputMode = ConversionOutputMode.CopyPreserveSource;
        r = Execute(o);
        string manifest = Record(r).ManifestPath;
        var fields = File.ReadAllLines(manifest).Where(l => !l.StartsWith("Layout=") && !l.StartsWith("Seal=") && !l.StartsWith("Status="));
        string body = string.Join("\n", fields);
        File.WriteAllText(manifest, body + "\nSeal=" + NbtReader.Sha256Hex(Encoding.UTF8.GetBytes(body)) + "\nStatus=Complete\n");
        Undo(r);
        Check(before == BackupPaths.Tree(W(o.SaveName)), "legacy record");
        Put(W(o.SaveName + @"\null\cm$converted\cache_2\0_0.xwmc"), "collision");
        o.OutputMode = ConversionOutputMode.InPlaceMove;
        Check(Service.Validate(o).HasErrors, "cache collision");
    }

    private static void Config()
    {
        string sections = "//server waypoints\nserver-waypoint:one\n//third-party waypoints\nthird-party-waypoint:two\n";
        File.AppendAllText(M(Guest + @"\config.txt"), sections);
        var o = Options(Guest, ConversionDirection.GuestToHost);
        var v = Service.Validate(o);
        Check(v.Warnings.Any(w => w.Contains("server_config.txt")) && v.Warnings.Any(w => w.Contains("DIM-1")), "warnings");
        var r = Execute(o);
        string cfg = File.ReadAllText(W(r.TargetSaveName + @"\server_config.txt"));
        Check(cfg.Contains("teleportAllowed:true") && cfg.Contains("useDefaultMapTeleport:true") &&
            cfg.Contains("useDefaultPlayerTeleport:true"), "minimal config");
        Check(File.ReadAllText(M(r.TargetMinimapSaveName + @"\config.txt")).Contains(sections), "waypoint sections");
        foreach (string dim in new[] { "dim%-1", "dim%1" })
            Check(File.Exists(M(r.TargetMinimapSaveName + "\\" + dim + @"\waypoints.txt")), "old waypoint");
        Put(M(Guest + @"\dim%1\waypoints.txt"), "collision");
        Check(Service.Validate(o).HasErrors, "duplicate mapping");
        Clone(Path.Combine(fixtures, Special), Path.Combine(temp, "special"));
        ctx = WorkspaceLocator.Resolve(Path.Combine(temp, "special"));
        foreach (string key in new[] { "Multiplayer_Any Address", "Realms_" })
        {
            o = Options(Service.GetSaveNames(ctx.XaeroRoot).Single(n => n.StartsWith(key)), ConversionDirection.GuestToGuest);
            Check(Service.Validate(o).Warnings.Any(w => w.Contains(key)), "special root " + key);
        }
    }
}
