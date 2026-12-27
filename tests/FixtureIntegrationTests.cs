using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using MCHostSwitcher.Core;

internal static class FixtureIntegrationTests
{
    private static int passed;
    private static int failed;

    public static int Main(string[] args)
    {
        if (args.Length < 1 || !Directory.Exists(args[0]))
        {
            Console.WriteLine("Usage: FixtureIntegrationTests <readonly-fixture-root>");
            return 64;
        }

        string fixtureRoot = Path.GetFullPath(args[0]);
        string preSnapshot = CaptureFixtureSnapshot(fixtureRoot);
        string tempRoot = Path.Combine(Path.GetTempPath(), "FX_" + Guid.NewGuid().ToString("N").Substring(0, 8));

        try
        {
            Console.WriteLine("Copying required fixture subsets to temp: " + tempRoot);
            CopyFileIfExists(fixtureRoot, tempRoot, "usercache.json");
            CopyFileIfExists(fixtureRoot, tempRoot, "usernamecache.json");
            CopyFileIfExists(fixtureRoot, tempRoot, "servers.dat");

            List<string> discoveredSaves = DiscoverSaveNames(fixtureRoot);
            foreach (string save in discoveredSaves)
            {
                CopyWorldMeta(fixtureRoot, tempRoot, save);
            }
            string fixtureXaero = Path.Combine(fixtureRoot, "xaero");
            if (Directory.Exists(fixtureXaero))
            {
                CopyDirectory(fixtureXaero, Path.Combine(tempRoot, "xaero"));
            }

            // Dynamically discover primarySave, mismatchSave, mpTemplate, worldId, targetIp
            WorkspaceContext baseCtx = WorkspaceLocator.Resolve(tempRoot);
            HostReplaceService hostSvcInit = new HostReplaceService();
            string primarySave = FindPrimarySave(tempRoot, discoveredSaves);
            string mismatchSave = FindMismatchSave(tempRoot, discoveredSaves, baseCtx, hostSvcInit);
            MultiplayerTemplate mpTemplate = FindPrimaryMultiplayerTemplate(baseCtx);

            string worldId = null;
            if (!string.IsNullOrEmpty(primarySave))
            {
                XaeroTemplateScanner.TryReadWorldIdFromSave(Path.Combine(tempRoot, "saves", primarySave), out worldId);
            }
            if (string.IsNullOrEmpty(worldId) && mpTemplate != null && !string.IsNullOrEmpty(mpTemplate.DetectedWorldId))
            {
                worldId = mpTemplate.DetectedWorldId;
            }
            if (string.IsNullOrEmpty(worldId))
            {
                worldId = "123456789";
            }
            string targetIp = (mpTemplate != null && !string.IsNullOrEmpty(mpTemplate.ServerSuffix))
                ? mpTemplate.ServerSuffix
                : "192.0.2.10";
            string targetFolderName = "Multiplayer_" + targetIp;

            Console.WriteLine(string.Format(
                "Discovered: saves={0}, primarySave={1}, mismatchSave={2}, hasTemplate={3}, worldId={4}",
                discoveredSaves.Count,
                primarySave ?? "(none)",
                mismatchSave ?? "(none)",
                mpTemplate != null ? "yes" : "no",
                worldId));

            Run("WorkspaceLocator detects root, saves/<primarySave>, and xaero/ on copy", delegate
            {
                WorkspaceContext c1 = WorkspaceLocator.Resolve(tempRoot);
                AssertTrue(c1.Mode == WorkspaceMode.FullVersionRoot && c1.HasSaves && c1.HasXaero, "full root");
                AssertTrue(!string.IsNullOrEmpty(primarySave), "at least one primary save required");
                WorkspaceContext c2 = WorkspaceLocator.Resolve(Path.Combine(tempRoot, "saves", primarySave));
                AssertTrue(c2.Mode == WorkspaceMode.FullVersionRoot &&
                    string.Equals(c2.InitialSelectedSave, primarySave, StringComparison.OrdinalIgnoreCase),
                    "save upward resolution");
                WorkspaceContext c3 = WorkspaceLocator.Resolve(Path.Combine(tempRoot, "xaero"));
                AssertTrue(c3.Mode == WorkspaceMode.FullVersionRoot, "xaero upward resolution");
            });

            Run("HostReplaceService inspects all saves cleanly and checks duplicate-name UUID versions", delegate
            {
                WorkspaceContext ctx = WorkspaceLocator.Resolve(tempRoot);
                HostReplaceService svc = new HostReplaceService();
                AssertTrue(discoveredSaves.Count > 0, "expected at least one save");

                int dupGroupsChecked = 0;
                foreach (string save in discoveredSaves)
                {
                    WorldHostSnapshot snap = svc.InspectWorld(Path.Combine(tempRoot, "saves", save), ctx);
                    AssertTrue(snap.Errors.Count == 0, "save inspect ok: " + save);

                    Dictionary<string, HashSet<string>> nameVersions = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                    foreach (PlayerRecord p in snap.Players)
                    {
                        if (string.IsNullOrEmpty(p.DisplayName) || p.DisplayName.StartsWith("(", StringComparison.Ordinal))
                        {
                            continue;
                        }
                        HashSet<string> vers;
                        if (!nameVersions.TryGetValue(p.DisplayName, out vers))
                        {
                            vers = new HashSet<string>(StringComparer.Ordinal);
                            nameVersions[p.DisplayName] = vers;
                        }
                        vers.Add(p.UuidVersionLabel);
                    }
                    foreach (KeyValuePair<string, HashSet<string>> kv in nameVersions)
                    {
                        if (kv.Value.Count >= 2)
                        {
                            List<PlayerRecord> hits = svc.SearchPlayers(snap.Players, kv.Key);
                            AssertTrue(hits.Count >= 2, "search must return all accounts for duplicate name");
                            dupGroupsChecked++;
                        }
                    }
                }
                if (mismatchSave != null)
                {
                    WorldHostSnapshot mm = svc.InspectWorld(Path.Combine(tempRoot, "saves", mismatchSave), ctx);
                    AssertTrue(mm.NeedsOldHostSyncPrompt, "mismatch save should detect Data.Player vs playerdata mismatch");
                }
                Console.WriteLine("  [host inspect] saves=" + discoveredSaves.Count +
                    ", dupMultiUuidGroups=" + dupGroupsChecked +
                    ", mismatchSave=" + (mismatchSave != null ? "detected" : "none"));
            });

            Run("HostReplaceService replaces host on primary save copy and One-Click Restore reverts cleanly", delegate
            {
                WorkspaceContext ctx = WorkspaceLocator.Resolve(tempRoot);
                HostReplaceService svc = new HostReplaceService();
                string saveDir = Path.Combine(tempRoot, "saves", primarySave);
                WorldHostSnapshot before = svc.InspectWorld(saveDir, ctx);
                string oldHost = before.HostUuid;
                string ftbQuestsBefore = ComputeSubtreeDigest(Path.Combine(saveDir, "ftbquests"));
                string ftbTeamsBefore = ComputeSubtreeDigest(Path.Combine(saveDir, "ftbteams"));

                PlayerRecord target = null;
                foreach (PlayerRecord p in before.Players)
                {
                    if (p.ParseOk && !string.Equals(p.EffectiveUuid, oldHost, StringComparison.OrdinalIgnoreCase))
                    {
                        target = p;
                        break;
                    }
                }
                AssertTrue(target != null, "need at least one non-host playerdata file to test replacement");

                HostReplaceOptions opts = new HostReplaceOptions();
                opts.WorldDir = saveDir;
                opts.TargetPlayerFilePath = target.FilePath;
                opts.SyncOldHostToPlayerData = false;
                opts.Workspace = ctx;

                HostReplaceResult res = svc.ExecuteReplace(opts);
                AssertTrue(res.Success && res.Verified, "host replace verified on temp copy");

                WorldHostSnapshot after = svc.InspectWorld(saveDir, ctx);
                AssertTrue(string.Equals(after.HostUuid, target.EffectiveUuid, StringComparison.OrdinalIgnoreCase),
                    "host switched to selected player UUID");
                AssertTrue(string.Equals(ftbQuestsBefore, ComputeSubtreeDigest(Path.Combine(saveDir, "ftbquests")), StringComparison.Ordinal),
                    "ftbquests subtree unchanged by host replace");
                AssertTrue(string.Equals(ftbTeamsBefore, ComputeSubtreeDigest(Path.Combine(saveDir, "ftbteams")), StringComparison.Ordinal),
                    "ftbteams subtree unchanged by host replace");

                BackupRestoreService restoreSvc = new BackupRestoreService();
                List<BackupRecord> backups = restoreSvc.ListRecentBackups(ctx);
                AssertTrue(backups.Count >= 1 && backups[0].Type == BackupRecordType.HostReplace, "host replace backup listed");
                RestoreResult rr = restoreSvc.RestoreBackup(backups[0]);
                AssertTrue(rr.Success, "restore host replace ok: " + rr.Message);
                AssertTrue(string.Equals(svc.InspectWorld(saveDir, ctx).HostUuid, oldHost, StringComparison.OrdinalIgnoreCase),
                    "host restored to original UUID");
            });

            Run("XaeroTemplateScanner scans multiplayer templates and servers.dat", delegate
            {
                WorkspaceContext ctx = WorkspaceLocator.Resolve(tempRoot);
                List<MultiplayerTemplate> templates = XaeroTemplateScanner.ScanMultiplayerTemplates(ctx.XaeroRoot, ctx.ServersDatPath);
                if (mpTemplate != null)
                {
                    AssertTrue(templates.Count >= 1, "at least one template expected");
                    AssertTrue(mpTemplate.ExistsOnDisk, "template exists on disk");
                    AssertTrue(!string.IsNullOrEmpty(mpTemplate.ServerSuffix), "server suffix parsed");
                    AssertTrue(!string.IsNullOrEmpty(mpTemplate.DetectedWorldId), "detected world id parsed");
                    Console.WriteLine("  [template ok] suffix=" + mpTemplate.ServerSuffix +
                        ", worldId=" + mpTemplate.DetectedWorldId +
                        ", hasDisplayName=" + (!string.IsNullOrEmpty(mpTemplate.ServerDisplayName)));
                }
                else
                {
                    Console.WriteLine("  [template skip] no on-disk Multiplayer_* template with detected world ID");
                }
            });

            Run("Xaero Host->Guest converts primary save, keeps all minimap dims, writes full-mesh connections, and restores", delegate
            {
                WorkspaceContext ctx = WorkspaceLocator.Resolve(tempRoot);
                XaeroConversionService svc = new XaeroConversionService();

                ConversionOptions opts = new ConversionOptions();
                opts.XaeroRoot = ctx.XaeroRoot;
                opts.SaveName = primarySave;
                opts.Direction = ConversionDirection.HostToGuest;
                opts.WorldId = worldId;
                opts.ServerAddress = targetIp;
                opts.ReplaceExistingTarget = true;
                opts.AllowIncompleteDimensions = true;

                ValidationResult v = svc.Validate(opts);
                AssertTrue(!v.HasErrors, "validate ok: " + string.Join(" | ", v.Errors.ToArray()));
                AssertTrue(v.ConvertedDimensions.Count >= 1, "at least 1 converted wm dim expected");
                int expectedWmConns = v.ConvertedDimensions.Count * (v.ConvertedDimensions.Count - 1) / 2;
                AssertTrue(v.PlannedWorldMapConnections == expectedWmConns,
                    "expected C(n,2)=" + expectedWmConns + " wm connections, got " + v.PlannedWorldMapConnections);

                string srcMm = Path.Combine(ctx.XaeroRoot, "minimap", primarySave);
                int expectedMmDims = Directory.Exists(srcMm) ? CountMinimapWaypointDims(srcMm) : 0;
                AssertTrue(v.MinimapWaypointDimensions.Count == expectedMmDims,
                    "all minimap waypoint dims preserved, expected=" + expectedMmDims + " got=" + v.MinimapWaypointDimensions.Count);

                ConversionResult res = svc.Execute(opts, null);
                AssertTrue(res.Success, "execute host->guest ok: " + string.Join(" | ", res.Log.ToArray()));

                string targetWm = Path.Combine(ctx.XaeroRoot, "world-map", targetFolderName);
                string targetMm = Path.Combine(ctx.XaeroRoot, "minimap", targetFolderName);

                int wmConnCount = CountConnectionLines(Path.Combine(targetWm, "server_config.txt"));
                AssertTrue(wmConnCount == expectedWmConns, "expected " + expectedWmConns + " wm connection lines, got " + wmConnCount);

                if (expectedMmDims > 0)
                {
                    string[] mmDims = Directory.GetDirectories(targetMm, "dim%*");
                    AssertTrue(mmDims.Length == expectedMmDims,
                        "expected all " + expectedMmDims + " minimap dim dirs preserved, got " + mmDims.Length);
                    foreach (string d in mmDims)
                    {
                        if (File.Exists(Path.Combine(srcMm, Path.GetFileName(d), "waypoints.txt")))
                        {
                            AssertTrue(File.Exists(Path.Combine(d, "mw$" + worldId + "_1.txt")),
                                "missing renamed waypoint in " + Path.GetFileName(d));
                        }
                    }
                    string mmCfgPath = Path.Combine(targetMm, "config.txt");
                    if (File.Exists(mmCfgPath))
                    {
                        string mmCfg = File.ReadAllText(mmCfgPath);
                        AssertTrue(mmCfg.Contains("usingMultiworldDetection:false"), "mm usingMultiworldDetection:false");
                        AssertTrue(mmCfg.Contains("ignoreServerLevelId:false"), "mm ignoreServerLevelId:false");
                        AssertTrue(!mmCfg.Contains("defaultMultiworldId:"), "mm no defaultMultiworldId:");
                    }
                }

                BackupRestoreService restoreSvc = new BackupRestoreService();
                BackupRecord latest = restoreSvc.ListRecentBackups(ctx)[0];
                AssertTrue(latest.Type == BackupRecordType.XaeroHostToGuest, "latest is XaeroHostToGuest");
                RestoreResult rr = restoreSvc.RestoreBackup(latest);
                AssertTrue(rr.Success, "restore host->guest ok: " + rr.Message);
                AssertTrue(HasAnyConvertedDim(Path.Combine(ctx.XaeroRoot, "world-map", primarySave)),
                    "source cm$converted restored");
                if (mpTemplate != null)
                {
                    AssertTrue(Directory.Exists(Path.Combine(ctx.XaeroRoot, "world-map", targetFolderName)),
                        "previous multiplayer slot restored");
                }
            });

            Run("Xaero Guest->Host cleans residual mw$default_1.txt and connection lines, then restores", delegate
            {
                if (mpTemplate == null)
                {
                    Console.WriteLine("  [skip] no multiplayer template available");
                    return;
                }
                WorkspaceContext ctx = WorkspaceLocator.Resolve(tempRoot);
                string mpFolder = mpTemplate.FolderName;
                string mpWm = Path.Combine(ctx.XaeroRoot, "world-map", mpFolder);
                string mpMm = Path.Combine(ctx.XaeroRoot, "minimap", mpFolder);
                string mpWid = mpTemplate.DetectedWorldId;

                File.AppendAllText(Path.Combine(mpWm, "server_config.txt"),
                    "\r\nconnection:minecraft$overworld/mw$" + mpWid + ":minecraft$the_nether/mw$" + mpWid + "\r\n");
                string dim0 = Path.Combine(mpMm, "dim%0");
                Directory.CreateDirectory(dim0);
                File.WriteAllText(Path.Combine(dim0, "mw$default_1.txt"), "stale");

                XaeroConversionService svc = new XaeroConversionService();
                ConversionOptions opts = new ConversionOptions();
                opts.XaeroRoot = ctx.XaeroRoot;
                opts.SaveName = mpFolder;
                opts.Direction = ConversionDirection.GuestToHost;
                opts.TargetWorldName = "RestoredTestWorld";
                string stub = Path.Combine(tempRoot,"saves",opts.TargetWorldName);
                AssertTrue(CopyNonEmptyMcas(Path.Combine(fixtureRoot, "saves", primarySave, "region"),
                    Path.Combine(stub, "region"), 1) > 0, "test world needs an actual overworld region");
                File.WriteAllText(Path.Combine(stub,"xaeromap.txt"),"id:" + mpWid);
                File.Copy(Path.Combine(tempRoot,"saves",primarySave,"level.dat"),Path.Combine(stub,"level.dat"));

                ValidationResult v = svc.Validate(opts);
                AssertTrue(!v.HasErrors, "guest->host validate ok: " + string.Join(" | ", v.Errors.ToArray()));
                AssertTrue(v.DetectedWorldId == mpWid, "detected id matches template");
                AssertTrue(v.ResidualWaypointFiles.Count >= 1, "residual detected");

                ConversionResult res = svc.Execute(opts, null);
                AssertTrue(res.Success, "guest->host execute ok: " + string.Join(" | ", res.Log.ToArray()));
                string targetWm = Path.Combine(ctx.XaeroRoot, "world-map", "RestoredTestWorld");
                string targetMm = Path.Combine(ctx.XaeroRoot, "minimap", "RestoredTestWorld");
                AssertTrue(!File.ReadAllText(Path.Combine(targetWm, "server_config.txt")).Contains("connection:"),
                    "wm connection cleaned");
                AssertTrue(File.Exists(Path.Combine(targetMm, "dim%0", "waypoints.txt")), "exact waypoint restored");
                AssertTrue(!File.Exists(Path.Combine(targetMm, "dim%0", "mw$default_1.txt")), "residual moved to backup");

                BackupRestoreService restoreSvc = new BackupRestoreService();
                BackupRecord latest = restoreSvc.ListRecentBackups(ctx)[0];
                RestoreResult rr = restoreSvc.RestoreBackup(latest);
                AssertTrue(rr.Success, "restore guest->host ok: " + rr.Message);
                AssertTrue(File.Exists(Path.Combine(dim0, "mw$default_1.txt")), "residual restored");
            });

            Run("XaeroRegionVerifier validates real native cm$converted zips (read-only)", delegate
            {
                string wmBase = Path.Combine(fixtureRoot, "xaero", "world-map", primarySave);
                List<string> samples = FindNativeRegionZips(wmBase, 4);
                AssertTrue(samples.Count > 0, "expected at least one native cm$converted zip");
                foreach (string zip in samples)
                {
                    XaeroRegionVerifyResult vr = XaeroRegionVerifier.VerifyZip(zip);
                    AssertTrue(vr.IsValid, "native zip invalid: " + Path.GetFileName(zip) + " -> " + vr.ErrorMessage);
                    AssertTrue(vr.MajorVersion == 6 && vr.MinorVersion == 8, "expected v6.8");
                    AssertTrue(vr.BytesConsumed == vr.RawByteLength, "exact EOF");
                    Console.WriteLine("  [native ok] " + Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(zip))) +
                        "/" + Path.GetFileName(zip) + " tiles=" + vr.LoadedTileCount +
                        " pal=" + vr.BlockPaletteCount + " biomes=" + vr.BiomePaletteCount +
                        " overlays=" + vr.OverlayCount + " h=[" + vr.MinHeight + ".." + vr.MaxHeight + "]");
                }
            });

