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
        XaeroGuestToGuest,
        HostUnbind,
        HostBind,
        PlayerMigrate
    }

    public sealed class BackupRecord
    {
        public BackupRecordType Type { get; set; }
        public string BackupDir { get; set; }
        public string ManifestPath { get; set; }
        public DateTime Timestamp { get; set; }
        public DateTime ManifestLastWriteUtc { get; set; }
        public WorkspaceContext Workspace { get; internal set; }
        public bool Unsupported
        {
            get
            {
                string schema = GetFirst("Schema");
                return Legacy && (IsBinding || IsPlayerMigrate || (schema.Length > 0 && schema != "1"));
            }
        }
        public bool IsBinding { get { return Type == BackupRecordType.HostBind || Type == BackupRecordType.HostUnbind; } }
        public bool IsPlayerMigrate { get { return Type == BackupRecordType.PlayerMigrate; } }
        public bool Legacy { get { return GetFirst("Schema") != (IsPlayerMigrate ? "4" : IsBinding ? "3" : "2"); } }
        public bool IsHost { get { return IsBinding || IsPlayerMigrate || Type == BackupRecordType.HostReplace || Type == BackupRecordType.HostSyncOnly; } }
        public bool Pending { get { return !Legacy && !IsRestored && GetFirst("Status") != "Complete" && GetFirst("Status") != "RolledBack"; } }
        public string StateText { get { return IsRestored ? "已还原" : Legacy ? "旧版 · 只读" : Pending ? "需要恢复" : GetFirst("Status") == "RolledBack" ? "已回滚" : "待检查"; } }
        public bool IsRestored { get; set; }
        public string Summary { get; set; }
        public Dictionary<string, List<string>> Entries { get; private set; }

        public string TypeLabel
        {
            get
            {
                switch (Type)
                {
                    case BackupRecordType.HostUnbind: return "解除绑定";
                    case BackupRecordType.HostBind: return "指定房主";
                    case BackupRecordType.PlayerMigrate: return "玩家数据迁移";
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

    public enum BackupHealthState
    {
        PendingCheck,
        Restorable,
        LegacyReadOnly,
        MissingOrCorrupt,
        TargetConflict,
        NeedsRecovery,
        RolledBack,
        Restored
    }

    public sealed class BackupInspection
    {
        public BackupHealthState HealthState { get; set; }
        public string StateLabel { get; set; }
        public string TargetSummary { get; set; }
        public string DetailText { get; set; }
        public bool CanRestore { get; set; }
        public bool CanDelete { get; set; }
        public List<string> ExternalLegacyPaths { get; private set; }

        public BackupInspection()
        {
            ExternalLegacyPaths = new List<string>();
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
                if (!Directory.Exists(root) || !BackupPaths.Safe(root))
                {
                    continue;
                }
                foreach (string dir in Directory.GetDirectories(root))
                {
                    if (!BackupPaths.Safe(dir)) continue;
                    string manifest = Path.Combine(dir, "backup_manifest.txt");
                    if (!File.Exists(manifest) || seen.Contains(manifest))
                    {
                        continue;
                    }
                    seen.Add(manifest);
                    BackupRecord rec = ParseManifest(dir, manifest);
                    if (rec != null && (includeRestored || !rec.IsRestored))
                    {
                        rec.Workspace = ctx;
                        if (!rec.IsHost && rec.GetFirst("Layout") == "LegacySplit")
                            rec.Summary = "经典双根 · " + rec.Summary;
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

        public BackupInspection InspectRecord(BackupRecord record)
        {
            BackupInspection info = new BackupInspection();
            if (record == null)
            {
                info.HealthState = BackupHealthState.MissingOrCorrupt;
                info.StateLabel = "缺件或损坏";
                info.DetailText = "备份记录为空。";
                info.CanRestore = false;
                info.CanDelete = false;
                return info;
            }
            if (record.Unsupported)
            {
                info.HealthState = BackupHealthState.LegacyReadOnly;
                info.StateLabel = "格式不支持";
                info.DetailText = "无法核对备份格式，已禁止自动还原与删除。";
                info.CanRestore = info.CanDelete = false;
                return info;
            }
            if (record.IsRestored)
            {
                info.HealthState = BackupHealthState.Restored;
                info.StateLabel = "已还原";
                info.DetailText = "该记录已完成还原。备份目录内可能仍保留撤销时归档的文件。";
                info.CanRestore = false;
                info.CanDelete = true;
                return info;
            }
            if (record.Legacy)
            {
                info.HealthState = BackupHealthState.LegacyReadOnly;
                info.StateLabel = "旧版待核对";
                info.DetailText = "旧版备份缺少创建时哈希，无法验证创建时完整性，仅支持只读查看与手动恢复。";
                info.CanRestore = false;
                info.CanDelete = true;
                string[] legacyKeys = new string[] { "LevelBackupPath", "OldHostPlayerDataBackupPath" };
                string normBackupDir = WorkspaceLocator.TrimDir(Path.GetFullPath(record.BackupDir));
                string prefix = normBackupDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                    Path.DirectorySeparatorChar;
                foreach (string key in legacyKeys)
                {
                    foreach (string rawPath in record.GetAll(key))
                    {
                        if (string.IsNullOrWhiteSpace(rawPath)) continue;
                        try
                        {
                            string full = Path.GetFullPath(rawPath.Trim());
                            bool inside = string.Equals(full, normBackupDir, StringComparison.OrdinalIgnoreCase) ||
                                full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
                            if (!inside && File.Exists(full))
                            {
                                info.ExternalLegacyPaths.Add(full);
                            }
                        }
                        catch (Exception) { }
                    }
                }
                if (info.ExternalLegacyPaths.Count > 0)
                {
                    info.DetailText += "\n检测到外部旧版备份文件（删除清单时不会删除它们）：\n" +
                        string.Join("\n", info.ExternalLegacyPaths.ToArray());
                }
                return info;
            }
            string status = record.GetFirst("Status");
            if (string.Equals(status, "RolledBack", StringComparison.OrdinalIgnoreCase))
            {
                info.HealthState = BackupHealthState.RolledBack;
                info.StateLabel = "已回滚";
                info.DetailText = "该操作失败后已自动回滚，无需再还原。";
                info.CanRestore = false;
                info.CanDelete = true;
                return info;
            }
            if (record.Pending)
            {
                info.HealthState = BackupHealthState.NeedsRecovery;
                info.StateLabel = "需要恢复";
                info.DetailText = "上次操作未完成，禁止普通清理，请先查看日志并核对存档。";
                info.CanRestore = false;
                info.CanDelete = false;
                return info;
            }
            try
            {
                string plan = CheckRestore(record);
                info.HealthState = BackupHealthState.Restorable;
                info.StateLabel = "可还原";
                info.TargetSummary = plan;
                info.DetailText = plan;
                info.CanRestore = true;
                info.CanDelete = true;
            }
            catch (Exception ex)
            {
                string msg = ex.Message ?? string.Empty;
                bool corrupt = msg.IndexOf("缺件", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    msg.IndexOf("缺失", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    msg.IndexOf("损坏", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    msg.IndexOf("发生变化", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    msg.IndexOf("哈希", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    msg.IndexOf("链接", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    msg.IndexOf("不可访问", StringComparison.OrdinalIgnoreCase) >= 0;
                info.HealthState = corrupt ? BackupHealthState.MissingOrCorrupt : BackupHealthState.TargetConflict;
                info.StateLabel = corrupt ? "缺件或损坏" : "需核对";
                info.DetailText = msg;
                info.CanRestore = false;
                info.CanDelete = true;
            }
            return info;
        }

        public static string CheckRestore(BackupRecord record)
        {
            if (record == null || record.Workspace == null || record.IsRestored)
                throw new IOException("请刷新备份列表，重新选择记录。");
            if (record.Legacy) throw new IOException("旧版记录无法确认原始哈希。请核对本机目录并手动恢复 level.dat、playerdata 或 world-map / minimap。");
            if (record.GetFirst("Status") != "Complete") throw new IOException("记录不完整，请先检查操作日志。");
            var current = ParseManifest(record.BackupDir, record.ManifestPath);
            if (current == null || current.IsRestored || current.Type != record.Type ||
                current.ManifestLastWriteUtc != record.ManifestLastWriteUtc)
                throw new IOException("备份发生变化，请刷新。");
            BackupPaths.CheckTree(record.BackupDir);
            return record.IsHost ? HostBackup.Validate(record) : MapBackup.Check(record);
        }

        public RestoreResult RestoreBackup(BackupRecord record)
        {
            try
            {
                CheckRestore(record);
                return record.IsHost ? HostBackup.Restore(record) : MapBackup.Restore(record);
            }
            catch (Exception ex)
            {
                return new RestoreResult { Message = "还原未完成：" + ex.Message };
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
                if (typeStr == "HostUnbind" || typeStr == "HostBind")
                {
                    rec.Type = typeStr == "HostBind" ? BackupRecordType.HostBind : BackupRecordType.HostUnbind;
                    string old = rec.GetFirst("OldHostUuid"), next = rec.GetFirst("NewHostUuid");
                    rec.Summary = rec.TypeLabel + "：" + rec.GetFirst("WorldName") + " (" +
                        (old.Length == 0 ? "未绑定" : ShortUuid(old)) + " → " +
                        (next.Length == 0 ? "未绑定" : ShortUuid(next)) + ")";
                }
                else if (string.Equals(typeStr, "PlayerMigrate", StringComparison.OrdinalIgnoreCase))
                {
                    rec.Type = BackupRecordType.PlayerMigrate;
                    string srcName = rec.GetFirst("SourceName");
                    string dstName = rec.GetFirst("TargetName");
                    string srcLabel = string.IsNullOrEmpty(srcName)
                        ? ShortUuid(rec.GetFirst("SourceUuid"))
                        : (srcName + "/" + ShortUuid(rec.GetFirst("SourceUuid")));
                    string dstLabel = string.IsNullOrEmpty(dstName)
                        ? ShortUuid(rec.GetFirst("TargetUuid"))
                        : (dstName + "/" + ShortUuid(rec.GetFirst("TargetUuid")));
                    string modeLabel = rec.GetFirst("RemoveSource") == "1" ? " · 移除源" : " · 复制";
                    rec.Summary = "玩家数据迁移：" + rec.GetFirst("WorldName") + " (" + srcLabel + " → " + dstLabel + modeLabel + ")";
                }
                else if (string.Equals(typeStr, "HostReplace", StringComparison.OrdinalIgnoreCase))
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
                try
                {
                    roots.Add(HostBackup.Root(ctx.StandaloneSavePath, ctx));
                }
                catch (Exception) { }
                roots.Add(WorkspaceLocator.TrimDir(Path.GetFullPath(
                    Path.Combine(ctx.StandaloneSavePath, ".mc-host-switcher-backups"))));
            }
            if (!string.IsNullOrEmpty(ctx.XaeroRoot))
            {
                roots.Add(WorkspaceLocator.TrimDir(Path.GetFullPath(
                    Path.Combine(ctx.XaeroRoot, ".xaero-converter-backups"))));
            }
            if (ctx.Layout != null && !string.IsNullOrEmpty(ctx.VersionRoot))
            {
                foreach (var layout in new[] {
                    new XaeroLayout(ctx.VersionRoot, XaeroLayoutKind.LegacySplit),
                    new XaeroLayout(Path.Combine(ctx.VersionRoot, "xaero"), XaeroLayoutKind.UnifiedModern) })
                    if (Directory.Exists(layout.BackupRoot) && !roots.Contains(layout.BackupRoot))
                        roots.Add(layout.BackupRoot);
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
                if (string.Equals(Path.GetDirectoryName(target), root, StringComparison.OrdinalIgnoreCase))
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
                BackupPaths.CheckTree(target);
                string path = Path.Combine(target, "backup_manifest.txt");
                BackupRecord found = File.Exists(path) ? ParseManifest(target, path) : null;
                if (found == null || found.Unsupported || found.Pending) throw new InvalidOperationException("记录缺失或操作中断，拒绝清理。");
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
