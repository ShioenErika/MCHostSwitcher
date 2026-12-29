using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Reflection;
using MCHostSwitcher.Core;
using MCHostSwitcher.UI;

internal static class Phase2RegressionTests
{
    private static readonly XaeroConversionService Service = new XaeroConversionService();
    private static string temp, worlds, regions;
    private static int passed, failed;

    [STAThread]
    private static int Main(string[] args)
    {
        temp = Path.Combine(Path.GetTempPath(), "X2_" + Guid.NewGuid().ToString("N").Substring(0, 12));
        worlds = Path.Combine(temp, "worlds");
        regions = Path.Combine(temp, @"newer\xaero\world-map\NewFormatWorld\null\cm$converted");
        Directory.CreateDirectory(temp);
        try
        {
            if (args.Length > 0 && Directory.Exists(args[0]))
            {
                Console.WriteLine("Phase 0 templates 3 + 6 (read-only copies)");
                Phase1RegressionTests.Clone(Path.Combine(args[0], "anvil_1165_and_262"), worlds);
                Phase1RegressionTests.Clone(Path.Combine(args[0], "newer_format_passthrough"), Path.Combine(temp, "newer"));
            }
            else
            {
                Console.WriteLine("Standalone checkout: using synthetic templates");
                Standalone();
            }
            Run("T10 external and embedded generation settings, inline ceiling, 26.2 v7.8 export", Metadata);
            Run("T11 1.16.5 section, lights, terrain and v4.8 offline export", Offline);
            Run("T11 5-bit spanning/padded boundaries, length checks and biomes", Packing);
            Run("T11 pre-flattening warning, partial conversion preserves waypoints", Unsupported);
            Run("T11 upgraded world, old regions and v6.8 output", Upgraded);
            Run("T11 split configs, priority and mixed source choice", Dimensions);
            Run("Share modern to split, package audit and source isolation", delegate { Share(false); });
            Run("Share split to modern, direct xaero and map-only", delegate { Share(true); });
            Run("WinForms share choice and invalidation", Ui);
            Run("T04 strict block and overlay keys, truncation, v9.8 and v6.9", Regions);
            Run("T10 26.4.1 v8.8 palettes, retrogen/status, waterlogged, nether ceiling and fail-closed", Modern2641);
            Console.WriteLine("Phase2RegressionTests -> Passed: {0}, Failed: {1}", passed, failed);
            return failed;
        }
        finally { Directory.Delete(temp, true); }
    }

    private static void Run(string title, Action test)
    {
        try { test(); passed++; Console.WriteLine("PASS " + title); }
        catch (Exception e) { failed++; Console.WriteLine("FAIL " + title + " " + e); }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Put(string path, string value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, value);
    }

    private static string World(string suffix) { return Path.Combine(worlds, "world_" + suffix); }
    private static string Region(string suffix) { return Path.Combine(World(suffix), @"region\r.0.0.mca"); }

    private static ConversionOptions Options(string name, bool split, string world)
    {
        string game = Path.Combine(temp, name);
        var layout = split ? new XaeroLayout(game, XaeroLayoutKind.LegacySplit) :
            new XaeroLayout(Path.Combine(game, "xaero"), XaeroLayoutKind.UnifiedModern);
        Directory.CreateDirectory(Path.Combine(layout.WorldMapRoot, @"Source\null"));
        Put(Path.Combine(layout.MinimapRoot, @"Source\dim%0\waypoints.txt"), "wp");
        return new ConversionOptions
        {
            XaeroRoot = layout.Root, SaveName = "Source", WorldId = "123", ServerAddress = "share.example",
            Direction = ConversionDirection.HostToGuest, OutputMode = ConversionOutputMode.CopyPreserveSource,
            EnableOfflineMcaGeneration = world != null, WorldSaveDir = world,
            CustomExportXaeroRoot = Path.Combine(temp, name + "_out")
        };
    }

    private static ConversionResult Execute(ConversionOptions o)
    {
        var result = Service.Execute(o, null);
        Check(result.Success, string.Join(" | ", result.Log));
        return result;
    }

    private static void Metadata()
    {
        string save = World("262");
        string[] folders = { "null", "DIM-1", "DIM1", "testmod$cavern" };
        string[] ids = { "minecraft:overworld", "minecraft:the_nether", "minecraft:the_end", "testmod:cavern" };
        for (int i = 0; i < folders.Length; i++)
        {
            bool ceiling;
            string type = DimensionRegionLocator.ReadLevelDatDimensionType(save, folders[i], out ceiling);
            Check(type == ids[i] && ceiling == (i == 3), "external metadata " + ids[i]);
            string reason;
            Check(DimensionRegionLocator.DetectHasCeiling(save, null, null, folders[i], out reason)
                == (i == 1 || i == 3), "ceiling " + ids[i]);
        }
        bool inline;
        Check(DimensionRegionLocator.ReadLevelDatDimensionType(World("1165"), "null", out inline) == ids[0], "embedded metadata");
        var o = Options("offline262", false, save);
        var v = Service.Validate(o);
        Check(!v.HasErrors && v.AllDiscoverableOfflineDimensions.Count == 1 &&
            v.OfflineGeneratableDimensions.Count == 1 &&
            v.OfflineGeneratableDimensions[0].DimensionName == "null", "26.2 offline plan");
        var r = Execute(o);
        Check(r.OfflineGeneratedZipCount == 1 && !r.Partial, "26.2 offline execute");
        string zip = Path.Combine(r.OutputXaeroRoot, "world-map", r.TargetSaveName, @"null\mw$123\0_0.zip");
        var vr = XaeroRegionVerifier.VerifyZip(zip);
        Check(vr.IsValid && vr.Level == RegionVerificationLevel.FullDecode &&
            vr.RawVersion == XaeroRegionWriter.V7FormatVersion && vr.LoadedTileCount > 0, "26.2 v7.8 readback");
    }