            Run("Same-region cross-check (Overworld r.0.0.mca vs native 0_0.zip, Nether ceiling penetration)", delegate
            {
                string saveDir = Path.Combine(fixtureRoot, "saves", primarySave);
                string owMca = Path.Combine(saveDir, "region", "r.0.0.mca");
                string owNativeZip = Path.Combine(fixtureRoot, "xaero", "world-map", primarySave, "null", "cm$converted", "0_0.zip");
                if (File.Exists(owMca) && File.Exists(owNativeZip))
                {
                    string owOffZip = Path.Combine(tempRoot, "crosscheck_ow_0_0.zip");
                    Stopwatch sw = Stopwatch.StartNew();
                    AnvilRegionReadSummary owSum;
                    ScannedRegion owReg = ChunkSurfaceScanner.ScanMcaFile(owMca, 0, 0, false, "null", CancellationToken.None, out owSum);
                    XaeroRegionWriteResult owWr = XaeroRegionWriter.WriteRegionZip(owReg, owOffZip);
                    sw.Stop();
                    AssertTrue(owWr.Written, "ow offline zip written");
                    XaeroRegionVerifyResult owOffVr = XaeroRegionVerifier.VerifyZip(owOffZip);
                    AssertTrue(owOffVr.IsValid, "ow offline zip verified: " + owOffVr.ErrorMessage);
                    XaeroRegionVerifyResult owNatVr = XaeroRegionVerifier.VerifyZip(owNativeZip);
                    AssertTrue(owNatVr.IsValid, "ow native zip verified");

                    int both = 0, either = 0;
                    double absDiffSum = 0;
                    for (int x = 0; x < 32; x++)
                    {
                        for (int z = 0; z < 32; z++)
                        {
                            bool a = owNatVr.LoadedTileMask[x, z];
                            bool b = owOffVr.LoadedTileMask[x, z];
                            if (a || b) either++;
                            if (a && b)
                            {
                                both++;
                                absDiffSum += Math.Abs(owNatVr.TileMeanHeights[x, z] - owOffVr.TileMeanHeights[x, z]);
                            }
                        }
                    }
                    double overlap = either > 0 ? (both * 100.0 / either) : 0;
                    double meanDiff = both > 0 ? (absDiffSum / both) : 0;
                    int biomeOverlap = 0;
                    foreach (string bm in owNatVr.BiomesSeen)
                    {
                        if (owOffVr.BiomesSeen.Contains(bm)) biomeOverlap++;
                    }
                    Console.WriteLine(string.Format(
                        "  [crosscheck OW r.0.0] {0}ms | overlap={1:F1}% ({2}/{3}) | mean|dH|={4:F2} | biomeOverlap={5}/{6} | corrupted={7}",
                        sw.ElapsedMilliseconds, overlap, both, either, meanDiff, biomeOverlap, owNatVr.BiomesSeen.Count, owSum.CorruptedChunks));
                    AssertTrue(overlap >= 98.0, "expected >=98% tile overlap, got " + overlap.ToString("F1"));
                    AssertTrue(biomeOverlap >= 1, "expected biome overlap");
                }
                else
                {
                    Console.WriteLine("  [crosscheck OW skip] r.0.0.mca or native 0_0.zip not present");
                }

                string neMca = Path.Combine(saveDir, "DIM-1", "region", "r.0.0.mca");
                if (File.Exists(neMca))
                {
                    string neOffZip = Path.Combine(tempRoot, "crosscheck_ne_0_0.zip");
                    Stopwatch sw = Stopwatch.StartNew();
                    AnvilRegionReadSummary neSum;
                    ScannedRegion neReg = ChunkSurfaceScanner.ScanMcaFile(neMca, 0, 0, true, "DIM-1", CancellationToken.None, out neSum);
                    XaeroRegionWriteResult neWr = XaeroRegionWriter.WriteRegionZip(neReg, neOffZip);
                    sw.Stop();
                    AssertTrue(neWr.Written, "nether offline zip written");
                    XaeroRegionVerifyResult neOffVr = XaeroRegionVerifier.VerifyZip(neOffZip);
                    AssertTrue(neOffVr.IsValid, "nether offline zip verified: " + neOffVr.ErrorMessage);
                    double sumH = 0; int cntH = 0;
                    for (int x = 0; x < 32; x++)
                        for (int z = 0; z < 32; z++)
                            if (neOffVr.LoadedTileMask[x, z]) { sumH += neOffVr.TileMeanHeights[x, z]; cntH++; }
                    double avgNetherH = cntH > 0 ? sumH / cntH : 127;
                    Console.WriteLine(string.Format(
                        "  [crosscheck DIM-1 r.0.0 ceiling] {0}ms | tiles={1} | avgFloorH={2:F1} | h=[{3}..{4}] | corrupted={5}",
                        sw.ElapsedMilliseconds, neOffVr.LoadedTileCount, avgNetherH, neOffVr.MinHeight, neOffVr.MaxHeight, neSum.CorruptedChunks));
                    AssertTrue(avgNetherH < 120.0, "nether ceiling penetration should yield cavern floor < 120, got " + avgNetherH.ToString("F1"));
                }
                else
                {
                    Console.WriteLine("  [crosscheck DIM-1 skip] DIM-1/region/r.0.0.mca not present");
                }
            });

