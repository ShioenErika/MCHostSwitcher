using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MCHostSwitcher.Core;
using MCHostSwitcher.UI;

internal static partial class V101RegressionTests
{
    private static int passed;
    private static int failed;

    private static readonly string UuidA = "11111111-1111-4111-8111-111111111111";
    private static readonly string UuidB = "22222222-2222-4222-8222-222222222222";
    private static readonly string UuidC = "33333333-3333-3333-8333-333333333333";

    [STAThread]
    private static int Main()
    {
        Run("01 clone A->B restore isolation (host + map, v2 & legacy)", Test01CloneRestoreIsolation);
        Run("02 locked level.dat + mid-commit rollback + NeedsRecovery", Test02LockedAndRollback);
        Run("03 unwritable backup root + post-commit failure", Test03UnwritableBackupAndPostCommit);
        Run("04 missing & tampered host backup before restore", Test04MissingOrTamperedHostBackup);
        Run("05 missing & tampered map backup before restore", Test05MissingOrTamperedMapBackup);
        Run("06 same-UUID refused + RestoreSelf confirm + UI default unselected", Test06SameUuidAndDefaultUnselected);
        Run("07 L(50) vs P(120) with N(80) both choices & timestamp orderings", Test07ConflictChoicesAndTimestamps);
        Run("08 WinForms XaeroConvertView clears A links when switching to B", Test08UiClearLinksOnWorldSwitch);
        Run("09 collisions blocked pre-write in Copy and InPlace", Test09CollisionsBlockedPreWrite);
        Run("10 non-empty share dir blocked + fault during Copy+Replace rolls back", Test10ShareNonEmptyAndFaultRollback);
        Run("11 share export content audit + no minimap mode", Test11ShareContentAudit);
        Run("12 blank/invalid/inside-source share path blocked", Test12BlankAndInvalidExportPath);
        Run("13 empty/corrupt/mismatch player rejected + legacy & missing Player ok", Test13PlayerValidationEdgeCases);
        Run("14 empty/0-byte/corrupt/missing-entry/mixed cm$converted", Test14NativeRegionVerification);
        Run("15 empty/missing playerdata allows HostSyncOnly create & safe restore", Test15EmptyPlayerDataSyncAndRestore);
        Run("16 GuestToHost Copy/InPlace cave ZIP policy + round-trip + GuestToGuest", Test16CaveZipPolicy);
        Run("17 delete backup size, pending refusal, legacy external .bak notice", Test17DeleteAndLegacyExternalNotice);
        Run("18 GuestToGuest same-dir same-ID vs different-ID + InspectRecord states", Test18SameDirAndInspectStates);
        Run("19 Guest-to-host cannot move without matching ID and populated region", Test19WorldIdentity);
        Run("20 Offline empty scan: partial result, undo, all empty and replacement", Test20EmptyScan);
        Run("21 Wizard badges cannot follow role or unrelated direction", Test21Wizard);
        Run("22 Compact host panel fits two rows and a three-digit level", Test22CompactHost);

        RunModernTests();
        Console.WriteLine();
        Console.WriteLine("V101 + V110 Regression Tests -> Passed: " + passed + ", Failed: " + failed);
        return failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action body)
    {
        try
        {
            HostBackup.OnStep = null;
            XaeroConversionService.OnStep = null;
            body();
            passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception ex)
        {
            failed++;
            Console.WriteLine("FAIL " + name);
            Console.WriteLine("  " + ex.Message);
        }
        finally
        {
            HostBackup.OnStep = null;
            XaeroConversionService.OnStep = null;
        }
    }

    private static void AssertTrue(bool cond, string msg)
    {
        if (!cond) throw new Exception("Assertion failed: " + msg);
    }