    private static void Offline()
    {
        AnvilChunk chunk = null;
        var summary = AnvilRegionReader.ReadRegionChunks(Region("1165"), delegate(int x, int z, AnvilChunk c) { chunk = c; }, CancellationToken.None);
        Check(summary.LoadedChunks == 1 && summary.CorruptedChunks == 0 && chunk.DataVersion == 2586 &&
            chunk.Status == "full" && chunk.XPos == 0 && chunk.ZPos == 0 && chunk.LegacyBiomes.Length == 1024, "Level");
        var sec = chunk.Sections.Single();
        Check(sec.SectionY == 4 && sec.BlockBitsPerEntry == 4 && !sec.BlockStatesSpanLongs &&
            sec.BlockData.Length == 256 && sec.GetBlockState(15, 0, 15).Name == "minecraft:stone" &&
            sec.GetBlockState(1, 1, 1).Name == "minecraft:grass_block" && sec.GetBlockState(0, 2, 0).Name == "minecraft:air" &&
            sec.BlockLight.Length == 2048 && sec.GetSkyLight(15, 15, 15) == 15, "section and lights");
        var tile = ChunkSurfaceScanner.ScanChunk(chunk, 0, 0, false, "test:wrong");
        Check(tile.Pixels[3, 7].Height == 65 && tile.Pixels[3, 7].Biome == "minecraft:plains", "height and biome");
        var o = Options("offline", true, World("1165"));
        o.ExportLayoutOverride = XaeroLayoutKind.UnifiedModern;
        string before = BackupPaths.Tree(o.XaeroRoot);
        var result = Execute(o);
        Check(result.OfflineGeneratedZipCount == 1 && !result.Partial && BackupPaths.Tree(o.XaeroRoot) == before, "offline copy");
        string zip = Path.Combine(result.OutputXaeroRoot, "world-map", result.TargetSaveName, @"null\mw$123\0_0.zip");
        var vr = XaeroRegionVerifier.VerifyZip(zip);
        Check(vr.IsValid && vr.Level == RegionVerificationLevel.FullDecode && vr.RawVersion == 262152 &&
            vr.LoadedTileCount == 1 && vr.MinHeight == 65 && vr.MaxHeight == 65 && vr.BiomesSeen.Contains("minecraft:plains"), "v4.8 readback");
    }

    private static void Packing()
    {
        foreach (int dv in new[] { 1631, 2230, 2528, 2529, 2586, 2730 })
        {
            bool spanning = dv < 2529;
            var chunk = AnvilRegionReader.ParseChunkNbt(Chunk(dv, spanning, 5));
            var sec = chunk.Sections.Single();
            Check(chunk.XPos == -3 && chunk.ZPos == 7 && sec.BlockStatesSpanLongs == spanning &&
                sec.BlockData.Length == (spanning ? 320 : 342) && sec.BlockPalette[16].IsWaterlogged, "layout and properties");
            for (int i = 0; i < 4096; i++)
                Check(sec.GetBlockPaletteIndex(i & 15, i >> 8, (i >> 4) & 15) == (i + 4) % 17, "5-bit index " + i);
            var tile = ChunkSurfaceScanner.ScanChunk(chunk, 0, 0, false, "test:fallback");
            Check(tile.Pixels[2, 7].Biome == "minecraft:forest" && tile.Pixels[7, 2].Biome == "test:fallback", "256 biomes");
            bool rejected = false;
            try { AnvilRegionReader.ParseChunkNbt(Chunk(dv, !spanning, 5)); }
            catch (NbtException e) { rejected = e.Message.Contains("BlockStates"); }
            Check(rejected, "wrong packing " + dv);
        }
        int[] ids = new int[1024];
        ids[6] = 8;
        ids[63 * 16 + 6] = 9;
        ids[16 * 16 + 6] = 4;
        ids[0] = 9999;
        string fallback = ChunkSurfaceScanner.GetFallbackBiomeForDimension("DIM1");
        Check(ChunkSurfaceScanner.LegacyBiome(ids, 9, -5, 6, fallback) == "minecraft:nether_wastes" &&
            ChunkSurfaceScanner.LegacyBiome(ids, 9, 999, 6, fallback) == "minecraft:the_end" &&
            ChunkSurfaceScanner.LegacyBiome(ids, 9, 65, 6, fallback) == "minecraft:forest" &&
            ChunkSurfaceScanner.LegacyBiome(ids, 0, 0, 0, fallback) == fallback, "1024 biomes");
    }

    private static void Unsupported()
    {
        var summary = AnvilRegionReader.ReadRegionChunks(Region("1122"), null, CancellationToken.None);
        Check(summary.UnsupportedLegacyChunks == 1 && summary.CorruptedChunks == 0 && summary.SkippedIncompleteChunks == 0 &&
            summary.Errors.Any(e => e.Contains("1.12.2") && e.Contains("转换所有区域")), "old format summary");
        var o = Options("old", false, World("1122"));
        var v = Service.Validate(o);
        Check(v.HasErrors && v.Warnings.Any(w => w.Contains("1.12.2")) && !v.OfflineGeneratableDimensions.Any() &&
            !Service.Execute(o, null).Success, "all unsupported");
        Phase1RegressionTests.Zip(Path.Combine(o.XaeroRoot, @"world-map\Source\DIM1\cm$converted\0_0.zip"), Phase1RegressionTests.Tile(4));
        Check(!Service.Execute(o, null).Success, "missing confirmation");
        o.AllowIncompleteDimensions = true;
        var result = Execute(o);
        Check(result.Partial && result.SkippedDimensions.Contains("null") &&
            File.ReadAllText(Path.Combine(result.OutputXaeroRoot, "minimap", result.TargetSaveName, @"dim%0\mw$123_1.txt")) == "wp",
            "waypoints lost");
    }

    private static void Upgraded()
    {
        string world = Path.Combine(temp, "upgraded");
        Phase1RegressionTests.Clone(World("1165"), world);
        File.Copy(Region("1122"), Path.Combine(world, @"region\r.1.0.mca"));
        var o = Options("upgradedMap", false, world);
        o.PreviewFingerprint = Service.Validate(o).Fingerprint;
        using (var s = File.Create(Path.Combine(world, "level.dat")))
        {
            Tag(s, 10, ""); Tag(s, 10, "Data"); Tag(s, 3, "DataVersion"); Int(s, 2860);
            s.WriteByte(0); s.WriteByte(0);
        }
        Check(Service.Validate(o).HasErrors, "world version changed after preview");
        o.PreviewFingerprint = null;
        var r = Execute(o);
        var vr = XaeroRegionVerifier.VerifyZip(Path.Combine(r.OutputXaeroRoot, "world-map", r.TargetSaveName, @"null\mw$123\0_0.zip"));
        Check(vr.IsValid && vr.RawVersion == 393224 && vr.LoadedTileCount == 1 && r.Partial &&
            r.OfflineLegacyChunkCount == 1 && r.OfflineCorruptedChunkCount == 0 &&
            r.Log.Any(l => l.Contains("1.12.2")), "upgraded source or late warning");
    }

