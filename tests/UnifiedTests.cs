using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using MCHostSwitcher.Core;

internal static class UnifiedTests
{
    private static int passed;
    private static int failed;

    public static int Main()
    {
        Run("Signed int world ID accepts negative and rejects invalid values", TestSignedIntegerWorldId);
        Run("GetMinimapDimensionName strictly matches DIM + optional minus + digits", TestGetMinimapDimensionName);
        Run("FormatXaeroServerSuffix matches Xaero MapProcessor port and IPv6 rules", TestFormatXaeroServerSuffix);
        Run("HostToGuest generates pairwise connection lines in world-map and minimap", TestHostToGuestConnections);
        Run("HostToGuest decouples missing cm$converted from minimap waypoints", TestDecoupledIncompleteDimensions);
        Run("HostToGuest blocks when ALL world-map dimensions lack cm$converted", TestAllDimensionsIncompleteBlocked);
        Run("HostToGuest cleans minimap config and preserves dimension types", TestMinimapConfigCleaning);
        Run("GuestToHost matches exact mw$<id>_*.txt and backs up residuals", TestGuestToHostExactMatchAndResiduals);
        Run("GuestToHost removes residual connection lines in both configs", TestGuestToHostRemovesConnections);
        Run("Tolerant missing minimap root allows world-map conversion", TestMissingMinimapRootTolerant);
        Run("ReplaceExistingTarget backs up existing Multiplayer target and restores cleanly", TestReplaceExistingTargetAndRestore);
        Run("Failed conversion rolls back replaced target and incomplete dims", TestFailedConversionRollback);
        Run("Legacy MC 1.15- UUIDMost/UUIDLeast and int Dimension parsed accurately", TestLegacyUuidAndIntDimension);
        Run("Duplicate-name multi-UUID profiles parsed and searchable", TestDuplicateNameMultiUuidSearch);
        Run("Host replace skips sync on hash match and supports optional backup+sync on mismatch", TestHostReplaceAndOldHostSync);
        Run("WorkspaceLocator resolves upward from saves/<world> and xaero", TestWorkspaceLocator);
        Run("Restored backups are marked and excluded from ListRecentBackups", TestBackupSortAndRestoredFiltering);
        Run("Restore refuses when source minimap directory already exists", TestRestoreMinimapConflictCheck);
        Run("DimensionRegionLocator maps vanilla and nested mod dimension folders", TestDimensionRegionLocator);
        Run("AnvilRegionReader decodes GZip, Zlib, Uncompressed, 4/5-bit, single-entry, negative Y, and skips corrupt chunks", TestAnvilReaderFormatsAndFaultTolerance);
        Run("ChunkSurfaceScanner handles open-sky overlays and ceiling penetration", TestChunkSurfaceScannerOpenAndCeiling);
        Run("XaeroRegionWriter + XaeroRegionVerifier round-trip and reject tampered bytes", TestXaeroRegionWriterAndVerifierRoundTripAndTamper);
        Run("Hybrid pipeline preserves native, generates offline dims, supports cancel rollback and restore", TestHybridPipelineCancelAndRestore);
        Run("TryReadWorldIdFromSave parses positive/negative IDs and rejects missing/corrupt files", TestTryReadWorldIdFromSave);
        Run("ServerAddress auto-sanitization and xaeromap.txt auto-ID/mismatch warning", TestServerAddressSanitizationAndXaeroMapId);
        Run("HostToGuest CopyPreserveSource keeps source SHA-256 untouched and restores replaced target", TestHostToGuestCopyModePreserveSourceAndRestore);
        Run("HostToGuest CopyPreserveSource with CustomExportXaeroRoot leaves original xaeroRoot untouched", TestHostToGuestCopyCustomExport);
        Run("GuestToHost CopyPreserveSource cleans config/residuals and keeps source untouched", TestGuestToHostCopyModePreserveSource);
        Run("CopyPreserveSource cancel and failure rollback leave zero residue and untouched source", TestCopyModeCancelAndFailureRollback);
        Run("GuestToGuest same-ID, changed-ID (mw$/waypoints/configs), Copy, InPlace, and Restore", TestGuestToGuestSameIdAndChangedIdAndRestore);
        Run("IncludeMinimapWaypoints=false leaves minimap untouched; FilterDeathWaypoints removes only type 1/2", TestMinimapIncludeFalseAndFilterDeathWaypoints);
        Run("CustomExportXaeroRoot writes standard xaero/ + 使用说明.txt and avoids xaero/xaero nesting", TestCustomExportStandardXaeroHierarchyNoNesting);
        Run("SelectedOfflineDimensions generates only subset and >500 .mca triggers warning", TestSelectedOfflineDimensionsAndLargeVolumeWarning);
        Run("HostSyncOnly writes playerdata with SHA-256, populates OldHostPlayerDataSummary, and restores cleanly", TestHostSyncOnlyAndOldHostPlayerDataSummary);
        Run("DeleteBackupDirectory rejects backup root, parent, traversal, and external paths", TestBackupSafeDeleteRejectsExternalPaths);

        Console.WriteLine();
        Console.WriteLine("Unit Tests -> Passed: " + passed + ", Failed: " + failed);
        return failed == 0 ? 0 : 1;
    }

    private static void TestSignedIntegerWorldId()
    {
        AssertTrue(XaeroConversionService.IsSignedInteger("0"), "0 should be valid");
        AssertTrue(XaeroConversionService.IsSignedInteger("123456789"), "positive int should be valid");
        AssertTrue(XaeroConversionService.IsSignedInteger("-123456789"), "negative int should be valid");
        AssertTrue(XaeroConversionService.IsSignedInteger(int.MinValue.ToString()), "int.MinValue should be valid");
        AssertTrue(XaeroConversionService.IsSignedInteger(int.MaxValue.ToString()), "int.MaxValue should be valid");

        AssertTrue(!XaeroConversionService.IsSignedInteger(""), "empty should fail");
        AssertTrue(!XaeroConversionService.IsSignedInteger("-"), "bare minus should fail");
        AssertTrue(!XaeroConversionService.IsSignedInteger("+123"), "leading plus should fail");
        AssertTrue(!XaeroConversionService.IsSignedInteger("999999999999"), "overflow should fail");
        AssertTrue(!XaeroConversionService.IsSignedInteger("-999999999999"), "underflow should fail");
        AssertTrue(!XaeroConversionService.IsSignedInteger("12a"), "non-digit should fail");
        AssertTrue(!XaeroConversionService.IsSignedInteger("12 34"), "space should fail");
    }

    private static void TestGetMinimapDimensionName()
    {
        AssertEqual("dim%0", XaeroConversionService.GetMinimapDimensionName("null"), "overworld");
        AssertEqual("dim%-1", XaeroConversionService.GetMinimapDimensionName("DIM-1"), "nether");
        AssertEqual("dim%1", XaeroConversionService.GetMinimapDimensionName("DIM1"), "end");
        AssertEqual("dim%42", XaeroConversionService.GetMinimapDimensionName("dim42"), "positive DIM");
        AssertEqual("dim%-99", XaeroConversionService.GetMinimapDimensionName("DIM-99"), "negative DIM");
        AssertEqual("dim%dimdoors$pocket", XaeroConversionService.GetMinimapDimensionName("dimdoors$pocket"),
            "dimdoors$ must NOT be truncated");
        AssertEqual("dim%custommod_dimension$realm_worlds%inferno_cavern",
            XaeroConversionService.GetMinimapDimensionName("custommod_dimension$realm_worlds%inferno_cavern"),
            "nested mod dim preserved");
    }

    private static void TestFormatXaeroServerSuffix()
    {
        AssertEqual("192.0.2.10", XaeroTemplateScanner.FormatXaeroServerSuffix("192.0.2.10:25565"), "ipv4 with port");
        AssertEqual("play.example.com", XaeroTemplateScanner.FormatXaeroServerSuffix("play.example.com."), "trailing dot stripped");
        AssertEqual("2001.db8..1", XaeroTemplateScanner.FormatXaeroServerSuffix("[2001:db8::1]:25565"), "ipv6 v5 brackets stripped and colons to dots");
        AssertEqual("2001.db8,,", XaeroTemplateScanner.FormatXaeroServerSuffix("[2001:db8::]:25565"), "ipv6 v5 trailing :: dots to commas");
        AssertEqual("2001\u00A7db8\u00A7\u00A71", XaeroTemplateScanner.FormatXaeroServerSuffix("2001\u00A7db8\u00A7\u00A71"), "pasted legacy section-sign suffix preserved");
        AssertEqual("mc.local", XaeroTemplateScanner.FormatXaeroServerSuffix(" mc.local:25575 "), "trimmed host:port");
    }