            // Discover up to 2 incomplete world-map dimensions with real non-empty .mca files
            List<string> stagedOfflineDims = new List<string>();
            int stagedMcaTotal = 0;
            {
                string srcSave = Path.Combine(fixtureRoot, "saves", primarySave);
                string dstSave = Path.Combine(tempRoot, "saves", primarySave);
                string wmSaveDir = Path.Combine(tempRoot, "xaero", "world-map", primarySave);
                if (Directory.Exists(wmSaveDir))
                {
                    string[] dimDirs = Directory.GetDirectories(wmSaveDir);
                    Array.Sort(dimDirs, StringComparer.OrdinalIgnoreCase);
                    foreach (string dd in dimDirs)
                    {
                        if (stagedOfflineDims.Count >= 2) break;
                        string dimName = Path.GetFileName(dd);
                        if (Directory.Exists(Path.Combine(dd, "cm$converted"))) continue;
                        string srcRegDir = DimensionRegionLocator.ResolveRegionDirectory(srcSave, dimName);
                        if (!Directory.Exists(srcRegDir)) continue;
                        List<RegionFileEntry> nonEmpty = DimensionRegionLocator.FindNonEmptyRegionFiles(srcRegDir);
                        if (nonEmpty.Count == 0) continue;
                        string dstRegDir = DimensionRegionLocator.ResolveRegionDirectory(dstSave, dimName);
                        int copied = CopyNonEmptyMcas(srcRegDir, dstRegDir, 16);
                        if (copied > 0)
                        {
                            stagedOfflineDims.Add(dimName);
                            stagedMcaTotal += copied;
                        }
                    }
                }
            }