    private static void Dimensions()
    {
        var o = Options("configs", true, World("1165"));
        string cfg = Path.Combine(o.XaeroRoot, @"XaeroWorldMap\Source\null\dimension_config.txt");
        Put(Path.Combine(o.XaeroRoot, @"XaeroWaypoints\Source\config.txt"), "dimensionType:minecraft$overworld:testmod$deep");
        Check(DimensionRegionLocator.ResolveDimensionTypeId(o.WorldSaveDir, o.XaeroRoot, "Source", "null") == "testmod:deep", "minimap");
        Put(cfg, "dimensionType:minecraft$the_nether:false$0.1$256$128$true$false$false$0.5$8.0$false");
        var plan = Service.Validate(o).OfflineGeneratableDimensions.Single();
        Check(plan.HasCeiling && plan.DimensionTypeId == "minecraft:the_nether", "classic dimension type");
        Put(cfg, "dimensionTypeId:testmod:first");
        Put(Path.Combine(o.XaeroRoot, @"xaero\world-map\Source\null\dimension_config.txt"), "dimensionTypeId:testmod:second");
        Check(Service.Validate(o).HasErrors, "mixed without choice");
        o.TargetLayout = XaeroLayoutKind.LegacySplit;
        Check(Service.Validate(o).OfflineGeneratableDimensions.Single().DimensionTypeId == "testmod:first", "split selection");
        o.TargetLayout = XaeroLayoutKind.UnifiedModern;
        Check(Service.Validate(o).OfflineGeneratableDimensions.Single().DimensionTypeId == "testmod:second", "modern selection");
    }

    private static void Share(bool split)
    {
        var o = Options(split ? "split" : "modern", split, null);
        var layout = XaeroLayout.Resolve(o.XaeroRoot, null);
        string src = Path.Combine(layout.WorldMapRoot, @"Source\null\cm$converted\0_0.zip");
        Phase1RegressionTests.Zip(src, Phase1RegressionTests.Tile(4));
        string before = BackupPaths.Tree(layout.GameRoot);
        var target = split ? XaeroLayoutKind.UnifiedModern : XaeroLayoutKind.LegacySplit;
        var original = Service.Validate(o);
        Check(!original.HasErrors && original.OutputLayout.Kind == layout.Kind, "default layout");
        o.ExportLayoutOverride = target;
        o.PreviewFingerprint = original.Fingerprint;
        Check(Service.Validate(o).HasErrors, "stale preview");
        o.PreviewFingerprint = null;
        var v = Service.Validate(o);
        Check(!v.HasErrors && v.Layout.Kind == layout.Kind && v.OutputLayout.Kind == target, "target preview");
        o.PreviewFingerprint = v.Fingerprint;
        var r = Execute(o);
        string pkg = r.ExportPackageRoot;
        string root = split ? Path.Combine(pkg, "xaero") : pkg;
        string map = split ? "world-map" : "XaeroWorldMap";
        string mini = split ? "minimap" : "XaeroWaypoints";
        Check(r.OutputXaeroRoot == root &&
            BackupPaths.Digest(Path.Combine(root, map, r.TargetSaveName, @"null\mw$123\0_0.zip")) == BackupPaths.Digest(src) &&
            File.ReadAllText(Path.Combine(root, mini, r.TargetSaveName, @"dim%0\mw$123_1.txt")) == "wp", "package content");
        string readme = File.ReadAllText(r.ExportReadmePath);
        Check(readme.Contains(map) && readme.Contains(mini) && !readme.Contains(layout.MiniKey) &&
            !readme.Contains(o.XaeroRoot), "instructions");
        MapPolicy.CheckPackage(pkg, o.XaeroRoot, true, target);
        bool rejected = false;
        try { MapPolicy.CheckPackage(pkg, o.XaeroRoot, true, layout.Kind); }
        catch (IOException) { rejected = true; }
        Check(rejected, "opposite package layout");
        o.PreviewFingerprint = null;
        o.IncludeMinimapWaypoints = false;
        o.CustomExportXaeroRoot = Path.Combine(temp, split ? @"direct\xaero" : "noMini");
        r = Execute(o);
        Check(Directory.Exists(Path.Combine(r.ExportPackageRoot, map)) &&
            !Directory.Exists(Path.Combine(r.ExportPackageRoot, "xaero")) &&
            !Directory.Exists(Path.Combine(r.ExportPackageRoot, mini)), "no nesting or minimap");
        MapPolicy.CheckPackage(r.ExportPackageRoot, o.XaeroRoot, false, target);
        string directText = File.ReadAllText(r.ExportReadmePath);
        Check(directText.Contains("仅含大地图") && !directText.Contains(mini) &&
            (!split || directText.Contains("当前 xaero 文件夹")), "map-only readme");
        Check(BackupPaths.Tree(layout.GameRoot) == before, "source changed");
        o.CustomExportXaeroRoot = Path.Combine(temp, "invalid");
        o.ExportLayoutOverride = XaeroLayoutKind.MixedConflict;
        Check(Service.Validate(o).HasErrors, "mixed target");
        o.CustomExportXaeroRoot = null;
        o.ExportLayoutOverride = target;
        Check(Service.Validate(o).OutputLayout.Kind == layout.Kind, "override outside share");
    }

    private static void Ui()
    {
        var o = Options("ui", false, null);
        using (var view = new XaeroConvertView(Service, null, null, null))
        {
            view.LoadWorkspace(WorkspaceLocator.Resolve(o.XaeroRoot), null, new[] { "Source" }, null);
            var box = view.ExportLayoutChoice;
            view.ApplyPreset(o.Direction, o.OutputMode, true);
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var method = typeof(XaeroConvertView).GetMethod("BuildOptions", flags);
            var preview = typeof(XaeroConvertView).GetField("preview", flags);
            Func<ConversionOptions> read = delegate { return (ConversionOptions)method.Invoke(view, null); };
            Check(box.Visible && box.Text == "跟随源布局" && !read().ExportLayoutOverride.HasValue, "share default");
            int changed = 0;
            view.MapChanged = delegate { changed++; };
            preview.SetValue(view, new ValidationResult());
            box.SelectedIndex = 2;
            Check(changed > 0 && preview.GetValue(view) == null &&
                read().ExportLayoutOverride == XaeroLayoutKind.LegacySplit, "invalidate and split");
            box.SelectedIndex = 1;
            Check(read().ExportLayoutOverride == XaeroLayoutKind.UnifiedModern, "modern");
            view.ApplyPreset(o.Direction, o.OutputMode, false);
            Check(!box.Visible && !read().ExportLayoutOverride.HasValue, "hidden outside share");
        }
    }