    private static void TestHostToGuestConnections()
    {
        string root = CreateTempXaeroRoot();
        try
        {
            string save = "HostWorld";
            string wm = Path.Combine(root, "world-map", save);
            CreateFile(Path.Combine(wm, "server_config.txt"), "ignoreHeightmaps:false\r\nteleportAllowed:true\r\n");
            CreateCompleteWmDim(wm, "null", "minecraft:overworld");
            CreateCompleteWmDim(wm, "DIM-1", "minecraft:the_nether");
            CreateCompleteWmDim(wm, "custommod_dimension$realm_worlds%inferno_cavern", "minecraft:the_nether");

            string mm = Path.Combine(root, "minimap", save);
            CreateFile(Path.Combine(mm, "dim%0", "waypoints.txt"), "wp0\r\n");
            CreateFile(Path.Combine(mm, "dim%-1", "waypoints.txt"), "wp-1\r\n");
            CreateFile(Path.Combine(mm, "dim%custommod_dimension$realm_worlds%inferno_cavern", "waypoints.txt"), "wp-mod\r\n");
            CreateFile(Path.Combine(mm, "config.txt"),
                "//waypoints config options\r\n" +
                "usingMultiworldDetection:true\r\n" +
                "ignoreServerLevelId:true\r\n" +
                "defaultMultiworldId:mw0,1,0\r\n" +
                "\r\n" +
                "//other config options\r\n" +
                "ignoreHeightmaps:false\r\n" +
                "\r\n" +
                "//dimension types (DO NOT EDIT)\r\n" +
                "dimensionType:minecraft$the_nether:minecraft$the_nether\r\n" +
                "//server waypoints\r\n");

            ConversionOptions opts = new ConversionOptions();
            opts.XaeroRoot = root;
            opts.SaveName = save;
            opts.Direction = ConversionDirection.HostToGuest;
            opts.WorldId = "-987654";
            opts.ServerAddress = "10.0.0.9";

            ConversionResult res = new XaeroConversionService().Execute(opts, null);
            AssertTrue(res.Success, "HostToGuest with negative ID should succeed");

            string wmCfg = File.ReadAllText(Path.Combine(root, "world-map", "Multiplayer_10.0.0.9", "server_config.txt"));
            AssertTrue(wmCfg.StartsWith("multiworldType:0\r\nignoreServerLevelId:false\r\n", StringComparison.Ordinal),
                "wm header must be set");
            AssertTrue(wmCfg.Contains("connection:DIM-1/mw$-987654:null/mw$-987654") == false,
                "must map DIM-1 and null to minecraft$ names");
            AssertTrue(wmCfg.Contains("connection:minecraft$the_nether/mw$-987654:minecraft$overworld/mw$-987654"),
                "must connect nether and overworld");
            AssertTrue(wmCfg.Contains("connection:minecraft$the_nether/mw$-987654:custommod_dimension$realm_worlds/inferno_cavern/mw$-987654"),
                "must convert % to / in world-map mod dim key");
            AssertTrue(wmCfg.Contains("connection:custommod_dimension$realm_worlds/inferno_cavern/mw$-987654:minecraft$overworld/mw$-987654"),
                "must connect overworld and mod dim");

            string mmCfg = File.ReadAllText(Path.Combine(root, "minimap", "Multiplayer_10.0.0.9", "config.txt"));
            int otherIdx = mmCfg.IndexOf("//other config options", StringComparison.Ordinal);
            int connIdx = mmCfg.IndexOf("connection:dim%-1/mw$-987654:dim%0/mw$-987654", StringComparison.Ordinal);
            int dimTypeIdx = mmCfg.IndexOf("//dimension types", StringComparison.Ordinal);
            AssertTrue(otherIdx >= 0 && connIdx > otherIdx && dimTypeIdx > connIdx,
                "minimap connection: lines must be inside //other config options before //dimension types");
            AssertTrue(mmCfg.Contains("connection:dim%-1/mw$-987654:dim%custommod_dimension$realm_worlds%inferno_cavern/mw$-987654"),
                "minimap connection must keep % and omit _1.txt");
            AssertTrue(!mmCfg.Contains("_1.txt"), "minimap connection must NOT contain _1.txt");
            AssertTrue(mmCfg.Contains("usingMultiworldDetection:false"), "must force usingMultiworldDetection:false");
            AssertTrue(mmCfg.Contains("ignoreServerLevelId:false"), "must force ignoreServerLevelId:false");
            AssertTrue(!mmCfg.Contains("defaultMultiworldId:"), "must delete defaultMultiworldId:");
            AssertTrue(mmCfg.Contains("dimensionType:minecraft$the_nether:minecraft$the_nether"), "must preserve dimension types");
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestDecoupledIncompleteDimensions()
    {
        string root = CreateTempXaeroRoot();
        try
        {
            string save = "HostWorld";
            string wm = Path.Combine(root, "world-map", save);
            CreateFile(Path.Combine(wm, "server_config.txt"), "ignoreHeightmaps:false\r\n");
            CreateCompleteWmDim(wm, "null", "minecraft:overworld");
            // 缺 cm$converted 且故意不给 dimension_config.txt，验证校验跳过 IncompleteDimensions
            Directory.CreateDirectory(Path.Combine(wm, "DIM1"));
            Directory.CreateDirectory(Path.Combine(wm, "DIM1", "cache"));

            string mm = Path.Combine(root, "minimap", save);
            CreateFile(Path.Combine(mm, "dim%0", "waypoints.txt"), "wp-ow\r\n");
            CreateFile(Path.Combine(mm, "dim%1", "waypoints.txt"), "wp-end\r\n");
            CreateFile(Path.Combine(mm, "config.txt"),
                "//other config options\r\nignoreHeightmaps:false\r\n\r\n//dimension types\r\n//server waypoints\r\n");

            ConversionOptions opts = new ConversionOptions();
            opts.XaeroRoot = root;
            opts.SaveName = save;
            opts.Direction = ConversionDirection.HostToGuest;
            opts.WorldId = "12345";
            opts.ServerAddress = "1.2.3.4";
            opts.AllowIncompleteDimensions = true;

            XaeroConversionService svc = new XaeroConversionService();
            ValidationResult v = svc.Validate(opts);
            AssertTrue(!v.HasErrors, "missing dimension_config.txt on incomplete dim must NOT error");
            AssertTrue(v.IncompleteDimensions.Contains("DIM1"), "DIM1 should be marked incomplete");
            AssertTrue(v.MinimapWaypointDimensions.Contains("dim%1"), "minimap dim%1 waypoint must still be included");

            ConversionResult res = svc.Execute(opts, null);
            AssertTrue(res.Success, "conversion should succeed");
            AssertTrue(!Directory.Exists(Path.Combine(root, "world-map", "Multiplayer_1.2.3.4", "DIM1")),
                "incomplete world-map DIM1 must be skipped/backed up");
            AssertTrue(Directory.Exists(Path.Combine(res.BackupPath, "world-map", save, "DIM1")),
                "incomplete world-map DIM1 must be in backup");
            AssertTrue(File.Exists(Path.Combine(root, "minimap", "Multiplayer_1.2.3.4", "dim%1", "mw$12345_1.txt")),
                "minimap dim%1 waypoint MUST be preserved and renamed!");
            string mmCfg = File.ReadAllText(Path.Combine(root, "minimap", "Multiplayer_1.2.3.4", "config.txt"));
            AssertTrue(mmCfg.Contains("connection:dim%0/mw$12345:dim%1/mw$12345"),
                "preserved minimap dim%1 must participate in minimap connection:");
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestAllDimensionsIncompleteBlocked()
    {
        string root = CreateTempXaeroRoot();
        try
        {
            string wm = Path.Combine(root, "world-map", "HostWorld");
            CreateFile(Path.Combine(wm, "server_config.txt"), "ignoreHeightmaps:false\r\n");
            Directory.CreateDirectory(Path.Combine(wm, "null"));
            Directory.CreateDirectory(Path.Combine(wm, "DIM-1"));

            ConversionOptions opts = new ConversionOptions();
            opts.XaeroRoot = root;
            opts.SaveName = "HostWorld";
            opts.Direction = ConversionDirection.HostToGuest;
            opts.WorldId = "12345";
            opts.ServerAddress = "1.2.3.4";

            ValidationResult v = new XaeroConversionService().Validate(opts);
            AssertTrue(v.HasErrors, "all dims missing cm$converted MUST error");
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestMinimapConfigCleaning()
    {
        string root = CreateTempXaeroRoot();
        try
        {
            string save = "HostWorld";
            string wm = Path.Combine(root, "world-map", save);
            CreateFile(Path.Combine(wm, "server_config.txt"), "ignoreHeightmaps:false\r\n");
            CreateCompleteWmDim(wm, "null", "minecraft:overworld");

            string mm = Path.Combine(root, "minimap", save);
            CreateFile(Path.Combine(mm, "dim%0", "waypoints.txt"), "wp0\r\n");
            CreateFile(Path.Combine(mm, "config.txt"),
                "//waypoints config options\r\n" +
                "usingMultiworldDetection:true\r\n" +
                "ignoreServerLevelId:true\r\n" +
                "defaultMultiworldId:mw0,1,0\r\n" +
                "connection:oldA:oldB\r\n" +
                "//dimension types (DO NOT EDIT)\r\n" +
                "dimensionType:examplemod$ancient_path:examplemod$ancient_path\r\n" +
                "//server waypoints\r\n");

            ConversionOptions opts = new ConversionOptions();
            opts.XaeroRoot = root;
            opts.SaveName = save;
            opts.Direction = ConversionDirection.HostToGuest;
            opts.WorldId = "777";
            opts.ServerAddress = "127.0.0.1";

            ConversionResult res = new XaeroConversionService().Execute(opts, null);
            AssertTrue(res.Success, "should succeed");
            string cfg = File.ReadAllText(Path.Combine(root, "minimap", "Multiplayer_127.0.0.1", "config.txt"));
            AssertTrue(cfg.Contains("usingMultiworldDetection:false"), "usingMultiworldDetection forced false");
            AssertTrue(cfg.Contains("ignoreServerLevelId:false"), "ignoreServerLevelId forced false");
            AssertTrue(!cfg.Contains("defaultMultiworldId:"), "defaultMultiworldId removed");
            AssertTrue(!cfg.Contains("connection:oldA:oldB"), "stale connection removed");
            AssertTrue(cfg.Contains("dimensionType:examplemod$ancient_path:examplemod$ancient_path"), "dimensionType kept");
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestGuestToHostExactMatchAndResiduals()
    {
        string root = CreateTempXaeroRoot();
        try
        {
            string src = "Multiplayer_10.0.0.2";
            string wm = Path.Combine(root, "world-map", src);
            CreateFile(Path.Combine(wm, "server_config.txt"),
                "multiworldType:0\r\nignoreServerLevelId:false\r\nignoreHeightmaps:false\r\nconnection:a:b\r\n");
            CreateGuestWmDim(wm, "null", "-555");

            string mm = Path.Combine(root, "minimap", src);
            CreateFile(Path.Combine(mm, "dim%0", "mw$-555_1.txt"), "real-wp\r\n");
            CreateFile(Path.Combine(mm, "dim%0", "mw$default_1.txt"), "residual-default\r\n");
            CreateFile(Path.Combine(mm, "dim%0", "mw$999_1.txt"), "residual-other\r\n");
            CreateFile(Path.Combine(mm, "config.txt"),
                "//waypoints config options\r\n" +
                "usingMultiworldDetection:false\r\n" +
                "ignoreServerLevelId:false\r\n" +
                "defaultMultiworldId:mw0,1,0\r\n" +
                "//other config options\r\n" +
                "ignoreHeightmaps:false\r\n" +
                "connection:dim%0/mw$-555:dim%-1/mw$-555\r\n");

            ConversionOptions opts = new ConversionOptions();
            opts.XaeroRoot = root;
            opts.SaveName = src;
            opts.Direction = ConversionDirection.GuestToHost;
            opts.TargetWorldName = "RestoredWorld";
            opts.OutputMode = ConversionOutputMode.CopyPreserveSource;

            XaeroConversionService svc = new XaeroConversionService();
            ValidationResult v = svc.Validate(opts);
            AssertTrue(!v.HasErrors, "residual files should warn, not error");
            AssertEqual("-555", v.DetectedWorldId, "negative detectedWorldId");
            AssertTrue(v.ResidualWaypointFiles.Count == 2, "two residual files detected");

            ConversionResult res = svc.Execute(opts, null);
            AssertTrue(res.Success, "guest to host should succeed");
            string mmTarget = Path.Combine(root, "minimap", "RestoredWorld", "dim%0");
            AssertEqual("real-wp\r\n", File.ReadAllText(Path.Combine(mmTarget, "waypoints.txt")), "exact file restored");
            AssertTrue(!File.Exists(Path.Combine(mmTarget, "mw$default_1.txt")), "residual default moved out");
            AssertTrue(!File.Exists(Path.Combine(mmTarget, "mw$999_1.txt")), "residual other moved out");
            AssertTrue(File.Exists(Path.Combine(mm, "dim%0", "mw$default_1.txt")),
                "residual retained in source");
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestGuestToHostRemovesConnections()
    {
        string root = CreateTempXaeroRoot();
        try
        {
            string src = "Multiplayer_10.0.0.3";
            string wm = Path.Combine(root, "world-map", src);
            CreateFile(Path.Combine(wm, "server_config.txt"),
                "multiworldType:0\r\nignoreServerLevelId:false\r\nignoreHeightmaps:false\r\n" +
                "connection:minecraft$overworld/mw$123:minecraft$the_nether/mw$123\r\n");
            CreateGuestWmDim(wm, "null", "123");
            CreateFile(Path.Combine(root, "minimap", src, "config.txt"),
                "//other config options\r\nignoreHeightmaps:false\r\n" +
                "connection:dim%0/mw$123:dim%-1/mw$123\r\n" +
                "//dimension types\r\ndimensionType:minecraft$overworld:minecraft$overworld\r\n");

            ConversionOptions opts = new ConversionOptions();
            opts.XaeroRoot = root;
            opts.SaveName = src;
            opts.Direction = ConversionDirection.GuestToHost;
            opts.TargetWorldName = "CleanHost";
            opts.OutputMode = ConversionOutputMode.CopyPreserveSource;

            ConversionResult res = new XaeroConversionService().Execute(opts, null);
            AssertTrue(res.Success, "should succeed");
            string wmCfg = File.ReadAllText(Path.Combine(root, "world-map", "CleanHost", "server_config.txt"));
            string mmCfg = File.ReadAllText(Path.Combine(root, "minimap", "CleanHost", "config.txt"));
            AssertTrue(!wmCfg.Contains("connection:"), "wm connection lines removed");
            AssertTrue(!mmCfg.Contains("connection:"), "mm connection lines removed");
            AssertTrue(mmCfg.Contains("dimensionType:minecraft$overworld:minecraft$overworld"), "mm dim types kept");
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestMissingMinimapRootTolerant()
    {
        string root = Path.Combine(Path.GetTempPath(), "UnifiedNoMini_" + Guid.NewGuid().ToString("N"));
        try
        {
            string wm = Path.Combine(root, "world-map", "SoloWorld");
            CreateFile(Path.Combine(wm, "server_config.txt"), "ignoreHeightmaps:false\r\n");
            CreateCompleteWmDim(wm, "null", "minecraft:overworld");

            ConversionOptions opts = new ConversionOptions();
            opts.XaeroRoot = root;
            opts.SaveName = "SoloWorld";
            opts.Direction = ConversionDirection.HostToGuest;
            opts.WorldId = "42";
            opts.ServerAddress = "9.9.9.9";

            XaeroConversionService svc = new XaeroConversionService();
            ValidationResult v = svc.Validate(opts);
            AssertTrue(!v.HasErrors && v.MinimapMissing, "missing minimap root should warn only");
            ConversionResult res = svc.Execute(opts, null);
            AssertTrue(res.Success, "world-map conversion should succeed without minimap");
            AssertTrue(Directory.Exists(Path.Combine(root, "world-map", "Multiplayer_9.9.9.9", "null", "mw$42")),
                "converted wm folder exists");
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestReplaceExistingTargetAndRestore()
    {
        string root = CreateTempXaeroRoot();
        try
        {
            string src = "HostWorld";
            string target = "Multiplayer_10.1.1.1";
            CreateFile(Path.Combine(root, "world-map", src, "server_config.txt"), "ignoreHeightmaps:false\r\n");
            CreateCompleteWmDim(Path.Combine(root, "world-map", src), "null", "minecraft:overworld");
            CreateFile(Path.Combine(root, "minimap", src, "dim%0", "waypoints.txt"), "host-wp\r\n");

            // 已存在联机空档
            CreateFile(Path.Combine(root, "world-map", target, "server_config.txt"), "empty\r\n");
            CreateGuestWmDim(Path.Combine(root, "world-map", target), "null", "8888");
            CreateFile(Path.Combine(root, "minimap", target, "dim%0", "mw$8888_1.txt"), "empty-wp\r\n");

            ConversionOptions opts = new ConversionOptions();
            opts.XaeroRoot = root;
            opts.SaveName = src;
            opts.Direction = ConversionDirection.HostToGuest;
            opts.WorldId = "8888";
            opts.ServerAddress = "10.1.1.1";
            opts.ReplaceExistingTarget = false;

            XaeroConversionService svc = new XaeroConversionService();
            AssertTrue(svc.Validate(opts).HasErrors, "existing target blocked when unchecked");

            opts.ReplaceExistingTarget = true;
            ConversionResult res = svc.Execute(opts, null);
            AssertTrue(res.Success, "replace existing target succeeds when checked");
            AssertEqual("host-wp\r\n",
                File.ReadAllText(Path.Combine(root, "minimap", target, "dim%0", "mw$8888_1.txt")),
                "target replaced with host waypoints");

            // 一键还原
            WorkspaceContext ctx = new WorkspaceContext();
            ctx.XaeroRoot = root;
            BackupRestoreService restoreSvc = new BackupRestoreService();
            List<BackupRecord> backups = restoreSvc.ListRecentBackups(ctx);
            AssertTrue(backups.Count == 1, "one backup manifest found");
            RestoreResult rr = restoreSvc.RestoreBackup(backups[0]);
            AssertTrue(rr.Success, "restore should succeed: " + rr.Message);
            AssertEqual("host-wp\r\n",
                File.ReadAllText(Path.Combine(root, "minimap", src, "dim%0", "waypoints.txt")),
                "host waypoints restored");
            AssertEqual("empty-wp\r\n",
                File.ReadAllText(Path.Combine(root, "minimap", target, "dim%0", "mw$8888_1.txt")),
                "previous empty slot restored");
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestFailedConversionRollback()
    {
        string root = CreateTempXaeroRoot();
        string cfgPath = Path.Combine(root, "world-map", "HostWorld", "server_config.txt");
        try
        {
            CreateFile(cfgPath, "ignoreHeightmaps:false\r\n");
            CreateCompleteWmDim(Path.Combine(root, "world-map", "HostWorld"), "null", "minecraft:overworld");
            Directory.CreateDirectory(Path.Combine(root, "world-map", "HostWorld", "DIM1"));
            File.SetAttributes(cfgPath, FileAttributes.ReadOnly);

            ConversionOptions opts = new ConversionOptions();
            opts.XaeroRoot = root;
            opts.SaveName = "HostWorld";
            opts.Direction = ConversionDirection.HostToGuest;
            opts.WorldId = "555";
            opts.ServerAddress = "5.5.5.5";
            opts.AllowIncompleteDimensions = true;

            ConversionResult res = new XaeroConversionService().Execute(opts, null);
            AssertTrue(!res.Success, "read-only server_config should fail");
            AssertTrue(Directory.Exists(Path.Combine(root, "world-map", "HostWorld", "null", "cm$converted")),
                "cm$converted rolled back");
            AssertTrue(Directory.Exists(Path.Combine(root, "world-map", "HostWorld", "DIM1")),
                "incomplete dim rolled back");
        }
        finally
        {
            if (File.Exists(cfgPath)) File.SetAttributes(cfgPath, FileAttributes.Normal);
            TryDelete(root);
        }
    }

    private static void TestLegacyUuidAndIntDimension()
    {
        Guid g = new Guid("11223344-5566-4788-99aa-bbccddeeff00");
        long most = unchecked((long)0x1122334455664788UL);
        long least = unchecked((long)0x99aabbccddeeff00UL);
        string computed = NbtReader.UuidFromMostLeast(most, least);
        AssertEqual(g.ToString().ToLowerInvariant(), computed, "UUIDMost/Least reconstruction");

        byte[] nbt = BuildLegacyPlayerNbt(most, least, 35, -1, 100.5, 64.0, -20.25, 3, 1976);
        int ps = NbtReader.RootPayloadStart(nbt);
        List<NbtTag> tags = NbtReader.Children(nbt, ps);
        PlayerNbtSummary summary = NbtReader.TryExtractPlayerSummary(nbt, tags);
        AssertTrue(summary.IsLegacyUuid, "should flag legacy UUID");
        AssertEqual(g.ToString().ToLowerInvariant(), summary.InnerUuid, "legacy UUID parsed");
        AssertEqual("正版/随机 (v4)", summary.UuidVersionLabel, "v4 label");
        AssertEqual("35", summary.XpLevel.ToString(), "XpLevel");
        AssertEqual("minecraft:the_nether (-1)", summary.Dimension, "int dimension -1");
        AssertTrue(summary.HasPos && Math.Abs(summary.PosX - 100.5) < 0.01, "Pos parsed");
        AssertEqual("3", summary.InventoryCount.ToString(), "Inventory count");
    }

    private static void TestDuplicateNameMultiUuidSearch()
    {
        string verRoot = Path.Combine(Path.GetTempPath(), "UnifiedNameTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            string saveDir = Path.Combine(verRoot, "saves", "WorldA");
            string pdDir = Path.Combine(saveDir, "playerdata");
            Directory.CreateDirectory(pdDir);

            string uuidV4 = "11111111-1111-4111-8111-111111111111";
            string uuidV3 = "22222222-2222-3222-8222-222222222222";
            CreateFile(Path.Combine(verRoot, "usercache.json"),
                "[{\"name\":\"Alex\",\"uuid\":\"" + uuidV4 + "\"}," +
                "{\"name\":\"Alex\",\"uuid\":\"" + uuidV3 + "\"}]");

            byte[] pV4 = BuildModernPlayerNbt(uuidV4, 116, "minecraft:overworld", 1, 2, 3, 8, 3465);
            byte[] pV3 = BuildModernPlayerNbt(uuidV3, 0, "minecraft:the_end", 10, 60, 10, 2, 3465);
            File.WriteAllBytes(Path.Combine(pdDir, uuidV4 + ".dat"), NbtReader.GzipBytes(pV4));
            File.WriteAllBytes(Path.Combine(pdDir, uuidV3 + ".dat"), NbtReader.GzipBytes(pV3));

            byte[] lvl = BuildLevelDat(pV4, 3465, false);
            File.WriteAllBytes(Path.Combine(saveDir, "level.dat"), NbtReader.GzipBytes(lvl));

            WorkspaceContext ctx = WorkspaceLocator.Resolve(verRoot);
            HostReplaceService svc = new HostReplaceService();
            WorldHostSnapshot snap = svc.InspectWorld(saveDir, ctx);
            AssertTrue(snap.Errors.Count == 0, "inspect succeeded");
            AssertEqual("Alex", snap.HostName, "host name resolved");
            AssertEqual("2", snap.Players.Count.ToString(), "both duplicate-name accounts loaded");
            AssertEqual("2", svc.SearchPlayers(snap.Players, "Alex").Count.ToString(), "search by name");
            AssertEqual("1", svc.SearchPlayers(snap.Players, "离线").Count.ToString(), "search by offline");
            AssertEqual("1", svc.SearchPlayers(snap.Players, "v4").Count.ToString(), "search by v4");
        }
        finally
        {
            TryDelete(verRoot);
        }
    }

    private static void TestHostReplaceAndOldHostSync()
    {
        string verRoot = Path.Combine(Path.GetTempPath(), "UnifiedHostReplace_" + Guid.NewGuid().ToString("N"));
        try
        {
            string saveDir = Path.Combine(verRoot, "saves", "WorldSync");
            string pdDir = Path.Combine(saveDir, "playerdata");
            Directory.CreateDirectory(pdDir);

            string hostUuid = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa";
            string guestUuid = "bbbbbbbb-bbbb-3bbb-8bbb-bbbbbbbbbbbb";

            byte[] hostLevelPlayer = BuildModernPlayerNbt(hostUuid, 99, "minecraft:overworld", 5, 70, 5, 10, 3465);
            byte[] hostOldPd = BuildModernPlayerNbt(hostUuid, 12, "minecraft:overworld", 0, 64, 0, 1, 3465);
            byte[] guestPd = BuildModernPlayerNbt(guestUuid, 50, "minecraft:the_nether", 20, 50, -10, 5, 3465);

            string hostPdPath = Path.Combine(pdDir, hostUuid + ".dat");
            string guestPdPath = Path.Combine(pdDir, guestUuid + ".dat");
            File.WriteAllBytes(hostPdPath, NbtReader.GzipBytes(hostOldPd));
            File.WriteAllBytes(guestPdPath, NbtReader.GzipBytes(guestPd));
            // 带 8 字节尾部长度测试 trailer 重写
            File.WriteAllBytes(Path.Combine(saveDir, "level.dat"), NbtReader.GzipBytes(BuildLevelDat(hostLevelPlayer, 3465, true)));

            WorkspaceContext ctx = WorkspaceLocator.Resolve(verRoot);
            HostReplaceService svc = new HostReplaceService();
            WorldHostSnapshot snap = svc.InspectWorld(saveDir, ctx);
            AssertTrue(snap.NeedsOldHostSyncPrompt, "mismatch must trigger sync prompt");

            HostReplaceOptions opts = new HostReplaceOptions();
            opts.WorldDir = saveDir;
            opts.TargetPlayerFilePath = guestPdPath;
            opts.SyncOldHostToPlayerData = true;
            opts.Workspace = ctx;

            HostReplaceResult res = svc.ExecuteReplace(opts);
            AssertTrue(res.Success && res.Verified, "host replace verified");
            AssertTrue(res.OldHostSyncPerformed, "old host synced to playerdata");
            AssertTrue(!string.IsNullOrEmpty(res.OldHostPlayerDataBackupPath) && File.Exists(res.OldHostPlayerDataBackupPath),
                "old host playerdata backed up");

            // 验证旧房主 playerdata 已更新为 Lv.99
            bool gz;
            byte[] updatedHostPd = NbtReader.ReadNbtFile(hostPdPath, out gz);
            PlayerNbtSummary updatedHostSum = NbtReader.TryExtractPlayerSummary(
                updatedHostPd, NbtReader.Children(updatedHostPd, NbtReader.RootPayloadStart(updatedHostPd)));
            AssertEqual("99", updatedHostSum.XpLevel.ToString(), "old host playerdata updated to Lv.99");

            // 再次检查新房主：应该哈希一致，静默跳过提示
            WorldHostSnapshot after = svc.InspectWorld(saveDir, ctx);
            AssertEqual(guestUuid, after.HostUuid, "new host UUID switched");
            AssertTrue(after.OldHostSyncStatus == OldHostSyncStatus.Matches, "new host hash matches playerdata");
            AssertTrue(!after.NeedsOldHostSyncPrompt, "no sync prompt when hashes match");

            // 一键还原
            BackupRestoreService restoreSvc = new BackupRestoreService();
            List<BackupRecord> list = restoreSvc.ListRecentBackups(ctx);
            AssertTrue(list.Count == 1, "one host replace backup");
            RestoreResult rr = restoreSvc.RestoreBackup(list[0]);
            AssertTrue(rr.Success, "restore host replace succeeds");
            WorldHostSnapshot restored = svc.InspectWorld(saveDir, ctx);
            AssertEqual(hostUuid, restored.HostUuid, "host UUID restored");
        }
        finally
        {
            TryDelete(verRoot);
        }
    }

    private static void TestWorkspaceLocator()
    {
        string verRoot = Path.Combine(Path.GetTempPath(), "UnifiedLocate_" + Guid.NewGuid().ToString("N"));
        try
        {
            string saveDir = Path.Combine(verRoot, "saves", "MyWorld");
            string xaeroDir = Path.Combine(verRoot, "xaero");
            Directory.CreateDirectory(saveDir);
            Directory.CreateDirectory(Path.Combine(xaeroDir, "world-map"));
            CreateFile(Path.Combine(saveDir, "level.dat"), "x");

            WorkspaceContext fromRoot = WorkspaceLocator.Resolve(verRoot);
            AssertTrue(fromRoot.Mode == WorkspaceMode.FullVersionRoot, "from root");
            WorkspaceContext fromSave = WorkspaceLocator.Resolve(saveDir);
            AssertTrue(fromSave.Mode == WorkspaceMode.FullVersionRoot, "from saves/<world>");
            AssertEqual("MyWorld", fromSave.InitialSelectedSave, "initial save remembered");
            AssertEqual(Path.GetFullPath(verRoot), Path.GetFullPath(fromSave.VersionRoot), "walked up 2 levels");
            WorkspaceContext fromXaero = WorkspaceLocator.Resolve(xaeroDir);
            AssertTrue(fromXaero.Mode == WorkspaceMode.FullVersionRoot, "from xaero/");
            AssertEqual(Path.GetFullPath(verRoot), Path.GetFullPath(fromXaero.VersionRoot), "walked up 1 level");
        }
        finally
        {
            TryDelete(verRoot);
        }
    }

    private static void TestBackupSortAndRestoredFiltering()
    {
        string root = CreateTempXaeroRoot();
        try
        {
            string bRoot = Path.Combine(root, ".xaero-converter-backups");
            string h2gDir = Path.Combine(bRoot, "20200101-120000_host-to-guest");
            string g2hDir = Path.Combine(bRoot, "20200101-120000_guest-to-host");
            // 故意让同一秒内 host-to-guest 字母序靠后，但 Timestamp 毫秒更早，且已标记还原
            CreateFile(Path.Combine(h2gDir, "backup_manifest.txt"),
                "Type=XaeroHostToGuest\r\n" +
                "Timestamp=2020-01-01 12:00:00.100\r\n" +
                "XaeroRoot=" + root + "\r\n" +
                "SourceSave=HostA\r\n" +
                "TargetSave=Multiplayer_1.1.1.1\r\n" +
                "WorldId=100\r\n" +
                "HasMinimap=0\r\n" +
                "Restored=1\r\n");
            CreateFile(Path.Combine(g2hDir, "backup_manifest.txt"),
                "Type=XaeroGuestToHost\r\n" +
                "Timestamp=2020-01-01 12:00:00.450\r\n" +
                "XaeroRoot=" + root + "\r\n" +
                "SourceSave=Multiplayer_1.1.1.1\r\n" +
                "TargetSave=HostB\r\n" +
                "WorldId=100\r\n" +
                "HasMinimap=0\r\n");

            WorkspaceContext ctx = new WorkspaceContext();
            ctx.XaeroRoot = root;
            BackupRestoreService svc = new BackupRestoreService();
            List<BackupRecord> active = svc.ListRecentBackups(ctx);
            AssertEqual("1", active.Count.ToString(), "restored backup should be excluded by default");
            AssertTrue(active[0].Type == BackupRecordType.XaeroGuestToHost, "guest-to-host should be first");

            List<BackupRecord> all = svc.ListRecentBackups(ctx, true);
            AssertEqual("2", all.Count.ToString(), "includeRestored=true should return both");
            AssertTrue(all[0].Type == BackupRecordType.XaeroGuestToHost, "newer millisecond timestamp sorts first");
            AssertTrue(all[1].IsRestored, "older record keeps IsRestored=true");

            // 模拟实际执行 HostToGuest -> Restore -> GuestToHost 确认还原后不再排首位
            string src = "RealHost";
            CreateFile(Path.Combine(root, "world-map", src, "server_config.txt"), "ignoreHeightmaps:false\r\n");
            CreateCompleteWmDim(Path.Combine(root, "world-map", src), "null", "minecraft:overworld");
            CreateFile(Path.Combine(root, "minimap", src, "dim%0", "waypoints.txt"), "wp\r\n");

            ConversionOptions h2gOpts = new ConversionOptions();
            h2gOpts.XaeroRoot = root;
            h2gOpts.SaveName = src;
            h2gOpts.Direction = ConversionDirection.HostToGuest;
            h2gOpts.WorldId = "321";
            h2gOpts.ServerAddress = "2.2.2.2";
            XaeroConversionService xSvc = new XaeroConversionService();
            AssertTrue(xSvc.Execute(h2gOpts, null).Success, "real h2g ok");

            BackupRecord top = svc.ListRecentBackups(ctx)[0];
            AssertTrue(top.GetFirst("SourceSave") == src, "real h2g manifest is top");
            AssertTrue(svc.RestoreBackup(top).Success, "restore succeeds");
            AssertTrue(File.ReadAllText(top.ManifestPath).Contains("Restored=1"), "Restored=1 appended to manifest");
            List<BackupRecord> afterRestore = svc.ListRecentBackups(ctx);
            AssertTrue(afterRestore.Count == 1 && afterRestore[0].Type == BackupRecordType.XaeroGuestToHost,
                "restored backup no longer appears in active list");
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestRestoreMinimapConflictCheck()
    {
        string root = CreateTempXaeroRoot();
        try
        {
            // HostToGuest 还原时若 sourceMinimap 已存在应拦截
            Directory.CreateDirectory(Path.Combine(root, "world-map", "Multiplayer_3.3.3.3"));
            Directory.CreateDirectory(Path.Combine(root, "minimap", "HostSave"));
            string b1 = Path.Combine(root, ".xaero-converter-backups", "b1");
            CreateFile(Path.Combine(b1, "backup_manifest.txt"),
                "Type=XaeroHostToGuest\r\n" +
                "Timestamp=2020-01-01 12:01:00.000\r\n" +
                "XaeroRoot=" + root + "\r\n" +
                "SourceSave=HostSave\r\n" +
                "TargetSave=Multiplayer_3.3.3.3\r\n" +
                "WorldId=123\r\n" +
                "HasMinimap=1\r\n");

            // GuestToHost 还原时若 sourceMinimap 已存在应拦截
            Directory.CreateDirectory(Path.Combine(root, "world-map", "RestoredSave"));
            Directory.CreateDirectory(Path.Combine(root, "minimap", "Multiplayer_4.4.4.4"));
            string b2 = Path.Combine(root, ".xaero-converter-backups", "b2");
            CreateFile(Path.Combine(b2, "backup_manifest.txt"),
                "Type=XaeroGuestToHost\r\n" +
                "Timestamp=2020-01-01 12:01:00.500\r\n" +
                "XaeroRoot=" + root + "\r\n" +
                "SourceSave=Multiplayer_4.4.4.4\r\n" +
                "TargetSave=RestoredSave\r\n" +
                "WorldId=456\r\n" +
                "HasMinimap=1\r\n");

            WorkspaceContext ctx = new WorkspaceContext();
            ctx.XaeroRoot = root;
            BackupRestoreService svc = new BackupRestoreService();
            List<BackupRecord> list = svc.ListRecentBackups(ctx);
            AssertEqual("2", list.Count.ToString(), "two backups found");

            RestoreResult r2 = svc.RestoreBackup(list[0]);
            AssertTrue(!r2.Success && r2.Message.Contains("minimap"), "guest->host restore must reject existing sourceMinimap");
            RestoreResult r1 = svc.RestoreBackup(list[1]);
            AssertTrue(!r1.Success && r1.Message.Contains("minimap"), "host->guest restore must reject existing sourceMinimap");
        }
        finally
        {
            TryDelete(root);
        }
    }

    // ---- NBT synthetic builders ----
    private static byte[] BuildLevelDat(byte[] playerFileNbt, int dataVersion, bool withTrailer)
    {
        int ps = NbtReader.RootPayloadStart(playerFileNbt);
        int pe = NbtReader.Skip(playerFileNbt, ps, NbtReader.TagCompound);
        byte[] playerPayload = new byte[pe - ps];
        Buffer.BlockCopy(playerFileNbt, ps, playerPayload, 0, playerPayload.Length);

        MemoryStream ms = new MemoryStream();
        ms.WriteByte(NbtReader.TagCompound); WriteShortBE(ms, 0); // root ""
        ms.WriteByte(NbtReader.TagCompound); WriteStringBE(ms, "Data");
        WriteIntTag(ms, "DataVersion", dataVersion);
        ms.WriteByte(NbtReader.TagCompound); WriteStringBE(ms, "Player");
        ms.Write(playerPayload, 0, playerPayload.Length);
        ms.WriteByte(0); // end Data
        ms.WriteByte(0); // end root

        byte[] nbt = ms.ToArray();
        if (!withTrailer) return nbt;
        byte[] trailer = new byte[8];
        Array.Copy(BitConverter.GetBytes(nbt.Length), 0, trailer, 4, 4);
        return NbtReader.Concat(nbt, trailer);
    }

    private static byte[] BuildModernPlayerNbt(string uuid, int xp, string dim, double x, double y, double z, int invCount, int dv)
    {
        Guid g = Guid.Parse(uuid);
        byte[] gb = g.ToByteArray();
        // Convert .NET Guid LE first 3 parts back to RFC 4122 BE
        int i0 = BitConverter.ToInt32(gb, 0);
        short p1 = BitConverter.ToInt16(gb, 4);
        short p2 = BitConverter.ToInt16(gb, 6);
        int i1 = ((ushort)p1 << 16) | (ushort)p2;
        int i2 = (gb[8] << 24) | (gb[9] << 16) | (gb[10] << 8) | gb[11];
        int i3 = (gb[12] << 24) | (gb[13] << 16) | (gb[14] << 8) | gb[15];

        MemoryStream ms = new MemoryStream();
        ms.WriteByte(NbtReader.TagCompound); WriteShortBE(ms, 0);
        ms.WriteByte(NbtReader.TagIntArray); WriteStringBE(ms, "UUID");
        WriteIntBE(ms, 4); WriteIntBE(ms, i0); WriteIntBE(ms, i1); WriteIntBE(ms, i2); WriteIntBE(ms, i3);
        WriteIntTag(ms, "DataVersion", dv);
        WriteIntTag(ms, "XpLevel", xp);
        ms.WriteByte(NbtReader.TagString); WriteStringBE(ms, "Dimension"); WriteStringBE(ms, dim);
        ms.WriteByte(NbtReader.TagList); WriteStringBE(ms, "Pos"); ms.WriteByte(NbtReader.TagDouble); WriteIntBE(ms, 3);
        WriteDoubleBE(ms, x); WriteDoubleBE(ms, y); WriteDoubleBE(ms, z);
        ms.WriteByte(NbtReader.TagList); WriteStringBE(ms, "Inventory"); ms.WriteByte(NbtReader.TagCompound); WriteIntBE(ms, invCount);
        for (int k = 0; k < invCount; k++) ms.WriteByte(0);
        ms.WriteByte(0);
        return ms.ToArray();
    }

    private static byte[] BuildLegacyPlayerNbt(long most, long least, int xp, int dimInt, double x, double y, double z, int invCount, int dv)
    {
        MemoryStream ms = new MemoryStream();
        ms.WriteByte(NbtReader.TagCompound); WriteShortBE(ms, 0);
        ms.WriteByte(NbtReader.TagLong); WriteStringBE(ms, "UUIDMost"); WriteLongBE(ms, most);
        ms.WriteByte(NbtReader.TagLong); WriteStringBE(ms, "UUIDLeast"); WriteLongBE(ms, least);
        WriteIntTag(ms, "DataVersion", dv);
        WriteIntTag(ms, "XpLevel", xp);
        WriteIntTag(ms, "Dimension", dimInt);
        ms.WriteByte(NbtReader.TagList); WriteStringBE(ms, "Pos"); ms.WriteByte(NbtReader.TagDouble); WriteIntBE(ms, 3);
        WriteDoubleBE(ms, x); WriteDoubleBE(ms, y); WriteDoubleBE(ms, z);
        ms.WriteByte(NbtReader.TagList); WriteStringBE(ms, "Inventory"); ms.WriteByte(NbtReader.TagCompound); WriteIntBE(ms, invCount);
        for (int k = 0; k < invCount; k++) ms.WriteByte(0);
        ms.WriteByte(0);
        return ms.ToArray();
    }

    private static void TestTryReadWorldIdFromSave()
    {
        string dir = Path.Combine(Path.GetTempPath(), "XaeroMapIdTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            string id;
            AssertTrue(!XaeroTemplateScanner.TryReadWorldIdFromSave(dir, out id), "missing file returns false");
            AssertTrue(!XaeroTemplateScanner.TryReadWorldIdFromSave(null, out id), "null dir returns false");

            CreateFile(Path.Combine(dir, "xaeromap.txt"), "id:123456789");
            AssertTrue(XaeroTemplateScanner.TryReadWorldIdFromSave(dir, out id) && id == "123456789", "positive ID parsed");

            CreateFile(Path.Combine(dir, "xaeromap.txt"), "\r\n# comment\r\n// other\r\nother:foo\r\n  ID: -987654321  \r\n");
            AssertTrue(XaeroTemplateScanner.TryReadWorldIdFromSave(dir, out id) && id == "-987654321", "negative ID with comments parsed");

            CreateFile(Path.Combine(dir, "xaeromap.txt"), "id:not_a_number\r\n");
            AssertTrue(!XaeroTemplateScanner.TryReadWorldIdFromSave(dir, out id), "invalid ID rejected");

            CreateFile(Path.Combine(dir, "xaeromap.txt"), "id:999999999999999\r\n");
            AssertTrue(!XaeroTemplateScanner.TryReadWorldIdFromSave(dir, out id), "overflow ID rejected");
        }
        finally
        {
            TryDelete(dir);
        }
    }

    private static void TestServerAddressSanitizationAndXaeroMapId()
    {
        string verRoot = Path.Combine(Path.GetTempPath(), "PlanASanitize_" + Guid.NewGuid().ToString("N"));
        try
        {
            string save = "HostWorld";
            string xaeroRoot = Path.Combine(verRoot, "xaero");
            string wmSave = Path.Combine(xaeroRoot, "world-map", save);
            string worldSaveDir = Path.Combine(verRoot, "saves", save);

            CreateFile(Path.Combine(wmSave, "server_config.txt"), "ignoreHeightmaps:false\r\n");
            CreateCompleteWmDim(wmSave, "null", "minecraft:overworld");
            CreateFile(Path.Combine(worldSaveDir, "xaeromap.txt"), "id:123456789");

            XaeroConversionService svc = new XaeroConversionService();

            // 1. Auto-fill from xaeromap.txt + IPv4:port sanitization
            ConversionOptions opts = new ConversionOptions();
            opts.XaeroRoot = xaeroRoot;
            opts.SaveName = save;
            opts.Direction = ConversionDirection.HostToGuest;
            opts.OutputMode = ConversionOutputMode.CopyPreserveSource;
            opts.WorldId = "";
            opts.ServerAddress = "192.0.2.10:25565";

            ValidationResult v1 = svc.Validate(opts);
            AssertTrue(!v1.HasErrors, "IPv4:port should pass: " + string.Join(" | ", v1.Errors.ToArray()));
            AssertEqual("123456789", v1.EffectiveWorldId, "auto world ID from xaeromap.txt");
            AssertEqual("192.0.2.10", v1.NormalizedServerSuffix, "port stripped");
            AssertEqual("Multiplayer_192.0.2.10", v1.TargetSaveName, "normalized target folder");

            // 2. IPv6 with brackets and port (Xaero v5: strip brackets, colons -> dots)
            opts.ServerAddress = "[2001:db8::1]:25565";
            ValidationResult v2 = svc.Validate(opts);
            AssertTrue(!v2.HasErrors, "IPv6:port should pass: " + string.Join(" | ", v2.Errors.ToArray()));
            AssertEqual("Multiplayer_2001.db8..1", v2.TargetSaveName, "IPv6 v5 folder suffix");

            // 3. Trailing dot + manual ID mismatch warning (still allowed)
            opts.ServerAddress = "play.example.com.";
            opts.WorldId = "555";
            ValidationResult v3 = svc.Validate(opts);
            AssertTrue(!v3.HasErrors, "trailing dot should pass");
            AssertEqual("Multiplayer_play.example.com", v3.TargetSaveName, "trailing dot stripped");
            bool sawMismatch = false;
            foreach (string w in v3.Warnings)
            {
                if (w.Contains("xaeromap.txt") && w.Contains("555") && w.Contains("123456789")) sawMismatch = true;
            }
            AssertTrue(sawMismatch, "mismatch warning expected when manual ID != xaeromap.txt");
        }
        finally
        {
            TryDelete(verRoot);
        }
    }

    private static void TestHostToGuestCopyModePreserveSourceAndRestore()
    {
        string verRoot = Path.Combine(Path.GetTempPath(), "PlanACopyH2G_" + Guid.NewGuid().ToString("N"));
        try
        {
            string save = "HostWorld";
            string xaeroRoot = Path.Combine(verRoot, "xaero");
            string wmSave = Path.Combine(xaeroRoot, "world-map", save);
            string mmSave = Path.Combine(xaeroRoot, "minimap", save);
            string worldSaveDir = Path.Combine(verRoot, "saves", save);

            CreateFile(Path.Combine(worldSaveDir, "xaeromap.txt"), "id:4242");
            CreateFile(Path.Combine(wmSave, "server_config.txt"), "ignoreHeightmaps:false\r\n");
            CreateCompleteWmDim(wmSave, "null", "minecraft:overworld");
            CreateCompleteWmDim(wmSave, "DIM-1", "minecraft:the_nether");
            // Incomplete dim (must NOT be copied, source must remain untouched!)
            CreateFile(Path.Combine(wmSave, "DIM1", "cache", "keep.xwmc"), "keep-me");
            CreateFile(Path.Combine(mmSave, "dim%0", "waypoints.txt"), "ow-wp\r\n");
            CreateFile(Path.Combine(mmSave, "dim%-1", "waypoints.txt"), "ne-wp\r\n");
            CreateFile(Path.Combine(mmSave, "dim%1", "waypoints.txt"), "end-wp\r\n");
            CreateFile(Path.Combine(mmSave, "config.txt"),
                "//waypoints config options\r\nusingMultiworldDetection:true\r\n//other config options\r\nignoreHeightmaps:false\r\n//dimension types\r\ndimensionType:minecraft$the_nether:minecraft$the_nether\r\n");

            // Existing empty target to verify replace + restore
            string target = "Multiplayer_10.1.2.3";
            CreateFile(Path.Combine(xaeroRoot, "world-map", target, "server_config.txt"), "old-empty\r\n");
            CreateFile(Path.Combine(xaeroRoot, "minimap", target, "dim%0", "mw$4242_1.txt"), "old-empty-wp\r\n");

            string srcWmSnapBefore = CaptureDirSha256Snapshot(wmSave);
            string srcMmSnapBefore = CaptureDirSha256Snapshot(mmSave);

            ConversionOptions opts = new ConversionOptions
            {
                XaeroRoot = xaeroRoot,
                SaveName = save,
                Direction = ConversionDirection.HostToGuest,
                OutputMode = ConversionOutputMode.CopyPreserveSource,
                WorldId = "",
                ServerAddress = "10.1.2.3:25565",
                ReplaceExistingTarget = true,
                AllowIncompleteDimensions = true
            };

            ConversionResult res = new XaeroConversionService().Execute(opts, null);
            AssertTrue(res.Success, "copy H2G should succeed: " + string.Join(" | ", res.Log.ToArray()));
            AssertEqual("4242", Path.GetFileNameWithoutExtension(
                Directory.GetFiles(Path.Combine(xaeroRoot, "minimap", target, "dim%0"), "mw$*_1.txt")[0]).Substring(3).Replace("_1", ""),
                "target used auto-detected ID 4242");

            // Verify source 100% SHA-256 unchanged
            AssertEqual(srcWmSnapBefore, CaptureDirSha256Snapshot(wmSave), "source world-map must be byte-identical");
            AssertEqual(srcMmSnapBefore, CaptureDirSha256Snapshot(mmSave), "source minimap must be byte-identical");

            // Verify target contents
            string targetWm = Path.Combine(xaeroRoot, "world-map", target);
            string targetMm = Path.Combine(xaeroRoot, "minimap", target);
            AssertTrue(!Directory.Exists(Path.Combine(targetWm, "DIM1")), "incomplete DIM1 not copied");
            AssertTrue(File.ReadAllText(Path.Combine(targetWm, "server_config.txt"))
                .Contains("connection:minecraft$the_nether/mw$4242:minecraft$overworld/mw$4242"),
                "target wm has connection:");
            AssertTrue(File.Exists(Path.Combine(targetMm, "dim%1", "mw$4242_1.txt")), "target keeps dim%1 waypoints");

            // One-click restore removes new copy and restores replaced empty slot, source still untouched!
            WorkspaceContext ctx = WorkspaceLocator.Resolve(verRoot);
            BackupRestoreService restoreSvc = new BackupRestoreService();
            BackupRecord rec = restoreSvc.ListRecentBackups(ctx)[0];
            AssertTrue(rec.Summary.Contains("[复制输出]"), "manifest summary tagged copy mode");
            RestoreResult rr = restoreSvc.RestoreBackup(rec);
            AssertTrue(rr.Success, "copy restore succeeds: " + rr.Message);
            AssertEqual("old-empty\r\n", File.ReadAllText(Path.Combine(targetWm, "server_config.txt")), "old target restored");
            AssertEqual("old-empty-wp\r\n", File.ReadAllText(Path.Combine(targetMm, "dim%0", "mw$4242_1.txt")), "old target wp restored");
            AssertEqual(srcWmSnapBefore, CaptureDirSha256Snapshot(wmSave), "source world-map still byte-identical after restore");
            AssertEqual(srcMmSnapBefore, CaptureDirSha256Snapshot(mmSave), "source minimap still byte-identical after restore");
        }
        finally
        {
            TryDelete(verRoot);
        }
    }

    private static void TestHostToGuestCopyCustomExport()
    {
        string verRoot = Path.Combine(Path.GetTempPath(), "PlanAExport_" + Guid.NewGuid().ToString("N"));
        string exportRoot = Path.Combine(Path.GetTempPath(), "PlanAExportOut_" + Guid.NewGuid().ToString("N"));
        try
        {
            string save = "HostWorld";
            string xaeroRoot = Path.Combine(verRoot, "xaero");
            string wmSave = Path.Combine(xaeroRoot, "world-map", save);
            string mmSave = Path.Combine(xaeroRoot, "minimap", save);
            CreateFile(Path.Combine(verRoot, "saves", save, "xaeromap.txt"), "id:-777");
            CreateFile(Path.Combine(wmSave, "server_config.txt"), "ignoreHeightmaps:false\r\n");
            CreateCompleteWmDim(wmSave, "null", "minecraft:overworld");
            CreateFile(Path.Combine(mmSave, "dim%0", "waypoints.txt"), "wp-export\r\n");

            string xaeroSnapBefore = CaptureDirSha256Snapshot(xaeroRoot);

            ConversionOptions opts = new ConversionOptions
            {
                XaeroRoot = xaeroRoot,
                SaveName = save,
                Direction = ConversionDirection.HostToGuest,
                OutputMode = ConversionOutputMode.CopyPreserveSource,
                CustomExportXaeroRoot = exportRoot,
                ServerAddress = "mc.host.test:25575"
            };

            ConversionResult res = new XaeroConversionService().Execute(opts, null);
            AssertTrue(res.Success && res.IsCustomExport, "custom export succeeded: " + string.Join(" | ", res.Log.ToArray()));
            AssertEqual(xaeroSnapBefore, CaptureDirSha256Snapshot(xaeroRoot),
                "original xaeroRoot must have ZERO modifications (no backups created inside it either)");
            AssertTrue(Directory.Exists(Path.Combine(exportRoot, "xaero", "world-map", "Multiplayer_mc.host.test", "null", "mw$-777")),
                "exported world-map exists under standard xaero/");
            AssertEqual("wp-export\r\n",
                File.ReadAllText(Path.Combine(exportRoot, "xaero", "minimap", "Multiplayer_mc.host.test", "dim%0", "mw$-777_1.txt")),
                "exported minimap waypoints exist under standard xaero/");
            AssertTrue(File.Exists(Path.Combine(exportRoot, "使用说明.txt")),
                "readme generated at export package root");
        }
        finally
        {
            TryDelete(verRoot);
            TryDelete(exportRoot);
        }
    }

    private static void TestGuestToHostCopyModePreserveSource()
    {
        string root = CreateTempXaeroRoot();
        try
        {
            string src = "Multiplayer_10.0.0.8";
            string wm = Path.Combine(root, "world-map", src);
            string mm = Path.Combine(root, "minimap", src);
            CreateFile(Path.Combine(wm, "server_config.txt"),
                "multiworldType:0\r\nignoreServerLevelId:false\r\nignoreHeightmaps:false\r\nconnection:a:b\r\n");
            CreateGuestWmDim(wm, "null", "321");
            CreateFile(Path.Combine(mm, "dim%0", "mw$321_1.txt"), "real-wp\r\n");
            CreateFile(Path.Combine(mm, "dim%0", "mw$default_1.txt"), "residual\r\n");
            CreateFile(Path.Combine(mm, "config.txt"),
                "//other config options\r\nignoreHeightmaps:false\r\nconnection:dim%0/mw$321:dim%-1/mw$321\r\n");

            string srcWmSnap = CaptureDirSha256Snapshot(wm);
            string srcMmSnap = CaptureDirSha256Snapshot(mm);

            ConversionOptions opts = new ConversionOptions
            {
                XaeroRoot = root,
                SaveName = src,
                Direction = ConversionDirection.GuestToHost,
                OutputMode = ConversionOutputMode.CopyPreserveSource,
                TargetWorldName = "CopiedHostWorld"
            };
            ConversionResult res = new XaeroConversionService().Execute(opts, null);
            AssertTrue(res.Success, "copy G2H ok: " + string.Join(" | ", res.Log.ToArray()));
            AssertEqual(srcWmSnap, CaptureDirSha256Snapshot(wm), "source guest world-map byte-identical");
            AssertEqual(srcMmSnap, CaptureDirSha256Snapshot(mm), "source guest minimap byte-identical");

            string dstWm = Path.Combine(root, "world-map", "CopiedHostWorld");
            string dstMm = Path.Combine(root, "minimap", "CopiedHostWorld");
            AssertTrue(!File.ReadAllText(Path.Combine(dstWm, "server_config.txt")).Contains("connection:"), "wm connection cleaned");
            AssertTrue(!File.ReadAllText(Path.Combine(dstMm, "config.txt")).Contains("connection:"), "mm connection cleaned");
            AssertEqual("real-wp\r\n", File.ReadAllText(Path.Combine(dstMm, "dim%0", "waypoints.txt")), "exact waypoint copied");
            AssertTrue(!File.Exists(Path.Combine(dstMm, "dim%0", "mw$default_1.txt")), "residual ignored in copy");
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestCopyModeCancelAndFailureRollback()
    {
        string verRoot = Path.Combine(Path.GetTempPath(), "PlanACopyCancel_" + Guid.NewGuid().ToString("N"));
        try
        {
            string save = "HostWorld";
            string xaeroRoot = Path.Combine(verRoot, "xaero");
            string wmSave = Path.Combine(xaeroRoot, "world-map", save);
            string mmSave = Path.Combine(xaeroRoot, "minimap", save);
            CreateFile(Path.Combine(verRoot, "saves", save, "xaeromap.txt"), "id:9001");
            CreateFile(Path.Combine(wmSave, "server_config.txt"), "ignoreHeightmaps:false\r\n");
            CreateCompleteWmDim(wmSave, "null", "minecraft:overworld");
            CreateFile(Path.Combine(mmSave, "dim%0", "waypoints.txt"), "wp\r\n");

            string srcWmSnap = CaptureDirSha256Snapshot(wmSave);
            string srcMmSnap = CaptureDirSha256Snapshot(mmSave);

            ConversionOptions opts = new ConversionOptions
            {
                XaeroRoot = xaeroRoot,
                SaveName = save,
                Direction = ConversionDirection.HostToGuest,
                OutputMode = ConversionOutputMode.CopyPreserveSource,
                ServerAddress = "10.2.3.4"
            };

            using (CancellationTokenSource cts = new CancellationTokenSource())
            {
                int seen = 0;
                ConversionResult cr = new XaeroConversionService().Execute(
                    opts,
                    null,
                    delegate(ConversionProgress cp)
                    {
                        seen++;
                        if (seen >= 1) cts.Cancel();
                    },
                    cts.Token);
                AssertTrue(!cr.Success && cr.Cancelled, "mid-copy cancel flagged");
                AssertTrue(!Directory.Exists(Path.Combine(xaeroRoot, "world-map", "Multiplayer_10.2.3.4")), "no partial target created");
                AssertTrue(Directory.GetDirectories(xaeroRoot, "._xcs_*").Length == 0, "staging cleaned up");
                AssertEqual(srcWmSnap, CaptureDirSha256Snapshot(wmSave), "source world-map untouched after cancel");
                AssertEqual(srcMmSnap, CaptureDirSha256Snapshot(mmSave), "source minimap untouched after cancel");
            }

            // Failure rollback when export root is nested inside source (blocked in Validate)
            opts.CustomExportXaeroRoot = Path.Combine(wmSave, "nested_export");
            AssertTrue(new XaeroConversionService().Validate(opts).HasErrors, "recursive export inside source rejected");
        }
        finally
        {
            TryDelete(verRoot);
        }
    }

    private static void TestGuestToGuestSameIdAndChangedIdAndRestore()
    {
        string root = CreateTempXaeroRoot();
        try
        {
            string src = "Multiplayer_10.1.1.1";
            string wm = Path.Combine(root, "world-map", src);
            string mm = Path.Combine(root, "minimap", src);
            CreateFile(Path.Combine(wm, "server_config.txt"),
                "multiworldType:0\r\nignoreServerLevelId:false\r\n" +
                "connection:minecraft$overworld/mw$100:minecraft$the_nether/mw$100\r\n");
            CreateGuestWmDim(wm, "null", "100");
            CreateGuestWmDim(wm, "DIM-1", "100");
            CreateFile(Path.Combine(mm, "dim%0", "mw$100_1.txt"), "wp-ow\r\n");
            CreateFile(Path.Combine(mm, "dim%-1", "mw$100_1.txt"), "wp-ne\r\n");
            CreateFile(Path.Combine(mm, "config.txt"),
                "//other config options\r\nignoreHeightmaps:false\r\n" +
                "connection:dim%0/mw$100:dim%-1/mw$100\r\n" +
                "//dimension types\r\ndimensionType:minecraft$overworld:minecraft$overworld\r\n");

            string srcWmSnap = CaptureDirSha256Snapshot(wm);
            string srcMmSnap = CaptureDirSha256Snapshot(mm);
            XaeroConversionService svc = new XaeroConversionService();

            // 1. Same-ID CopyPreserveSource (WorldId empty)
            ConversionOptions copySameOpts = new ConversionOptions
            {
                XaeroRoot = root,
                SaveName = src,
                Direction = ConversionDirection.GuestToGuest,
                OutputMode = ConversionOutputMode.CopyPreserveSource,
                ServerAddress = "frp.example.com:25565"
            };
            ConversionResult r1 = svc.Execute(copySameOpts, null);
            AssertTrue(r1.Success, "G2G same-ID copy ok: " + string.Join(" | ", r1.Log.ToArray()));
            AssertEqual(srcWmSnap, CaptureDirSha256Snapshot(wm), "source wm untouched on copy");
            AssertEqual(srcMmSnap, CaptureDirSha256Snapshot(mm), "source mm untouched on copy");
            string sameTarget = "Multiplayer_frp.example.com";
            AssertTrue(Directory.Exists(Path.Combine(root, "world-map", sameTarget, "null", "mw$100")), "mw$100 preserved");
            AssertTrue(File.Exists(Path.Combine(root, "minimap", sameTarget, "dim%0", "mw$100_1.txt")), "wp preserved");
            AssertTrue(File.ReadAllText(Path.Combine(root, "world-map", sameTarget, "server_config.txt"))
                .Contains("connection:minecraft$overworld/mw$100:minecraft$the_nether/mw$100"), "connection preserved");

            // 2. Changed-ID CopyPreserveSource (100 -> -200, also guards Regex $ backreference)
            ConversionOptions copyDiffOpts = new ConversionOptions
            {
                XaeroRoot = root,
                SaveName = src,
                Direction = ConversionDirection.GuestToGuest,
                OutputMode = ConversionOutputMode.CopyPreserveSource,
                WorldId = "-200",
                ServerAddress = "[2001:db8::5]:25565"
            };
            ConversionResult r2 = svc.Execute(copyDiffOpts, null);
            AssertTrue(r2.Success, "G2G changed-ID copy ok: " + string.Join(" | ", r2.Log.ToArray()));
            string diffTarget = "Multiplayer_2001.db8..5";
            AssertTrue(Directory.Exists(Path.Combine(root, "world-map", diffTarget, "null", "mw$-200")), "mw$-200 created");
            AssertTrue(File.Exists(Path.Combine(root, "minimap", diffTarget, "dim%0", "mw$-200_1.txt")), "wp renamed to -200");
            string diffWmCfg = File.ReadAllText(Path.Combine(root, "world-map", diffTarget, "server_config.txt"));
            AssertTrue(diffWmCfg.Contains("connection:minecraft$overworld/mw$-200:minecraft$the_nether/mw$-200") &&
                !diffWmCfg.Contains("mw$100"), "server_config connection rewritten");
            string diffDimCfg = File.ReadAllText(Path.Combine(root, "world-map", diffTarget, "null", "dimension_config.txt"));
            AssertTrue(diffDimCfg.Contains("MWName:mw$-200:Map 1"), "dimension_config MWName rewritten");
            string diffMmCfg = File.ReadAllText(Path.Combine(root, "minimap", diffTarget, "config.txt"));
            AssertTrue(diffMmCfg.Contains("connection:dim%0/mw$-200:dim%-1/mw$-200") &&
                !diffMmCfg.Contains("mw$100"), "minimap config connection rewritten");

            // 3. InPlaceMove changed-ID (100 -> 9876) + One-click restore
            ConversionOptions inPlaceOpts = new ConversionOptions
            {
                XaeroRoot = root,
                SaveName = src,
                Direction = ConversionDirection.GuestToGuest,
                OutputMode = ConversionOutputMode.InPlaceMove,
                WorldId = "9876",
                ServerAddress = "198.51.100.99:25565"
            };
            ConversionResult r3 = svc.Execute(inPlaceOpts, null);
            AssertTrue(r3.Success, "G2G changed-ID InPlace ok: " + string.Join(" | ", r3.Log.ToArray()));
            AssertTrue(!Directory.Exists(wm), "source moved");
            string ipTarget = "Multiplayer_198.51.100.99";
            AssertTrue(Directory.Exists(Path.Combine(root, "world-map", ipTarget, "null", "mw$9876")), "InPlace mw$9876 exists");
            AssertTrue(File.Exists(Path.Combine(root, "minimap", ipTarget, "dim%0", "mw$9876_1.txt")), "InPlace wp renamed");

            WorkspaceContext ctx = new WorkspaceContext { XaeroRoot = root };
            BackupRestoreService restoreSvc = new BackupRestoreService();
            BackupRecord top = restoreSvc.ListRecentBackups(ctx)[0];
            AssertTrue(top.Type == BackupRecordType.XaeroGuestToGuest, "backup type is XaeroGuestToGuest");
            RestoreResult rr = restoreSvc.RestoreBackup(top);
            AssertTrue(rr.Success, "G2G restore ok: " + rr.Message);
            AssertEqual(srcWmSnap, CaptureDirSha256Snapshot(wm), "source wm fully restored byte-identical");
            AssertEqual(srcMmSnap, CaptureDirSha256Snapshot(mm), "source mm fully restored byte-identical");
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestMinimapIncludeFalseAndFilterDeathWaypoints()
    {
        string root = CreateTempXaeroRoot();
        try
        {
            // Unit check of IsXaeroDeathWaypointLine
            AssertTrue(XaeroConversionService.IsXaeroDeathWaypointLine(
                "waypoint:gui.xaero_deathpoint:D:40:74:67:0:false:1:gui.xaero_default:false:0:1:true"), "type 1 is deathpoint");
            AssertTrue(XaeroConversionService.IsXaeroDeathWaypointLine(
                "waypoint:gui.xaero_deathpoint_old:D:-302:67:-753:0:false:2:gui.xaero_default:false:0:1:true"), "type 2 is old deathpoint");
            AssertTrue(!XaeroConversionService.IsXaeroDeathWaypointLine(
                "waypoint:home:H:-1970:83:-1201:2:false:0:gui.xaero_default:false:0:0:false"), "type 0 normal kept");
            AssertTrue(!XaeroConversionService.IsXaeroDeathWaypointLine(
                "waypoint:temp:T:1:2:3:2:false:3:gui.xaero_default:false:0:0:true"), "type 3 destination kept");
            AssertTrue(!XaeroConversionService.IsXaeroDeathWaypointLine(
                "waypoint:my_death_note:M:1:2:3:2:false:0:gui.xaero_default:false:0:0:false"), "user waypoint named death kept");
            AssertTrue(!XaeroConversionService.IsXaeroDeathWaypointLine("#comment"), "comment kept");
            AssertTrue(!XaeroConversionService.IsXaeroDeathWaypointLine("sets:gui.xaero_default"), "sets line kept");

            string save = "HostWpTest";
            string wm = Path.Combine(root, "world-map", save);
            string mm = Path.Combine(root, "minimap", save);
            CreateFile(Path.Combine(wm, "server_config.txt"), "ignoreHeightmaps:false\r\n");
            CreateCompleteWmDim(wm, "null", "minecraft:overworld");
            string origWp =
                "sets:gui.xaero_default\r\n" +
                "#\r\n" +
                "#waypoint:name:initials:x:y:z:color:disabled:type:set:rotate_on_tp:tp_yaw:visibility_type:destination\r\n" +
                "#\r\n" +
                "waypoint:gui.xaero_deathpoint:D:10:64:10:0:false:1:gui.xaero_default:false:0:1:true\r\n" +
                "waypoint:home:H:1:64:1:2:false:0:gui.xaero_default:false:0:0:false\r\n" +
                "waypoint:gui.xaero_deathpoint_old:D:20:64:20:0:false:2:gui.xaero_default:false:0:1:true\r\n" +
                "waypoint:dest:G:30:64:30:5:false:3:gui.xaero_default:false:0:0:true\r\n";
            CreateFile(Path.Combine(mm, "dim%0", "waypoints.txt"), origWp);

            // Pre-existing minimap in target must NOT be touched when IncludeMinimapWaypoints = false
            string existingTargetMm = Path.Combine(root, "minimap", "Multiplayer_10.3.3.3", "dim%0", "mw$500_1.txt");
            CreateFile(existingTargetMm, "teammate-private-wp\r\n");

            XaeroConversionService svc = new XaeroConversionService();

            // 1. IncludeMinimapWaypoints = false
            ConversionOptions wmOnlyOpts = new ConversionOptions
            {
                XaeroRoot = root,
                SaveName = save,
                Direction = ConversionDirection.HostToGuest,
                OutputMode = ConversionOutputMode.CopyPreserveSource,
                WorldId = "500",
                ServerAddress = "10.3.3.3",
                IncludeMinimapWaypoints = false,
                ReplaceExistingTarget = true
            };
            ConversionResult r1 = svc.Execute(wmOnlyOpts, null);
            AssertTrue(r1.Success, "wm-only copy ok");
            AssertTrue(Directory.Exists(Path.Combine(root, "world-map", "Multiplayer_10.3.3.3", "null", "mw$500")), "wm created");
            AssertEqual("teammate-private-wp\r\n", File.ReadAllText(existingTargetMm), "existing teammate minimap untouched!");

            // 2. IncludeMinimapWaypoints = true, FilterDeathWaypoints = true (InPlace + Restore!)
            ConversionOptions filterOpts = new ConversionOptions
            {
                XaeroRoot = root,
                SaveName = save,
                Direction = ConversionDirection.HostToGuest,
                OutputMode = ConversionOutputMode.InPlaceMove,
                WorldId = "501",
                ServerAddress = "10.4.4.4",
                IncludeMinimapWaypoints = true,
                FilterDeathWaypoints = true
            };
            ConversionResult r2 = svc.Execute(filterOpts, null);
            AssertTrue(r2.Success, "filter deathpoints InPlace ok");
            AssertEqual("2", r2.FilteredDeathWaypointCount.ToString(), "removed exactly 2 deathpoints");
            string filteredWp = File.ReadAllText(Path.Combine(root, "minimap", "Multiplayer_10.4.4.4", "dim%0", "mw$501_1.txt"));
            AssertTrue(!filteredWp.Contains("gui.xaero_deathpoint"), "all deathpoints removed");
            AssertTrue(filteredWp.Contains("waypoint:home:H:") && filteredWp.Contains("waypoint:dest:G:") &&
                filteredWp.Contains("sets:gui.xaero_default"), "normal/dest/sets preserved");

            // Restore must bring back original deathpoints verbatim
            WorkspaceContext ctx = new WorkspaceContext { XaeroRoot = root };
            BackupRestoreService restoreSvc = new BackupRestoreService();
            RestoreResult rr = restoreSvc.RestoreBackup(restoreSvc.ListRecentBackups(ctx)[0]);
            AssertTrue(rr.Success, "restore after deathpoint filter ok");
            AssertEqual(origWp, File.ReadAllText(Path.Combine(mm, "dim%0", "waypoints.txt")), "original deathpoints restored verbatim");
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestCustomExportStandardXaeroHierarchyNoNesting()
    {
        string verRoot = Path.Combine(Path.GetTempPath(), "ExportHier_" + Guid.NewGuid().ToString("N"));
        string normalOut = Path.Combine(Path.GetTempPath(), "ExportPkg_" + Guid.NewGuid().ToString("N"));
        string alreadyXaeroParent = Path.Combine(Path.GetTempPath(), "ExportDirect_" + Guid.NewGuid().ToString("N"));
        string alreadyXaero = Path.Combine(alreadyXaeroParent, "xaero");
        try
        {
            string save = "HostW";
            string xaeroRoot = Path.Combine(verRoot, "xaero");
            CreateFile(Path.Combine(verRoot, "saves", save, "xaeromap.txt"), "id:1234");
            CreateFile(Path.Combine(xaeroRoot, "world-map", save, "server_config.txt"), "ignoreHeightmaps:false\r\n");
            CreateCompleteWmDim(Path.Combine(xaeroRoot, "world-map", save), "null", "minecraft:overworld");
            CreateFile(Path.Combine(xaeroRoot, "minimap", save, "dim%0", "waypoints.txt"), "wp\r\n");

            XaeroConversionService svc = new XaeroConversionService();

            // 1. Non-xaero export folder => creates <normalOut>\xaero\... and <normalOut>\使用说明.txt
            ConversionResult r1 = svc.Execute(new ConversionOptions
            {
                XaeroRoot = xaeroRoot,
                SaveName = save,
                Direction = ConversionDirection.HostToGuest,
                OutputMode = ConversionOutputMode.CopyPreserveSource,
                CustomExportXaeroRoot = normalOut,
                ServerAddress = "1.2.3.4"
            }, null);
            AssertTrue(r1.Success, "normal export ok");
            AssertTrue(Directory.Exists(Path.Combine(normalOut, "xaero", "world-map", "Multiplayer_1.2.3.4")), "standard xaero/world-map");
            AssertTrue(Directory.Exists(Path.Combine(normalOut, "xaero", "minimap", "Multiplayer_1.2.3.4")), "standard xaero/minimap");
            AssertTrue(File.Exists(Path.Combine(normalOut, "使用说明.txt")), "readme created");
            AssertTrue(!Directory.Exists(Path.Combine(normalOut, "xaero", "xaero")), "no nesting");

            // 2. Folder already named "xaero" => outputs directly under it, NO xaero\xaero\
            ConversionResult r2 = svc.Execute(new ConversionOptions
            {
                XaeroRoot = xaeroRoot,
                SaveName = save,
                Direction = ConversionDirection.HostToGuest,
                OutputMode = ConversionOutputMode.CopyPreserveSource,
                CustomExportXaeroRoot = alreadyXaero,
                ServerAddress = "5.6.7.8"
            }, null);
            AssertTrue(r2.Success, "direct xaero export ok");
            AssertTrue(Directory.Exists(Path.Combine(alreadyXaero, "world-map", "Multiplayer_5.6.7.8")), "direct world-map");
            AssertTrue(Directory.Exists(Path.Combine(alreadyXaero, "minimap", "Multiplayer_5.6.7.8")), "direct minimap");
            AssertTrue(!Directory.Exists(Path.Combine(alreadyXaero, "xaero")), "NO xaero/xaero nesting!");
            AssertTrue(File.Exists(Path.Combine(alreadyXaero, "使用说明.txt")), "readme created in direct xaero dir");
        }
        finally
        {
            TryDelete(verRoot);
            TryDelete(normalOut);
            TryDelete(alreadyXaeroParent);
        }
    }

    private static void TestSelectedOfflineDimensionsAndLargeVolumeWarning()
    {
        string verRoot = Path.Combine(Path.GetTempPath(), "SelOffDim_" + Guid.NewGuid().ToString("N"));
        try
        {
            string save = "SelWorld";
            string xaeroRoot = Path.Combine(verRoot, "xaero");
            string wmSave = Path.Combine(xaeroRoot, "world-map", save);
            string mmSave = Path.Combine(xaeroRoot, "minimap", save);
            string worldSaveDir = Path.Combine(verRoot, "saves", save);

            CreateFile(Path.Combine(wmSave, "server_config.txt"), "ignoreHeightmaps:false\r\n");
            CreateCompleteWmDim(wmSave, "null", "minecraft:overworld");
            Directory.CreateDirectory(Path.Combine(wmSave, "DIM-1"));
            Directory.CreateDirectory(Path.Combine(wmSave, "DIM1"));
            CreateFile(Path.Combine(mmSave, "dim%0", "waypoints.txt"), "wp0\r\n");
            CreateFile(Path.Combine(mmSave, "dim%-1", "waypoints.txt"), "wp-1\r\n");
            CreateFile(Path.Combine(mmSave, "dim%1", "waypoints.txt"), "wp1\r\n");

            byte[] chunk = BuildSyntheticChunkNbt(0, 0, 0, "minecraft:full", 3,
                new string[] { "minecraft:air", "minecraft:end_stone" }, 4, 1,
                new string[] { "minecraft:the_end" }, 0, 0, MakeLightArray(8), null);
            string neDir = Path.Combine(worldSaveDir, "DIM-1", "region");
            string endDir = Path.Combine(worldSaveDir, "DIM1", "region");
            Directory.CreateDirectory(neDir);
            Directory.CreateDirectory(endDir);
            WriteSyntheticMca(Path.Combine(neDir, "r.0.0.mca"), new McaSlotSpec[] { McaSlotSpec.FromZlib(0, 0, chunk) });
            WriteSyntheticMca(Path.Combine(endDir, "r.0.0.mca"), new McaSlotSpec[] { McaSlotSpec.FromZlib(0, 0, chunk) });

            XaeroConversionService svc = new XaeroConversionService();

            // Select ONLY DIM1
            ConversionOptions opts = new ConversionOptions
            {
                XaeroRoot = xaeroRoot,
                SaveName = save,
                Direction = ConversionDirection.HostToGuest,
                OutputMode = ConversionOutputMode.CopyPreserveSource,
                WorldId = "777",
                ServerAddress = "10.8.8.8",
                EnableOfflineMcaGeneration = true,
                AllowIncompleteDimensions = true,
                SelectedOfflineDimensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "DIM1" }
            };
            ValidationResult v = svc.Validate(opts);
            AssertTrue(!v.HasErrors, "validate ok");
            AssertEqual("2", v.AllDiscoverableOfflineDimensions.Count.ToString(), "2 discoverable offline dims");
            AssertEqual("1", v.OfflineGeneratableDimensions.Count.ToString(), "only 1 selected offline dim");
            AssertEqual("DIM1", v.OfflineGeneratableDimensions[0].DimensionName, "DIM1 selected");
            AssertTrue(v.IncompleteDimensions.Contains("DIM-1"), "unselected DIM-1 skipped");

            ConversionResult res = svc.Execute(opts, null);
            AssertTrue(res.Success, "execute ok");
            AssertTrue(Directory.Exists(Path.Combine(xaeroRoot, "world-map", "Multiplayer_10.8.8.8", "DIM1", "mw$777")), "DIM1 generated");
            AssertTrue(!Directory.Exists(Path.Combine(xaeroRoot, "world-map", "Multiplayer_10.8.8.8", "DIM-1")), "DIM-1 skipped in world-map");
            AssertTrue(File.Exists(Path.Combine(xaeroRoot, "minimap", "Multiplayer_10.8.8.8", "dim%-1", "mw$777_1.txt")), "DIM-1 waypoint kept");

            // Large volume > 500 warning check (must be >8192 bytes to count as non-empty region files)
            byte[] stub = new byte[12288];
            for (int i = 0; i < 501; i++)
            {
                File.WriteAllBytes(Path.Combine(neDir, "r." + i + ".0.mca"), stub);
            }
            opts.SelectedOfflineDimensions = null; // select all
            ValidationResult vLarge = svc.Validate(opts);
            bool sawLargeWarn = false;
            foreach (string w in vLarge.Warnings)
            {
                if (w.Contains("大体积离线生成预警") && w.Contains("500")) sawLargeWarn = true;
            }
            AssertTrue(sawLargeWarn, ">500 .mca must emit large-volume warning");
        }
        finally
        {
            TryDelete(verRoot);
        }
    }

    private static void TestHostSyncOnlyAndOldHostPlayerDataSummary()
    {
        string verRoot = Path.Combine(Path.GetTempPath(), "HostSyncOnly_" + Guid.NewGuid().ToString("N"));
        try
        {
            string saveDir = Path.Combine(verRoot, "saves", "SoloToDed");
            string pdDir = Path.Combine(saveDir, "playerdata");
            Directory.CreateDirectory(pdDir);

            string hostUuid = "cccccccc-cccc-4ccc-8ccc-cccccccccccc";
            byte[] lvlPlayer = BuildModernPlayerNbt(hostUuid, 77, "minecraft:overworld", 100, 70, 200, 12, 3465);
            byte[] oldPd = BuildModernPlayerNbt(hostUuid, 15, "minecraft:the_nether", 5, 50, 5, 2, 3465);

            string hostPdPath = Path.Combine(pdDir, hostUuid + ".dat");
            byte[] origPdBytes = NbtReader.GzipBytes(oldPd);
            File.WriteAllBytes(hostPdPath, origPdBytes);
            File.WriteAllBytes(Path.Combine(saveDir, "level.dat"), NbtReader.GzipBytes(BuildLevelDat(lvlPlayer, 3465, false)));

            WorkspaceContext ctx = WorkspaceLocator.Resolve(verRoot);
            HostReplaceService svc = new HostReplaceService();
            WorldHostSnapshot before = svc.InspectWorld(saveDir, ctx);
            AssertTrue(before.NeedsOldHostSyncPrompt, "mismatch detected");
            AssertTrue(before.OldHostPlayerDataSummary != null, "OldHostPlayerDataSummary populated");
            AssertEqual("15", before.OldHostPlayerDataSummary.XpLevel.ToString(), "old pd Lv.15");
            AssertEqual("77", before.HostPlayerSummary.XpLevel.ToString(), "level.dat Lv.77");

            HostReplaceResult syncRes = svc.SyncCurrentHostToPlayerData(saveDir, ctx, null);
            AssertTrue(syncRes.Success && syncRes.Verified && syncRes.OldHostSyncPerformed, "sync-only succeeded");

            WorldHostSnapshot after = svc.InspectWorld(saveDir, ctx);
            AssertTrue(after.OldHostSyncStatus == OldHostSyncStatus.Matches, "status is now Matches");
            AssertEqual("77", after.OldHostPlayerDataSummary.XpLevel.ToString(), "pd updated to Lv.77");

            // Restore HostSyncOnly
            BackupRestoreService restoreSvc = new BackupRestoreService();
            List<BackupRecord> list = restoreSvc.ListRecentBackups(ctx);
            AssertEqual("1", list.Count.ToString(), "one HostSyncOnly backup");
            AssertTrue(list[0].Type == BackupRecordType.HostSyncOnly, "type is HostSyncOnly");
            RestoreResult rr = restoreSvc.RestoreBackup(list[0]);
            AssertTrue(rr.Success, "restore HostSyncOnly ok: " + rr.Message);
            AssertEqual(NbtReader.Sha256Hex(origPdBytes), NbtReader.Sha256Hex(File.ReadAllBytes(hostPdPath)),
                "original playerdata restored byte-identical");
        }
        finally
        {
            TryDelete(verRoot);
        }
    }

    private static void TestBackupSafeDeleteRejectsExternalPaths()
    {
        string verRoot = Path.Combine(Path.GetTempPath(), "SafeDel_" + Guid.NewGuid().ToString("N"));
        string externalDir = Path.Combine(Path.GetTempPath(), "SafeDelExt_" + Guid.NewGuid().ToString("N"));
        try
        {
            string bRoot = Path.Combine(verRoot, ".mc-host-switcher-backups");
            string validBackup = Path.Combine(bRoot, "20200101-120000_host-sync-only");
            string saveDir = Path.Combine(verRoot, "saves", "KeepMe");
            Directory.CreateDirectory(validBackup);
            Directory.CreateDirectory(saveDir);
            Directory.CreateDirectory(externalDir);
            CreateFile(Path.Combine(validBackup, "backup_manifest.txt"), "Type=HostSyncOnly\r\n");

            WorkspaceContext ctx = new WorkspaceContext { VersionRoot = verRoot };
            BackupRestoreService svc = new BackupRestoreService();

            // Must reject root itself, saves/, .. traversal, and external dirs
            string[] forbidden = new string[]
            {
                bRoot,
                verRoot,
                saveDir,
                externalDir,
                Path.Combine(bRoot, "..", "saves", "KeepMe")
            };
            foreach (string bad in forbidden)
            {
                bool threw = false;
                try { svc.DeleteBackupDirectory(ctx, bad); }
                catch (InvalidOperationException) { threw = true; }
                AssertTrue(threw, "must reject deleting forbidden path: " + bad);
            }
            AssertTrue(Directory.Exists(saveDir) && Directory.Exists(externalDir), "forbidden dirs untouched");

            // Must allow deleting strict child inside backup root
            AssertTrue(svc.DeleteBackupDirectory(ctx, validBackup), "valid backup deleted");
            AssertTrue(!Directory.Exists(validBackup), "backup dir removed");
        }
        finally
        {
            TryDelete(verRoot);
            TryDelete(externalDir);
        }
    }

    private static string CaptureDirSha256Snapshot(string dir)
    {
        List<string> lines = new List<string>();
        if (Directory.Exists(dir))
        {
            foreach (string d in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories))
            {
                lines.Add("D|" + d.Substring(dir.Length).TrimStart('\\', '/'));
            }
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                string hash = NbtReader.Sha256Hex(File.ReadAllBytes(f));
                lines.Add("F|" + f.Substring(dir.Length).TrimStart('\\', '/') + "|" + hash);
            }
        }
        lines.Sort(StringComparer.OrdinalIgnoreCase);
        return string.Join("\n", lines.ToArray());
    }

    private static void TestDimensionRegionLocator()
    {
        string save = Path.Combine("C:", "world");
        AssertEqual(Path.Combine(save, "region"), DimensionRegionLocator.ResolveRegionDirectory(save, "null"), "overworld");
        AssertEqual(Path.Combine(save, "DIM-1", "region"), DimensionRegionLocator.ResolveRegionDirectory(save, "DIM-1"), "nether");
        AssertEqual(Path.Combine(save, "DIM1", "region"), DimensionRegionLocator.ResolveRegionDirectory(save, "DIM1"), "end");
        AssertEqual(Path.Combine(save, "dimensions", "examplemod", "ancient_path", "region"),
            DimensionRegionLocator.ResolveRegionDirectory(save, "examplemod$ancient_path"), "mod dim");
        AssertEqual(Path.Combine(save, "dimensions", "custommod_dimension", "realm_worlds", "sky_island", "region"),
            DimensionRegionLocator.ResolveRegionDirectory(save, "custommod_dimension$realm_worlds%sky_island"), "nested mod dim");

        int rx, rz;
        AssertTrue(DimensionRegionLocator.TryParseRegionFileName("r.-12.34.mca", out rx, out rz) && rx == -12 && rz == 34, "parse negative rx");
        AssertTrue(!DimensionRegionLocator.TryParseRegionFileName("bad.mca", out rx, out rz), "reject bad filename");
    }

    private static void TestAnvilReaderFormatsAndFaultTolerance()
    {
        string dir = Path.Combine(Path.GetTempPath(), "AnvilTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string mcaPath = Path.Combine(dir, "r.0.0.mca");
        try
        {
            // Build 3 valid chunks + 1 FDICT zlib + 1 OOB offset + 1 incomplete status
            byte[] cGzip = BuildSyntheticChunkNbt(0, 0, -4, "minecraft:full", -4,
                new string[] { "minecraft:air", "minecraft:stone", "minecraft:grass_block" }, 4, 2,
                new string[] { "minecraft:plains", "minecraft:taiga" }, 1, 1,
                MakeLightArray(5), MakeLightArray(13));

            string[] pal18 = new string[18];
            pal18[0] = "minecraft:air";
            for (int i = 1; i < 18; i++) pal18[i] = "minecraft:wool_" + i;
            byte[] cZlib5 = BuildSyntheticChunkNbt(1, 0, 0, "minecraft:full", 0,
                pal18, 5, 17,
                new string[] { "minecraft:desert", "minecraft:forest", "minecraft:savanna", "minecraft:ocean" }, 2, 3,
                null, null);

            byte[] cRawSingle = BuildSyntheticChunkNbt(2, 0, 0, "minecraft:full", 4,
                new string[] { "minecraft:obsidian" }, 0, 0,
                new string[] { "minecraft:the_end" }, 0, 0,
                null, null);

            byte[] cIncomplete = BuildSyntheticChunkNbt(5, 0, 0, "minecraft:noise", 0,
                new string[] { "minecraft:stone" }, 0, 0,
                new string[] { "minecraft:plains" }, 0, 0,
                null, null);

            WriteSyntheticMca(mcaPath, new McaSlotSpec[]
            {
                McaSlotSpec.FromGzip(0, 0, cGzip),
                McaSlotSpec.FromZlib(1, 0, cZlib5),
                McaSlotSpec.FromRaw(2, 0, cRawSingle),
                McaSlotSpec.FromFdictZlib(3, 0),
                McaSlotSpec.OutOfBounds(4, 0),
                McaSlotSpec.FromZlib(5, 0, cIncomplete)
            });

            Dictionary<string, AnvilChunk> loaded = new Dictionary<string, AnvilChunk>();
            AnvilRegionReadSummary summary = AnvilRegionReader.ReadRegionChunks(
                mcaPath,
                delegate(int lx, int lz, AnvilChunk chunk)
                {
                    loaded[lx + "," + lz] = chunk;
                },
                CancellationToken.None);

            AssertEqual("3", summary.LoadedChunks.ToString(), "3 valid chunks loaded");
            AssertEqual("1", summary.SkippedIncompleteChunks.ToString(), "1 noise chunk skipped");
            AssertEqual("2", summary.CorruptedChunks.ToString(), "2 corrupted slots skipped safely");

            // Check negative Y 4-bit chunk (0,0)
            AnvilChunk ch0 = loaded["0,0"];
            AssertEqual("-4", ch0.Sections[0].SectionY.ToString(), "negative section Y");
            AssertEqual("minecraft:grass_block", ch0.Sections[0].GetBlockState(1, 2, 3).Name, "4-bit palette decoded");
            AssertEqual("minecraft:taiga", ch0.Sections[0].GetBiome(1, 2, 3), "1-bit biome decoded");
            AssertEqual("5", ch0.Sections[0].GetBlockLight(1, 2, 3).ToString(), "BlockLight nibble");
            AssertEqual("13", ch0.Sections[0].GetSkyLight(1, 2, 3).ToString(), "SkyLight nibble");

            // Check 5-bit block palette & 2-bit biome chunk (1,0)
            AnvilChunk ch1 = loaded["1,0"];
            AssertEqual("minecraft:wool_17", ch1.Sections[0].GetBlockState(1, 2, 3).Name, "5-bit palette decoded");
            AssertEqual("minecraft:ocean", ch1.Sections[0].GetBiome(1, 2, 3), "2-bit biome decoded");

            // Check single-entry palette (2,0)
            AnvilChunk ch2 = loaded["2,0"];
            AssertEqual("minecraft:obsidian", ch2.Sections[0].GetBlockState(7, 8, 9).Name, "single-entry block palette");
            AssertEqual("minecraft:the_end", ch2.Sections[0].GetBiome(7, 8, 9), "single-entry biome palette");
        }
        finally
        {
            TryDelete(dir);
        }
    }

    private static void TestChunkSurfaceScannerOpenAndCeiling()
    {
        // 1. Open-sky chunk with water x2 + oak_leaves + stone at Y=62
        AnvilChunk openChunk = new AnvilChunk();
        openChunk.YPos = 0;
        AnvilSection openSec = new AnvilSection();
        openSec.SectionY = 4; // Y=64..79
        openSec.BlockPalette = new BlockStateEntry[]
        {
            BlockStateEntry.Air,
            BlockStateEntry.CreateSimple("minecraft:oak_leaves"),
            BlockStateEntry.Water,
            BlockStateEntry.CreateSimple("minecraft:stone")
        };
        openSec.BlockBitsPerEntry = 4;
        openSec.BlockEntriesPerLong = 16;
        openSec.BlockMask = 0xFUL;
        openSec.BlockData = new long[256];
        SetPackedBlock(openSec.BlockData, 4, 0, 5, 0, 1); // Y=69 oak_leaves
        SetPackedBlock(openSec.BlockData, 4, 0, 4, 0, 2); // Y=68 water
        SetPackedBlock(openSec.BlockData, 4, 0, 3, 0, 2); // Y=67 water (merges!)
        SetPackedBlock(openSec.BlockData, 4, 0, 2, 0, 3); // Y=66 stone
        openSec.BiomePalette = new string[] { "minecraft:river" };
        openSec.BlockLight = MakeLightArray(9);
        openChunk.Sections.Add(openSec);

        ScannedTile openTile = ChunkSurfaceScanner.ScanChunk(openChunk, 0, 0, false, "minecraft:plains");
        ScannedPixel px = openTile.Pixels[0, 0];
        AssertEqual("minecraft:stone", px.State.Name, "surface block below overlays");
        AssertEqual("66", px.Height.ToString(), "surface height");
        AssertEqual("69", px.TopHeight.ToString(), "top height includes leaves");
        AssertEqual("2", px.Overlays.Length.ToString(), "leaves + merged water overlays");
        AssertEqual("minecraft:oak_leaves", px.Overlays[0].State.Name, "first overlay is leaves");
        AssertEqual("minecraft:water", px.Overlays[1].State.Name, "second overlay is water");
        AssertEqual("4", px.Overlays[1].Opacity.ToString(), "two water blocks merged opacity=4");
        AssertEqual("minecraft:river", px.Biome, "biome preserved");

        // 2. Ceiling chunk (nether): bedrock Y=127..125, air Y=124..50, netherrack Y=49
        AnvilChunk netherChunk = new AnvilChunk();
        netherChunk.YPos = 0;
        AnvilSection roofSec = new AnvilSection();
        roofSec.SectionY = 7; // Y=112..127
        roofSec.BlockPalette = new BlockStateEntry[] { BlockStateEntry.Air, BlockStateEntry.CreateSimple("minecraft:bedrock") };
        roofSec.BlockBitsPerEntry = 4;
        roofSec.BlockEntriesPerLong = 16;
        roofSec.BlockMask = 0xFUL;
        roofSec.BlockData = new long[256];
        SetPackedBlock(roofSec.BlockData, 4, 0, 15, 0, 1); // Y=127
        SetPackedBlock(roofSec.BlockData, 4, 0, 14, 0, 1); // Y=126
        SetPackedBlock(roofSec.BlockData, 4, 0, 13, 0, 1); // Y=125
        roofSec.BiomePalette = new string[] { "minecraft:nether_wastes" };

        AnvilSection floorSec = new AnvilSection();
        floorSec.SectionY = 3; // Y=48..63
        floorSec.BlockPalette = new BlockStateEntry[] { BlockStateEntry.Air, BlockStateEntry.CreateSimple("minecraft:netherrack") };
        floorSec.BlockBitsPerEntry = 4;
        floorSec.BlockEntriesPerLong = 16;
        floorSec.BlockMask = 0xFUL;
        floorSec.BlockData = new long[256];
        SetPackedBlock(floorSec.BlockData, 4, 0, 1, 0, 1); // Y=49
        floorSec.BlockLight = MakeLightArray(11);
        floorSec.BiomePalette = new string[] { "minecraft:crimson_forest" };

        netherChunk.Sections.Add(roofSec);
        netherChunk.Sections.Add(floorSec);

        ScannedTile netherTile = ChunkSurfaceScanner.ScanChunk(netherChunk, 0, 0, true, "minecraft:nether_wastes");
        ScannedPixel npx = netherTile.Pixels[0, 0];
        AssertEqual("minecraft:netherrack", npx.State.Name, "ceiling penetration hits netherrack floor");
        AssertEqual("49", npx.Height.ToString(), "cavern floor Y=49");
        AssertEqual("11", npx.Light.ToString(), "BlockLight from air above floor");
        AssertEqual("minecraft:crimson_forest", npx.Biome, "floor biome selected");
    }

    private static void TestXaeroRegionWriterAndVerifierRoundTripAndTamper()
    {
        string dir = Path.Combine(Path.GetTempPath(), "XaeroCodecTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string zipPath = Path.Combine(dir, "0_0.zip");
        try
        {
            ScannedRegion region = new ScannedRegion(0, 0, false);
            ScannedTile tile = new ScannedTile(1, 0);
            for (int bx = 0; bx < 16; bx++)
            {
                for (int bz = 0; bz < 16; bz++)
                {
                    ScannedPixel px = new ScannedPixel();
                    if (bx == 0 && bz == 0)
                    {
                        px.State = BlockStateEntry.GrassBlock;
                        px.Height = 64;
                        px.TopHeight = 64;
                        px.Light = 15;
                        px.Biome = "minecraft:plains";
                    }
                    else if (bx == 1 && bz == 0)
                    {
                        px.State = BlockStateEntry.CreateSimple("minecraft:stone");
                        px.Height = -40;
                        px.TopHeight = -40;
                        px.Light = 0;
                        px.Biome = "minecraft:deep_dark";
                    }
                    else if (bx == 2 && bz == 0)
                    {
                        px.State = BlockStateEntry.CreateSimple("minecraft:sand");
                        px.Height = 60;
                        px.TopHeight = 63;
                        px.Light = 7;
                        px.Biome = "minecraft:river";
                        px.Overlays = new ScannedOverlay[]
                        {
                            new ScannedOverlay { State = BlockStateEntry.Water, Opacity = 2, Light = 12 },
                            new ScannedOverlay { State = BlockStateEntry.CreateSimple("minecraft:oak_leaves"), Opacity = 1, Light = 10 }
                        };
                    }
                    else if (bx == 3 && bz == 0)
                    {
                        // topHeight > 255 guard test (must NOT set FlagDifferentTopHeight or crash)
                        px.State = BlockStateEntry.CreateSimple("minecraft:calcite");
                        px.Height = 300;
                        px.TopHeight = 305;
                        px.Light = 15;
                        px.Biome = "minecraft:stony_peaks";
                    }
                    else
                    {
                        px.State = BlockStateEntry.CreateSimple("minecraft:oak_leaves"); // shares palette with overlay!
                        px.Height = 70;
                        px.TopHeight = 70;
                        px.Light = 10;
                        px.Biome = "minecraft:plains";
                    }
                    tile.Pixels[bx, bz] = px;
                }
            }
            region.Tiles[1, 0] = tile;
            region.LoadedTileCount = 1;

            XaeroRegionWriteResult wr = XaeroRegionWriter.WriteRegionZip(region, zipPath);
            AssertTrue(wr.Written, "zip written");
            XaeroRegionVerifyResult vr = XaeroRegionVerifier.VerifyZip(zipPath);
            AssertTrue(vr.IsValid, "verifier passed: " + vr.ErrorMessage);
            AssertEqual("393224", vr.RawVersion.ToString(), "version 393224");
            AssertEqual("1", vr.LoadedTileCount.ToString(), "1 loaded tile");
            AssertEqual("2", vr.OverlayCount.ToString(), "2 overlays");
            AssertEqual("-40", vr.MinHeight.ToString(), "negative height preserved");
            AssertEqual("300", vr.MaxHeight.ToString(), "high Y=300 preserved");
            AssertEqual(vr.RawByteLength.ToString(), vr.BytesConsumed.ToString(), "exact EOF consumed");

            byte[] raw = XaeroRegionWriter.EncodeRegionBytes(region, null);

            // Tamper 1: truncated
            byte[] trunc = new byte[raw.Length - 1];
            Buffer.BlockCopy(raw, 0, trunc, 0, trunc.Length);
            AssertTrue(!XaeroRegionVerifier.VerifyBytes(trunc, "trunc").IsValid, "truncated must fail");

            // Tamper 2: trailing garbage byte
            byte[] extra = new byte[raw.Length + 1];
            Buffer.BlockCopy(raw, 0, extra, 0, raw.Length);
            extra[extra.Length - 1] = 0x42;
            AssertTrue(!XaeroRegionVerifier.VerifyBytes(extra, "extra").IsValid, "trailing byte must fail");

            // Tamper 3: bad version
            byte[] badVer = (byte[])raw.Clone();
            badVer[1] = 0x00; badVer[2] = 0x63; // major = 99
            AssertTrue(!XaeroRegionVerifier.VerifyBytes(badVer, "badVer").IsValid, "bad version must fail");

            // Tamper 4: OOB block palette index (corrupt second tile's block palette ref? use pixel (1,0) stone? wait pixel (1,0) is new, pixel (0,1) reuses oak_leaves!)
            byte[] oobBlock = BuildMinimalSinglePixelRegion(0xFF, 393224, true, false);
            AssertTrue(!XaeroRegionVerifier.VerifyBytes(oobBlock, "oobBlock").IsValid, "OOB block palette index must fail");

            // Tamper 5: OOB biome palette index
            byte[] oobBiome = BuildMinimalSinglePixelRegion(0xFF, 393224, false, true);
            AssertTrue(!XaeroRegionVerifier.VerifyBytes(oobBiome, "oobBiome").IsValid, "OOB biome palette index must fail");
        }
        finally
        {
            TryDelete(dir);
        }
    }

    private static void TestHybridPipelineCancelAndRestore()
    {
        string verRoot = Path.Combine(Path.GetTempPath(), "HybridPipeTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            string save = "HybridWorld";
            string xaeroRoot = Path.Combine(verRoot, "xaero");
            string wmSave = Path.Combine(xaeroRoot, "world-map", save);
            string mmSave = Path.Combine(xaeroRoot, "minimap", save);
            string worldSaveDir = Path.Combine(verRoot, "saves", save);

            CreateFile(Path.Combine(wmSave, "server_config.txt"), "ignoreHeightmaps:false\r\n");
            CreateCompleteWmDim(wmSave, "null", "minecraft:overworld");
            // DIM-1 lacks cm$converted AND lacks dimension_config.txt, but has .mca
            Directory.CreateDirectory(Path.Combine(wmSave, "DIM-1"));
            // DIM1 lacks cm$converted AND has NO .mca (but minimap waypoint exists!)
            Directory.CreateDirectory(Path.Combine(wmSave, "DIM1"));

            CreateFile(Path.Combine(mmSave, "dim%0", "waypoints.txt"), "wp0\r\n");
            CreateFile(Path.Combine(mmSave, "dim%-1", "waypoints.txt"), "wp-1\r\n");
            CreateFile(Path.Combine(mmSave, "dim%1", "waypoints.txt"), "wp1\r\n");
            CreateFile(Path.Combine(mmSave, "config.txt"),
                "//other config options\r\nignoreHeightmaps:false\r\n\r\n//dimension types\r\n//server waypoints\r\n");

            // Create synthetic DIM-1/region/r.0.0.mca
            string netherRegDir = Path.Combine(worldSaveDir, "DIM-1", "region");
            Directory.CreateDirectory(netherRegDir);
            byte[] netherChunk = BuildSyntheticChunkNbt(0, 0, 0, "minecraft:full", 3,
                new string[] { "minecraft:air", "minecraft:netherrack" }, 4, 1,
                new string[] { "minecraft:nether_wastes" }, 0, 0,
                MakeLightArray(10), null);
            WriteSyntheticMca(Path.Combine(netherRegDir, "r.0.0.mca"), new McaSlotSpec[]
            {
                McaSlotSpec.FromZlib(0, 0, netherChunk)
            });

            ConversionOptions opts = new ConversionOptions();
            opts.XaeroRoot = xaeroRoot;
            opts.SaveName = save;
            opts.Direction = ConversionDirection.HostToGuest;
            opts.WorldId = "777";
            opts.ServerAddress = "10.9.8.7";
            opts.AllowIncompleteDimensions = true;
            opts.EnableOfflineMcaGeneration = true;

            XaeroConversionService svc = new XaeroConversionService();
            ValidationResult v = svc.Validate(opts);
            AssertTrue(!v.HasErrors, "hybrid validate ok: " + string.Join(" | ", v.Errors.ToArray()));
            AssertEqual("1", v.ConvertedDimensions.Count.ToString(), "1 native dim (null)");
            AssertEqual("1", v.OfflineGeneratableDimensions.Count.ToString(), "1 offline dim (DIM-1)");
            AssertEqual("1", v.IncompleteDimensions.Count.ToString(), "1 incomplete dim (DIM1)");
            AssertTrue(v.OfflineGeneratableDimensions[0].HasCeiling, "DIM-1 auto-detected as ceiling dim");
            AssertEqual("1", v.PlannedWorldMapConnections.ToString(), "C(2,2)=1 wm connection");

            // Test pre-cancelled token rolls back cleanly
            using (CancellationTokenSource cts = new CancellationTokenSource())
            {
                cts.Cancel();
                ConversionResult cancelled = svc.Execute(opts, null, null, cts.Token);
                AssertTrue(!cancelled.Success && cancelled.Cancelled, "cancel flagged");
                AssertTrue(Directory.Exists(Path.Combine(wmSave, "null", "cm$converted")), "native intact after cancel");
                AssertTrue(!Directory.Exists(Path.Combine(xaeroRoot, "world-map", "Multiplayer_10.9.8.7")), "target not created on cancel");
            }

            // Test real hybrid execution
            int progressCalls = 0;
            ConversionResult res = svc.Execute(opts, null, delegate(ConversionProgress cp) { progressCalls++; }, CancellationToken.None);
            AssertTrue(res.Success, "hybrid execute ok: " + string.Join(" | ", res.Log.ToArray()));
            AssertTrue(progressCalls >= 1, "determinate progress reported");
            AssertEqual("1", res.OfflineGeneratedZipCount.ToString(), "1 offline zip generated");

            string targetWm = Path.Combine(xaeroRoot, "world-map", "Multiplayer_10.9.8.7");
            string offlineZip = Path.Combine(targetWm, "DIM-1", "mw$777", "0_0.zip");
            AssertTrue(File.Exists(offlineZip), "offline zip placed in mw$777");
            AssertTrue(XaeroRegionVerifier.VerifyZip(offlineZip).IsValid, "offline zip verified");
            AssertTrue(File.Exists(Path.Combine(targetWm, "DIM-1", "dimension_config.txt")), "default dimension_config.txt created");
            AssertTrue(XaeroRegionVerifier.VerifyZip(Path.Combine(targetWm, "null", "mw$777", "0_0.zip")).IsValid, "native zip valid");

            string wmCfg = File.ReadAllText(Path.Combine(targetWm, "server_config.txt"));
            AssertTrue(wmCfg.Contains("connection:minecraft$the_nether/mw$777:minecraft$overworld/mw$777"),
                "offline DIM-1 included in world-map connections");

            // All 3 minimap waypoint dims preserved
            string targetMm = Path.Combine(xaeroRoot, "minimap", "Multiplayer_10.9.8.7");
            AssertTrue(File.Exists(Path.Combine(targetMm, "dim%1", "mw$777_1.txt")), "DIM1 minimap waypoint kept");

            // Also verify all-missing-cm$converted passes when offline MCA exists
            string onlyOfflineSave = "OnlyOffline";
            string onlyWm = Path.Combine(xaeroRoot, "world-map", onlyOfflineSave);
            CreateFile(Path.Combine(onlyWm, "server_config.txt"), "ignoreHeightmaps:false\r\n");
            Directory.CreateDirectory(Path.Combine(onlyWm, "DIM-1"));
            string onlySaveDir = Path.Combine(verRoot, "saves", onlyOfflineSave, "DIM-1", "region");
            Directory.CreateDirectory(onlySaveDir);
            WriteSyntheticMca(Path.Combine(onlySaveDir, "r.0.0.mca"), new McaSlotSpec[] { McaSlotSpec.FromZlib(0, 0, netherChunk) });
            ConversionOptions onlyOpts = new ConversionOptions
            {
                XaeroRoot = xaeroRoot,
                SaveName = onlyOfflineSave,
                Direction = ConversionDirection.HostToGuest,
                WorldId = "888",
                ServerAddress = "10.9.8.8",
                EnableOfflineMcaGeneration = true
            };
            AssertTrue(!svc.Validate(onlyOpts).HasErrors, "all-missing-cm$converted allowed with offline MCA");

            // One-click restore reverts hybrid conversion cleanly
            WorkspaceContext ctx = WorkspaceLocator.Resolve(verRoot);
            BackupRestoreService restoreSvc = new BackupRestoreService();
            BackupRecord latest = restoreSvc.ListRecentBackups(ctx)[0];
            RestoreResult rr = restoreSvc.RestoreBackup(latest);
            AssertTrue(rr.Success, "restore hybrid ok: " + rr.Message);
            AssertTrue(Directory.Exists(Path.Combine(wmSave, "null", "cm$converted")), "native restored");
            AssertTrue(!Directory.Exists(Path.Combine(wmSave, "DIM-1", "mw$777")), "offline mw$ removed");
            AssertTrue(!File.Exists(Path.Combine(wmSave, "DIM-1", "dimension_config.txt")), "auto-created dim cfg removed");
            AssertTrue(Directory.Exists(Path.Combine(wmSave, "DIM1")), "skipped DIM1 restored");
        }
        finally
        {
            TryDelete(verRoot);
        }
    }

    private sealed class McaSlotSpec
    {
        public int LocalX;
        public int LocalZ;
        public int CompressionType;
        public byte[] Payload;
        public bool OutOfBoundsFlag;

        public static McaSlotSpec FromGzip(int lx, int lz, byte[] nbt)
        {
            return new McaSlotSpec { LocalX = lx, LocalZ = lz, CompressionType = 1, Payload = NbtReader.GzipBytes(nbt) };
        }
        public static McaSlotSpec FromZlib(int lx, int lz, byte[] nbt)
        {
            using (MemoryStream outp = new MemoryStream())
            {
                outp.WriteByte(0x78);
                outp.WriteByte(0x9C);
                using (DeflateStream ds = new DeflateStream(outp, CompressionMode.Compress, true))
                {
                    ds.Write(nbt, 0, nbt.Length);
                }
                // Adler-32 trailer (not checked by DeflateStream, nice for spec validity)
                uint s1 = 1, s2 = 0;
                for (int i = 0; i < nbt.Length; i++) { s1 = (s1 + nbt[i]) % 65521; s2 = (s2 + s1) % 65521; }
                uint adler = (s2 << 16) | s1;
                outp.WriteByte((byte)(adler >> 24)); outp.WriteByte((byte)(adler >> 16));
                outp.WriteByte((byte)(adler >> 8)); outp.WriteByte((byte)adler);
                return new McaSlotSpec { LocalX = lx, LocalZ = lz, CompressionType = 2, Payload = outp.ToArray() };
            }
        }
        public static McaSlotSpec FromRaw(int lx, int lz, byte[] nbt)
        {
            return new McaSlotSpec { LocalX = lx, LocalZ = lz, CompressionType = 3, Payload = nbt };
        }
        public static McaSlotSpec FromFdictZlib(int lx, int lz)
        {
            return new McaSlotSpec { LocalX = lx, LocalZ = lz, CompressionType = 2, Payload = new byte[] { 0x78, 0xBB, 0x00, 0x00, 0x00, 0x01, 0x03, 0x00 } };
        }
        public static McaSlotSpec OutOfBounds(int lx, int lz)
        {
            return new McaSlotSpec { LocalX = lx, LocalZ = lz, OutOfBoundsFlag = true };
        }
    }

    private static void WriteSyntheticMca(string path, McaSlotSpec[] slots)
    {
        byte[] header = new byte[8192];
        using (MemoryStream body = new MemoryStream())
        {
            int nextSector = 2;
            foreach (McaSlotSpec s in slots)
            {
                int hOff = ((s.LocalZ * 32) + s.LocalX) * 4;
                if (s.OutOfBoundsFlag)
                {
                    header[hOff] = 0x01; header[hOff + 1] = 0x00; header[hOff + 2] = 0x00; header[hOff + 3] = 0x01;
                    continue;
                }
                int dataLen = s.Payload.Length + 1;
                int totalLen = dataLen + 4;
                int sectorCount = (totalLen + 4095) / 4096;
                header[hOff] = (byte)((nextSector >> 16) & 0xFF);
                header[hOff + 1] = (byte)((nextSector >> 8) & 0xFF);
                header[hOff + 2] = (byte)(nextSector & 0xFF);
                header[hOff + 3] = (byte)sectorCount;
                nextSector += sectorCount;

                WriteIntBE(body, dataLen);
                body.WriteByte((byte)s.CompressionType);
                body.Write(s.Payload, 0, s.Payload.Length);
                int pad = sectorCount * 4096 - totalLen;
                for (int i = 0; i < pad; i++) body.WriteByte(0);
            }
            using (FileStream fs = File.Create(path))
            {
                fs.Write(header, 0, header.Length);
                byte[] b = body.ToArray();
                fs.Write(b, 0, b.Length);
            }
        }
    }

    private static byte[] BuildSyntheticChunkNbt(
        int xPos, int zPos, int yPos, string status, int sectionY,
        string[] blockPalette, int blockBits, int fillBlockIdx,
        string[] biomePalette, int biomeBits, int fillBiomeIdx,
        byte[] blockLight, byte[] skyLight)
    {
        MemoryStream ms = new MemoryStream();
        ms.WriteByte(NbtReader.TagCompound); WriteShortBE(ms, 0);
        WriteIntTag(ms, "DataVersion", 3465);
        WriteIntTag(ms, "xPos", xPos);
        WriteIntTag(ms, "zPos", zPos);
        WriteIntTag(ms, "yPos", yPos);
        ms.WriteByte(NbtReader.TagString); WriteStringBE(ms, "Status"); WriteStringBE(ms, status);

        ms.WriteByte(NbtReader.TagList); WriteStringBE(ms, "sections");
        ms.WriteByte(NbtReader.TagCompound); WriteIntBE(ms, 1);

        // section compound
        ms.WriteByte(NbtReader.TagByte); WriteStringBE(ms, "Y"); ms.WriteByte(unchecked((byte)(sbyte)sectionY));

        // block_states
        ms.WriteByte(NbtReader.TagCompound); WriteStringBE(ms, "block_states");
        ms.WriteByte(NbtReader.TagList); WriteStringBE(ms, "palette");
        ms.WriteByte(NbtReader.TagCompound); WriteIntBE(ms, blockPalette.Length);
        for (int i = 0; i < blockPalette.Length; i++)
        {
            ms.WriteByte(NbtReader.TagString); WriteStringBE(ms, "Name"); WriteStringBE(ms, blockPalette[i]);
            ms.WriteByte(0);
        }
        if (blockPalette.Length > 1 && blockBits > 0)
        {
            int epl = 64 / blockBits;
            int longCount = (4096 + epl - 1) / epl;
            long[] arr = new long[longCount];
            SetPackedBlock(arr, blockBits, 1, 2, 3, fillBlockIdx);
            ms.WriteByte(NbtReader.TagLongArray); WriteStringBE(ms, "data"); WriteIntBE(ms, arr.Length);
            for (int i = 0; i < arr.Length; i++) WriteLongBE(ms, arr[i]);
        }
        ms.WriteByte(0); // end block_states

        // biomes
        ms.WriteByte(NbtReader.TagCompound); WriteStringBE(ms, "biomes");
        ms.WriteByte(NbtReader.TagList); WriteStringBE(ms, "palette");
        ms.WriteByte(NbtReader.TagString); WriteIntBE(ms, biomePalette.Length);
        for (int i = 0; i < biomePalette.Length; i++) WriteStringBE(ms, biomePalette[i]);
        if (biomePalette.Length > 1 && biomeBits > 0)
        {
            int epl = 64 / biomeBits;
            int longCount = (64 + epl - 1) / epl;
            long[] arr = new long[longCount];
            int idx = ((2 >> 2) << 4) | ((3 >> 2) << 2) | (1 >> 2);
            int li = idx / epl;
            int bo = (idx - li * epl) * biomeBits;
            arr[li] |= (long)((ulong)fillBiomeIdx << bo);
            ms.WriteByte(NbtReader.TagLongArray); WriteStringBE(ms, "data"); WriteIntBE(ms, arr.Length);
            for (int i = 0; i < arr.Length; i++) WriteLongBE(ms, arr[i]);
        }
        ms.WriteByte(0); // end biomes

        if (blockLight != null)
        {
            ms.WriteByte(NbtReader.TagByteArray); WriteStringBE(ms, "BlockLight"); WriteIntBE(ms, blockLight.Length);
            ms.Write(blockLight, 0, blockLight.Length);
        }
        if (skyLight != null)
        {
            ms.WriteByte(NbtReader.TagByteArray); WriteStringBE(ms, "SkyLight"); WriteIntBE(ms, skyLight.Length);
            ms.Write(skyLight, 0, skyLight.Length);
        }
        ms.WriteByte(0); // end section
        ms.WriteByte(0); // end root
        return ms.ToArray();
    }

    private static void SetPackedBlock(long[] arr, int bits, int x, int y, int z, int val)
    {
        int epl = 64 / bits;
        int idx = (y << 8) | (z << 4) | x;
        int li = idx / epl;
        int bo = (idx - li * epl) * bits;
        ulong mask = (1UL << bits) - 1UL;
        ulong cur = (ulong)arr[li];
        cur &= ~(mask << bo);
        cur |= ((ulong)val & mask) << bo;
        arr[li] = (long)cur;
    }

    private static byte[] MakeLightArray(byte value)
    {
        byte b = (byte)(((value & 0xF) << 4) | (value & 0xF));
        byte[] arr = new byte[2048];
        for (int i = 0; i < arr.Length; i++) arr[i] = b;
        return arr;
    }

    private static byte[] BuildMinimalSinglePixelRegion(byte marker, int version, bool badBlockIdx, bool badBiomeIdx)
    {
        MemoryStream ms = new MemoryStream();
        ms.WriteByte(marker);
        WriteIntBE(ms, version);
        ms.WriteByte(0x00); // chunk (0,0)
        for (int tx = 0; tx < 4; tx++)
        {
            for (int tz = 0; tz < 4; tz++)
            {
                if (tx != 0 || tz != 0)
                {
                    WriteIntBE(ms, -1);
                    continue;
                }
                for (int i = 0; i < 256; i++)
                {
                    if (badBlockIdx)
                    {
                        WriteIntBE(ms, 1); // not grass, NOT new palette entry => reads idx 0 from empty palette
                        WriteIntBE(ms, 0);
                    }
                    else if (badBiomeIdx)
                    {
                        WriteIntBE(ms, 1048576); // grass + hasBiome, NOT new biome entry => reads idx 0 from empty palette
                        WriteIntBE(ms, 0);
                    }
                }
                ms.WriteByte(1);
                WriteIntBE(ms, int.MaxValue);
                ms.WriteByte(32);
            }
        }
        return ms.ToArray();
    }

    private static void WriteShortBE(Stream s, int v) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
    private static void WriteIntBE(Stream s, int v) { s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
    private static void WriteLongBE(Stream s, long v) { WriteIntBE(s, (int)(v >> 32)); WriteIntBE(s, (int)v); }
    private static void WriteDoubleBE(Stream s, double v) { byte[] b = BitConverter.GetBytes(v); for (int i = 7; i >= 0; i--) s.WriteByte(b[i]); }
    private static void WriteStringBE(Stream s, string str) { byte[] b = Encoding.UTF8.GetBytes(str); WriteShortBE(s, b.Length); s.Write(b, 0, b.Length); }
    private static void WriteIntTag(Stream s, string name, int v) { s.WriteByte(NbtReader.TagInt); WriteStringBE(s, name); WriteIntBE(s, v); }

    private static string CreateTempXaeroRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "UnifiedXaeroTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "world-map"));
        Directory.CreateDirectory(Path.Combine(root, "minimap"));
        return root;
    }

    private static void CreateCompleteWmDim(string wmSave, string dim, string dimTypeId)
    {
        string d = Path.Combine(wmSave, dim);
        var region = new ScannedRegion(0,0,false);
        region.Tiles[0,0] = new ScannedTile(0,0);
        region.LoadedTileCount = 1;
        XaeroRegionWriter.WriteRegionZip(region, Path.Combine(d, "cm$converted", "0_0.zip"));
        CreateFile(Path.Combine(d, "cache", "0.xwmc"), "cache");
        CreateFile(Path.Combine(d, "dimension_config.txt"),
            "MWName:cm$converted:gui.xaero_converted_world_save\r\ndimensionTypeId:" + dimTypeId + "\r\n");
    }

    private static void CreateGuestWmDim(string wmSave, string dim, string worldId)
    {
        string d = Path.Combine(wmSave, dim);
        var region = new ScannedRegion(0,0,false);
        region.Tiles[0,0] = new ScannedTile(0,0);
        region.LoadedTileCount = 1;
        XaeroRegionWriter.WriteRegionZip(region, Path.Combine(d, "mw$" + worldId, "0_0.zip"));
        CreateFile(Path.Combine(d, "mw$" + worldId, "cache", "0.xwmc"), "cache");
        CreateFile(Path.Combine(d, "dimension_config.txt"),
            "MWName:mw$" + worldId + ":Map 1\r\ndimensionTypeId:minecraft:overworld\r\n");
    }

    private static void CreateFile(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    private static void TryDelete(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
    }

    private static void Run(string name, Action test)
    {
        try { test(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + "\n  " + ex.Message); }
    }

    private static void AssertTrue(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException(msg);
    }

    private static void AssertEqual(string expected, string actual, string msg)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(msg + " (expected=\"" + expected + "\", actual=\"" + actual + "\")");
        }
    }
}
