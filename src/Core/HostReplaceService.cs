using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace MCHostSwitcher.Core
{
    public enum OldHostSyncStatus
    {
        NoHostPlayerTag,
        HostUuidUnknown,
        Matches,
        PlayerDataMissing,
        HashMismatch,
        PlayerDataDamaged,
        PlayerDataOlderAndMismatch
    }

    public sealed class PlayerRecord
    {
        public string FilePath { get; set; }
        public string FileUuid { get; set; }
        public string InnerUuid { get; set; }
        public string PlayerName { get; set; }
        public string UuidVersionLabel { get; set; }
        public bool IsLegacyUuid { get; set; }
        public int DataVersion { get; set; }
        public int XpLevel { get; set; }
        public bool HasXpLevel { get; set; }
        public string Dimension { get; set; }
        public bool HasPos { get; set; }
        public double PosX { get; set; }
        public double PosY { get; set; }
        public double PosZ { get; set; }
        public int InventoryCount { get; set; }
        public bool HasInventory { get; set; }
        public string Problem { get; internal set; }
        internal string FileHash;
        internal string PayloadHash;
        internal PlayerNbtSummary Summary;
        public bool ParseOk { get; set; }
        public bool IsCurrentHost { get; set; }
        public long Size { get; set; }
        public DateTime Modified { get; set; }

        public string EffectiveUuid
        {
            get { return string.IsNullOrEmpty(InnerUuid) ? FileUuid : InnerUuid; }
        }

        public bool FileMatchesInnerUuid
        {
            get
            {
                return string.IsNullOrEmpty(InnerUuid) ||
                    string.Equals(InnerUuid, FileUuid, StringComparison.OrdinalIgnoreCase);
            }
        }

        public string DisplayName
        {
            get { return string.IsNullOrEmpty(PlayerName) ? "(未知玩家)" : PlayerName; }
        }

        public string FormatPos()
        {
            if (!HasPos)
            {
                return "未知";
            }
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0:F0}, {1:F0}, {2:F0}",
                PosX, PosY, PosZ);
        }

        public string FormatNote()
        {
            List<string> notes = new List<string>();
            if (!ParseOk)
            {
                notes.Add(!FileMatchesInnerUuid ? "UUID 不符" : "不可用");
            }
            else
            {
                if (IsCurrentHost)
                {
                    notes.Add("当前房主");
                }
                if (string.IsNullOrEmpty(InnerUuid))
                {
                    notes.Add("缺少UUID");
                }
                else if (!FileMatchesInnerUuid)
                {
                    notes.Add("UUID与文件名不符");
                }
                if (IsLegacyUuid)
                {
                    notes.Add("旧版UUID");
                }
            }
            return string.Join("；", notes.ToArray());
        }
    }

    public sealed class WorldHostSnapshot
    {
        public string WorldDir { get; set; }
        internal string LevelHash;
        internal string OldFileHash;
        public string WorldName { get; set; }
        public string LevelPath { get; set; }
        public string PlayerDataDir { get; set; }
        public int DataVersion { get; set; }
        public bool IsModern { get; internal set; }
        public string VersionName { get; internal set; }
        public string VersionWarning { get; internal set; }
        internal string RosterHash;
        public int UnusableCount { get { return Players.Count(p => !p.ParseOk); } }
        public int MatchedNames { get { return Players.Count(p => p.ParseOk && !string.IsNullOrEmpty(p.PlayerName)); } }
        public string CacheWarning { get; internal set; }
        public bool HasPlayerTag { get; set; }
        public string HostUuid { get; set; }
        public string HostName { get; set; }
        public string HostUuidVersionLabel { get; set; }
        public bool HostIsLegacyUuid { get; set; }
        public string HostPlayerPayloadSha256 { get; set; }
        public int HostPlayerPayloadLength { get; set; }
        public PlayerNbtSummary HostPlayerSummary { get; set; }
        public DateTime LevelDatModified { get; set; }
        public OldHostSyncStatus OldHostSyncStatus { get; set; }
        public string OldHostPlayerDataPath { get; set; }
        public string OldHostPlayerDataSha256 { get; set; }
        public DateTime OldHostPlayerDataModified { get; set; }
        public bool OldHostPlayerDataExists { get; set; }
        public PlayerNbtSummary OldHostPlayerDataSummary { get; set; }
        public int NameCacheCount { get; set; }
        public List<PlayerRecord> Players { get; private set; }
        public List<string> Errors { get; private set; }

        public WorldHostSnapshot()
        {
            DataVersion = -1;
            Players = new List<PlayerRecord>();
            Errors = new List<string>();
        }

        public bool NeedsOldHostSyncPrompt
        {
            get
            {
                return OldHostSyncStatus == OldHostSyncStatus.PlayerDataDamaged ||
                    OldHostSyncStatus == OldHostSyncStatus.PlayerDataMissing ||
                    OldHostSyncStatus == OldHostSyncStatus.HashMismatch ||
                    OldHostSyncStatus == OldHostSyncStatus.PlayerDataOlderAndMismatch;
            }
        }

        public string OldHostSyncDescription
        {
            get
            {
                if (IsModern) return HostUuid == null ? "未绑定 · 按账号读取" : "已绑定";
                switch (OldHostSyncStatus)
                {
                    case OldHostSyncStatus.Matches:
                        return "与 playerdata 一致（无需回写）";
                    case OldHostSyncStatus.PlayerDataDamaged:
                        return "房主玩家文件损坏，需确认修复";
                    case OldHostSyncStatus.PlayerDataMissing:
                        return "playerdata 中缺少旧房主文件";
                    case OldHostSyncStatus.PlayerDataOlderAndMismatch:
                        return "两份进度不同，文件时间仅供参考";
                    case OldHostSyncStatus.HashMismatch:
                        return "两份进度不同，文件时间仅供参考";
                    case OldHostSyncStatus.NoHostPlayerTag:
                        return "level.dat 无 Data.Player";
                    default:
                        return "无法识别旧房主 UUID";
                }
            }
        }
    }

    public enum HostAction { Replace, Sync, RestoreSelf, Unbind, Bind }

    public sealed class HostReplaceOptions
    {
        public string WorldDir { get; set; }
        public string TargetPlayerFilePath { get; set; }
        private bool? sync;
        public bool SyncOldHostToPlayerData { get { return sync == true; } set { sync = value; } }
        internal bool HasChoice { get { return sync.HasValue; } }
        public HostAction Action { get; set; }
        public bool ConfirmUnusablePlayers { get; set; }
        public bool ConfirmRepair { get; set; }
        public bool ConfirmRestoreSelf { get; set; }
        public WorldHostSnapshot Preview { get; set; }
        public string BackupRoot { get; set; }
        public bool AllowUuidMismatch { get; set; }
        public bool AllowDataVersionMismatch { get; set; }
        public WorkspaceContext Workspace { get; set; }
    }

    public sealed class HostReplaceResult
    {
        public bool NoChange { get; internal set; }
        public bool Success { get; set; }
        public bool Verified { get; set; }
        public string LevelBackupPath { get; set; }
        public string ManifestBackupDir { get; set; }
        public bool OldHostSyncPerformed { get; set; }
        public string OldHostPlayerDataBackupPath { get; set; }
        public bool OldHostPlayerDataCreated { get; set; }
        public string VerificationDetail { get; set; }
        public List<string> Log { get; private set; }

        public HostReplaceResult()
        {
            Log = new List<string>();
        }
    }

    public sealed class HostReplaceService
    {
        private static readonly Regex UuidFileRegex = new Regex(
            @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\.dat$",
            RegexOptions.Compiled);

        public List<string> GetWorldSaves(WorkspaceContext ctx)
        {
            List<string> saves = new List<string>();
            if (ctx == null)
            {
                return saves;
            }
            if (ctx.Mode == WorkspaceMode.SaveOnly && !string.IsNullOrEmpty(ctx.StandaloneSavePath))
            {
                if (File.Exists(Path.Combine(ctx.StandaloneSavePath, "level.dat")))
                {
                    saves.Add(ctx.StandaloneSavePath);
                }
                return saves;
            }
            if (string.IsNullOrEmpty(ctx.SavesRoot) || !Directory.Exists(ctx.SavesRoot))
            {
                return saves;
            }
            foreach (string dir in Directory.GetDirectories(ctx.SavesRoot))
            {
                if (File.Exists(Path.Combine(dir, "level.dat")))
                {
                    saves.Add(WorkspaceLocator.TrimDir(dir));
                }
            }
            saves.Sort(StringComparer.CurrentCultureIgnoreCase);
            return saves;
        }

        public WorldHostSnapshot InspectWorld(string worldDir, WorkspaceContext ctx)
        {
            WorldHostSnapshot snap = new WorldHostSnapshot();
            try
            {
                snap.WorldDir = WorkspaceLocator.TrimDir(Path.GetFullPath(worldDir));
                snap.WorldName = Path.GetFileName(snap.WorldDir);
                snap.LevelPath = Path.Combine(snap.WorldDir, "level.dat");
                snap.PlayerDataDir = Path.Combine(snap.WorldDir, "playerdata");
                ctx = ctx ?? WorkspaceLocator.Resolve(snap.WorldDir);
                HostBackup.Root(snap.WorldDir, ctx);
                HostBackup.CheckPath(snap.PlayerDataDir);
                PlayerNameCache cache = PlayerNameCache.LoadFromFiles(ctx.UserCachePath, ctx.UsernameCachePath);
                snap.NameCacheCount = cache.Count;
                snap.CacheWarning = cache.Warning;

                byte[] raw = HostBackup.Read(snap.LevelPath);
                HostData level = HostData.Level(raw);
                snap.LevelHash = HostBackup.Hash(raw);
                snap.LevelDatModified = File.GetLastWriteTime(snap.LevelPath);
                snap.DataVersion = level.Version;
                snap.VersionName = level.VersionName;
                snap.IsModern = WorldLayout.IsReferenceWorld(level, snap.WorldDir);
                snap.VersionWarning = WorldLayout.VersionWarning(level, snap.IsModern);
                if (snap.IsModern)
                {
                    snap.PlayerDataDir = WorldLayout.ModernDirectory(snap.WorldDir);
                    snap.HostUuid = level.Binding;
                    snap.HostName = cache.Lookup(level.Binding);
                }
                snap.HasPlayerTag = level.Player != null;
                snap.OldHostSyncStatus = OldHostSyncStatus.NoHostPlayerTag;
                if (snap.HasPlayerTag)
                {
                    PlayerNbtSummary summary = level.Summary;
                    snap.HostPlayerSummary = summary;
                    snap.HostUuid = summary.InnerUuid;
                    snap.HostIsLegacyUuid = summary.IsLegacyUuid;
                    snap.HostUuidVersionLabel = summary.UuidVersionLabel;
                    snap.HostName = cache.Lookup(snap.HostUuid);
                    snap.HostPlayerPayloadLength = level.Player.Length;
                    snap.HostPlayerPayloadSha256 = HostBackup.Hash(level.Player);
                    snap.OldHostPlayerDataPath = Path.Combine(snap.PlayerDataDir, snap.HostUuid + ".dat");
                    snap.OldHostSyncStatus = OldHostSyncStatus.PlayerDataMissing;
                }

                if (Directory.Exists(snap.PlayerDataDir))
                {
                    foreach (string file in Directory.GetFiles(snap.PlayerDataDir))
                    {
                        if (!UuidFileRegex.IsMatch(Path.GetFileName(file).ToLowerInvariant())) continue;
                        PlayerRecord rec = ReadPlayerRecord(file, cache, snap.HostUuid);
                        if (snap.IsModern)
                        {
                            if (rec.FileHash == null) throw new IOException("无法核验玩家原件：" + file);
                            if (rec.IsLegacyUuid) { rec.ParseOk = false; rec.Problem = "新版角色缺少整数数组 UUID。"; }
                        }
                        snap.Players.Add(rec);
                        if (snap.IsModern) continue;
                        if (!rec.IsCurrentHost) continue;
                        if (snap.OldHostPlayerDataExists) throw new IOException("发现重复房主文件，已停止。");
                        snap.OldHostPlayerDataExists = true;
                        snap.OldHostPlayerDataModified = rec.Modified;
                        snap.OldFileHash = rec.FileHash;
                        if (!rec.FileMatchesInnerUuid || rec.FileHash == null) throw new IOException(rec.Problem);
                        snap.OldHostPlayerDataSummary = rec.ParseOk ? rec.Summary : null;
                        snap.OldHostPlayerDataSha256 = rec.PayloadHash;
                        snap.OldHostSyncStatus = !rec.ParseOk ? OldHostSyncStatus.PlayerDataDamaged :
                            rec.PayloadHash == snap.HostPlayerPayloadSha256 ? OldHostSyncStatus.Matches :
                            rec.Modified < snap.LevelDatModified ? OldHostSyncStatus.PlayerDataOlderAndMismatch :
                            OldHostSyncStatus.HashMismatch;
                    }
                }
                if (snap.IsModern)
                {
                    if (snap.Players.GroupBy(p=>p.FileUuid).Any(g=>g.Count()>1) ||
                        snap.Players.Where(p=>!string.IsNullOrEmpty(p.InnerUuid)).GroupBy(p=>p.InnerUuid).Any(g=>g.Count()>1))
                        throw new IOException("玩家 UUID 重复，无法确认角色归属。");
                    var current = snap.Players.SingleOrDefault(p=>p.IsCurrentHost);
                    if (snap.HostUuid != null && (current == null || !current.ParseOk))
                        throw new IOException("当前绑定的玩家文件缺失或损坏，请检查备份：" +
                            Path.Combine(snap.PlayerDataDir, snap.HostUuid + ".dat") +
                            (current == null ? "" : " " + current.Problem));
                    if (current != null) snap.HostPlayerSummary = current.Summary;
                    snap.RosterHash = WorldLayout.Digest(snap.Players.Select(p=>
                        new KeyValuePair<string,string>(Path.GetFileName(p.FilePath), p.FileHash)));
                }
                snap.Players.Sort(delegate(PlayerRecord x, PlayerRecord y)
                {
                    return x.IsCurrentHost == y.IsCurrentHost ? y.Modified.CompareTo(x.Modified) :
                        y.IsCurrentHost.CompareTo(x.IsCurrentHost);
                });
            }
            catch (Exception ex) { snap.Errors.Add(ex.Message); }
            return snap;
        }

        public List<PlayerRecord> SearchPlayers(List<PlayerRecord> players, string keyword)
        {
            if (players == null)
            {
                return new List<PlayerRecord>();
            }
            if (string.IsNullOrWhiteSpace(keyword))
            {
                return new List<PlayerRecord>(players);
            }
            string q = keyword.Trim();
            List<PlayerRecord> filtered = new List<PlayerRecord>();
            for (int i = 0; i < players.Count; i++)
            {
                PlayerRecord p = players[i];
                if (ContainsIgnoreCase(p.PlayerName, q) ||
                    ContainsIgnoreCase(p.FileUuid, q) ||
                    ContainsIgnoreCase(p.InnerUuid, q) ||
                    ContainsIgnoreCase(p.UuidVersionLabel, q) ||
                    (q == "离线" && p.UuidVersionLabel == "UUID v3") ||
                    (q == "正版" && p.UuidVersionLabel == "UUID v4") ||
                    ContainsIgnoreCase(p.Dimension, q))
                {
                    filtered.Add(p);
                }
            }
            return filtered;
        }

        public HostReplaceResult ExecuteReplace(HostReplaceOptions options)
        {
            HostReplaceResult result = new HostReplaceResult();
            try
            {
                if (options == null || string.IsNullOrWhiteSpace(options.WorldDir)) throw new IOException("请选择存档。");
                WorkspaceContext ctx = options.Workspace ?? WorkspaceLocator.Resolve(options.WorldDir);
                WorldHostSnapshot snap = InspectWorld(options.WorldDir, ctx);
                if (snap.Errors.Count > 0) throw new IOException(snap.Errors[0]);
                if (snap.IsModern)
                {
                    ExecuteBinding(options, snap, ctx, result);
                    return result;
                }
                if (options.Action == HostAction.Unbind || options.Action == HostAction.Bind)
                    throw new IOException("旧版存档不能修改房主引用。");
                PlayerRecord candidate = null;
                if (options.Action == HostAction.Replace)
                {
                    candidate = snap.Players.SingleOrDefault(p => HostBackup.Same(p.FilePath, options.TargetPlayerFilePath));
                    if (candidate == null) throw new IOException("请选择当前世界内的玩家文件。");
                    if (!candidate.ParseOk) throw new IOException(candidate.Problem);
                    if (candidate.IsCurrentHost) throw new IOException("你已是当前房主，无需替换。可单独选择恢复本人进度。");
                }
                else if (options.Action == HostAction.RestoreSelf)
                {
                    if (!options.ConfirmRestoreSelf) throw new IOException("从玩家文件恢复当前房主需要二次确认。");
                    candidate = snap.Players.SingleOrDefault(p => p.IsCurrentHost);
                    if (candidate == null || !candidate.ParseOk) throw new IOException("当前房主没有可用的玩家文件。");
                }
                else if (options.Action != HostAction.Sync || !snap.HasPlayerTag)
                    throw new IOException("当前世界没有可同步的本地主机进度。");

                WorldHostSnapshot seen = options.Preview;
                if (seen != null && (!HostBackup.Same(seen.WorldDir, snap.WorldDir) ||
                    seen.Errors.Count != 0 || seen.LevelHash != snap.LevelHash || seen.OldFileHash != snap.OldFileHash ||
                    (candidate != null && !seen.Players.Any(p => HostBackup.Same(p.FilePath, candidate.FilePath) &&
                        p.FileHash == candidate.FileHash))))
                    throw new IOException("存档或玩家文件在预览后有变化，请重新核对。");

                if (options.Action != HostAction.RestoreSelf && snap.NeedsOldHostSyncPrompt)
                {
                    if (!options.HasChoice) throw new IOException("请明确选择当前房主下次加入时使用的进度。");
                    if (!snap.OldHostPlayerDataExists && !options.SyncOldHostToPlayerData)
                        throw new IOException("缺少玩家文件，请确认新建后再操作。");
                    if (snap.OldHostSyncStatus == OldHostSyncStatus.PlayerDataDamaged &&
                        (!options.ConfirmRepair || !options.SyncOldHostToPlayerData))
                        throw new IOException("玩家文件损坏，请确认备份并用本地主机进度修复。");
                }
                if (options.Action != HostAction.Replace &&
                    (!snap.NeedsOldHostSyncPrompt || (options.Action == HostAction.Sync && !options.SyncOldHostToPlayerData)))
                {
                    result.NoChange = true;
                    result.Log.Add(!snap.NeedsOldHostSyncPrompt ? "进度一致，无需改动。" : "保留现有玩家文件，尚未换主。");
                    return result;
                }
                if (!options.AllowDataVersionMismatch && snap.DataVersion > 0 &&
                    ((candidate != null && DifferentVersion(snap.DataVersion, candidate.DataVersion)) ||
                    (snap.OldHostPlayerDataSummary != null && DifferentVersion(snap.DataVersion, snap.OldHostPlayerDataSummary.DataVersion)) ||
                    (snap.HostPlayerSummary != null && DifferentVersion(snap.DataVersion, snap.HostPlayerSummary.DataVersion))))
                    throw new IOException("角色与世界的数据版本不同，需单独确认。");

                HostBackup.Execute(snap, candidate, options, ctx, result);
            }
            catch (Exception ex) { result.Log.Add(ex.Message); }
            return result;
        }

        private static void ExecuteBinding(HostReplaceOptions options, WorldHostSnapshot snap, WorkspaceContext ctx, HostReplaceResult result)
        {
            if (options.Action != HostAction.Unbind && options.Action != HostAction.Bind)
                throw new IOException("新版世界请使用解除绑定或高级指定，不能执行旧版换主。");
            var seen = options.Preview;
            if (seen == null || !seen.IsModern || seen.Errors.Count != 0 || !HostBackup.Same(seen.WorldDir,snap.WorldDir) ||
                seen.LevelHash != snap.LevelHash || seen.RosterHash != snap.RosterHash)
                throw new IOException("预览已失效，世界或角色有变化，请重新核对。");
            string next = null;
            if (options.Action == HostAction.Bind)
            {
                var player = snap.Players.SingleOrDefault(p => HostBackup.Same(p.FilePath, options.TargetPlayerFilePath));
                if (player == null || !player.ParseOk) throw new IOException("请选择本世界中有效的角色文件。");
                next = player.FileUuid;
            }
            if (next == snap.HostUuid)
            {
                result.NoChange = true;
                result.Log.Add("绑定状态未改变，无需写入。");
                return;
            }
            if (next == null && snap.UnusableCount > 0 && !options.ConfirmUnusablePlayers)
                throw new IOException("有异常玩家文件，请核对后确认。");
            // Binding edits only change the level reference. Older guests may not
            // have rejoined since a world upgrade; report this without blocking.
            if (snap.DataVersion > 0 && snap.Players.Any(p => p.ParseOk &&
                (next == null || p.FileUuid == next || p.IsCurrentHost) && DifferentVersion(snap.DataVersion,p.DataVersion)))
                result.Log.Add("角色和世界的数据版本不同，此操作不会转换玩家文件。");
            HostBackup.ExecuteBinding(snap, next, options, ctx, result);
        }

        private static bool DifferentVersion(int world, int player)
        {
            return player > 0 && world != player;
        }

        public HostReplaceResult SyncCurrentHostToPlayerData(string worldDir, WorkspaceContext ctx, string backupRoot)
        {
            return ExecuteReplace(new HostReplaceOptions { Action = HostAction.Sync, WorldDir = worldDir,
                SyncOldHostToPlayerData = true, Workspace = ctx, BackupRoot = backupRoot });
        }

        public static string FormatPlayerSummaryLine(PlayerNbtSummary summary)
        {
            if (summary == null)
            {
                return "(无数据)";
            }
            string lv = summary.HasXpLevel ? ("Lv." + summary.XpLevel) : "未知";
            string inv = summary.HasInventory ? (summary.InventoryCount + " 条") : "未知";
            string dim = string.IsNullOrEmpty(summary.Dimension) ? "未知" : summary.Dimension;
            string pos = summary.HasPos
                ? string.Format(CultureInfo.InvariantCulture, "{0:F0}, {1:F0}, {2:F0}", summary.PosX, summary.PosY, summary.PosZ)
                : "未知";
            return string.Format("等级 {0}  |  背包 {1}  |  维度 {2}  |  坐标 ({3})", lv, inv, dim, pos);
        }

        private static PlayerRecord ReadPlayerRecord(
            string path,
            PlayerNameCache nameCache,
            string currentHostUuid)
        {
            PlayerRecord rec = new PlayerRecord();
            rec.FilePath = path;
            rec.FileUuid = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            rec.UuidVersionLabel = NbtReader.GetUuidVersionLabel(rec.FileUuid);
            rec.DataVersion = -1;
            rec.Dimension = "未知";
            rec.PlayerName = nameCache.Lookup(rec.FileUuid);
            rec.IsCurrentHost = string.Equals(rec.FileUuid, currentHostUuid, StringComparison.OrdinalIgnoreCase);
            try
            {
                byte[] raw = HostBackup.Read(path);
                rec.Modified = File.GetLastWriteTime(path);
                rec.Size = raw.Length;
                rec.FileHash = HostBackup.Hash(raw);
                HostData player = HostData.PlayerFile(raw, rec);
                rec.PayloadHash = HostBackup.Hash(player.Player);
                rec.Summary = player.Summary;
                PlayerNbtSummary summary = rec.Summary;
                rec.IsLegacyUuid = summary.IsLegacyUuid;
                if (!string.IsNullOrEmpty(summary.InnerUuid))
                {
                    rec.UuidVersionLabel = summary.UuidVersionLabel;
                    string innerName = nameCache.Lookup(summary.InnerUuid);
                    if (!string.IsNullOrEmpty(innerName))
                    {
                        rec.PlayerName = innerName;
                    }
                }
                rec.DataVersion = summary.DataVersion;
                rec.XpLevel = summary.XpLevel;
                rec.HasXpLevel = summary.HasXpLevel;
                rec.Dimension = summary.Dimension;
                rec.HasPos = summary.HasPos;
                rec.PosX = summary.PosX;
                rec.PosY = summary.PosY;
                rec.PosZ = summary.PosZ;
                rec.InventoryCount = summary.InventoryCount;
                rec.HasInventory = summary.HasInventory;
                rec.ParseOk = true;
            }
            catch (Exception ex)
            {
                rec.ParseOk = false;
                rec.Problem = ex.Message;
            }
            return rec;
        }

        private static bool ContainsIgnoreCase(string text, string keyword)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }
            return text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