    private static void Regions()
    {
        for (int i = 0; i < 3; i++)
        {
            string path = Path.Combine(regions, i + "_0.zip");
            var vr = XaeroRegionVerifier.VerifyNative(path);
            Check(vr.IsValid && vr.MajorVersion == 7 + i && vr.MinorVersion == 8, "version");
            if (i == 2)
            {
                Check(vr.Level == RegionVerificationLevel.PassthroughNewerVersion && !XaeroRegionVerifier.VerifyZip(path).IsValid, "future");
                continue;
            }
            Check(vr.Level == RegionVerificationLevel.FullDecode && vr.LoadedTileCount > 0 && vr.BytesConsumed == vr.RawByteLength &&
                vr.SampleBlocks.Contains(i == 0 ? "minecraft:creaking_heart" : "minecraft:oak_planks"), "decode");
            using (var zip = ZipFile.OpenRead(path))
            using (var input = zip.Entries.Single().Open())
            using (var ms = new MemoryStream())
            {
                input.CopyTo(ms);
                byte[] data = ms.ToArray();
                Check(!XaeroRegionVerifier.VerifyBytes(data.Take(data.Length - 1).ToArray(), path).IsValid, "truncated");
                data[2] = (byte)(8 - i);
                var bad = XaeroRegionVerifier.VerifyBytes(data, path);
                Check(!bad.IsValid && bad.ErrorMessage.Contains(i == 0 ? "缺少 id" : "缺少 Name"), "wrong key");
            }
        }
        string future = Path.Combine(regions, "3_0.zip");
        Phase1RegressionTests.Zip(future, new byte[] { 255, 0, 6, 0, 9, 1 });
        var plan = Service.Validate(new ConversionOptions { XaeroRoot = Path.Combine(temp, @"newer\xaero"),
            SaveName = "NewFormatWorld", WorldId = "123", ServerAddress = "map.example",
            Direction = ConversionDirection.HostToGuest, OutputMode = ConversionOutputMode.CopyPreserveSource });
        Check(!plan.HasErrors && plan.Details.Any(d => d.Contains("v6.9")) && plan.Details.Any(d => d.Contains("v9.8")) &&
            plan.Details.Count(d => d.Contains("原生透传")) == 2, "passthrough versions");

        var region = new ScannedRegion(0, 0, false) { LoadedTileCount = 1 };
        var tile = region.Tiles[0, 0] = new ScannedTile(0, 0);
        var glass = BlockStateEntry.CreateSimple("minecraft:glass");
        for (int x = 0; x < 16; x++)
            for (int z = 0; z < 16; z++)
                tile.Pixels[x, z] = new ScannedPixel { State = BlockStateEntry.GrassBlock };
        tile.Pixels[0, 0].Overlays = new[] { new ScannedOverlay { State = glass } };
        foreach (byte version in new byte[] { 7, 8 })
        {
            int fmt = version == 7 ? XaeroRegionWriter.V7FormatVersion : XaeroRegionWriter.V8FormatVersion;
            var data = XaeroRegionWriter.EncodeRegionBytes(region, new XaeroRegionWriteResult(), fmt);
            var vr = XaeroRegionVerifier.VerifyBytes(data, "overlay");
            Check(vr.IsValid && vr.MajorVersion == version && vr.OverlayCount == 1, "overlay " + version);
            data[2] = (byte)(15 - version);
            Check(!XaeroRegionVerifier.VerifyBytes(data, "overlay").IsValid, "wrong overlay key");
        }
    }