    private static void AssertEqual<T>(T expected, T actual, string msg)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception(msg + " (expected=" + expected + ", actual=" + actual + ")");
        }
    }

    private static void WithTemp(Action<string> action)
    {
        string dir = Path.Combine(Path.GetTempPath(), "MCHSV101_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            action(dir);
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
    }

    // ---- Test 01 ----
    private static void Test01CloneRestoreIsolation()
    {
        WithTemp(delegate(string root)
        {
            string packA = Path.Combine(root, "packA");
            string packB = Path.Combine(root, "packB");
            SetupSimpleWorld(packA, "World1", 50, 120, 80, 1000, 2000);
            SetupSimpleXaeroHost(packA, "World1", "777");

            WorkspaceContext ctxA = WorkspaceLocator.Resolve(packA);
            HostReplaceService hSvc = new HostReplaceService();
            HostReplaceResult hr = hSvc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = Path.Combine(packA, "saves", "World1"),
                TargetPlayerFilePath = Path.Combine(packA, "saves", "World1", "playerdata", UuidB + ".dat"),
                SyncOldHostToPlayerData = true,
                Workspace = ctxA
            });
            AssertTrue(hr.Success && hr.Verified, "packA host replace ok");

            XaeroConversionService xSvc = new XaeroConversionService();
            ConversionResult xr = xSvc.Execute(new ConversionOptions
            {
                XaeroRoot = Path.Combine(packA, "xaero"),
                SaveName = "World1",
                Direction = ConversionDirection.HostToGuest,
                ServerAddress = "play.example.com",
                WorldId = "777",
                OutputMode = ConversionOutputMode.CopyPreserveSource
            }, null);
            AssertTrue(xr.Success, "packA map convert ok");

            // Clone A -> B
            CopyDir(packA, packB);
            string digestABefore = DirDigest(packA);

            WorkspaceContext ctxB = WorkspaceLocator.Resolve(packB);
            BackupRestoreService br = new BackupRestoreService();
            List<BackupRecord> recsB = br.ListRecentBackups(ctxB, false);
            AssertTrue(recsB.Count == 2, "packB sees 2 backups");

            foreach (BackupRecord r in recsB)
            {
                RestoreResult rr = br.RestoreBackup(r);
                AssertTrue(rr.Success, "packB restore ok: " + rr.Message);
            }
            AssertEqual(digestABefore, DirDigest(packA), "packA completely untouched when restoring packB");
            AssertEqual(UuidA, hSvc.InspectWorld(Path.Combine(packB, "saves", "World1"), ctxB).HostUuid, "packB host reverted");
            AssertTrue(!Directory.Exists(Path.Combine(packB, "xaero", "world-map", "Multiplayer_play.example.com")),
                "packB map target removed after copy restore");

            // Legacy manifest pointing to A inside B must be read-only / refused
            string legacyDir = Path.Combine(packB, ".mc-host-switcher-backups", "legacy_host");
            Directory.CreateDirectory(legacyDir);
            string legacyLevelBak = Path.Combine(packA, "saves", "World1", "level.dat");
            WriteFile(Path.Combine(legacyDir, "backup_manifest.txt"),
                "Type=HostReplace\r\nTimestamp=2025-01-01 00:00:00\r\nWorldName=World1\r\nLevelBackupPath=" + legacyLevelBak + "\r\n");
            BackupRecord legacyRec = br.ListRecentBackups(ctxB, true).First(r => r.Legacy);
            BackupInspection insp = br.InspectRecord(legacyRec);
            AssertEqual(BackupHealthState.LegacyReadOnly, insp.HealthState, "legacy marked read-only");
            AssertTrue(!insp.CanRestore, "legacy cannot auto-restore");
            AssertTrue(!br.RestoreBackup(legacyRec).Success, "legacy restore refused");
            AssertEqual(digestABefore, DirDigest(packA), "packA untouched after legacy refusal");
        });
    }

    // ---- Test 02 ----
    private static void Test02LockedAndRollback()
    {
        WithTemp(delegate(string root)
        {
            string pack = Path.Combine(root, "pack");
            string world = SetupSimpleWorld(pack, "WorldLock", 50, 120, 80, 1000, 2000);
            string levelPath = Path.Combine(world, "level.dat");
            string oldPlayerPath = Path.Combine(world, "playerdata", UuidA + ".dat");
            byte[] lBefore = File.ReadAllBytes(levelPath);
            byte[] pBefore = File.ReadAllBytes(oldPlayerPath);

            WorkspaceContext ctx = WorkspaceLocator.Resolve(pack);
            HostReplaceService svc = new HostReplaceService();
            using (File.Open(levelPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                HostReplaceResult r = svc.ExecuteReplace(new HostReplaceOptions
                {
                    WorldDir = world,
                    TargetPlayerFilePath = Path.Combine(world, "playerdata", UuidB + ".dat"),
                    SyncOldHostToPlayerData = true,
                    Workspace = ctx
                });
                AssertTrue(!r.Success, "locked level.dat must fail");
            }
            AssertTrue(BytesEqual(lBefore, File.ReadAllBytes(levelPath)), "level.dat unchanged");
            AssertTrue(BytesEqual(pBefore, File.ReadAllBytes(oldPlayerPath)), "old playerdata unchanged on lock failure");

            // Mid-commit rollback after P applied, before L
            HostBackup.OnStep = delegate(string step)
            {
                if (step == "intent level.dat") throw new IOException("injected before L");
            };
            HostReplaceResult r2 = svc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = world,
                TargetPlayerFilePath = Path.Combine(world, "playerdata", UuidB + ".dat"),
                SyncOldHostToPlayerData = true,
                Workspace = ctx
            });
            HostBackup.OnStep = null;
            AssertTrue(!r2.Success, "injected failure fails");
            AssertTrue(BytesEqual(lBefore, File.ReadAllBytes(levelPath)), "L intact after rollback");
            AssertTrue(BytesEqual(pBefore, File.ReadAllBytes(oldPlayerPath)), "P rolled back after failure");
            string manifest2 = File.ReadAllText(Path.Combine(r2.ManifestBackupDir, "backup_manifest.txt"));
            AssertTrue(manifest2.Contains("Status=RolledBack"), "manifest marked RolledBack");
        });
    }

    // ---- Test 03 ----
    private static void Test03UnwritableBackupAndPostCommit()
    {
        WithTemp(delegate(string root)
        {
            string pack = Path.Combine(root, "pack");
            string world = SetupSimpleWorld(pack, "WorldUnw", 50, 120, 80, 1000, 2000);
            string levelPath = Path.Combine(world, "level.dat");
            string oldPlayerPath = Path.Combine(world, "playerdata", UuidA + ".dat");
            byte[] lBefore = File.ReadAllBytes(levelPath);
            byte[] pBefore = File.ReadAllBytes(oldPlayerPath);

            // Occupy backup root with a regular file so directory creation fails
            File.WriteAllText(Path.Combine(pack, ".mc-host-switcher-backups"), "blocker");
            WorkspaceContext ctx = WorkspaceLocator.Resolve(pack);
            HostReplaceService svc = new HostReplaceService();
            HostReplaceResult r = svc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = world,
                TargetPlayerFilePath = Path.Combine(world, "playerdata", UuidB + ".dat"),
                SyncOldHostToPlayerData = true,
                Workspace = ctx
            });
            AssertTrue(!r.Success, "blocked backup root fails");
            AssertTrue(BytesEqual(lBefore, File.ReadAllBytes(levelPath)), "L untouched");
            AssertTrue(BytesEqual(pBefore, File.ReadAllBytes(oldPlayerPath)), "P untouched");
            File.Delete(Path.Combine(pack, ".mc-host-switcher-backups"));

            // Post-commit verify failure rolls back
            HostBackup.OnStep = delegate(string step)
            {
                if (step == "verify") throw new IOException("injected verify failure");
            };
            HostReplaceResult r2 = svc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = world,
                TargetPlayerFilePath = Path.Combine(world, "playerdata", UuidB + ".dat"),
                SyncOldHostToPlayerData = true,
                Workspace = ctx
            });
            HostBackup.OnStep = null;
            AssertTrue(!r2.Success, "verify failure must not report success");
            AssertTrue(BytesEqual(lBefore, File.ReadAllBytes(levelPath)), "L rolled back");
            AssertTrue(BytesEqual(pBefore, File.ReadAllBytes(oldPlayerPath)), "P rolled back");
        });
    }

    // ---- Test 04 ----
    private static void Test04MissingOrTamperedHostBackup()
    {
        WithTemp(delegate(string root)
        {
            string pack = Path.Combine(root, "pack");
            string world = SetupSimpleWorld(pack, "WorldTamper", 50, 120, 80, 1000, 2000);
            WorkspaceContext ctx = WorkspaceLocator.Resolve(pack);
            HostReplaceService svc = new HostReplaceService();
            HostReplaceResult hr = svc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = world,
                TargetPlayerFilePath = Path.Combine(world, "playerdata", UuidB + ".dat"),
                SyncOldHostToPlayerData = true,
                Workspace = ctx
            });
            AssertTrue(hr.Success, "replace ok");

            byte[] lNow = File.ReadAllBytes(Path.Combine(world, "level.dat"));
            string bakP = Path.Combine(hr.ManifestBackupDir, "original", "playerdata", UuidA + ".dat");
            byte[] savedBakP = File.ReadAllBytes(bakP);

            // Missing player backup
            File.Delete(bakP);
            BackupRestoreService br = new BackupRestoreService();
            BackupRecord rec = br.ListRecentBackups(ctx, false)[0];
            AssertTrue(!br.RestoreBackup(rec).Success, "missing backup refused");
            AssertTrue(!rec.IsRestored, "not marked restored");
            AssertTrue(BytesEqual(lNow, File.ReadAllBytes(Path.Combine(world, "level.dat"))), "level.dat untouched");

            // Tampered player backup
            File.WriteAllBytes(bakP, savedBakP.Concat(new byte[] { 0xFF }).ToArray());
            BackupRecord rec2 = br.ListRecentBackups(ctx, false)[0];
            BackupInspection insp = br.InspectRecord(rec2);
            AssertEqual(BackupHealthState.MissingOrCorrupt, insp.HealthState, "tampered marked MissingOrCorrupt");
            AssertTrue(!br.RestoreBackup(rec2).Success, "tampered backup refused");
            AssertTrue(BytesEqual(lNow, File.ReadAllBytes(Path.Combine(world, "level.dat"))), "level.dat untouched");
        });
    }

    // ---- Test 05 ----
    private static void Test05MissingOrTamperedMapBackup()
    {
        WithTemp(delegate(string root)
        {
            string pack = Path.Combine(root, "pack");
            SetupSimpleXaeroHost(pack, "MapW", "777");
            string xaero = Path.Combine(pack, "xaero");
            XaeroConversionService svc = new XaeroConversionService();
            ConversionResult cr = svc.Execute(new ConversionOptions
            {
                XaeroRoot = xaero,
                SaveName = "MapW",
                Direction = ConversionDirection.HostToGuest,
                ServerAddress = "s.example.com",
                WorldId = "777",
                OutputMode = ConversionOutputMode.CopyPreserveSource
            }, null);
            AssertTrue(cr.Success, "map convert ok");

            string targetWm = Path.Combine(xaero, "world-map", "Multiplayer_s.example.com");
            // Tamper moves.log inside backup
            File.AppendAllText(Path.Combine(cr.BackupPath, "moves.log"), "tamper\n");
            WorkspaceContext ctx = WorkspaceLocator.Resolve(pack);
            BackupRestoreService br = new BackupRestoreService();
            BackupRecord rec = br.ListRecentBackups(ctx, false)[0];
            BackupInspection insp = br.InspectRecord(rec);
            AssertEqual(BackupHealthState.MissingOrCorrupt, insp.HealthState, "tampered map backup flagged");
            AssertTrue(!br.RestoreBackup(rec).Success, "tampered map restore refused");
            AssertTrue(Directory.Exists(targetWm), "target untouched");
            AssertTrue(!rec.IsRestored, "not marked restored");
        });
    }

    // ---- Test 06 ----
    private static void Test06SameUuidAndDefaultUnselected()
    {
        WithTemp(delegate(string root)
        {
            string pack = Path.Combine(root, "pack");
            string world = SetupSimpleWorld(pack, "SelfWorld", 48, 0, 80, 2000, 1000);
            WorkspaceContext ctx = WorkspaceLocator.Resolve(pack);
            HostReplaceService svc = new HostReplaceService();

            HostReplaceResult bad = svc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = world,
                TargetPlayerFilePath = Path.Combine(world, "playerdata", UuidA + ".dat"),
                Action = HostAction.Replace,
                SyncOldHostToPlayerData = false,
                Workspace = ctx
            });
            AssertTrue(!bad.Success, "same UUID replace must be refused");
            AssertEqual(48, svc.InspectWorld(world, ctx).HostPlayerSummary.XpLevel, "host xp stays 48");

            // RestoreSelf without ConfirmRestoreSelf must fail
            HostReplaceResult noConfirm = svc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = world,
                Action = HostAction.RestoreSelf,
                ConfirmRestoreSelf = false,
                Workspace = ctx
            });
            AssertTrue(!noConfirm.Success, "RestoreSelf without confirm refused");

            // RestoreSelf with confirm succeeds and can be restored
            HostReplaceResult okSelf = svc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = world,
                Action = HostAction.RestoreSelf,
                ConfirmRestoreSelf = true,
                Workspace = ctx
            });
            AssertTrue(okSelf.Success && okSelf.Verified, "RestoreSelf with confirm succeeds");
            AssertEqual(0, svc.InspectWorld(world, ctx).HostPlayerSummary.XpLevel, "host xp restored to 0 from P");

            // WinForms HostReplaceView must NOT pre-select any player
            using (HostReplaceView view = new HostReplaceView(svc, null, null))
            {
                view.Size = new System.Drawing.Size(900, 600);
                view.LoadWorkspace(ctx, new List<string> { world }, true);
                AssertEqual(0, view.PlayerListView.SelectedItems.Count, "no default player selected in HostReplaceView");
            }
        });
    }

    // ---- Test 07 ----
    private static void Test07ConflictChoicesAndTimestamps()
    {
        for (int order = 0; order < 2; order++)
        {
            long tLocal = order == 0 ? 1000 : 3000;
            long tPlayer = order == 0 ? 3000 : 1000;
            foreach (bool keepLocal in new bool[] { true, false })
            {
                WithTemp(delegate(string root)
                {
                    string pack = Path.Combine(root, "pack");
                    string world = SetupSimpleWorld(pack, "ConflictW", 50, 120, 80, tLocal, tPlayer);
                    WorkspaceContext ctx = WorkspaceLocator.Resolve(pack);
                    HostReplaceService svc = new HostReplaceService();

                    // Missing choice refused
                    HostReplaceResult miss = svc.ExecuteReplace(new HostReplaceOptions
                    {
                        WorldDir = world,
                        TargetPlayerFilePath = Path.Combine(world, "playerdata", UuidB + ".dat"),
                        Action = HostAction.Replace,
                        Workspace = ctx
                    });
                    AssertTrue(!miss.Success, "missing conflict choice must fail");

                    HostReplaceResult res = svc.ExecuteReplace(new HostReplaceOptions
                    {
                        WorldDir = world,
                        TargetPlayerFilePath = Path.Combine(world, "playerdata", UuidB + ".dat"),
                        Action = HostAction.Replace,
                        SyncOldHostToPlayerData = keepLocal,
                        Workspace = ctx
                    });
                    AssertTrue(res.Success && res.Verified, "conflict replace ok");
                    WorldHostSnapshot after = svc.InspectWorld(world, ctx);
                    AssertEqual(UuidB, after.HostUuid, "new host is B");
                    AssertEqual(80, after.HostPlayerSummary.XpLevel, "new host L is B(80)");
                    PlayerRecord pA = after.Players.First(p => p.FileUuid == UuidA);
                    AssertEqual(keepLocal ? 50 : 120, pA.XpLevel, "P(A) matches user choice regardless of timestamp");
                });
            }
        }

        // Sync + KeepPlayerFile -> NoChange & zero backups
        WithTemp(delegate(string root)
        {
            string pack = Path.Combine(root, "pack");
            string world = SetupSimpleWorld(pack, "SyncNoop", 50, 120, 80, 1000, 2000);
            WorkspaceContext ctx = WorkspaceLocator.Resolve(pack);
            HostReplaceService svc = new HostReplaceService();
            HostReplaceResult res = svc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = world,
                Action = HostAction.Sync,
                SyncOldHostToPlayerData = false,
                Workspace = ctx
            });
            AssertTrue(res.NoChange && !res.Success, "Sync+KeepPlayerFile is NoChange");
            AssertEqual(0, new BackupRestoreService().ListRecentBackups(ctx, true).Count, "no fake backup created");
        });
    }

    // ---- Test 08 ----
    private static void Test08UiClearLinksOnWorldSwitch()
    {
        WithTemp(delegate(string root)
        {
            string pack = Path.Combine(root, "pack");
            string saveA = Path.Combine(pack, "saves", "WorldA");
            Directory.CreateDirectory(saveA);
            WriteFile(Path.Combine(saveA, "xaeromap.txt"), "id:777\r\n");
            SetupSimpleXaeroHost(pack, "WorldA", "777");
            SetupSimpleXaeroHost(pack, "WorldB", null); // No matching saves/WorldB

            WorkspaceContext ctx = WorkspaceLocator.Resolve(pack);
            using (XaeroConvertView view = new XaeroConvertView(new XaeroConversionService(), null, null, null))
            {
                view.Size = new System.Drawing.Size(960, 660);
                view.LoadWorkspace(ctx, new List<string> { saveA }, new string[] { "WorldA", "WorldB" }, new List<MultiplayerTemplate>());
                int idxA = view.SaveCombo.Items.IndexOf("WorldA");
                int idxB = view.SaveCombo.Items.IndexOf("WorldB");
                view.SaveCombo.SelectedIndex = idxA;
                view.SetOfflineMcaForTest(true);
                AssertTrue(view.WorldSaveCombo.Text.EndsWith("WorldA", StringComparison.OrdinalIgnoreCase), "WorldA auto-matched");

                view.SaveCombo.SelectedIndex = idxB;
                AssertEqual(string.Empty, view.WorldSaveCombo.Text, "WorldB must NOT inherit WorldA save path");
            }
        });
    }

    // ---- Test 09 ----
    private static void Test09CollisionsBlockedPreWrite()
    {
        WithTemp(delegate(string root)
        {
            // GuestToHost residual waypoints.txt collision
            string xaero1 = Path.Combine(root, "x1");
            SetupSimpleXaeroGuest(xaero1, "Multiplayer_old.host", "123", false);
            WriteFile(Path.Combine(xaero1, "minimap", "Multiplayer_old.host", "dim%0", "waypoints.txt"), "stale-wp\r\n");
            foreach (ConversionOutputMode mode in new ConversionOutputMode[] { ConversionOutputMode.CopyPreserveSource, ConversionOutputMode.InPlaceMove })
            {
                ValidationResult v = new XaeroConversionService().Validate(new ConversionOptions
                {
                    XaeroRoot = xaero1,
                    SaveName = "Multiplayer_old.host",
                    Direction = ConversionDirection.GuestToHost,
                    TargetWorldName = "HostTarget",
                    OutputMode = mode
                });
                AssertTrue(v.HasErrors, "G2H waypoints.txt collision blocked in " + mode);
            }

            // HostToGuest mw$<id>_1.txt collision
            string xaero2 = Path.Combine(root, "pack2", "xaero");
            SetupSimpleXaeroHost(Path.Combine(root, "pack2"), "HWorld", "555");
            WriteFile(Path.Combine(xaero2, "minimap", "HWorld", "dim%0", "mw$555_1.txt"), "conflict\r\n");
            ValidationResult v2 = new XaeroConversionService().Validate(new ConversionOptions
            {
                XaeroRoot = xaero2,
                SaveName = "HWorld",
                Direction = ConversionDirection.HostToGuest,
                ServerAddress = "new.host",
                WorldId = "555",
                OutputMode = ConversionOutputMode.CopyPreserveSource
            });
            AssertTrue(v2.HasErrors, "H2G mw$555_1.txt collision blocked");

            // GuestToGuest ID-change waypoint collision
            string xaero3 = Path.Combine(root, "x3");
            SetupSimpleXaeroGuest(xaero3, "Multiplayer_a.host", "111", false);
            WriteFile(Path.Combine(xaero3, "minimap", "Multiplayer_a.host", "dim%0", "mw$222_1.txt"), "conflict\r\n");
            ValidationResult v3 = new XaeroConversionService().Validate(new ConversionOptions
            {
                XaeroRoot = xaero3,
                SaveName = "Multiplayer_a.host",
                Direction = ConversionDirection.GuestToGuest,
                ServerAddress = "b.host",
                WorldId = "222",
                OutputMode = ConversionOutputMode.CopyPreserveSource
            });
            AssertTrue(v3.HasErrors, "G2G ID-change collision blocked");
        });
    }

    // ---- Test 10 ----
    private static void Test10ShareNonEmptyAndFaultRollback()
    {
        WithTemp(delegate(string root)
        {
            string pack = Path.Combine(root, "pack");
            SetupSimpleXaeroHost(pack, "ShareW", "777");
            string xaero = Path.Combine(pack, "xaero");
            XaeroConversionService svc = new XaeroConversionService();

            // Non-empty export blocked
            string nonEmpty = Path.Combine(root, "nonempty");
            WriteFile(Path.Combine(nonEmpty, "existing.txt"), "keep me");
            ConversionResult r1 = svc.Execute(new ConversionOptions
            {
                XaeroRoot = xaero,
                SaveName = "ShareW",
                Direction = ConversionDirection.HostToGuest,
                ServerAddress = "play.example.com",
                WorldId = "777",
                OutputMode = ConversionOutputMode.CopyPreserveSource,
                CustomExportXaeroRoot = nonEmpty
            }, null);
            AssertTrue(!r1.Success, "non-empty share dir blocked");
            AssertEqual("keep me", File.ReadAllText(Path.Combine(nonEmpty, "existing.txt")), "existing file untouched");

            // Copy + ReplaceExistingTarget with fault after commit rolls back old target cleanly
            string existingTarget = Path.Combine(xaero, "world-map", "Multiplayer_play.example.com");
            WriteFile(Path.Combine(existingTarget, "old_marker.txt"), "old-target");
            XaeroConversionService.OnStep = delegate(string step)
            {
                if (step == "after-commit") throw new IOException("injected post-commit fault");
            };
            ConversionResult r2 = svc.Execute(new ConversionOptions
            {
                XaeroRoot = xaero,
                SaveName = "ShareW",
                Direction = ConversionDirection.HostToGuest,
                ServerAddress = "play.example.com",
                WorldId = "777",
                OutputMode = ConversionOutputMode.CopyPreserveSource,
                ReplaceExistingTarget = true
            }, null);
            XaeroConversionService.OnStep = null;
            AssertTrue(!r2.Success, "faulted copy+replace fails");
            AssertEqual("old-target", File.ReadAllText(Path.Combine(existingTarget, "old_marker.txt")),
                "old target rolled back intact");
        });
    }

    // ---- Test 11 ----
    private static void Test11ShareContentAudit()
    {
        WithTemp(delegate(string root)
        {
            string pack = Path.Combine(root, "pack");
            SetupSimpleXaeroHost(pack, "AuditW", "777");
            string xaero = Path.Combine(pack, "xaero");
            string wpPath = Path.Combine(xaero, "minimap", "AuditW", "dim%0", "waypoints.txt");
            WriteFile(wpPath,
                "waypoint:Home:H:10:64:20:0:false:0:gui.xaero_default:false:0:0:false\r\n" +
                "waypoint:Death:D:30:64:40:0:false:1:gui.xaero_deathpoint:false:0:0:false\r\n");

            string export1 = Path.Combine(root, "export1");
            Directory.CreateDirectory(export1);
            ConversionResult r1 = new XaeroConversionService().Execute(new ConversionOptions
            {
                XaeroRoot = xaero,
                SaveName = "AuditW",
                Direction = ConversionDirection.HostToGuest,
                ServerAddress = "play.example.com",
                WorldId = "777",
                OutputMode = ConversionOutputMode.CopyPreserveSource,
                CustomExportXaeroRoot = export1,
                IncludeMinimapWaypoints = true,
                FilterDeathWaypoints = true
            }, null);
            AssertTrue(r1.Success, "share export1 ok: " + string.Join(" | ", r1.Log.ToArray()));
            AssertTrue(File.Exists(Path.Combine(export1, "使用说明.txt")), "readme created");
            string outWp = File.ReadAllText(Path.Combine(export1, "xaero", "minimap", "Multiplayer_play.example.com", "dim%0", "mw$777_1.txt"));
            AssertTrue(outWp.Contains("Home") && !outWp.Contains("Death"), "death waypoint filtered, custom kept");
            // Ensure no staging/backup/local path leaked
            foreach (string f in Directory.GetFiles(export1, "*", SearchOption.AllDirectories))
            {
                if (Path.GetFileName(f) == "使用说明.txt") continue;
                AssertTrue(!f.Contains("backup") && !f.Contains(".log"), "no backup/log in export: " + f);
                if (f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                {
                    AssertTrue(File.ReadAllText(f).IndexOf(xaero, StringComparison.OrdinalIgnoreCase) < 0,
                        "no local xaero path leaked in " + f);
                }
            }

            // Reusing export1 blocked
            AssertTrue(!new XaeroConversionService().Execute(new ConversionOptions
            {
                XaeroRoot = xaero,
                SaveName = "AuditW",
                Direction = ConversionDirection.HostToGuest,
                ServerAddress = "play.example.com",
                WorldId = "777",
                OutputMode = ConversionOutputMode.CopyPreserveSource,
                CustomExportXaeroRoot = export1
            }, null).Success, "reusing non-empty export dir blocked");

            // No minimap mode
            string export2 = Path.Combine(root, "export2");
            ConversionResult r2 = new XaeroConversionService().Execute(new ConversionOptions
            {
                XaeroRoot = xaero,
                SaveName = "AuditW",
                Direction = ConversionDirection.HostToGuest,
                ServerAddress = "play.example.com",
                WorldId = "777",
                OutputMode = ConversionOutputMode.CopyPreserveSource,
                CustomExportXaeroRoot = export2,
                IncludeMinimapWaypoints = false
            }, null);
            AssertTrue(r2.Success, "share export2 without minimap ok");
            AssertTrue(!Directory.Exists(Path.Combine(export2, "xaero", "minimap")), "no minimap dir when disabled");
        });
    }

    // ---- Test 12 ----
    private static void Test12BlankAndInvalidExportPath()
    {
        WithTemp(delegate(string root)
        {
            string pack = Path.Combine(root, "pack");
            SetupSimpleXaeroHost(pack, "BlankW", "777");
            string xaero = Path.Combine(pack, "xaero");
            XaeroConversionService svc = new XaeroConversionService();

            string[] badPaths = new string[] { "", "   ", Path.Combine(xaero, "inside_export") };
            foreach (string bp in badPaths)
            {
                ValidationResult v = svc.Validate(new ConversionOptions
                {
                    XaeroRoot = xaero,
                    SaveName = "BlankW",
                    Direction = ConversionDirection.HostToGuest,
                    ServerAddress = "p.example.com",
                    WorldId = "777",
                    OutputMode = ConversionOutputMode.CopyPreserveSource,
                    CustomExportXaeroRoot = bp
                });
                AssertTrue(v.HasErrors, "export path rejected: '" + bp + "'");
            }
            AssertTrue(!Directory.Exists(Path.Combine(xaero, "world-map", "Multiplayer_p.example.com")),
                "local xaero never written");
        });
    }

    // ---- Test 13 ----
    private static void Test13PlayerValidationEdgeCases()
    {
        WithTemp(delegate(string root)
        {
            string pack = Path.Combine(root, "pack");
            string world = SetupSimpleWorld(pack, "EdgeW", 10, 20, 30, 1000, 1000);
            string pd = Path.Combine(world, "playerdata");
            WorkspaceContext ctx = WorkspaceLocator.Resolve(pack);
            HostReplaceService svc = new HostReplaceService();

            // Empty compound player file
            string emptyUuid = "44444444-4444-4444-8444-444444444444";
            string emptyFile = Path.Combine(pd, emptyUuid + ".dat");
            File.WriteAllBytes(emptyFile, NbtReader.GzipBytes(new byte[] { 10, 0, 0, 0 }));
            AssertTrue(!svc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = world,
                TargetPlayerFilePath = emptyFile,
                SyncOldHostToPlayerData = false,
                Workspace = ctx
            }).Success, "empty compound rejected");

            // UUID mismatch file (named C, inner B)
            string mismatchFile = Path.Combine(pd, UuidC + ".dat");
            File.WriteAllBytes(mismatchFile, BuildPlayerFile(UuidB, 99, 5, false));
            AssertTrue(!svc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = world,
                TargetPlayerFilePath = mismatchFile,
                SyncOldHostToPlayerData = false,
                Workspace = ctx
            }).Success, "filename/inner UUID mismatch rejected");
            File.Delete(mismatchFile);
            File.Delete(emptyFile);

            // Legacy UUIDMost/UUIDLeast accepted
            string legacyUuid = "55555555-5555-4555-8555-555555555555";
            string legacyFile = Path.Combine(pd, legacyUuid + ".dat");
            File.WriteAllBytes(legacyFile, BuildPlayerFile(legacyUuid, 77, 8, true));
            AssertTrue(svc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = world,
                TargetPlayerFilePath = legacyFile,
                SyncOldHostToPlayerData = false,
                Workspace = ctx
            }).Success, "legacy UUIDMost/UUIDLeast accepted");

            // World without Data.Player can accept valid N and restore cleanly
            string pack2 = Path.Combine(root, "pack2");
            string world2 = Path.Combine(pack2, "saves", "NoPlayerW");
            Directory.CreateDirectory(Path.Combine(world2, "playerdata"));
            File.WriteAllBytes(Path.Combine(world2, "level.dat"), BuildLevelFile(null, 0, 0, 3465));
            File.WriteAllBytes(Path.Combine(world2, "playerdata", UuidB + ".dat"), BuildPlayerFile(UuidB, 42, 3, false));
            WorkspaceContext ctx2 = WorkspaceLocator.Resolve(pack2);
            HostReplaceResult r2 = svc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = world2,
                TargetPlayerFilePath = Path.Combine(world2, "playerdata", UuidB + ".dat"),
                Workspace = ctx2
            });
            AssertTrue(r2.Success && r2.Verified, "no Data.Player accepts valid N");
            AssertEqual(UuidB, svc.InspectWorld(world2, ctx2).HostUuid, "inserted host UUID is B");
            BackupRecord rec2 = new BackupRestoreService().ListRecentBackups(ctx2, false)[0];
            AssertTrue(new BackupRestoreService().RestoreBackup(rec2).Success, "restore removes inserted Player");
            AssertTrue(!svc.InspectWorld(world2, ctx2).HasPlayerTag, "Data.Player absent after restore");

            // Damaged P requires ConfirmRepair
            string pack3 = Path.Combine(root, "pack3");
            string world3 = SetupSimpleWorld(pack3, "DmgW", 50, 120, 80, 1000, 1000);
            File.WriteAllBytes(Path.Combine(world3, "playerdata", UuidA + ".dat"), new byte[] { 1, 2, 3, 4 });
            WorkspaceContext ctx3 = WorkspaceLocator.Resolve(pack3);
            AssertTrue(!svc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = world3,
                TargetPlayerFilePath = Path.Combine(world3, "playerdata", UuidB + ".dat"),
                SyncOldHostToPlayerData = true,
                ConfirmRepair = false,
                Workspace = ctx3
            }).Success, "damaged P blocked without ConfirmRepair");
            AssertTrue(svc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = world3,
                TargetPlayerFilePath = Path.Combine(world3, "playerdata", UuidB + ".dat"),
                SyncOldHostToPlayerData = true,
                ConfirmRepair = true,
                Workspace = ctx3
            }).Success, "damaged P repaired with ConfirmRepair");
        });
    }

    // ---- Test 14 ----
    private static void Test14NativeRegionVerification()
    {
        WithTemp(delegate(string root)
        {
            XaeroConversionService svc = new XaeroConversionService();

            // 1. Empty cm$converted
            string p1 = Path.Combine(root, "p1");
            SetupBaseHostMeta(Path.Combine(p1, "xaero"), "W");
            Directory.CreateDirectory(Path.Combine(p1, "xaero", "world-map", "W", "null", "cm$converted"));
            AssertTrue(svc.Validate(BaseH2G(Path.Combine(p1, "xaero"), "W")).HasErrors, "empty cm$converted blocked");

            // 2. 0-byte zip
            string p2 = Path.Combine(root, "p2");
            SetupBaseHostMeta(Path.Combine(p2, "xaero"), "W");
            WriteFile(Path.Combine(p2, "xaero", "world-map", "W", "null", "cm$converted", "0_0.zip"), "");
            AssertTrue(svc.Validate(BaseH2G(Path.Combine(p2, "xaero"), "W")).HasErrors, "0-byte zip blocked");

            // 3. Corrupt zip
            string p3 = Path.Combine(root, "p3");
            SetupBaseHostMeta(Path.Combine(p3, "xaero"), "W");
            string p3Cm = Path.Combine(p3, "xaero", "world-map", "W", "null", "cm$converted");
            Directory.CreateDirectory(p3Cm);
            File.WriteAllBytes(Path.Combine(p3Cm, "0_0.zip"), new byte[] { 80, 75, 1, 2, 3, 4 });
            AssertTrue(svc.Validate(BaseH2G(Path.Combine(p3, "xaero"), "W")).HasErrors, "corrupt zip blocked");

            // 4. Zip missing region.xaero
            string p4 = Path.Combine(root, "p4");
            SetupBaseHostMeta(Path.Combine(p4, "xaero"), "W");
            string p4Cm = Path.Combine(p4, "xaero", "world-map", "W", "null", "cm$converted");
            Directory.CreateDirectory(p4Cm);
            string noEntryZip = Path.Combine(p4Cm, "0_0.zip");
            using (ZipArchive za = ZipFile.Open(noEntryZip, ZipArchiveMode.Create))
            {
                ZipArchiveEntry e = za.CreateEntry("other.txt");
                using (StreamWriter sw = new StreamWriter(e.Open())) sw.Write("hi");
            }
            AssertTrue(svc.Validate(BaseH2G(Path.Combine(p4, "xaero"), "W")).HasErrors, "zip without region.xaero blocked");

            // 5. Mixed good + bad zip
            string p5 = Path.Combine(root, "p5");
            SetupSimpleXaeroHost(p5, "W", "777");
            File.WriteAllBytes(Path.Combine(p5, "xaero", "world-map", "W", "null", "cm$converted", "1_0.zip"), new byte[] { 1, 2, 3 });
            AssertTrue(svc.Validate(BaseH2G(Path.Combine(p5, "xaero"), "W")).HasErrors, "mixed good+bad zip blocked");
        });
    }

    // ---- Test 15 ----
    private static void Test15EmptyPlayerDataSyncAndRestore()
    {
        WithTemp(delegate(string root)
        {
            string pack = Path.Combine(root, "pack");
            string world = Path.Combine(pack, "saves", "EmptyPd");
            Directory.CreateDirectory(world); // No playerdata dir at all
            File.WriteAllBytes(Path.Combine(world, "level.dat"), BuildLevelFile(UuidA, 33, 4, 3465));

            WorkspaceContext ctx = WorkspaceLocator.Resolve(pack);
            HostReplaceService svc = new HostReplaceService();
            HostReplaceResult r = svc.SyncCurrentHostToPlayerData(world, ctx, null);
            AssertTrue(r.Success && r.Verified && r.OldHostPlayerDataCreated, "created first playerdata file");

            string pdFile = Path.Combine(world, "playerdata", UuidA + ".dat");
            AssertTrue(File.Exists(pdFile), "playerdata file exists");

            BackupRestoreService br = new BackupRestoreService();
            BackupRecord rec = br.ListRecentBackups(ctx, false)[0];
            AssertTrue(br.RestoreBackup(rec).Success, "restore removes newly created playerdata file");
            AssertTrue(!File.Exists(pdFile), "playerdata file removed after restore");
        });
    }

    // ---- Test 16 ----
    private static void Test16CaveZipPolicy()
    {
        WithTemp(delegate(string root)
        {
            foreach (ConversionOutputMode mode in new ConversionOutputMode[] { ConversionOutputMode.CopyPreserveSource, ConversionOutputMode.InPlaceMove })
            {
                string pack = Path.Combine(root, "cave_" + mode);
                string xaero = Path.Combine(pack, "xaero");
                SetupSimpleXaeroGuest(xaero, "Multiplayer_old.host", "123", true);
                string stubSave = Path.Combine(pack, "saves", "SoloWorld");
                AddIdentity(stubSave);
                File.WriteAllBytes(Path.Combine(stubSave, "level.dat"), BuildLevelFile(UuidA, 10, 1, 3465));

                ConversionResult r = new XaeroConversionService().Execute(new ConversionOptions
                {
                    XaeroRoot = xaero,
                    SaveName = "Multiplayer_old.host",
                    Direction = ConversionDirection.GuestToHost,
                    TargetWorldName = "SoloWorld",
                    OutputMode = mode
                }, null);
                AssertTrue(r.Success, "G2H cave ok in " + mode + ": " + string.Join(" | ", r.Log.ToArray()));

                string targetWm = Path.Combine(xaero, "world-map", "SoloWorld");
                AssertEqual(0, Directory.GetFiles(targetWm, "*.zip", SearchOption.AllDirectories).Length,
                    "no surface/cave ZIPs in default single-player active dir (" + mode + ")");
                AssertTrue(Directory.Exists(Path.Combine(targetWm, "DIM-1", "caves", "-2147483648")),
                    "cave layer dir preserved (" + mode + ")");
                AssertTrue(File.Exists(Path.Combine(targetWm, "DIM-1", "caves", "-2147483648", "cache", "0.xwmc")),
                    "cave cache preserved (" + mode + ")");

                if (mode == ConversionOutputMode.InPlaceMove)
                {
                    WorkspaceContext ctx = WorkspaceLocator.Resolve(pack);
                    BackupRecord rec = new BackupRestoreService().ListRecentBackups(ctx, false)[0];
                    AssertTrue(new BackupRestoreService().RestoreBackup(rec).Success, "InPlace restore ok");
                    AssertTrue(File.Exists(Path.Combine(xaero, "world-map", "Multiplayer_old.host", "DIM-1", "mw$123", "caves", "-2147483648", "0_0.zip")),
                        "cave zip restored on InPlace undo");
                }
            }

            // Round-trip: H2G does not leak root caves/*.zip into new mw$, preserves cm$converted/caves
            string packRt = Path.Combine(root, "rt");
            SetupSimpleXaeroHost(packRt, "RTW", "456");
            string dimRoot = Path.Combine(packRt, "xaero", "world-map", "RTW", "null");
            WriteValidRegionZip(Path.Combine(dimRoot, "caves", "1", "0_0.zip"));
            WriteValidRegionZip(Path.Combine(dimRoot, "cm$converted", "caves", "2", "0_0.zip"));
            ConversionResult rtRes = new XaeroConversionService().Execute(new ConversionOptions
            {
                XaeroRoot = Path.Combine(packRt, "xaero"),
                SaveName = "RTW",
                Direction = ConversionDirection.HostToGuest,
                ServerAddress = "rt.host",
                WorldId = "456",
                OutputMode = ConversionOutputMode.CopyPreserveSource
            }, null);
            AssertTrue(rtRes.Success, "round-trip H2G ok");
            string rtOut = Path.Combine(packRt, "xaero", "world-map", "Multiplayer_rt.host", "null", "mw$456");
            AssertTrue(!File.Exists(Path.Combine(rtOut, "caves", "1", "0_0.zip")), "root old cave ZIP must not leak");
            AssertTrue(File.Exists(Path.Combine(rtOut, "caves", "2", "0_0.zip")), "native cm$converted/caves ZIP preserved");

            // GuestToGuest preserves cave ZIPs
            string packG2G = Path.Combine(root, "g2g_cave");
            SetupSimpleXaeroGuest(Path.Combine(packG2G, "xaero"), "Multiplayer_a.host", "123", true);
            ConversionResult g2gRes = new XaeroConversionService().Execute(new ConversionOptions
            {
                XaeroRoot = Path.Combine(packG2G, "xaero"),
                SaveName = "Multiplayer_a.host",
                Direction = ConversionDirection.GuestToGuest,
                ServerAddress = "b.host",
                OutputMode = ConversionOutputMode.CopyPreserveSource
            }, null);
            AssertTrue(g2gRes.Success, "G2G cave ok");
            AssertTrue(File.Exists(Path.Combine(packG2G, "xaero", "world-map", "Multiplayer_b.host", "DIM-1", "mw$123", "caves", "-2147483648", "0_0.zip")),
                "G2G preserves cave ZIPs");
        });
    }

    // ---- Test 17 ----
    private static void Test17DeleteAndLegacyExternalNotice()
    {
        WithTemp(delegate(string root)
        {
            string pack = Path.Combine(root, "pack");
            string world = SetupSimpleWorld(pack, "DelW", 10, 20, 30, 1000, 1000);
            WorkspaceContext ctx = WorkspaceLocator.Resolve(pack);
            HostReplaceService svc = new HostReplaceService();
            HostReplaceResult hr = svc.ExecuteReplace(new HostReplaceOptions
            {
                WorldDir = world,
                TargetPlayerFilePath = Path.Combine(world, "playerdata", UuidB + ".dat"),
                SyncOldHostToPlayerData = true,
                Workspace = ctx
            });
            AssertTrue(hr.Success, "replace ok");

            BackupRestoreService br = new BackupRestoreService();
            long size = BackupRestoreService.ComputeDirectorySizeBytes(hr.ManifestBackupDir);
            AssertTrue(size > 0, "backup has positive size");
            AssertTrue(br.DeleteBackupDirectory(ctx, hr.ManifestBackupDir), "delete succeeded");
            AssertTrue(!Directory.Exists(hr.ManifestBackupDir), "backup folder gone");

            // NeedsRecovery refuses deletion
            string pendingDir = Path.Combine(pack, ".mc-host-switcher-backups", "20261227-000000-abcdef123456_host-replace");
            WriteFile(Path.Combine(pendingDir, "backup_manifest.txt"),
                "Schema=2\nType=HostReplace\nWorldName=DelW\nStatus=Committing\n");
            bool threw = false;
            try { br.DeleteBackupDirectory(ctx, pendingDir); } catch { threw = true; }
            AssertTrue(threw && Directory.Exists(pendingDir), "pending record cannot be deleted");

            // Legacy external .bak notice
            string extBak = Path.Combine(world, "level.dat.bak_20260101");
            WriteFile(extBak, "old-bak");
            string legDir = Path.Combine(pack, ".mc-host-switcher-backups", "legacy_ext");
            WriteFile(Path.Combine(legDir, "backup_manifest.txt"),
                "Type=HostReplace\r\nTimestamp=2025-01-01 00:00:00\r\nWorldName=DelW\r\nLevelBackupPath=" + extBak + "\r\n");
            BackupRecord legRec = br.ListRecentBackups(ctx, true).First(r => r.Legacy);
            BackupInspection insp = br.InspectRecord(legRec);
            AssertTrue(insp.ExternalLegacyPaths.Contains(Path.GetFullPath(extBak)), "external .bak reported");
        });
    }

    // ---- Test 18 ----
    private static void Test18SameDirAndInspectStates()
    {
        WithTemp(delegate(string root)
        {
            string xaero = Path.Combine(root, "xaero");
            SetupSimpleXaeroGuest(xaero, "Multiplayer_same.host", "123", false);
            XaeroConversionService svc = new XaeroConversionService();

            ValidationResult sameId = svc.Validate(new ConversionOptions
            {
                XaeroRoot = xaero,
                SaveName = "Multiplayer_same.host",
                Direction = ConversionDirection.GuestToGuest,
                ServerAddress = "same.host:25565",
                OutputMode = ConversionOutputMode.CopyPreserveSource
            });
            AssertTrue(sameId.HasErrors && sameId.Errors.Any(e => e.Contains("无需搬迁")),
                "same dir + same ID explains no move needed: " + string.Join(" | ", sameId.Errors.ToArray()));

            ValidationResult diffId = svc.Validate(new ConversionOptions
            {
                XaeroRoot = xaero,
                SaveName = "Multiplayer_same.host",
                Direction = ConversionDirection.GuestToGuest,
                ServerAddress = "same.host:25565",
                WorldId = "999",
                OutputMode = ConversionOutputMode.CopyPreserveSource
            });
            AssertTrue(diffId.HasErrors && diffId.Errors.Any(e => e.Contains("世界 ID 不同")),
                "same dir + diff ID blocks overwrite: " + string.Join(" | ", diffId.Errors.ToArray()));
        });
    }

    private static void AddIdentity(string save)
    {
        WriteFile(Path.Combine(save, "xaeromap.txt"), "id:123");
        string dir = Path.Combine(save, "region");
        Directory.CreateDirectory(dir);
        byte[] data = new byte[12288];
        data[2] = 2; data[3] = 1; // first location-table entry points to sector 2
        File.WriteAllBytes(Path.Combine(dir, "r.0.0.mca"), data);
    }

    private static void Test19WorldIdentity()
    {
        WithTemp(delegate(string root)
        {
            string x = Path.Combine(root, "xaero");
            string world = SetupSimpleWorld(root, "Local", 48, 48, 120, 1, 2);
            string source = "Multiplayer_old.host";
            SetupSimpleXaeroGuest(x, source, "123", false);
            AddIdentity(world);
            var o = new ConversionOptions { XaeroRoot=x, SaveName=source, TargetWorldName="Local",
                Direction=ConversionDirection.GuestToHost, OutputMode=ConversionOutputMode.InPlaceMove };
            var svc = new XaeroConversionService();
            string id = Path.Combine(world, "xaeromap.txt");
            File.Delete(id);
            foreach (string value in new string[] {null, "id:broken", "id:456"})
            {
                if (value != null) File.WriteAllText(id, value);
                AssertTrue(!svc.Execute(o,null).Success && Directory.Exists(Path.Combine(x,"world-map",source)), "fail closed");
                o.OutputMode=ConversionOutputMode.CopyPreserveSource;
                var v=svc.Validate(o);
                AssertTrue(!v.HasErrors && v.Warnings.Count>0, "copy still available with warning");
                o.OutputMode=ConversionOutputMode.InPlaceMove;
            }
            File.WriteAllText(id,"id:123");
            AssertTrue(!svc.Validate(o).HasErrors,"matched");
            File.WriteAllBytes(Path.Combine(world,"region","r.0.0.mca"),new byte[12288]);
            AssertTrue(svc.Validate(o).HasErrors,"unallocated region");
            AddIdentity(world);
            File.Delete(Path.Combine(x,"world-map",source,"DIM-1","mw$123","0_0.zip"));
            AssertTrue(svc.Validate(o).HasErrors,"empty source");
        });
    }

    private static void Test20EmptyScan()
    {
        WithTemp(delegate(string root)
        {
            foreach (var mode in new[]{ ConversionOutputMode.CopyPreserveSource, ConversionOutputMode.InPlaceMove })
            {
                string pack=Path.Combine(root,mode.ToString()), x=Path.Combine(pack,"xaero");
                SetupSimpleXaeroHost(pack,"Local","777");
                string source=Path.Combine(x,"world-map","Local");
                string cfg=Path.Combine(source,"DIM1","dimension_config.txt");
                WriteFile(cfg,"caveModeType:1");
                string region=Path.Combine(pack,"saves","Local","DIM1","region");
                Directory.CreateDirectory(region);
                File.WriteAllBytes(Path.Combine(region,"r.0.0.mca"),new byte[12288]);
                var o=BaseH2G(x,"Local");
                o.OutputMode=mode;
                o.EnableOfflineMcaGeneration=true;
                o.AllowIncompleteDimensions=true;
                var svc=new XaeroConversionService();
                var v=svc.Validate(o);
                AssertTrue(v.IncompleteDimensions.Count==0 && v.OfflineGeneratableDimensions.Count==1,"runtime-only skip");
                var r=svc.Execute(o,null);
                AssertTrue(r.Success && r.Partial && r.SkippedDimensions.SequenceEqual(new[]{"DIM1"}),string.Join(" | ",r.Log.ToArray()));
                AssertTrue(!Directory.Exists(Path.Combine(x,"world-map",v.TargetSaveName,"DIM1")),"zero output excluded");
                var restore=new BackupRestoreService();
                var rec=restore.ListRecentBackups(WorkspaceLocator.Resolve(pack))[0];
                AssertTrue(restore.RestoreBackup(rec).Success && File.ReadAllText(cfg)=="caveModeType:1","undo skip");
                File.Delete(Path.Combine(source,"null","cm$converted","0_0.zip"));
                string old=Path.Combine(x,"world-map",v.TargetSaveName,"old.txt");
                WriteFile(old,"keep");
                o.ReplaceExistingTarget=true;
                AssertTrue(!svc.Execute(o,null).Success && File.ReadAllText(old)=="keep" && File.Exists(cfg),"no valid output");
            }
        });
    }

    private static void Test21Wizard()
    {
        using (var view = new WizardView())
        {
            var flags=System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var map=typeof(WizardView).GetField("mapStepBadge",flags);
            var host=typeof(WizardView).GetField("hostStepBadge",flags);
            view.SelectScenario(WizardScenario.OldHostHandover);
            view.MarkHostCompleted("ok");
            view.MarkMapCompleted(ConversionDirection.HostToGuest,"done");
            AssertEqual("done",(string)map.GetValue(view),"matched badge");
            view.ResetMapStatus();
            AssertTrue(map.GetValue(view)==null && (string)host.GetValue(view)=="ok","changing map preserves completed host action");
            view.MarkMapCompleted(ConversionDirection.HostToGuest,"done");
            view.SelectScenario(WizardScenario.NewHostTakeover);
            AssertTrue(map.GetValue(view)==null && host.GetValue(view)==null,"reset both badges");
            view.MarkMapCompleted(ConversionDirection.GuestToGuest,"unrelated");
            AssertTrue(map.GetValue(view)==null,"ignore unrelated operation");
        }
    }

    private static void Test22CompactHost()
    {
        WithTemp(delegate(string root)
        {
            string world=SetupSimpleWorld(root,"Local",50,120,80,0,20);
            using (var form=new Form())
            using (var view=new HostReplaceView(new HostReplaceService(),null,null))
            {
                form.ClientSize = ThemeManager.SSize(690,454);
                form.StartPosition=FormStartPosition.Manual;
                form.Location=new System.Drawing.Point(-12000,-12000);
                form.ShowInTaskbar=false;
                view.Dock=DockStyle.Fill;
                form.Controls.Add(view);
                form.Show();
                view.LoadWorkspace(WorkspaceLocator.Resolve(root),new List<string>{world},true);
                var list=view.PlayerListView;
                AssertTrue(list.Items[1].Bounds.Bottom<=list.ClientSize.Height,"second row clipped");
                AssertTrue(list.Columns[2].Width>=TextRenderer.MeasureText("Lv.120",list.Font).Width+ThemeManager.S(12),"level clipped");
            }
        });
    }

    // ---- Helpers ----
    private static ConversionOptions BaseH2G(string xaero, string save)
    {
        return new ConversionOptions
        {
            XaeroRoot = xaero,
            SaveName = save,
            Direction = ConversionDirection.HostToGuest,
            ServerAddress = "p.example.com",
            WorldId = "777",
            OutputMode = ConversionOutputMode.CopyPreserveSource
        };
    }

    private static string SetupSimpleWorld(string packRoot, string worldName, int xpL, int xpP, int xpN, long timeL, long timeP)
    {
        string world = Path.Combine(packRoot, "saves", worldName);
        string pd = Path.Combine(world, "playerdata");
        Directory.CreateDirectory(pd);
        string lp = Path.Combine(world, "level.dat");
        string pp = Path.Combine(pd, UuidA + ".dat");
        string np = Path.Combine(pd, UuidB + ".dat");
        File.WriteAllBytes(lp, BuildLevelFile(UuidA, xpL, 2, 3465));
        File.WriteAllBytes(pp, BuildPlayerFile(UuidA, xpP, 5, false));
        File.WriteAllBytes(np, BuildPlayerFile(UuidB, xpN, 3, false));
        File.SetLastWriteTimeUtc(lp, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(timeL));
        File.SetLastWriteTimeUtc(pp, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(timeP));
        WriteFile(Path.Combine(packRoot, "usercache.json"),
            "[{\"name\":\"Alice\",\"uuid\":\"" + UuidA + "\"},{\"name\":\"Bob\",\"uuid\":\"" + UuidB + "\"}]");
        return world;
    }

    private static void SetupBaseHostMeta(string xaero, string save)
    {
        string wm = Path.Combine(xaero, "world-map", save);
        WriteFile(Path.Combine(wm, "server_config.txt"), "multiworldType:0\r\n");
        WriteFile(Path.Combine(wm, "null", "dimension_config.txt"),
            "MWName:cm$converted:gui.xaero_converted_world_save\r\ndimensionTypeId:minecraft:overworld\r\n");
    }

    private static void SetupSimpleXaeroHost(string packRoot, string save, string worldId)
    {
        string xaero = Path.Combine(packRoot, "xaero");
        SetupBaseHostMeta(xaero, save);
        WriteValidRegionZip(Path.Combine(xaero, "world-map", save, "null", "cm$converted", "0_0.zip"));
        WriteFile(Path.Combine(xaero, "minimap", save, "config.txt"), "//waypoints config options\r\n");
        WriteFile(Path.Combine(xaero, "minimap", save, "dim%0", "waypoints.txt"),
            "waypoint:Home:H:1:64:2:0:false:0:gui.xaero_default:false:0:0:false\r\n");
        if (!string.IsNullOrEmpty(worldId))
        {
            WriteFile(Path.Combine(packRoot, "saves", save, "xaeromap.txt"), "id:" + worldId + "\r\n");
        }
    }

    private static void SetupSimpleXaeroGuest(string xaero, string save, string worldId, bool withCaves)
    {
        string wm = Path.Combine(xaero, "world-map", save);
        WriteFile(Path.Combine(wm, "server_config.txt"), "multiworldType:0\r\nignoreServerLevelId:false\r\n");
        WriteFile(Path.Combine(wm, "DIM-1", "dimension_config.txt"), "MWName:mw$" + worldId + ":default\r\ndimensionTypeId:minecraft:the_nether\r\n");
        WriteValidRegionZip(Path.Combine(wm, "DIM-1", "mw$" + worldId, "0_0.zip"));
        if (withCaves)
        {
            WriteValidRegionZip(Path.Combine(wm, "DIM-1", "mw$" + worldId, "caves", "-2147483648", "0_0.zip"));
            WriteFile(Path.Combine(wm, "DIM-1", "mw$" + worldId, "caves", "-2147483648", "cache", "0.xwmc"), "cache-data");
        }
        WriteFile(Path.Combine(xaero, "minimap", save, "config.txt"), "//waypoints config options\r\n");
        WriteFile(Path.Combine(xaero, "minimap", save, "dim%0", "mw$" + worldId + "_1.txt"), "wp-data\r\n");
    }

    private static void WriteValidRegionZip(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        ScannedRegion region = new ScannedRegion(0, 0, false);
        region.Tiles[0, 0] = new ScannedTile(0, 0);
        region.LoadedTileCount = 1;
        XaeroRegionWriter.WriteRegionZip(region, path);
    }

    private static byte[] BuildLevelFile(string uuid, int xp, int invCount, int dataVersion)
    {
        List<byte> data = new List<byte>();
        AddInt(data, "DataVersion", dataVersion);
        AddLong(data, "RandomSeed", 123456789L);
        if (!string.IsNullOrEmpty(uuid))
        {
            AddTagHeader(data, NbtReader.TagCompound, "Player");
            data.AddRange(BuildPlayerPayload(uuid, xp, invCount, false, dataVersion));
        }
        data.Add(NbtReader.TagEnd);

        List<byte> root = new List<byte>();
        AddTagHeader(root, NbtReader.TagCompound, "");
        AddTagHeader(root, NbtReader.TagCompound, "Data");
        root.AddRange(data);
        root.Add(NbtReader.TagEnd);
        return NbtReader.GzipBytes(root.ToArray());
    }

    private static byte[] BuildPlayerFile(string uuid, int xp, int invCount, bool legacyUuid)
    {
        List<byte> root = new List<byte>();
        AddTagHeader(root, NbtReader.TagCompound, "");
        root.AddRange(BuildPlayerPayload(uuid, xp, invCount, legacyUuid, 3465));
        return NbtReader.GzipBytes(root.ToArray());
    }

    private static byte[] BuildPlayerPayload(string uuid, int xp, int invCount, bool legacyUuid, int dataVersion)
    {
        List<byte> b = new List<byte>();
        AddInt(b, "DataVersion", dataVersion);
        AddInt(b, "XpLevel", xp);
        AddString(b, "Dimension", "minecraft:overworld");
        Guid g = new Guid(uuid);
        byte[] gb = g.ToByteArray();
        byte[] big = new byte[16];
        // reverse .NET GUID endianness to Java UUID big-endian bytes
        big[0] = gb[3]; big[1] = gb[2]; big[2] = gb[1]; big[3] = gb[0];
        big[4] = gb[5]; big[5] = gb[4];
        big[6] = gb[7]; big[7] = gb[6];
        Array.Copy(gb, 8, big, 8, 8);
        if (legacyUuid)
        {
            AddLong(b, "UUIDMost", NbtReader.ReadLong(big, 0));
            AddLong(b, "UUIDLeast", NbtReader.ReadLong(big, 8));
        }
        else
        {
            AddTagHeader(b, NbtReader.TagIntArray, "UUID");
            WriteIntBE(b, 4);
            b.AddRange(big);
        }
        AddTagHeader(b, NbtReader.TagList, "Inventory");
        b.Add(NbtReader.TagCompound);
        WriteIntBE(b, invCount);
        for (int i = 0; i < invCount; i++)
        {
            AddString(b, "id", "minecraft:stone");
            b.Add(NbtReader.TagEnd);
        }
        b.Add(NbtReader.TagEnd);
        return b.ToArray();
    }

    private static void AddTagHeader(List<byte> b, byte type, string name)
    {
        byte[] nb = Encoding.UTF8.GetBytes(name);
        b.Add(type);
        b.Add((byte)((nb.Length >> 8) & 0xFF));
        b.Add((byte)(nb.Length & 0xFF));
        b.AddRange(nb);
    }

    private static void AddInt(List<byte> b, string name, int v)
    {
        AddTagHeader(b, NbtReader.TagInt, name);
        WriteIntBE(b, v);
    }

    private static void AddLong(List<byte> b, string name, long v)
    {
        AddTagHeader(b, NbtReader.TagLong, name);
        WriteIntBE(b, (int)((ulong)v >> 32));
        WriteIntBE(b, (int)((ulong)v & 0xFFFFFFFFUL));
    }

    private static void AddString(List<byte> b, string name, string val)
    {
        byte[] vb = Encoding.UTF8.GetBytes(val);
        AddTagHeader(b, NbtReader.TagString, name);
        b.Add((byte)((vb.Length >> 8) & 0xFF));
        b.Add((byte)(vb.Length & 0xFF));
        b.AddRange(vb);
    }

    private static void WriteIntBE(List<byte> b, int v)
    {
        b.Add((byte)((v >> 24) & 0xFF));
        b.Add((byte)((v >> 16) & 0xFF));
        b.Add((byte)((v >> 8) & 0xFF));
        b.Add((byte)(v & 0xFF));
    }

    private static void WriteFile(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    private static bool BytesEqual(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    private static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (string f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        foreach (string d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
    }

    private static string DirDigest(string root)
    {
        List<string> items = new List<string>();
        foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
        {
            items.Add(f.Substring(root.Length) + "|" + NbtReader.Sha256Hex(File.ReadAllBytes(f)));
        }
        items.Sort(StringComparer.OrdinalIgnoreCase);
        return string.Join("\n", items.ToArray());
    }
}