            Run("Dynamic missing dims E2E hybrid conversion, verify & restore", delegate
            {
                if (stagedOfflineDims.Count == 0)
                {
                    Console.WriteLine("  [skip] no incomplete world-map dimensions with .mca files found");
                    return;
                }
                WorkspaceContext ctx = WorkspaceLocator.Resolve(tempRoot);
                XaeroConversionService svc = new XaeroConversionService();
                ConversionOptions opts = new ConversionOptions();
                opts.XaeroRoot = ctx.XaeroRoot;
                opts.SaveName = primarySave;
                opts.Direction = ConversionDirection.HostToGuest;
                opts.WorldId = worldId;
                opts.ServerAddress = targetIp;
                opts.ReplaceExistingTarget = true;
                opts.AllowIncompleteDimensions = true;
                opts.EnableOfflineMcaGeneration = true;

                ValidationResult v = svc.Validate(opts);
                AssertTrue(!v.HasErrors, "hybrid validate ok: " + string.Join(" | ", v.Errors.ToArray()));
                AssertTrue(v.OfflineGeneratableDimensions.Count == stagedOfflineDims.Count,
                    "expected " + stagedOfflineDims.Count + " offline dims, got " + v.OfflineGeneratableDimensions.Count);
                int totalDims = v.ConvertedDimensions.Count + v.OfflineGeneratableDimensions.Count;
                int expectedConns = totalDims * (totalDims - 1) / 2;
                AssertTrue(v.PlannedWorldMapConnections == expectedConns,
                    "expected C(" + totalDims + ",2)=" + expectedConns + " wm connections, got " + v.PlannedWorldMapConnections);

                Stopwatch sw = Stopwatch.StartNew();
                int progressHits = 0;
                ConversionResult res = svc.Execute(
                    opts,
                    null,
                    delegate(ConversionProgress cp) { progressHits++; },
                    CancellationToken.None);
                sw.Stop();
                AssertTrue(res.Success, "hybrid E2E execute ok: " + string.Join(" | ", res.Log.ToArray()));
                AssertTrue(progressHits == stagedMcaTotal, "determinate progress hit for every mca");

                string targetWm = Path.Combine(ctx.XaeroRoot, "world-map", targetFolderName);
                int totalVerified = 0;
                foreach (string d in stagedOfflineDims)
                {
                    string mwDir = Path.Combine(targetWm, d, "mw$" + worldId);
                    AssertTrue(Directory.Exists(mwDir), "missing mw dir for " + d);
                    string[] zips = Directory.GetFiles(mwDir, "*.zip");
                    AssertTrue(zips.Length > 0, "expected generated zips for " + d);
                    foreach (string z in zips)
                    {
                        XaeroRegionVerifyResult vr = XaeroRegionVerifier.VerifyZip(z);
                        AssertTrue(vr.IsValid, "generated zip failed verify: " + z + " -> " + vr.ErrorMessage);
                        totalVerified++;
                    }
                }
                int wmConnCount = CountConnectionLines(Path.Combine(targetWm, "server_config.txt"));
                AssertTrue(wmConnCount == expectedConns, "expected " + expectedConns + " wm connections, got " + wmConnCount);
                Console.WriteLine(string.Format(
                    "  [hybrid E2E] {0}ms | stagedDims={1} | mcas={2} | verifiedZips={3}/{3} | conns={4}",
                    sw.ElapsedMilliseconds, stagedOfflineDims.Count, stagedMcaTotal, totalVerified, wmConnCount));

                BackupRestoreService restoreSvc = new BackupRestoreService();
                BackupRecord latest = restoreSvc.ListRecentBackups(ctx)[0];
                RestoreResult rr = restoreSvc.RestoreBackup(latest);
                AssertTrue(rr.Success, "restore hybrid E2E ok: " + rr.Message);
                foreach (string d in stagedOfflineDims)
                {
                    AssertTrue(!Directory.Exists(Path.Combine(ctx.XaeroRoot, "world-map", primarySave, d, "mw$" + worldId)),
                        "offline mw$ removed on restore for " + d);
                }
            });