    private static void Modern2641()
    {
        // 1. Format version selection across MC generations
        Check(XaeroRegionWriter.SelectOfflineFormatVersion(new ScannedRegion(0, 0, false) { LegacyOnly = true, MaxChunkDataVersion = 2586 }, 2586) == XaeroRegionWriter.LegacyFormatVersion, "1.16.5 -> v4.8");
        Check(XaeroRegionWriter.SelectOfflineFormatVersion(new ScannedRegion(0, 0, false) { LegacyOnly = true, MaxChunkDataVersion = 2586 }, 2860) == XaeroRegionWriter.FormatVersion, "1.18 upgraded -> v6.8");
        Check(XaeroRegionWriter.SelectOfflineFormatVersion(new ScannedRegion(0, 0, false) { MaxChunkDataVersion = 4189 }, 4189) == XaeroRegionWriter.FormatVersion, "1.21.4 -> v6.8");
        Check(XaeroRegionWriter.SelectOfflineFormatVersion(new ScannedRegion(0, 0, false) { MaxChunkDataVersion = 4325 }, 4325) == XaeroRegionWriter.V7FormatVersion, "1.21.5 -> v7.8");
        Check(XaeroRegionWriter.SelectOfflineFormatVersion(new ScannedRegion(0, 0, false) { MaxChunkDataVersion = 4903 }, 4903) == XaeroRegionWriter.V7FormatVersion, "26.2 -> v7.8");
        Check(XaeroRegionWriter.SelectOfflineFormatVersion(new ScannedRegion(0, 0, false) { MaxChunkDataVersion = 5023 }, 5023) == XaeroRegionWriter.V8FormatVersion, "26.3 -> v8.8");
        Check(XaeroRegionWriter.SelectOfflineFormatVersion(new ScannedRegion(0, 0, false) { MaxChunkDataVersion = 4903 }, 5141) == XaeroRegionWriter.V8FormatVersion, "26.2->26.4.1 upgraded -> v8.8");
        Check(XaeroRegionWriter.SelectOfflineFormatVersion(new ScannedRegion(0, 0, false) { UsesV8ChunkFormat = true }, -1) == XaeroRegionWriter.V8FormatVersion, "v8 chunk flag -> v8.8");

        // 2. Parse 26.4.1 TAG_String palette + lowercase status
        byte[] chunkStr = Chunk2641StringPalette(5141, "status", "minecraft:full", 4,
            new[] { "minecraft:air", "minecraft:stone", "minecraft:grass_block" }, "minecraft:plains");
        var parsedStr = AnvilRegionReader.ParseChunkNbt(chunkStr);
        Check(parsedStr != null && parsedStr.UsesV8ChunkFormat && parsedStr.Status == "minecraft:full" &&
            parsedStr.Sections.Count == 1 && parsedStr.Sections[0].BlockPalette.Length == 3 &&
            parsedStr.Sections[0].GetBlockState(0, 0, 0).Name == "minecraft:stone" &&
            parsedStr.Sections[0].GetBlockState(0, 1, 0).IsGrassBlockDefault, "26.4.1 TAG_String palette");

        // 3. Parse 26.4.1 heterogeneous "" + id/properties mixed palette + retrogen.target_status + waterlogged + snowy grass
        byte[] chunkMixed = Chunk2641MixedPalette(5141, true);
        var parsedMixed = AnvilRegionReader.ParseChunkNbt(chunkMixed);
        Check(parsedMixed != null && parsedMixed.UsesV8ChunkFormat && parsedMixed.Status == "minecraft:full", "retrogen.target_status");
        var secMixed = parsedMixed.Sections.Single();
        Check(secMixed.BlockPalette[0].Name == "minecraft:air" &&
            secMixed.BlockPalette[1].Name == "minecraft:grass_block" && secMixed.BlockPalette[1].IsGrassBlockDefault &&
            secMixed.BlockPalette[2].Name == "minecraft:grass_block" && !secMixed.BlockPalette[2].IsGrassBlockDefault &&
            secMixed.BlockPalette[3].Name == "minecraft:oak_stairs" && secMixed.BlockPalette[3].IsWaterlogged &&
            secMixed.BlockPalette[4].Name == "minecraft:oak_leaves", "mixed heterogeneous palette");
        var tileMixed = ChunkSurfaceScanner.ScanChunk(parsedMixed, 1, 0, false, "minecraft:plains");
        Check(tileMixed.Pixels[0, 0].State.Name == "minecraft:oak_stairs" &&
            tileMixed.Pixels[0, 0].Overlays != null &&
            tileMixed.Pixels[0, 0].Overlays.Length == 2 &&
            tileMixed.Pixels[0, 0].Overlays[0].State.Name == "minecraft:oak_leaves" &&
            tileMixed.Pixels[0, 0].Overlays[1].State.IsWater &&
            tileMixed.Pixels[0, 0].Overlays[1].Opacity == 2, "waterlogged + leaves overlay");
        Check(tileMixed.Pixels[1, 0].State.Name == "minecraft:grass_block" &&
            !tileMixed.Pixels[1, 0].State.IsGrassBlockDefault, "snowy grass_block not default");

        // Check below_zero_retrogen precedence over retrogen
        byte[] chunkBzr = Chunk2641StatusPrecedence("minecraft:full", "minecraft:empty");
        var parsedBzr = AnvilRegionReader.ParseChunkNbt(chunkBzr);
        Check(parsedBzr != null && parsedBzr.Status == "minecraft:full", "below_zero_retrogen precedence");

        // Check normalization of v8.8 vs v7.8 on mixed region (including Air, snowy grass, oak_stairs with properties, oak_leaves overlay)
        var testRegion = new ScannedRegion(0, 0, false) { UsesV8ChunkFormat = true, LoadedTileCount = 1 };
        testRegion.Tiles[0, 0] = tileMixed;
        byte[] v8Bytes = XaeroRegionWriter.EncodeRegionBytes(testRegion, new XaeroRegionWriteResult(), XaeroRegionWriter.V8FormatVersion);
        var v8Vr = XaeroRegionVerifier.VerifyBytes(v8Bytes, "v8_mixed");
        Check(v8Vr.IsValid && v8Vr.RawVersion == XaeroRegionWriter.V8FormatVersion && v8Vr.OverlayCount > 0 &&
            v8Vr.SampleBlocks.Contains("minecraft:oak_stairs") && v8Vr.SampleBlocks.Contains("minecraft:grass_block"), "v8.8 normalized encode");
        byte[] v7Bytes = XaeroRegionWriter.EncodeRegionBytes(testRegion, new XaeroRegionWriteResult(), XaeroRegionWriter.V7FormatVersion);
        var v7Vr = XaeroRegionVerifier.VerifyBytes(v7Bytes, "v7_mixed");
        Check(v7Vr.IsValid && v7Vr.RawVersion == XaeroRegionWriter.V7FormatVersion && v7Vr.OverlayCount > 0, "v7.8 normalized encode");
        // Verify wrong version header fails strict key/properties verification
        byte[] tamperedV8AsV7 = (byte[])v8Bytes.Clone();
        tamperedV8AsV7[2] = 7;
        Check(!XaeroRegionVerifier.VerifyBytes(tamperedV8AsV7, "tampered").IsValid, "v8 payload rejected as v7");

        // 4. End-to-end 26.4.1 offline generation (overworld + nether ceiling + unknown future dim fail-closed)
        string world2641 = Path.Combine(temp, "world_2641");
        Directory.CreateDirectory(Path.Combine(world2641, @"players\data"));
        using (var s = File.Create(Path.Combine(world2641, "level.dat")))
        {
            Tag(s, 10, ""); Tag(s, 10, "Data"); Tag(s, 3, "DataVersion"); Int(s, 5141);
            s.WriteByte(0); s.WriteByte(0);
        }
        string wgsDir = Directory.CreateDirectory(Path.Combine(world2641, @"data\minecraft")).FullName;
        using (var s = File.Create(Path.Combine(wgsDir, "world_gen_settings.dat")))
        {
            Tag(s, 10, ""); Tag(s, 3, "DataVersion"); Int(s, 5141);
            Tag(s, 10, "data"); Settings(s); s.WriteByte(0); s.WriteByte(0);
        }
        string owMca = Path.Combine(world2641, @"dimensions\minecraft\overworld\region\r.0.0.mca");
        WriteMcaSlots(owMca, new[] { chunkStr, chunkMixed });
        string neMca = Path.Combine(world2641, @"dimensions\minecraft\the_nether\region\r.0.0.mca");
        WriteMcaSlots(neMca, new[] { Chunk2641NetherCeiling(5141) });
        string endMca = Path.Combine(world2641, @"dimensions\minecraft\the_end\region\r.0.0.mca");
        WriteMcaSlots(endMca, new[] { ChunkUnknownFuturePalette(9999) });

        var o = Options("offline2641", false, world2641);
        Directory.CreateDirectory(Path.Combine(o.XaeroRoot, @"world-map\Source\DIM-1"));
        Directory.CreateDirectory(Path.Combine(o.XaeroRoot, @"world-map\Source\DIM1"));
        Put(Path.Combine(o.XaeroRoot, @"minimap\Source\dim%1\waypoints.txt"), "end_wp");
        o.AllowIncompleteDimensions = true;

        var v = Service.Validate(o);
        Check(!v.HasErrors && v.OfflineGeneratableDimensions.Count == 2 &&
            v.OfflineGeneratableDimensions.Any(d => d.DimensionName == "null" && !d.HasCeiling) &&
            v.OfflineGeneratableDimensions.Any(d => d.DimensionName == "DIM-1" && d.HasCeiling) &&
            v.IncompleteDimensions.Contains("DIM1") &&
            v.Warnings.Any(w => w.Contains("DIM1") && w.Contains("解码失败")), "26.4.1 validate");

        var res = Execute(o);
        Check(res.OfflineGeneratedZipCount == 2 && res.Partial && res.SkippedDimensions.Contains("DIM1"), "26.4.1 execute");

        string owZip = Path.Combine(res.OutputXaeroRoot, "world-map", res.TargetSaveName, @"null\mw$123\0_0.zip");
        var owVr = XaeroRegionVerifier.VerifyZip(owZip);
        Check(owVr.IsValid && owVr.Level == RegionVerificationLevel.FullDecode &&
            owVr.RawVersion == XaeroRegionWriter.V8FormatVersion && owVr.LoadedTileCount == 2 &&
            owVr.OverlayCount > 0 && owVr.BiomesSeen.Contains("minecraft:plains"), "26.4.1 overworld v8.8");

        string neZip = Path.Combine(res.OutputXaeroRoot, "world-map", res.TargetSaveName, @"DIM-1\mw$123\0_0.zip");
        var neVr = XaeroRegionVerifier.VerifyZip(neZip);
        Check(neVr.IsValid && neVr.Level == RegionVerificationLevel.FullDecode &&
            neVr.RawVersion == XaeroRegionWriter.V8FormatVersion && neVr.LoadedTileCount == 1 &&
            neVr.MinHeight == 64 && neVr.MaxHeight == 64 &&
            neVr.BiomesSeen.Contains("minecraft:basalt_deltas"), "26.4.1 nether ceiling v8.8");

        Check(File.ReadAllText(Path.Combine(res.OutputXaeroRoot, "minimap", res.TargetMinimapSaveName, @"dim%1\mw$123_1.txt")) == "end_wp",
            "26.4.1 failed dim waypoints kept");
    }

