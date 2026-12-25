using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace MCHostSwitcher.Core
{
    public enum BackupRecordType
    {
        HostReplace,
        HostSyncOnly,
        XaeroHostToGuest,
        XaeroGuestToHost,
        XaeroGuestToGuest
    }

    public sealed class BackupRecord
    {
        public BackupRecordType Type { get; set; }
        public string BackupDir { get; set; }
        public string ManifestPath { get; set; }
        public DateTime Timestamp { get; set; }
        public DateTime ManifestLastWriteUtc { get; set; }
        public bool IsRestored { get; set; }
        public string Summary { get; set; }
        public Dictionary<string, List<string>> Entries { get; private set; }

        public string TypeLabel
        {
            get
            {
                switch (Type)
                {
                    case BackupRecordType.HostReplace: return "房主替换";
                    case BackupRecordType.HostSyncOnly: return "房主同步";
                    case BackupRecordType.XaeroHostToGuest: return "Xaero 主机→从机";
                    case BackupRecordType.XaeroGuestToHost: return "Xaero 从机→主机";
                    case BackupRecordType.XaeroGuestToGuest: return "Xaero 从机换服";
                    default: return "未知";
                }
            }
        }

        public BackupRecord()
        {
            Entries = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        }

        public string GetFirst(string key)
        {
            List<string> vals;
            if (Entries.TryGetValue(key, out vals) && vals.Count > 0)
            {
                return vals[0];
            }
            return string.Empty;
        }

        public List<string> GetAll(string key)
        {
            List<string> vals;
            if (Entries.TryGetValue(key, out vals))
            {
                return vals;
            }
            return new List<string>();
        }
    }

    public sealed class RestoreResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
    }

    public sealed class BackupRestoreService
    {
        public List<BackupRecord> ListRecentBackups(WorkspaceContext ctx)
        {
            return ListRecentBackups(ctx, false);
        }

        public List<BackupRecord> ListRecentBackups(WorkspaceContext ctx, bool includeRestored)
        {
            List<BackupRecord> records = new List<BackupRecord>();
            if (ctx == null)
            {
                return records;
            }

            List<string> scanRoots = GetAllowedBackupRoots(ctx);

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string root in scanRoots)
            {
                if (!Directory.Exists(root))
                {
                    continue;
                }
                foreach (string dir in Directory.GetDirectories(root))
                {
                    string manifest = Path.Combine(dir, "backup_manifest.txt");
                    if (!File.Exists(manifest) || seen.Contains(manifest))
                    {
                        continue;
                    }
                    seen.Add(manifest);
                    BackupRecord rec = ParseManifest(dir, manifest);
                    if (rec != null && (includeRestored || !rec.IsRestored))
                    {
                        records.Add(rec);
                    }
                }
            }

            return records
                .OrderByDescending(delegate(BackupRecord r) { return r.Timestamp; })
                .ThenByDescending(delegate(BackupRecord r) { return r.ManifestLastWriteUtc; })
                .ThenByDescending(delegate(BackupRecord r) { return r.BackupDir; })
                .ToList();
        }

        public RestoreResult RestoreBackup(BackupRecord record)
        {
            RestoreResult result = new RestoreResult();
            if (record == null)
            {
                result.Message = "没有可还原的备份记录。";
                return result;
            }

            try
            {
                if (record.Type == BackupRecordType.HostReplace)
                {
                    result = RestoreHostReplace(record);
                }
                else if (record.Type == BackupRecordType.HostSyncOnly)
                {
                    result = RestoreHostSyncOnly(record);
                }
                else if (record.Type == BackupRecordType.XaeroHostToGuest)
                {
                    result = RestoreXaeroHostToGuest(record);
                }
                else if (record.Type == BackupRecordType.XaeroGuestToHost)
                {
                    result = RestoreXaeroGuestToHost(record);
                }
                else if (record.Type == BackupRecordType.XaeroGuestToGuest)
                {
                    result = RestoreXaeroGuestToGuest(record);
                }
                else
                {
                    result.Message = "不支持的备份类型。";
                    return result;
                }

                if (result.Success)
                {
                    MarkManifestRestored(record);
                }
                return result;
            }
            catch (Exception ex)
            {
                result.Message = "还原失败：" + ex.Message;
                return result;
            }
        }

        private static void MarkManifestRestored(BackupRecord record)
        {
            record.IsRestored = true;
            if (string.IsNullOrEmpty(record.ManifestPath) || !File.Exists(record.ManifestPath))
            {
                return;
            }
            try
            {
                string existing = File.ReadAllText(record.ManifestPath, Encoding.UTF8);
                string prefix = (existing.Length > 0 && !existing.EndsWith("\n", StringComparison.Ordinal))
                    ? Environment.NewLine
                    : string.Empty;
                File.AppendAllText(
                    record.ManifestPath,
                    prefix + "Restored=1" + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch (Exception)
            {
                // 还原已成功，标记写入失败不覆盖还原结果
            }
        }

        private static RestoreResult RestoreHostReplace(BackupRecord record)
        {
            RestoreResult result = new RestoreResult();
            string worldDir = record.GetFirst("WorldDir");
            string levelBackup = record.GetFirst("LevelBackupPath");
            if (string.IsNullOrEmpty(worldDir) || string.IsNullOrEmpty(levelBackup) || !File.Exists(levelBackup))
            {
                result.Message = "找不到 level.dat 备份文件：" + levelBackup;
                return result;
            }

            string levelPath = Path.Combine(worldDir, "level.dat");
            byte[] backupBytes = File.ReadAllBytes(levelBackup);
            string backupHash = NbtReader.Sha256Hex(backupBytes);

            File.Copy(levelBackup, levelPath, true);
            byte[] restoredBytes = File.ReadAllBytes(levelPath);
            if (!string.Equals(NbtReader.Sha256Hex(restoredBytes), backupHash, StringComparison.Ordinal))
            {
                result.Message = "level.dat 还原后哈希校验不一致！";
                return result;
            }

            bool synced = record.GetFirst("OldHostSyncPerformed") == "1";
            if (synced)
            {
                string pdPath = record.GetFirst("OldHostPlayerDataPath");
                string pdBackup = record.GetFirst("OldHostPlayerDataBackupPath");
                bool created = record.GetFirst("OldHostPlayerDataCreated") == "1";
                if (!string.IsNullOrEmpty(pdBackup) && File.Exists(pdBackup) && !string.IsNullOrEmpty(pdPath))
                {
                    File.Copy(pdBackup, pdPath, true);
                }
                else if (created && !string.IsNullOrEmpty(pdPath) && File.Exists(pdPath))
                {
                    File.Delete(pdPath);
                }
            }

            result.Success = true;
            result.Message = "已成功还原存档 " + Path.GetFileName(worldDir) + " 的 level.dat" +
                (synced ? " 及旧房主 playerdata" : string.Empty) + "（SHA-256 校验通过）。";
            return result;
        }

        private static RestoreResult RestoreHostSyncOnly(BackupRecord record)
        {
            RestoreResult result = new RestoreResult();
            string worldDir = record.GetFirst("WorldDir");
            string pdPath = record.GetFirst("OldHostPlayerDataPath");
            string pdBackup = record.GetFirst("OldHostPlayerDataBackupPath");
            bool created = record.GetFirst("OldHostPlayerDataCreated") == "1";

            if (string.IsNullOrEmpty(pdPath))
            {
                result.Message = "备份清单缺少 OldHostPlayerDataPath。";
                return result;
            }

            if (created)
            {
                if (File.Exists(pdPath))
                {
                    File.Delete(pdPath);
                }
                result.Success = true;
                result.Message = "已成功撤销房主同步（已移除新建的 " + Path.GetFileName(pdPath) + "）。";
                return result;
            }

            if (string.IsNullOrEmpty(pdBackup) || !File.Exists(pdBackup))
            {
                result.Message = "找不到原 playerdata 备份文件：" + pdBackup;
                return result;
            }

            byte[] backupBytes = File.ReadAllBytes(pdBackup);
            string backupHash = NbtReader.Sha256Hex(backupBytes);
            File.Copy(pdBackup, pdPath, true);
            byte[] restoredBytes = File.ReadAllBytes(pdPath);
            if (!string.Equals(NbtReader.Sha256Hex(restoredBytes), backupHash, StringComparison.Ordinal))
            {
                result.Message = "playerdata 还原后 SHA-256 校验不一致！";
                return result;
            }

            result.Success = true;
            result.Message = "已成功还原存档 " + Path.GetFileName(worldDir) + " 的房主 playerdata（" +
                Path.GetFileName(pdPath) + "，SHA-256 校验通过）。";
            return result;
        }

        private static RestoreResult RestoreXaeroHostToGuest(BackupRecord record)
        {
            RestoreResult result = new RestoreResult();
            string xaeroRoot = record.GetFirst("XaeroRoot");
            string sourceSave = record.GetFirst("SourceSave");
            string targetSave = record.GetFirst("TargetSave");
            string worldId = record.GetFirst("WorldId");
            bool hasMinimap = record.GetFirst("HasMinimap") == "1";
            bool isCopyMode = string.Equals(record.GetFirst("OutputMode"), "Copy", StringComparison.OrdinalIgnoreCase);
            string backupDir = record.BackupDir;

            if (isCopyMode)
            {
                return RestoreCopyModeBackup(record, "主机→从机");
            }

            string worldMapRoot = Path.Combine(xaeroRoot, "world-map");
            string minimapRoot = Path.Combine(xaeroRoot, "minimap");
            string sourceWorld = Path.Combine(worldMapRoot, sourceSave);
            string targetWorld = Path.Combine(worldMapRoot, targetSave);
            string sourceMinimap = Path.Combine(minimapRoot, sourceSave);
            string targetMinimap = Path.Combine(minimapRoot, targetSave);

            if (!Directory.Exists(targetWorld))
            {
                result.Message = "找不到待还原的目标目录：" + targetWorld;
                return result;
            }
            if (Directory.Exists(sourceWorld))
            {
                result.Message = "原存档名已存在，无法覆盖还原：" + sourceWorld;
                return result;
            }
            if (hasMinimap && Directory.Exists(sourceMinimap))
            {
                result.Message = "原 minimap 存档名已存在，无法覆盖还原：" + sourceMinimap;
                return result;
            }

            FileTransaction tx = new FileTransaction();
            try
            {
                tx.MoveDirectory(targetWorld, sourceWorld);
                if (hasMinimap && Directory.Exists(targetMinimap))
                {
                    tx.MoveDirectory(targetMinimap, sourceMinimap);
                }

                // 若曾替换已有联机空档，将其还原回 targetSave
                string replacedWm = Path.Combine(backupDir, "replaced-target", "world-map", targetSave);
                if (record.GetFirst("ReplacedWorldTarget") == "1" && Directory.Exists(replacedWm))
                {
                    tx.MoveDirectory(replacedWm, targetWorld);
                }
                string replacedMm = Path.Combine(backupDir, "replaced-target", "minimap", targetSave);
                if (record.GetFirst("ReplacedMinimapTarget") == "1" && Directory.Exists(replacedMm))
                {
                    tx.MoveDirectory(replacedMm, targetMinimap);
                }

                // 恢复被转换的大地图维度
                foreach (string dimName in record.GetAll("ConvertedDim"))
                {
                    string dimDir = Path.Combine(sourceWorld, dimName);
                    string mwDir = Path.Combine(dimDir, "mw$" + worldId);
                    if (Directory.Exists(mwDir))
                    {
                        MoveDirIfExists(tx, Path.Combine(mwDir, "cache"), Path.Combine(dimDir, "cache"));
                        MoveDirIfExists(tx, Path.Combine(mwDir, "cache_1"), Path.Combine(dimDir, "cache_1"));
                        MoveDirIfExists(tx, Path.Combine(mwDir, "caves"), Path.Combine(dimDir, "caves"));
                        MoveFileIfExists(tx, Path.Combine(mwDir, ".lock"), Path.Combine(dimDir, ".lock"));
                        tx.MoveDirectory(mwDir, Path.Combine(dimDir, "cm$converted"));
                    }
                    RestoreBackedUpFile(tx, backupDir, xaeroRoot, Path.Combine(dimDir, "dimension_config.txt"));
                }

                // 恢复离线生成的维度（移出 mw$ 与自动创建的 dimension_config.txt）
                HashSet<string> createdDimCfgs = new HashSet<string>(
                    record.GetAll("CreatedDimensionConfig"),
                    StringComparer.OrdinalIgnoreCase);
                foreach (string dimName in record.GetAll("OfflineGeneratedDim"))
                {
                    string dimDir = Path.Combine(sourceWorld, dimName);
                    string mwDir = Path.Combine(dimDir, "mw$" + worldId);
                    if (Directory.Exists(mwDir))
                    {
                        MoveDirIfExists(tx, Path.Combine(mwDir, "cache"), Path.Combine(dimDir, "cache"));
                        MoveDirIfExists(tx, Path.Combine(mwDir, "cache_1"), Path.Combine(dimDir, "cache_1"));
                        MoveDirIfExists(tx, Path.Combine(mwDir, "caves"), Path.Combine(dimDir, "caves"));
                        MoveFileIfExists(tx, Path.Combine(mwDir, ".lock"), Path.Combine(dimDir, ".lock"));
                        string offlineStore = Path.Combine(backupDir, "_restored_offline", dimName);
                        tx.MoveDirectory(mwDir, offlineStore);
                    }
                    string dimCfg = Path.Combine(dimDir, "dimension_config.txt");
                    if (createdDimCfgs.Contains(dimName))
                    {
                        if (File.Exists(dimCfg))
                        {
                            string cfgStore = Path.Combine(backupDir, "_restored_offline", dimName + "_dimension_config.txt");
                            tx.MoveFile(dimCfg, cfgStore);
                        }
                    }
                    else
                    {
                        RestoreBackedUpFile(tx, backupDir, xaeroRoot, dimCfg);
                    }
                }

                // 恢复跳过的未转换大地图维度
                foreach (string dimName in record.GetAll("IncompleteDim"))
                {
                    string backedUpDim = Path.Combine(backupDir, "world-map", sourceSave, dimName);
                    string origDim = Path.Combine(sourceWorld, dimName);
                    if (Directory.Exists(backedUpDim) && !Directory.Exists(origDim))
                    {
                        tx.MoveDirectory(backedUpDim, origDim);
                    }
                }

                RestoreBackedUpFile(tx, backupDir, xaeroRoot, Path.Combine(sourceWorld, "server_config.txt"));

                // 恢复 minimap 航点与 config.txt
                if (hasMinimap && Directory.Exists(sourceMinimap))
                {
                    bool filterDeath = record.GetFirst("FilterDeathWaypoints") == "1";
                    foreach (string wpSpec in record.GetAll("MinimapWaypoint"))
                    {
                        string[] parts = wpSpec.Split('|');
                        if (parts.Length != 3) continue;
                        string dimDir = Path.Combine(sourceMinimap, parts[0]);
                        string destFile = Path.Combine(dimDir, parts[2]);
                        string origFile = Path.Combine(dimDir, parts[1]);
                        MoveFileIfExists(tx, destFile, origFile);
                        if (filterDeath)
                        {
                            RestoreBackedUpFile(tx, backupDir, xaeroRoot, origFile);
                        }
                    }

                    string mmCfg = Path.Combine(sourceMinimap, "config.txt");
                    string mmCfgBackup = Path.Combine(backupDir, "minimap", sourceSave, "config.txt");
                    if (File.Exists(mmCfgBackup))
                    {
                        tx.WriteFile(mmCfg, File.ReadAllBytes(mmCfgBackup));
                    }
                    else if (record.GetFirst("CreatedMinimapConfig") == "1" && File.Exists(mmCfg))
                    {
                        File.Delete(mmCfg);
                    }
                }

                result.Success = true;
                result.Message = "已成功还原 Xaero 主机→从机转换：" + targetSave + " → " + sourceSave;
                return result;
            }
            catch (Exception ex)
            {
                try { tx.Rollback(); } catch (Exception) { }
                result.Message = "还原失败并已回滚：" + ex.Message;
                return result;
            }
        }

        private static RestoreResult RestoreXaeroGuestToHost(BackupRecord record)
        {
            RestoreResult result = new RestoreResult();
            string xaeroRoot = record.GetFirst("XaeroRoot");
            string sourceSave = record.GetFirst("SourceSave");
            string targetSave = record.GetFirst("TargetSave");
            string worldId = record.GetFirst("WorldId");
            bool hasMinimap = record.GetFirst("HasMinimap") == "1";
            bool isCopyMode = string.Equals(record.GetFirst("OutputMode"), "Copy", StringComparison.OrdinalIgnoreCase);
            string backupDir = record.BackupDir;

            if (isCopyMode)
            {
                return RestoreCopyModeBackup(record, "从机→主机");
            }

            string worldMapRoot = Path.Combine(xaeroRoot, "world-map");
            string minimapRoot = Path.Combine(xaeroRoot, "minimap");
            string sourceWorld = Path.Combine(worldMapRoot, sourceSave);
            string targetWorld = Path.Combine(worldMapRoot, targetSave);
            string sourceMinimap = Path.Combine(minimapRoot, sourceSave);
            string targetMinimap = Path.Combine(minimapRoot, targetSave);

            if (!Directory.Exists(targetWorld))
            {
                result.Message = "找不到待还原的目标目录：" + targetWorld;
                return result;
            }
            if (Directory.Exists(sourceWorld))
            {
                result.Message = "原联机存档名已存在，无法覆盖还原：" + sourceWorld;
                return result;
            }
            if (hasMinimap && Directory.Exists(sourceMinimap))
            {
                result.Message = "原联机 minimap 存档名已存在，无法覆盖还原：" + sourceMinimap;
                return result;
            }

            FileTransaction tx = new FileTransaction();
            try
            {
                tx.MoveDirectory(targetWorld, sourceWorld);
                if (hasMinimap && Directory.Exists(targetMinimap))
                {
                    tx.MoveDirectory(targetMinimap, sourceMinimap);
                }

                string replacedWm = Path.Combine(backupDir, "replaced-target", "world-map", targetSave);
                if (record.GetFirst("ReplacedWorldTarget") == "1" && Directory.Exists(replacedWm))
                {
                    tx.MoveDirectory(replacedWm, targetWorld);
                }
                string replacedMm = Path.Combine(backupDir, "replaced-target", "minimap", targetSave);
                if (record.GetFirst("ReplacedMinimapTarget") == "1" && Directory.Exists(replacedMm))
                {
                    tx.MoveDirectory(replacedMm, targetMinimap);
                }

                foreach (string dimName in record.GetAll("ConvertedDim"))
                {
                    string dimDir = Path.Combine(sourceWorld, dimName);
                    string mwDir = Path.Combine(dimDir, "mw$" + worldId);
                    tx.CreateDirectory(mwDir);
                    MoveDirIfExists(tx, Path.Combine(dimDir, "cache"), Path.Combine(mwDir, "cache"));
                    MoveDirIfExists(tx, Path.Combine(dimDir, "cache_1"), Path.Combine(mwDir, "cache_1"));
                    MoveDirIfExists(tx, Path.Combine(dimDir, "caves"), Path.Combine(mwDir, "caves"));
                    MoveFileIfExists(tx, Path.Combine(dimDir, ".lock"), Path.Combine(mwDir, ".lock"));
                    RestoreBackedUpFile(tx, backupDir, xaeroRoot, Path.Combine(dimDir, "dimension_config.txt"));
                }

                foreach (string relZip in record.GetAll("MovedZip"))
                {
                    string src = Path.Combine(backupDir, relZip);
                    string dst = Path.Combine(xaeroRoot, relZip);
                    MoveFileIfExists(tx, src, dst);
                }

                RestoreBackedUpFile(tx, backupDir, xaeroRoot, Path.Combine(sourceWorld, "server_config.txt"));

                if (hasMinimap && Directory.Exists(sourceMinimap))
                {
                    bool filterDeath = record.GetFirst("FilterDeathWaypoints") == "1";
                    foreach (string wpSpec in record.GetAll("MinimapWaypoint"))
                    {
                        string[] parts = wpSpec.Split('|');
                        if (parts.Length != 3) continue;
                        string dimDir = Path.Combine(sourceMinimap, parts[0]);
                        string origFile = Path.Combine(dimDir, parts[1]);
                        MoveFileIfExists(tx, Path.Combine(dimDir, parts[2]), origFile);
                        if (filterDeath)
                        {
                            RestoreBackedUpFile(tx, backupDir, xaeroRoot, origFile);
                        }
                    }
                    foreach (string relRes in record.GetAll("MovedResidual"))
                    {
                        MoveFileIfExists(tx, Path.Combine(backupDir, relRes), Path.Combine(xaeroRoot, relRes));
                    }
                    RestoreBackedUpFile(tx, backupDir, xaeroRoot, Path.Combine(sourceMinimap, "config.txt"));
                }

                result.Success = true;
                result.Message = "已成功还原 Xaero 从机→主机转换：" + targetSave + " → " + sourceSave;
                return result;
            }
            catch (Exception ex)
            {
                try { tx.Rollback(); } catch (Exception) { }
                result.Message = "还原失败并已回滚：" + ex.Message;
                return result;
            }
        }

        private static RestoreResult RestoreXaeroGuestToGuest(BackupRecord record)
        {
            RestoreResult result = new RestoreResult();
            string xaeroRoot = record.GetFirst("XaeroRoot");
            string sourceSave = record.GetFirst("SourceSave");
            string targetSave = record.GetFirst("TargetSave");
            string sourceWorldId = record.GetFirst("SourceWorldId");
            string targetWorldId = record.GetFirst("TargetWorldId");
            if (string.IsNullOrEmpty(sourceWorldId)) sourceWorldId = record.GetFirst("WorldId");
            if (string.IsNullOrEmpty(targetWorldId)) targetWorldId = sourceWorldId;
            bool worldIdChanged = record.GetFirst("WorldIdChanged") == "1";
            bool hasMinimap = record.GetFirst("HasMinimap") == "1";
            bool filterDeath = record.GetFirst("FilterDeathWaypoints") == "1";
            bool isCopyMode = string.Equals(record.GetFirst("OutputMode"), "Copy", StringComparison.OrdinalIgnoreCase);
            string backupDir = record.BackupDir;

            if (isCopyMode)
            {
                return RestoreCopyModeBackup(record, "从机换服");
            }

            string worldMapRoot = Path.Combine(xaeroRoot, "world-map");
            string minimapRoot = Path.Combine(xaeroRoot, "minimap");
            string sourceWorld = Path.Combine(worldMapRoot, sourceSave);
            string targetWorld = Path.Combine(worldMapRoot, targetSave);
            string sourceMinimap = Path.Combine(minimapRoot, sourceSave);
            string targetMinimap = Path.Combine(minimapRoot, targetSave);

            if (!Directory.Exists(targetWorld))
            {
                result.Message = "找不到待还原的目标目录：" + targetWorld;
                return result;
            }
            if (Directory.Exists(sourceWorld))
            {
                result.Message = "原联机存档名已存在，无法覆盖还原：" + sourceWorld;
                return result;
            }
            if (hasMinimap && Directory.Exists(sourceMinimap))
            {
                result.Message = "原联机 minimap 存档名已存在，无法覆盖还原：" + sourceMinimap;
                return result;
            }

            FileTransaction tx = new FileTransaction();
            try
            {
                tx.MoveDirectory(targetWorld, sourceWorld);
                if (hasMinimap && Directory.Exists(targetMinimap))
                {
                    tx.MoveDirectory(targetMinimap, sourceMinimap);
                }

                string replacedWm = Path.Combine(backupDir, "replaced-target", "world-map", targetSave);
                if (record.GetFirst("ReplacedWorldTarget") == "1" && Directory.Exists(replacedWm))
                {
                    tx.MoveDirectory(replacedWm, targetWorld);
                }
                string replacedMm = Path.Combine(backupDir, "replaced-target", "minimap", targetSave);
                if (record.GetFirst("ReplacedMinimapTarget") == "1" && Directory.Exists(replacedMm))
                {
                    tx.MoveDirectory(replacedMm, targetMinimap);
                }

                if (worldIdChanged)
                {
                    foreach (string dimName in record.GetAll("RenamedDim"))
                    {
                        string dimDir = Path.Combine(sourceWorld, dimName);
                        string newMw = Path.Combine(dimDir, "mw$" + targetWorldId);
                        string oldMw = Path.Combine(dimDir, "mw$" + sourceWorldId);
                        MoveDirIfExists(tx, newMw, oldMw);
                        RestoreBackedUpFile(tx, backupDir, xaeroRoot, Path.Combine(dimDir, "dimension_config.txt"));
                    }
                    RestoreBackedUpFile(tx, backupDir, xaeroRoot, Path.Combine(sourceWorld, "server_config.txt"));
                }

                if (hasMinimap && Directory.Exists(sourceMinimap))
                {
                    if (worldIdChanged)
                    {
                        foreach (string wpSpec in record.GetAll("MinimapWaypoint"))
                        {
                            string[] parts = wpSpec.Split('|');
                            if (parts.Length != 3) continue;
                            string dimDir = Path.Combine(sourceMinimap, parts[0]);
                            string destFile = Path.Combine(dimDir, parts[2]);
                            string origFile = Path.Combine(dimDir, parts[1]);
                            MoveFileIfExists(tx, destFile, origFile);
                            if (filterDeath)
                            {
                                RestoreBackedUpFile(tx, backupDir, xaeroRoot, origFile);
                            }
                        }
                        RestoreBackedUpFile(tx, backupDir, xaeroRoot, Path.Combine(sourceMinimap, "config.txt"));
                    }
                    else if (filterDeath)
                    {
                        foreach (string wpRel in record.GetAll("FilteredWaypoint"))
                        {
                            string[] parts = wpRel.Split('|');
                            if (parts.Length != 2) continue;
                            string origFile = Path.Combine(sourceMinimap, parts[0], parts[1]);
                            RestoreBackedUpFile(tx, backupDir, xaeroRoot, origFile);
                        }
                    }
                }

                result.Success = true;
                result.Message = "已成功还原 Xaero 从机换服迁移：" + targetSave + " → " + sourceSave;
                return result;
            }
            catch (Exception ex)
            {
                try { tx.Rollback(); } catch (Exception) { }
                result.Message = "还原失败并已回滚：" + ex.Message;
                return result;
            }
        }

        private static RestoreResult RestoreCopyModeBackup(BackupRecord record, string dirLabel)
        {
            RestoreResult result = new RestoreResult();
            string xaeroRoot = record.GetFirst("XaeroRoot");
            string outputXaeroRoot = record.GetFirst("OutputXaeroRoot");
            if (string.IsNullOrEmpty(outputXaeroRoot))
            {
                outputXaeroRoot = xaeroRoot;
            }
            string targetSave = record.GetFirst("TargetSave");
            bool hasMinimap = record.GetFirst("HasMinimap") == "1";
            string backupDir = record.BackupDir;

            string targetWorld = Path.Combine(outputXaeroRoot, "world-map", targetSave);
            string targetMinimap = Path.Combine(outputXaeroRoot, "minimap", targetSave);
            string archiveWm = Path.Combine(backupDir, "_restored_copy_target", "world-map", targetSave);
            string archiveMm = Path.Combine(backupDir, "_restored_copy_target", "minimap", targetSave);
            string replacedWm = Path.Combine(backupDir, "replaced-target", "world-map", targetSave);
            string replacedMm = Path.Combine(backupDir, "replaced-target", "minimap", targetSave);

            FileTransaction tx = new FileTransaction();
            try
            {
                if (Directory.Exists(targetWorld))
                {
                    tx.MoveDirectory(targetWorld, archiveWm);
                }
                if (hasMinimap && Directory.Exists(targetMinimap))
                {
                    tx.MoveDirectory(targetMinimap, archiveMm);
                }

                if (record.GetFirst("ReplacedWorldTarget") == "1" && Directory.Exists(replacedWm))
                {
                    tx.MoveDirectory(replacedWm, targetWorld);
                }
                if (record.GetFirst("ReplacedMinimapTarget") == "1" && Directory.Exists(replacedMm))
                {
                    tx.MoveDirectory(replacedMm, targetMinimap);
                }

                result.Success = true;
                result.Message = "已成功还原 Xaero " + dirLabel + " 复制输出：" + targetSave +
                    "（已移除新生成的目标目录" +
                    (record.GetFirst("ReplacedWorldTarget") == "1" || record.GetFirst("ReplacedMinimapTarget") == "1"
                        ? "并恢复原目标目录"
                        : string.Empty) +
                    "，源存档全程未改动）。";
                return result;
            }
            catch (Exception ex)
            {
                try { tx.Rollback(); } catch (Exception) { }
                result.Message = "还原失败并已回滚：" + ex.Message;
                return result;
            }
        }

        private static BackupRecord ParseManifest(string dir, string manifestPath)
        {
            try
            {
                string[] lines = File.ReadAllLines(manifestPath, Encoding.UTF8);
                BackupRecord rec = new BackupRecord();
                rec.BackupDir = dir;
                rec.ManifestPath = manifestPath;

                foreach (string line in lines)
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1);
                    List<string> list;
                    if (!rec.Entries.TryGetValue(key, out list))
                    {
                        list = new List<string>();
                        rec.Entries[key] = list;
                    }
                    list.Add(val);
                }

                string typeStr = rec.GetFirst("Type");
                if (string.Equals(typeStr, "HostReplace", StringComparison.OrdinalIgnoreCase))
                {
                    rec.Type = BackupRecordType.HostReplace;
                    rec.Summary = "房主替换：" + rec.GetFirst("WorldName") + " (" +
                        ShortUuid(rec.GetFirst("OldHostUuid")) + " → " + ShortUuid(rec.GetFirst("NewHostUuid")) + ")";
                }
                else if (string.Equals(typeStr, "HostSyncOnly", StringComparison.OrdinalIgnoreCase))
                {
                    rec.Type = BackupRecordType.HostSyncOnly;
                    string hName = rec.GetFirst("HostName");
                    string hLabel = string.IsNullOrEmpty(hName)
                        ? ShortUuid(rec.GetFirst("HostUuid"))
                        : (hName + " / " + ShortUuid(rec.GetFirst("HostUuid")));
                    rec.Summary = "仅同步房主到 playerdata：" + rec.GetFirst("WorldName") + " (" + hLabel + ")";
                }
                else if (string.Equals(typeStr, "XaeroHostToGuest", StringComparison.OrdinalIgnoreCase))
                {
                    rec.Type = BackupRecordType.XaeroHostToGuest;
                    string modeTag = string.Equals(rec.GetFirst("OutputMode"), "Copy", StringComparison.OrdinalIgnoreCase)
                        ? " [复制输出]" : string.Empty;
                    rec.Summary = "Xaero 主机→从机：" + rec.GetFirst("SourceSave") + " → " + rec.GetFirst("TargetSave") + modeTag;
                }
                else if (string.Equals(typeStr, "XaeroGuestToHost", StringComparison.OrdinalIgnoreCase))
                {
                    rec.Type = BackupRecordType.XaeroGuestToHost;
                    string modeTag = string.Equals(rec.GetFirst("OutputMode"), "Copy", StringComparison.OrdinalIgnoreCase)
                        ? " [复制输出]" : string.Empty;
                    rec.Summary = "Xaero 从机→主机：" + rec.GetFirst("SourceSave") + " → " + rec.GetFirst("TargetSave") + modeTag;
                }
                else if (string.Equals(typeStr, "XaeroGuestToGuest", StringComparison.OrdinalIgnoreCase))
                {
                    rec.Type = BackupRecordType.XaeroGuestToGuest;
                    string modeTag = string.Equals(rec.GetFirst("OutputMode"), "Copy", StringComparison.OrdinalIgnoreCase)
                        ? " [复制输出]" : string.Empty;
                    string idTag = rec.GetFirst("WorldIdChanged") == "1"
                        ? (" (ID " + rec.GetFirst("SourceWorldId") + "→" + rec.GetFirst("TargetWorldId") + ")")
                        : string.Empty;
                    rec.Summary = "Xaero 从机换服：" + rec.GetFirst("SourceSave") + " → " + rec.GetFirst("TargetSave") + idTag + modeTag;
                }
                else
                {
                    return null;
                }

                rec.ManifestLastWriteUtc = File.GetLastWriteTimeUtc(manifestPath);
                rec.IsRestored = string.Equals(rec.GetFirst("Restored"), "1", StringComparison.Ordinal);

                DateTime ts;
                string tsRaw = rec.GetFirst("Timestamp");
                string[] formats = new string[] { "yyyy-MM-dd HH:mm:ss.fff", "yyyy-MM-dd HH:mm:ss" };
                if (DateTime.TryParseExact(
                    tsRaw,
                    formats,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out ts))
                {
                    rec.Timestamp = ts;
                }
                else if (DateTime.TryParse(
                    tsRaw,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out ts))
                {
                    rec.Timestamp = ts;
                }
                else
                {
                    rec.Timestamp = Directory.GetCreationTime(dir);
                }
                return rec;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void RestoreBackedUpFile(
            FileTransaction tx,
            string backupDir,
            string xaeroRoot,
            string destPath)
        {
            string relative = destPath.Substring(xaeroRoot.Length)
                .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string backupFile = Path.Combine(backupDir, relative);
            if (File.Exists(backupFile))
            {
                tx.WriteFile(destPath, File.ReadAllBytes(backupFile));
            }
        }

        private static void MoveDirIfExists(FileTransaction tx, string src, string dst)
        {
            if (Directory.Exists(src) && !Directory.Exists(dst))
            {
                tx.MoveDirectory(src, dst);
            }
        }

        private static void MoveFileIfExists(FileTransaction tx, string src, string dst)
        {
            if (File.Exists(src) && !File.Exists(dst))
            {
                tx.MoveFile(src, dst);
            }
        }

        private static string ShortUuid(string uuid)
        {
            if (string.IsNullOrEmpty(uuid)) return "?";
            return uuid.Length > 8 ? uuid.Substring(0, 8) : uuid;
        }

        public static List<string> GetAllowedBackupRoots(WorkspaceContext ctx)
        {
            List<string> roots = new List<string>();
            if (ctx == null)
            {
                return roots;
            }
            if (!string.IsNullOrEmpty(ctx.VersionRoot))
            {
                roots.Add(WorkspaceLocator.TrimDir(Path.GetFullPath(
                    Path.Combine(ctx.VersionRoot, ".mc-host-switcher-backups"))));
            }
            if (!string.IsNullOrEmpty(ctx.StandaloneSavePath))
            {
                roots.Add(WorkspaceLocator.TrimDir(Path.GetFullPath(
                    Path.Combine(ctx.StandaloneSavePath, ".mc-host-switcher-backups"))));
            }
            if (!string.IsNullOrEmpty(ctx.XaeroRoot))
            {
                roots.Add(WorkspaceLocator.TrimDir(Path.GetFullPath(
                    Path.Combine(ctx.XaeroRoot, ".xaero-converter-backups"))));
            }
            return roots;
        }

        public bool DeleteBackupDirectory(WorkspaceContext ctx, string backupDir)
        {
            if (ctx == null)
            {
                throw new InvalidOperationException("工作区上下文为空，无法校验备份目录安全性。");
            }
            if (string.IsNullOrWhiteSpace(backupDir))
            {
                throw new InvalidOperationException("待删除的备份路径为空。");
            }

            string target = WorkspaceLocator.TrimDir(Path.GetFullPath(backupDir.Trim()));
            List<string> allowedRoots = GetAllowedBackupRoots(ctx);
            bool insideAllowed = false;
            foreach (string root in allowedRoots)
            {
                if (string.Equals(target, root, StringComparison.OrdinalIgnoreCase))
                {
                    insideAllowed = false;
                    break;
                }
                string prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                    Path.DirectorySeparatorChar;
                if (target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    insideAllowed = true;
                    break;
                }
            }

            if (!insideAllowed)
            {
                throw new InvalidOperationException("拒绝删除非本工具备份目录内的路径：" + target);
            }

            if (Directory.Exists(target))
            {
                Directory.Delete(target, true);
            }
            return !Directory.Exists(target);
        }

        public static long ComputeDirectorySizeBytes(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return 0;
            }
            long total = 0;
            try
            {
                foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        total += new FileInfo(file).Length;
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return total;
        }

        public static string FormatByteSize(long bytes)
        {
            if (bytes < 1024L)
            {
                return bytes + " B";
            }
            if (bytes < 1024L * 1024L)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:F1} KB", bytes / 1024.0);
            }
            if (bytes < 1024L * 1024L * 1024L)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:F2} MB", bytes / (1024.0 * 1024.0));
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:F2} GB", bytes / (1024.0 * 1024.0 * 1024.0));
        }
    }
}