            Run("Auto-read xaeromap.txt + IP:port + Copy/Export + offline MCA leaves source xaero/ byte-identical", delegate
            {
                string saveDir = Path.Combine(tempRoot, "saves", primarySave);
                string autoId;
                bool hasAutoId = XaeroTemplateScanner.TryReadWorldIdFromSave(saveDir, out autoId);
                string xaeroDir = Path.Combine(tempRoot, "xaero");
                string beforeXaeroSnap = CaptureFullSha256Snapshot(xaeroDir);
                string exportRoot = Path.Combine(Path.GetTempPath(), "FixtureExport_" + Guid.NewGuid().ToString("N"));
                try
                {
                    ConversionOptions opts = new ConversionOptions
                    {
                        XaeroRoot = xaeroDir,
                        SaveName = primarySave,
                        Direction = ConversionDirection.HostToGuest,
                        OutputMode = ConversionOutputMode.CopyPreserveSource,
                        CustomExportXaeroRoot = exportRoot,
                        WorldId = hasAutoId ? "" : worldId,
                        ServerAddress = targetIp + ":25565",
                        EnableOfflineMcaGeneration = stagedOfflineDims.Count > 0,
                        AllowIncompleteDimensions = true
                    };

                    XaeroConversionService svc = new XaeroConversionService();
                    ValidationResult v = svc.Validate(opts);
                    AssertTrue(!v.HasErrors, "export validate ok: " + string.Join(" | ", v.Errors.ToArray()));
                    if (hasAutoId)
                    {
                        AssertTrue(v.EffectiveWorldId == autoId, "auto-filled effective world id");
                    }
                    AssertTrue(v.TargetSaveName == targetFolderName, "port stripped cleanly");
                    AssertTrue(v.IsCustomExport, "custom export flagged");

                    ConversionResult res = svc.Execute(opts, null);
                    AssertTrue(res.Success, "copy+export ok: " + string.Join(" | ", res.Log.ToArray()));

                    string afterXaeroSnap = CaptureFullSha256Snapshot(xaeroDir);
                    AssertTrue(string.Equals(beforeXaeroSnap, afterXaeroSnap, StringComparison.Ordinal),
                        "source tempRoot/xaero changed during custom export copy mode!");

                    string expWm = Path.Combine(exportRoot, "xaero", "world-map", targetFolderName);
                    AssertTrue(File.Exists(Path.Combine(exportRoot, "使用说明.txt")), "使用说明.txt generated at export root");
                    AssertTrue(!Directory.Exists(Path.Combine(exportRoot, "xaero", "xaero")), "no xaero/xaero nesting");
                    int expectedDims = v.ConvertedDimensions.Count + v.OfflineGeneratableDimensions.Count;
                    AssertTrue(Directory.GetDirectories(expWm).Length == expectedDims, "exported dims match plan");

                    int wmConns = CountConnectionLines(Path.Combine(expWm, "server_config.txt"));
                    int expectedConns = expectedDims * (expectedDims - 1) / 2;
                    AssertTrue(wmConns == expectedConns, "exported server_config.txt connections match C(n,2)");

                    int verifiedCount = 0;
                    string effId = hasAutoId ? autoId : worldId;
                    foreach (string dim in stagedOfflineDims)
                    {
                        string[] zips = Directory.GetFiles(Path.Combine(expWm, dim, "mw$" + effId), "*.zip");
                        AssertTrue(zips.Length > 0, "expected zips in exported " + dim);
                        foreach (string z in zips)
                        {
                            AssertTrue(XaeroRegionVerifier.VerifyZip(z).IsValid, "exported zip invalid: " + z);
                            verifiedCount++;
                        }
                    }
                    Console.WriteLine("  [export ok] dims=" + expectedDims + ", conns=" + wmConns +
                        ", autoId=" + hasAutoId + ", verifiedOfflineZips=" + verifiedCount +
                        ", source xaero/ 100% untouched");
                }
                finally
                {
                    TryDelete(exportRoot);
                }
            });