    private static void WriteMcaSlots(string path, byte[][] chunks)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (var s = File.Create(path))
        {
            int nextSector = 2;
            byte[] header = new byte[4096];
            for (int i = 0; i < chunks.Length; i++)
            {
                int sectors = (chunks[i].Length + 5 + 4095) / 4096;
                int off = i * 4;
                header[off] = (byte)(nextSector >> 16);
                header[off + 1] = (byte)(nextSector >> 8);
                header[off + 2] = (byte)nextSector;
                header[off + 3] = (byte)sectors;
                s.Position = nextSector * 4096L;
                Int(s, chunks[i].Length + 1);
                s.WriteByte(3);
                s.Write(chunks[i], 0, chunks[i].Length);
                nextSector += sectors;
            }
            s.Position = 0;
            s.Write(header, 0, header.Length);
            s.SetLength(nextSector * 4096L);
        }
    }

    private static byte[] Chunk2641StringPalette(int dv, string statusKey, string statusVal, int secY, string[] palette, string biome)
    {
        using (var s = new MemoryStream())
        {
            Tag(s, 10, ""); Tag(s, 3, "DataVersion"); Int(s, dv);
            Tag(s, 3, "xPos"); Int(s, 0); Tag(s, 3, "zPos"); Int(s, 0); Tag(s, 3, "yPos"); Int(s, -4);
            Tag(s, 8, statusKey); Str(s, statusVal);
            Tag(s, 9, "sections"); s.WriteByte(10); Int(s, 1);
            Tag(s, 1, "Y"); s.WriteByte((byte)(sbyte)secY);
            Tag(s, 10, "block_states");
            Tag(s, 9, "palette"); s.WriteByte(8); Int(s, palette.Length);
            foreach (string b in palette) Str(s, b);
            ulong[] words = new ulong[256];
            for (int i = 0; i < 4096; i++)
            {
                int val = i < 256 ? 1 : i < 512 ? 2 : 0;
                words[i / 16] |= (ulong)val << ((i % 16) * 4);
            }
            Tag(s, 12, "data"); Int(s, words.Length);
            foreach (ulong w in words) { Int(s, (int)(w >> 32)); Int(s, (int)w); }
            s.WriteByte(0);
            Tag(s, 10, "biomes");
            Tag(s, 9, "palette"); s.WriteByte(8); Int(s, 1); Str(s, biome);
            s.WriteByte(0);
            s.WriteByte(0); s.WriteByte(0);
            return s.ToArray();
        }
    }

    private static byte[] Chunk2641MixedPalette(int dv, bool useRetrogen)
    {
        using (var s = new MemoryStream())
        {
            Tag(s, 10, ""); Tag(s, 3, "DataVersion"); Int(s, dv);
            Tag(s, 3, "xPos"); Int(s, 1); Tag(s, 3, "zPos"); Int(s, 0); Tag(s, 3, "yPos"); Int(s, -4);
            if (useRetrogen)
            {
                Tag(s, 10, "retrogen"); Tag(s, 8, "target_status"); Str(s, "minecraft:full"); s.WriteByte(0);
                Tag(s, 8, "status"); Str(s, "minecraft:empty");
            }
            else
            {
                Tag(s, 8, "status"); Str(s, "minecraft:full");
            }
            Tag(s, 9, "sections"); s.WriteByte(10); Int(s, 1);
            Tag(s, 1, "Y"); s.WriteByte(4);
            Tag(s, 10, "block_states");
            Tag(s, 9, "palette"); s.WriteByte(10); Int(s, 5);
            // 0: heterogeneous "" air
            Tag(s, 8, ""); Str(s, "minecraft:air"); s.WriteByte(0);
            // 1: heterogeneous "" grass_block
            Tag(s, 8, ""); Str(s, "minecraft:grass_block"); s.WriteByte(0);
            // 2: id + properties snowy grass_block
            Tag(s, 8, "id"); Str(s, "minecraft:grass_block");
            Tag(s, 10, "properties"); Tag(s, 8, "snowy"); Str(s, "true"); s.WriteByte(0); s.WriteByte(0);
            // 3: id + properties waterlogged oak_stairs
            Tag(s, 8, "id"); Str(s, "minecraft:oak_stairs");
            Tag(s, 10, "properties"); Tag(s, 8, "waterlogged"); Str(s, "true");
            Tag(s, 8, "facing"); Str(s, "north"); s.WriteByte(0); s.WriteByte(0);
            // 4: id + properties oak_leaves
            Tag(s, 8, "id"); Str(s, "minecraft:oak_leaves");
            Tag(s, 10, "properties"); Tag(s, 8, "persistent"); Str(s, "true"); s.WriteByte(0); s.WriteByte(0);

            ulong[] words = new ulong[256];
            for (int y = 0; y < 16; y++)
            {
                for (int z = 0; z < 16; z++)
                {
                    for (int x = 0; x < 16; x++)
                    {
                        int val = 0;
                        if (x == 0 && z == 0 && y == 1) val = 3;      // waterlogged stairs
                        else if (x == 0 && z == 0 && y == 2) val = 4; // oak_leaves overlay above stairs
                        else if (x == 1 && z == 0 && y == 1) val = 2; // snowy grass_block
                        else if (y == 0) val = 1;                     // default grass_block
                        int idx = (y << 8) | (z << 4) | x;
                        words[idx / 16] |= (ulong)val << ((idx % 16) * 4);
                    }
                }
            }
            Tag(s, 12, "data"); Int(s, words.Length);
            foreach (ulong w in words) { Int(s, (int)(w >> 32)); Int(s, (int)w); }
            s.WriteByte(0);
            Tag(s, 10, "biomes");
            Tag(s, 9, "palette"); s.WriteByte(8); Int(s, 1); Str(s, "minecraft:plains");
            s.WriteByte(0);
            s.WriteByte(0); s.WriteByte(0);
            return s.ToArray();
        }
    }

    private static byte[] Chunk2641StatusPrecedence(string bzrStatus, string retroStatus)
    {
        using (var s = new MemoryStream())
        {
            Tag(s, 10, ""); Tag(s, 3, "DataVersion"); Int(s, 5141);
            Tag(s, 10, "below_zero_retrogen"); Tag(s, 8, "target_status"); Str(s, bzrStatus); s.WriteByte(0);
            Tag(s, 10, "retrogen"); Tag(s, 8, "target_status"); Str(s, retroStatus); s.WriteByte(0);
            Tag(s, 8, "status"); Str(s, "minecraft:empty");
            Tag(s, 9, "sections"); s.WriteByte(10); Int(s, 1);
            Tag(s, 1, "Y"); s.WriteByte(4);
            Tag(s, 10, "block_states");
            Tag(s, 9, "palette"); s.WriteByte(8); Int(s, 1); Str(s, "minecraft:stone");
            s.WriteByte(0); s.WriteByte(0); s.WriteByte(0);
            return s.ToArray();
        }
    }

    private static byte[] Chunk2641NetherCeiling(int dv)
    {
        using (var s = new MemoryStream())
        {
            Tag(s, 10, ""); Tag(s, 3, "DataVersion"); Int(s, dv);
            Tag(s, 3, "xPos"); Int(s, 0); Tag(s, 3, "zPos"); Int(s, 0); Tag(s, 3, "yPos"); Int(s, 0);
            Tag(s, 8, "status"); Str(s, "minecraft:full");
            Tag(s, 9, "sections"); s.WriteByte(10); Int(s, 2);

            // Section 7 (Y=112..127): bedrock ceiling at ly=15, air below
            Tag(s, 1, "Y"); s.WriteByte(7);
            Tag(s, 10, "block_states");
            Tag(s, 9, "palette"); s.WriteByte(8); Int(s, 2); Str(s, "minecraft:air"); Str(s, "minecraft:bedrock");
            ulong[] roof = new ulong[256];
            for (int i = 15 * 256; i < 4096; i++) roof[i / 16] |= 1UL << ((i % 16) * 4);
            Tag(s, 12, "data"); Int(s, roof.Length);
            foreach (ulong w in roof) { Int(s, (int)(w >> 32)); Int(s, (int)w); }
            s.WriteByte(0);
            Tag(s, 10, "biomes"); Tag(s, 9, "palette"); s.WriteByte(8); Int(s, 1); Str(s, "minecraft:basalt_deltas"); s.WriteByte(0);
            s.WriteByte(0);

            // Section 4 (Y=64..79): basalt floor at ly=0, air above
            Tag(s, 1, "Y"); s.WriteByte(4);
            Tag(s, 10, "block_states");
            Tag(s, 9, "palette"); s.WriteByte(8); Int(s, 2); Str(s, "minecraft:air"); Str(s, "minecraft:basalt");
            ulong[] floor = new ulong[256];
            for (int i = 0; i < 256; i++) floor[i / 16] |= 1UL << ((i % 16) * 4);
            Tag(s, 12, "data"); Int(s, floor.Length);
            foreach (ulong w in floor) { Int(s, (int)(w >> 32)); Int(s, (int)w); }
            s.WriteByte(0);
            Tag(s, 10, "biomes"); Tag(s, 9, "palette"); s.WriteByte(8); Int(s, 1); Str(s, "minecraft:basalt_deltas"); s.WriteByte(0);
            s.WriteByte(0);

            s.WriteByte(0);
            return s.ToArray();
        }
    }

    private static byte[] ChunkUnknownFuturePalette(int dv)
    {
        using (var s = new MemoryStream())
        {
            Tag(s, 10, ""); Tag(s, 3, "DataVersion"); Int(s, dv);
            Tag(s, 8, "status"); Str(s, "minecraft:full");
            Tag(s, 9, "sections"); s.WriteByte(10); Int(s, 1);
            Tag(s, 1, "Y"); s.WriteByte(4);
            Tag(s, 10, "block_states");
            Tag(s, 9, "palette"); s.WriteByte(10); Int(s, 1);
            Tag(s, 8, "future_block_key"); Str(s, "minecraft:stone"); s.WriteByte(0);
            s.WriteByte(0); s.WriteByte(0); s.WriteByte(0);
            return s.ToArray();
        }
    }

    private static byte[] Chunk262Classic(int dv)
    {
        using (var s = new MemoryStream())
        {
            Tag(s, 10, ""); Tag(s, 3, "DataVersion"); Int(s, dv);
            Tag(s, 3, "xPos"); Int(s, 0); Tag(s, 3, "zPos"); Int(s, 0); Tag(s, 3, "yPos"); Int(s, -4);
            Tag(s, 8, "Status"); Str(s, "minecraft:full");
            Tag(s, 9, "sections"); s.WriteByte(10); Int(s, 1);
            Tag(s, 1, "Y"); s.WriteByte(4);
            Tag(s, 10, "block_states");
            Tag(s, 9, "palette"); s.WriteByte(10); Int(s, 2);
            Tag(s, 8, "Name"); Str(s, "minecraft:air"); s.WriteByte(0);
            Tag(s, 8, "Name"); Str(s, "minecraft:stone"); s.WriteByte(0);
            ulong[] words = new ulong[256];
            for (int i = 0; i < 256; i++) words[i / 16] |= 1UL << ((i % 16) * 4);
            Tag(s, 12, "data"); Int(s, words.Length);
            foreach (ulong w in words) { Int(s, (int)(w >> 32)); Int(s, (int)w); }
            s.WriteByte(0);
            Tag(s, 10, "biomes"); Tag(s, 9, "palette"); s.WriteByte(8); Int(s, 1); Str(s, "minecraft:plains"); s.WriteByte(0);
            s.WriteByte(0); s.WriteByte(0);
            return s.ToArray();
        }
    }

    private static void Int(Stream s, int value)
    {
        s.WriteByte((byte)(value >> 24)); s.WriteByte((byte)(value >> 16));
        s.WriteByte((byte)(value >> 8)); s.WriteByte((byte)value);
    }

    private static void Str(Stream s, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        s.WriteByte((byte)(bytes.Length >> 8)); s.WriteByte((byte)bytes.Length);
        s.Write(bytes, 0, bytes.Length);
    }

    private static void Tag(Stream s, byte type, string name) { s.WriteByte(type); Str(s, name); }

    // Use independent bit-by-bit placement. Entry 12 (value 16) needs bit 64 in the spanning layout.
    private static byte[] Chunk(int version, bool spanning, int bits)
    {
        using (var s = new MemoryStream())
        {
            Tag(s, 10, ""); Tag(s, 3, "DataVersion"); Int(s, version);
            Tag(s, 10, "Level");
            Tag(s, 3, "xPos"); Int(s, bits == 5 ? -3 : 0);
            Tag(s, 3, "zPos"); Int(s, bits == 5 ? 7 : 0);
            if (bits != 0)
            {
                Tag(s, 8, "Status"); Str(s, "full");
                int n = bits == 5 ? 256 : 1024;
                Tag(s, 11, "Biomes"); Int(s, n);
                for (int i = 0; i < n; i++) Int(s, bits == 4 ? 1 : i == 114 ? 4 : 999);
            }
            Tag(s, 9, "Sections"); s.WriteByte(10); Int(s, 1);
            Tag(s, 1, "Y"); s.WriteByte(4);
            if (bits == 0)
            {
                Tag(s, 7, "Blocks"); Int(s, 4096); s.Write(new byte[4096], 0, 4096);
                Tag(s, 7, "Data"); Int(s, 2048); s.Write(new byte[2048], 0, 2048);
            }
            else
            {
                int count = bits == 5 ? 17 : 3;
                Tag(s, 9, "Palette"); s.WriteByte(10); Int(s, count);
                for (int i = 0; i < count; i++)
                {
                    Tag(s, 8, "Name");
                    Str(s, i == 0 ? "minecraft:air" : i == 1 ? "minecraft:grass_block" : i == 2 ? "minecraft:stone" : "test:block" + i);
                    if (i == 16)
                    {
                        Tag(s, 10, "Properties"); Tag(s, 8, "waterlogged"); Str(s, "true"); s.WriteByte(0);
                    }
                    s.WriteByte(0);
                }
                ulong[] words = new ulong[bits == 4 ? 256 : spanning ? 320 : 342];
                int offset = 0;
                for (int i = 0; i < 4096; i++)
                {
                    if (!spanning && offset % 64 + bits > 64) offset += 64 - offset % 64;
                    int value = bits == 5 ? (i + 4) % 17 : i < 256 ? 2 : i < 512 ? 1 : 0;
                    for (int b = 0; b < bits; b++, offset++)
                        if ((value & (1 << b)) != 0) words[offset / 64] |= 1UL << (offset % 64);
                }
                Tag(s, 12, "BlockStates"); Int(s, words.Length);
                foreach (ulong word in words) { Int(s, (int)(word >> 32)); Int(s, (int)word); }
                Tag(s, 7, "BlockLight"); Int(s, 2048); s.Write(new byte[2048], 0, 2048);
                Tag(s, 7, "SkyLight"); Int(s, 2048); s.Write(Enumerable.Repeat((byte)255, 2048).ToArray(), 0, 2048);
            }
            s.WriteByte(0); s.WriteByte(0); s.WriteByte(0);
            return s.ToArray();
        }
    }

    private static void Standalone()
    {
        for (int i = 0; i < 3; i++)
            Phase1RegressionTests.Zip(Path.Combine(regions, i + "_0.zip"), Phase1RegressionTests.Tile((byte)(7 + i)));
        foreach (string name in new[] { "1165", "1122", "262" })
        {
            string world = World(name);
            int dv = name == "1165" ? 2586 : name == "262" ? 4903 : 1343;
            Directory.CreateDirectory(world);
            using (var s = File.Create(Path.Combine(world, "level.dat")))
            {
                Tag(s, 10, ""); Tag(s, 10, "Data"); Tag(s, 3, "DataVersion"); Int(s, dv);
                if (dv == 2586) { Tag(s, 10, "WorldGenSettings"); Settings(s); s.WriteByte(0); }
                s.WriteByte(0); s.WriteByte(0);
            }
            if (name == "262")
            {
                string dir = Directory.CreateDirectory(Path.Combine(world, @"data\minecraft")).FullName;
                using (var s = File.Create(Path.Combine(dir, "world_gen_settings.dat")))
                {
                    Tag(s, 10, ""); Tag(s, 3, "DataVersion"); Int(s, dv);
                    Tag(s, 10, "data"); Settings(s); s.WriteByte(0); s.WriteByte(0);
                }
                WriteMcaSlots(Path.Combine(world, @"dimensions\minecraft\overworld\region\r.0.0.mca"),
                    new[] { Chunk262Classic(dv) });
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Region(name)));
            using (var s = File.Create(Region(name)))
            {
                byte[] bytes = Chunk(dv, false, name == "1165" ? 4 : 0);
                int sectors = (bytes.Length + 4100) / 4096;
                Int(s, 512 + sectors);
                s.Position = 8192;
                Int(s, bytes.Length + 1); s.WriteByte(3); s.Write(bytes, 0, bytes.Length);
                s.SetLength((2 + sectors) * 4096);
            }
        }
    }

    private static void Settings(Stream s)
    {
        Tag(s, 10, "dimensions");
        foreach (string id in new[] { "minecraft:overworld", "minecraft:the_nether", "minecraft:the_end" })
        {
            Tag(s, 10, id); Tag(s, 8, "type"); Str(s, id); s.WriteByte(0);
        }
        Tag(s, 10, "testmod:cavern"); Tag(s, 10, "type"); Tag(s, 1, "has_ceiling"); s.WriteByte(1);
        s.WriteByte(0); s.WriteByte(0); s.WriteByte(0);
    }
}