            Run("GuestToGuest (same-ID + FilterDeathWaypoints + changed-ID) on copy & restore", delegate
            {
                if (mpTemplate == null)
                {
                    Console.WriteLine("  [skip] no multiplayer template available");
                    return;
                }
                WorkspaceContext ctx = WorkspaceLocator.Resolve(tempRoot);
                XaeroConversionService svc = new XaeroConversionService();
                BackupRestoreService restoreSvc = new BackupRestoreService();
                string mpFolder = mpTemplate.FolderName;
                string mpWid = mpTemplate.DetectedWorldId;
                string origWpPath = Path.Combine(ctx.XaeroRoot, "minimap", mpFolder, "dim%0", "mw$" + mpWid + "_1.txt");
                bool hadOrigWp = File.Exists(origWpPath);
                string origWpContent = hadOrigWp ? File.ReadAllText(origWpPath) : null;

                ConversionOptions sameOpts = new ConversionOptions
                {
                    XaeroRoot = ctx.XaeroRoot,
                    SaveName = mpFolder,
                    Direction = ConversionDirection.GuestToGuest,
                    OutputMode = ConversionOutputMode.InPlaceMove,
                    ServerAddress = "198.51.100.20:25565",
                    FilterDeathWaypoints = true
                };
                ConversionResult r1 = svc.Execute(sameOpts, null);
                AssertTrue(r1.Success, "G2G same-ID ok: " + string.Join(" | ", r1.Log.ToArray()));
                string movedWpPath = Path.Combine(ctx.XaeroRoot, "minimap", "Multiplayer_198.51.100.20", "dim%0", "mw$" + mpWid + "_1.txt");
                if (hadOrigWp)
                {
                    string newWpContent = File.ReadAllText(movedWpPath);
                    AssertTrue(!newWpContent.Contains("gui.xaero_deathpoint"), "all deathpoints removed");
                }

                BackupRecord b1 = restoreSvc.ListRecentBackups(ctx)[0];
                AssertTrue(b1.Type == BackupRecordType.XaeroGuestToGuest, "backup type XaeroGuestToGuest");
                AssertTrue(restoreSvc.RestoreBackup(b1).Success, "restore G2G same-ID ok");
                if (hadOrigWp)
                {
                    AssertTrue(string.Equals(origWpContent, File.ReadAllText(origWpPath), StringComparison.Ordinal),
                        "original waypoints restored verbatim");
                }

                ConversionOptions diffOpts = new ConversionOptions
                {
                    XaeroRoot = ctx.XaeroRoot,
                    SaveName = mpFolder,
                    Direction = ConversionDirection.GuestToGuest,
                    OutputMode = ConversionOutputMode.InPlaceMove,
                    WorldId = "-999888",
                    ServerAddress = "198.51.100.20:25565"
                };
                ConversionResult r2 = svc.Execute(diffOpts, null);
                AssertTrue(r2.Success, "G2G changed-ID ok: " + string.Join(" | ", r2.Log.ToArray()));
                AssertTrue(Directory.Exists(Path.Combine(ctx.XaeroRoot, "world-map", "Multiplayer_198.51.100.20", "null", "mw$-999888")) ||
                    Directory.GetDirectories(Path.Combine(ctx.XaeroRoot, "world-map", "Multiplayer_198.51.100.20")).Length > 0,
                    "changed-ID target created");
                if (hadOrigWp)
                {
                    AssertTrue(File.Exists(Path.Combine(ctx.XaeroRoot, "minimap", "Multiplayer_198.51.100.20", "dim%0", "mw$-999888_1.txt")),
                        "mw$-999888_1.txt created");
                }

                BackupRecord b2 = restoreSvc.ListRecentBackups(ctx)[0];
                AssertTrue(restoreSvc.RestoreBackup(b2).Success, "restore G2G changed-ID ok");
                if (hadOrigWp)
                {
                    AssertTrue(File.Exists(origWpPath), "original waypoint file restored");
                }
            });

            Run("SelectedOfflineDimensions generates ONLY first offline dim and restores", delegate
            {
                if (stagedOfflineDims.Count < 2)
                {
                    Console.WriteLine("  [skip] fewer than 2 offline dims staged");
                    return;
                }
                string keepDim = stagedOfflineDims[0];
                string skipDim = stagedOfflineDims[1];
                WorkspaceContext ctx = WorkspaceLocator.Resolve(tempRoot);
                XaeroConversionService svc = new XaeroConversionService();
                ConversionOptions opts = new ConversionOptions
                {
                    XaeroRoot = ctx.XaeroRoot,
                    SaveName = primarySave,
                    Direction = ConversionDirection.HostToGuest,
                    OutputMode = ConversionOutputMode.CopyPreserveSource,
                    WorldId = worldId,
                    ServerAddress = "203.0.113.30:25565",
                    EnableOfflineMcaGeneration = true,
                    AllowIncompleteDimensions = true,
                    SelectedOfflineDimensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { keepDim }
                };
                ValidationResult v = svc.Validate(opts);
                AssertTrue(!v.HasErrors, "validate ok: " + string.Join(" | ", v.Errors.ToArray()));
                AssertTrue(v.AllDiscoverableOfflineDimensions.Count == stagedOfflineDims.Count, "discoverable dims match");
                AssertTrue(v.OfflineGeneratableDimensions.Count == 1 &&
                    string.Equals(v.OfflineGeneratableDimensions[0].DimensionName, keepDim, StringComparison.OrdinalIgnoreCase),
                    "only selected dim enabled");
                AssertTrue(v.IncompleteDimensions.Contains(skipDim), "unselected dim skipped");

                ConversionResult res = svc.Execute(opts, null);
                AssertTrue(res.Success, "execute ok: " + string.Join(" | ", res.Log.ToArray()));
                string dstWm = Path.Combine(ctx.XaeroRoot, "world-map", "Multiplayer_203.0.113.30");
                AssertTrue(Directory.Exists(Path.Combine(dstWm, keepDim, "mw$" + worldId)), "selected dim generated");
                AssertTrue(!Directory.Exists(Path.Combine(dstWm, skipDim)), "unselected dim skipped in world-map");

                BackupRestoreService restoreSvc = new BackupRestoreService();
                AssertTrue(restoreSvc.RestoreBackup(restoreSvc.ListRecentBackups(ctx)[0]).Success, "restore copy ok");
            });

            Run("HostSyncOnly on mismatched save matches after sync and restores cleanly", delegate
            {
                if (mismatchSave == null)
                {
                    Console.WriteLine("  [skip] no save with Data.Player vs playerdata mismatch found");
                    return;
                }
                WorkspaceContext ctx = WorkspaceLocator.Resolve(tempRoot);
                HostReplaceService svc = new HostReplaceService();
                string saveDir = Path.Combine(tempRoot, "saves", mismatchSave);
                WorldHostSnapshot before = svc.InspectWorld(saveDir, ctx);
                AssertTrue(before.NeedsOldHostSyncPrompt, "mismatch save starts mismatched");
                AssertTrue(before.OldHostPlayerDataSummary != null, "OldHostPlayerDataSummary extracted");

                HostReplaceResult syncRes = svc.SyncCurrentHostToPlayerData(saveDir, ctx, null);
                AssertTrue(syncRes.Success && syncRes.Verified && syncRes.OldHostSyncPerformed, "HostSyncOnly ok");

                WorldHostSnapshot after = svc.InspectWorld(saveDir, ctx);
                AssertTrue(after.OldHostSyncStatus == OldHostSyncStatus.Matches, "status matches after sync");

                BackupRestoreService restoreSvc = new BackupRestoreService();
                BackupRecord rec = restoreSvc.ListRecentBackups(ctx)[0];
                AssertTrue(rec.Type == BackupRecordType.HostSyncOnly, "backup type HostSyncOnly");
                AssertTrue(restoreSvc.RestoreBackup(rec).Success, "restore HostSyncOnly ok");

                WorldHostSnapshot restored = svc.InspectWorld(saveDir, ctx);
                AssertTrue(restored.NeedsOldHostSyncPrompt, "mismatch state restored cleanly");
            });
        }
        finally
        {
            TryDelete(tempRoot);
            string postSnapshot = CaptureFixtureSnapshot(fixtureRoot);
            if (!string.Equals(preSnapshot, postSnapshot, StringComparison.Ordinal))
            {
                failed++;
                Console.WriteLine("FAIL Read-only redline violated! Fixture directory changed during tests!");
            }
            else
            {
                passed++;
                Console.WriteLine("PASS Read-only fixture redline verified: fixture directory 100% untouched & temp cleaned");
            }
        }

        Console.WriteLine();
        Console.WriteLine("Fixture Integration Tests -> Passed: " + passed + ", Failed: " + failed);
        return failed == 0 ? 0 : 1;
    }

    private static List<string> DiscoverSaveNames(string root)
    {
        List<string> result = new List<string>();
        string savesDir = Path.Combine(root, "saves");
        if (!Directory.Exists(savesDir)) return result;
        foreach (string d in Directory.GetDirectories(savesDir))
        {
            if (File.Exists(Path.Combine(d, "level.dat")))
            {
                result.Add(Path.GetFileName(d));
            }
        }
        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }

    private static string FindPrimarySave(string root, List<string> saves)
    {
        string best = null;
        int bestScore = -1;
        foreach (string save in saves)
        {
            string wmDir = Path.Combine(root, "xaero", "world-map", save);
            if (!Directory.Exists(wmDir) || !HasAnyConvertedDim(wmDir)) continue;
            int score = 0;
            if (File.Exists(Path.Combine(root, "saves", save, "xaeromap.txt"))) score += 1000;
            string pd = Path.Combine(root, "saves", save, "playerdata");
            if (Directory.Exists(pd)) score += Directory.GetFiles(pd, "*.dat").Length;
            if (score > bestScore)
            {
                bestScore = score;
                best = save;
            }
        }
        return best;
    }

    private static string FindMismatchSave(string root, List<string> saves, WorkspaceContext ctx, HostReplaceService svc)
    {
        foreach (string save in saves)
        {
            WorldHostSnapshot snap = svc.InspectWorld(Path.Combine(root, "saves", save), ctx);
            if (snap.Errors.Count == 0 && snap.NeedsOldHostSyncPrompt && snap.OldHostPlayerDataSummary != null)
            {
                return save;
            }
        }
        return null;
    }

    private static MultiplayerTemplate FindPrimaryMultiplayerTemplate(WorkspaceContext ctx)
    {
        if (ctx == null || string.IsNullOrEmpty(ctx.XaeroRoot)) return null;
        List<MultiplayerTemplate> templates = XaeroTemplateScanner.ScanMultiplayerTemplates(ctx.XaeroRoot, ctx.ServersDatPath);
        foreach (MultiplayerTemplate t in templates)
        {
            if (t.ExistsOnDisk && !string.IsNullOrEmpty(t.DetectedWorldId))
            {
                return t;
            }
        }
        return null;
    }

    private static bool HasAnyConvertedDim(string wmSaveDir)
    {
        if (!Directory.Exists(wmSaveDir)) return false;
        foreach (string d in Directory.GetDirectories(wmSaveDir))
        {
            if (Directory.Exists(Path.Combine(d, "cm$converted"))) return true;
        }
        return false;
    }

    private static int CountMinimapWaypointDims(string mmSaveDir)
    {
        if (!Directory.Exists(mmSaveDir)) return 0;
        int count = 0;
        foreach (string d in Directory.GetDirectories(mmSaveDir, "dim%*"))
        {
            if (File.Exists(Path.Combine(d, "waypoints.txt"))) count++;
        }
        return count;
    }

    private static int CountConnectionLines(string configPath)
    {
        if (!File.Exists(configPath)) return 0;
        int count = 0;
        foreach (string line in File.ReadAllLines(configPath))
        {
            if (line.StartsWith("connection:", StringComparison.Ordinal)) count++;
        }
        return count;
    }

    private static List<string> FindNativeRegionZips(string wmSaveDir, int maxCount)
    {
        List<string> results = new List<string>();
        if (!Directory.Exists(wmSaveDir)) return results;
        string[] dims = Directory.GetDirectories(wmSaveDir);
        Array.Sort(dims, StringComparer.OrdinalIgnoreCase);
        foreach (string d in dims)
        {
            string cm = Path.Combine(d, "cm$converted");
            if (!Directory.Exists(cm)) continue;
            string[] zips = Directory.GetFiles(cm, "*.zip");
            Array.Sort(zips, StringComparer.OrdinalIgnoreCase);
            foreach (string z in zips)
            {
                results.Add(z);
                if (results.Count >= maxCount) return results;
            }
        }
        return results;
    }

    private static string CaptureFixtureSnapshot(string root)
    {
        List<string> lines = new List<string>();
        string[] subChecks = new string[]
        {
            Path.Combine(root, "usercache.json"),
            Path.Combine(root, "usernamecache.json"),
            Path.Combine(root, "servers.dat")
        };
        foreach (string f in subChecks)
        {
            if (File.Exists(f))
            {
                FileInfo fi = new FileInfo(f);
                lines.Add(f + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks);
            }
        }
        AddDirSnapshot(Path.Combine(root, "saves"), lines, false);
        AddDirSnapshot(Path.Combine(root, "xaero"), lines, true);
        lines.Sort(StringComparer.OrdinalIgnoreCase);
        return string.Join("\n", lines.ToArray());
    }

    private static void AddDirSnapshot(string dir, List<string> lines, bool recursive)
    {
        if (!Directory.Exists(dir)) return;
        foreach (string d in Directory.GetDirectories(dir))
        {
            lines.Add("D|" + d);
            if (recursive)
            {
                AddDirSnapshot(d, lines, true);
            }
            else
            {
                string lvl = Path.Combine(d, "level.dat");
                if (File.Exists(lvl))
                {
                    FileInfo fi = new FileInfo(lvl);
                    lines.Add("F|" + lvl + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks);
                }
                string xm = Path.Combine(d, "xaeromap.txt");
                if (File.Exists(xm))
                {
                    FileInfo fi = new FileInfo(xm);
                    lines.Add("F|" + xm + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks);
                }
                string pd = Path.Combine(d, "playerdata");
                if (Directory.Exists(pd))
                {
                    AddDirSnapshot(pd, lines, false);
                }
                AddMcaRegionSnapshot(Path.Combine(d, "region"), lines);
                AddMcaRegionSnapshot(Path.Combine(d, "DIM-1", "region"), lines);
                AddMcaRegionSnapshot(Path.Combine(d, "DIM1", "region"), lines);
                string dimsRoot = Path.Combine(d, "dimensions");
                if (Directory.Exists(dimsRoot))
                {
                    foreach (string ns in Directory.GetDirectories(dimsRoot))
                    {
                        foreach (string dim in Directory.GetDirectories(ns))
                        {
                            AddMcaRegionSnapshot(Path.Combine(dim, "region"), lines);
                        }
                    }
                }
            }
        }
        foreach (string f in Directory.GetFiles(dir))
        {
            FileInfo fi = new FileInfo(f);
            lines.Add("F|" + f + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks);
        }
    }

    private static void AddMcaRegionSnapshot(string regionDir, List<string> lines)
    {
        if (!Directory.Exists(regionDir)) return;
        foreach (string f in Directory.GetFiles(regionDir, "r.*.*.mca"))
        {
            FileInfo fi = new FileInfo(f);
            lines.Add("M|" + f + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks);
        }
    }

    private static int CopyNonEmptyMcas(string srcDir, string dstDir, int maxCount)
    {
        Directory.CreateDirectory(dstDir);
        List<RegionFileEntry> entries = DimensionRegionLocator.FindNonEmptyRegionFiles(srcDir);
        entries.Sort(delegate(RegionFileEntry a, RegionFileEntry b)
        {
            bool a0 = a.RegionX == 0 && a.RegionZ == 0;
            bool b0 = b.RegionX == 0 && b.RegionZ == 0;
            if (a0 != b0) return a0 ? -1 : 1;
            int cmp = a.RegionX.CompareTo(b.RegionX);
            return cmp != 0 ? cmp : a.RegionZ.CompareTo(b.RegionZ);
        });
        int count = Math.Min(maxCount, entries.Count);
        for (int i = 0; i < count; i++)
        {
            string s = entries[i].FilePath;
            File.Copy(s, Path.Combine(dstDir, Path.GetFileName(s)), true);
        }
        return count;
    }

    private static string CaptureFullSha256Snapshot(string dir)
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

    private static void CopyWorldMeta(string srcRoot, string dstRoot, string worldName)
    {
        string src = Path.Combine(srcRoot, "saves", worldName);
        string dst = Path.Combine(dstRoot, "saves", worldName);
        Directory.CreateDirectory(dst);
        File.Copy(Path.Combine(src, "level.dat"), Path.Combine(dst, "level.dat"), true);
        string xmSrc = Path.Combine(src, "xaeromap.txt");
        if (File.Exists(xmSrc))
        {
            File.Copy(xmSrc, Path.Combine(dst, "xaeromap.txt"), true);
        }
        string pdSrc = Path.Combine(src, "playerdata");
        if (Directory.Exists(pdSrc))
        {
            CopyDirectory(pdSrc, Path.Combine(dst, "playerdata"));
        }
        string ftbQuestsSrc = Path.Combine(src, "ftbquests");
        if (Directory.Exists(ftbQuestsSrc))
        {
            CopyDirectory(ftbQuestsSrc, Path.Combine(dst, "ftbquests"));
        }
        string ftbTeamsSrc = Path.Combine(src, "ftbteams");
        if (Directory.Exists(ftbTeamsSrc))
        {
            CopyDirectory(ftbTeamsSrc, Path.Combine(dst, "ftbteams"));
        }
    }

    private static string ComputeSubtreeDigest(string dir)
    {
        if (!Directory.Exists(dir)) return "MISSING";
        List<string> lines = new List<string>();
        foreach (string d in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories))
        {
            lines.Add("D|" + d.Substring(dir.Length).TrimStart('\\', '/'));
        }
        foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
        {
            lines.Add("F|" + f.Substring(dir.Length).TrimStart('\\', '/') + "|" + NbtReader.Sha256Hex(File.ReadAllBytes(f)));
        }
        lines.Sort(StringComparer.OrdinalIgnoreCase);
        return string.Join("\n", lines.ToArray());
    }

    private static void CopyFileIfExists(string srcRoot, string dstRoot, string rel)
    {
        string s = Path.Combine(srcRoot, rel);
        if (File.Exists(s))
        {
            string d = Path.Combine(dstRoot, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(d));
            File.Copy(s, d, true);
        }
    }

    private static void CopyDirectory(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (string file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), true);
        }
        foreach (string dir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(dir, Path.Combine(destinationDir, Path.GetFileName(dir)));
        }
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
}
