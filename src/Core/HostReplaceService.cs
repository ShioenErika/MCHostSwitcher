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
                return "-";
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
                notes.Add("无法解析");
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
        public string WorldName { get; set; }
        public string LevelPath { get; set; }
        public string PlayerDataDir { get; set; }
        public int DataVersion { get; set; }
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
                return OldHostSyncStatus == OldHostSyncStatus.PlayerDataMissing ||
                    OldHostSyncStatus == OldHostSyncStatus.HashMismatch ||
                    OldHostSyncStatus == OldHostSyncStatus.PlayerDataOlderAndMismatch;
            }
        }

        public string OldHostSyncDescription
        {
            get
            {
                switch (OldHostSyncStatus)
                {
                    case OldHostSyncStatus.Matches:
                        return "与 playerdata 一致（无需回写）";
                    case OldHostSyncStatus.PlayerDataMissing:
                        return "playerdata 中缺少旧房主文件";
                    case OldHostSyncStatus.PlayerDataOlderAndMismatch:
                        return "playerdata 旧于 level.dat 且哈希不一致";
                    case OldHostSyncStatus.HashMismatch:
                        return "playerdata 与 level.dat 哈希不一致";
                    case OldHostSyncStatus.NoHostPlayerTag:
                        return "level.dat 无 Data.Player";
                    default:
                        return "无法识别旧房主 UUID";
                }
            }
        }
    }

    public sealed class HostReplaceOptions
    {
        public string WorldDir { get; set; }
        public string TargetPlayerFilePath { get; set; }
        public bool SyncOldHostToPlayerData { get; set; }
        public string BackupRoot { get; set; }
        public bool AllowUuidMismatch { get; set; }
        public bool AllowDataVersionMismatch { get; set; }
        public WorkspaceContext Workspace { get; set; }
    }

    public sealed class HostReplaceResult
    {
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
            snap.WorldDir = WorkspaceLocator.TrimDir(worldDir);
            snap.WorldName = Path.GetFileName(snap.WorldDir);
            snap.LevelPath = Path.Combine(snap.WorldDir, "level.dat");
            snap.PlayerDataDir = Path.Combine(snap.WorldDir, "playerdata");

            if (!File.Exists(snap.LevelPath))
            {
                snap.Errors.Add("未找到 level.dat 文件。");
                return snap;
            }
            if (!Directory.Exists(snap.PlayerDataDir))
            {
                snap.Errors.Add("未找到 playerdata 文件夹。");
                return snap;
            }

            string userCachePath = ctx == null ? null : ctx.UserCachePath;
            string usernameCachePath = ctx == null ? null : ctx.UsernameCachePath;
            if (string.IsNullOrEmpty(userCachePath) && string.IsNullOrEmpty(usernameCachePath))
            {
                // 如果只选了 saves/<世界>，尝试向上探测缓存文件
                WorkspaceContext probed = WorkspaceLocator.Resolve(snap.WorldDir);
                userCachePath = probed.UserCachePath;
                usernameCachePath = probed.UsernameCachePath;
            }
            PlayerNameCache nameCache = PlayerNameCache.LoadFromFiles(userCachePath, usernameCachePath);
            snap.NameCacheCount = nameCache.Count;

            byte[] levelBytes;
            List<NbtTag> dataTags;
            NbtTag playerTag;
            try
            {
                bool gz;
                levelBytes = NbtReader.ReadNbtFile(snap.LevelPath, out gz);
                int payloadStart = NbtReader.RootPayloadStart(levelBytes);
                NbtReader.Skip(levelBytes, payloadStart, NbtReader.TagCompound);
                List<NbtTag> rootTags = NbtReader.Children(levelBytes, payloadStart);
                NbtTag dataTag = NbtReader.Find(rootTags, "Data");
                if (dataTag == null || dataTag.Type != NbtReader.TagCompound)
                {
                    snap.Errors.Add("level.dat 中没有 Data 复合标签。");
                    return snap;
                }
                dataTags = NbtReader.Children(levelBytes, dataTag.Start);
                playerTag = NbtReader.Find(dataTags, "Player");
                if (playerTag != null && playerTag.Type != NbtReader.TagCompound)
                {
                    snap.Errors.Add("level.dat 中的 Data.Player 不是复合标签。");
                    return snap;
                }
            }
            catch (Exception ex)
            {
                snap.Errors.Add("level.dat 无法解析：" + ex.Message);
                return snap;
            }

            snap.LevelDatModified = File.GetLastWriteTime(snap.LevelPath);

            NbtTag dvTag = NbtReader.Find(dataTags, "DataVersion");
            if (dvTag != null && dvTag.Type == NbtReader.TagInt)
            {
                snap.DataVersion = NbtReader.ReadInt(levelBytes, dvTag.Start);
            }

            if (playerTag == null)
            {
                snap.HasPlayerTag = false;
                snap.OldHostSyncStatus = OldHostSyncStatus.NoHostPlayerTag;
            }
            else
            {
                snap.HasPlayerTag = true;
                snap.HostPlayerPayloadLength = playerTag.End - playerTag.Start;
                snap.HostPlayerPayloadSha256 = NbtReader.Sha256Hex(
                    levelBytes, playerTag.Start, snap.HostPlayerPayloadLength);

                List<NbtTag> playerKeys = NbtReader.Children(levelBytes, playerTag.Start);
                PlayerNbtSummary hostSummary = NbtReader.TryExtractPlayerSummary(levelBytes, playerKeys);
                snap.HostPlayerSummary = hostSummary;
                snap.HostUuid = hostSummary.InnerUuid;
                snap.HostIsLegacyUuid = hostSummary.IsLegacyUuid;
                snap.HostUuidVersionLabel = hostSummary.UuidVersionLabel;
                snap.HostName = nameCache.Lookup(snap.HostUuid);

                if (string.IsNullOrEmpty(snap.HostUuid))
                {
                    snap.OldHostSyncStatus = OldHostSyncStatus.HostUuidUnknown;
                }
                else
                {
                    snap.OldHostPlayerDataPath = Path.Combine(
                        snap.PlayerDataDir, snap.HostUuid + ".dat");
                    if (!File.Exists(snap.OldHostPlayerDataPath))
                    {
                        snap.OldHostPlayerDataExists = false;
                        snap.OldHostSyncStatus = OldHostSyncStatus.PlayerDataMissing;
                    }
                    else
                    {
                        snap.OldHostPlayerDataExists = true;
                        snap.OldHostPlayerDataModified = File.GetLastWriteTime(snap.OldHostPlayerDataPath);
                        try
                        {
                            bool gzOld;
                            byte[] pb = NbtReader.ReadNbtFile(snap.OldHostPlayerDataPath, out gzOld);
                            int ps = NbtReader.RootPayloadStart(pb);
                            int pe = NbtReader.Skip(pb, ps, NbtReader.TagCompound);
                            snap.OldHostPlayerDataSha256 = NbtReader.Sha256Hex(pb, ps, pe - ps);
                            List<NbtTag> oldPdKeys = NbtReader.Children(pb, ps);
                            snap.OldHostPlayerDataSummary = NbtReader.TryExtractPlayerSummary(pb, oldPdKeys);
                            if (string.Equals(
                                snap.OldHostPlayerDataSha256,
                                snap.HostPlayerPayloadSha256,
                                StringComparison.Ordinal))
                            {
                                snap.OldHostSyncStatus = OldHostSyncStatus.Matches;
                            }
                            else if (snap.OldHostPlayerDataModified < snap.LevelDatModified)
                            {
                                snap.OldHostSyncStatus = OldHostSyncStatus.PlayerDataOlderAndMismatch;
                            }
                            else
                            {
                                snap.OldHostSyncStatus = OldHostSyncStatus.HashMismatch;
                            }
                        }
                        catch (Exception)
                        {
                            snap.OldHostSyncStatus = OldHostSyncStatus.HashMismatch;
                        }
                    }
                }
            }

            foreach (string file in Directory.GetFiles(snap.PlayerDataDir, "*.dat"))
            {
                if (!UuidFileRegex.IsMatch(Path.GetFileName(file)))
                {
                    continue;
                }
                PlayerRecord rec = ReadPlayerRecord(file, nameCache, snap.HostUuid);
                snap.Players.Add(rec);
            }

            List<PlayerRecord> sortedPlayers = snap.Players
                .OrderByDescending(delegate(PlayerRecord p) { return p.IsCurrentHost; })
                .ThenByDescending(delegate(PlayerRecord p) { return p.Modified; })
                .ToList();
            snap.Players.Clear();
            snap.Players.AddRange(sortedPlayers);

            if (snap.Players.Count == 0)
            {
                snap.Errors.Add("playerdata 文件夹中没有 <玩家UUID>.dat 文件。");
            }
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
            if (options == null || string.IsNullOrEmpty(options.WorldDir) ||
                string.IsNullOrEmpty(options.TargetPlayerFilePath))
            {
                result.Log.Add("参数不完整。");
                return result;
            }

            WorldHostSnapshot snap = InspectWorld(options.WorldDir, options.Workspace);
            if (snap.Errors.Count > 0)
            {
                result.Log.AddRange(snap.Errors);
                return result;
            }

            if (!File.Exists(options.TargetPlayerFilePath))
            {
                result.Log.Add("找不到所选玩家文件：" + options.TargetPlayerFilePath);
                return result;
            }

            string targetFileUuid = Path.GetFileNameWithoutExtension(options.TargetPlayerFilePath).ToLowerInvariant();
            byte[] srcBytes;
            int srcPayloadStart;
            int srcPayloadEnd;
            PlayerNbtSummary srcSummary;
            try
            {
                bool gzSrc;
                srcBytes = NbtReader.ReadNbtFile(options.TargetPlayerFilePath, out gzSrc);
                srcPayloadStart = NbtReader.RootPayloadStart(srcBytes);
                srcPayloadEnd = NbtReader.Skip(srcBytes, srcPayloadStart, NbtReader.TagCompound);
                List<NbtTag> srcTags = NbtReader.Children(srcBytes, srcPayloadStart);
                srcSummary = NbtReader.TryExtractPlayerSummary(srcBytes, srcTags);
            }
            catch (Exception ex)
            {
                result.Log.Add("读取所选玩家数据失败：" + ex.Message);
                return result;
            }

            if (!string.IsNullOrEmpty(srcSummary.InnerUuid) &&
                !string.Equals(srcSummary.InnerUuid, targetFileUuid, StringComparison.OrdinalIgnoreCase) &&
                !options.AllowUuidMismatch)
            {
                result.Log.Add("文件内 UUID 与文件名不一致，请确认后再执行。");
                return result;
            }

            if (srcSummary.DataVersion > 0 && snap.DataVersion > 0 &&
                srcSummary.DataVersion != snap.DataVersion &&
                !options.AllowDataVersionMismatch)
            {
                result.Log.Add("玩家 DataVersion (" + srcSummary.DataVersion +
                    ") 与世界 DataVersion (" + snap.DataVersion + ") 不一致，请确认后再执行。");
                return result;
            }

            byte[] payload = new byte[srcPayloadEnd - srcPayloadStart];
            Buffer.BlockCopy(srcBytes, srcPayloadStart, payload, 0, payload.Length);

            // 读取 level.dat 原始内容以便字节级拼接
            bool gzLevel;
            byte[] levelBytes = NbtReader.ReadNbtFile(snap.LevelPath, out gzLevel);
            int levelRootStart = NbtReader.RootPayloadStart(levelBytes);
            int levelNbtEnd = NbtReader.Skip(levelBytes, levelRootStart, NbtReader.TagCompound);
            List<NbtTag> rootTags = NbtReader.Children(levelBytes, levelRootStart);
            NbtTag dataTag = NbtReader.Find(rootTags, "Data");
            List<NbtTag> dataTags = NbtReader.Children(levelBytes, dataTag.Start);
            NbtTag playerTag = NbtReader.Find(dataTags, "Player");

            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string selectedEffectiveUuid = string.IsNullOrEmpty(srcSummary.InnerUuid)
                ? targetFileUuid
                : srcSummary.InnerUuid;

            // 可选：先备份并回写旧房主 Data.Player 到 playerdata/<旧房主UUID>.dat
            bool shouldSyncOldHost = options.SyncOldHostToPlayerData &&
                playerTag != null &&
                !string.IsNullOrEmpty(snap.HostUuid) &&
                !string.Equals(selectedEffectiveUuid, snap.HostUuid, StringComparison.OrdinalIgnoreCase) &&
                snap.NeedsOldHostSyncPrompt;

            if (shouldSyncOldHost)
            {
                string oldPdPath = Path.Combine(snap.PlayerDataDir, snap.HostUuid + ".dat");
                bool oldExisted = File.Exists(oldPdPath);
                string oldBakPath = null;
                if (oldExisted)
                {
                    oldBakPath = UniqueBackupFile(oldPdPath + ".bak-" + stamp);
                    try
                    {
                        File.Copy(oldPdPath, oldBakPath, false);
                    }
                    catch (Exception ex)
                    {
                        result.Log.Add("备份旧房主 playerdata 失败：" + ex.Message);
                        return result;
                    }
                }

                byte[] oldPayload = new byte[playerTag.End - playerTag.Start];
                Buffer.BlockCopy(levelBytes, playerTag.Start, oldPayload, 0, oldPayload.Length);
                byte[] oldFileNbt = new byte[3 + oldPayload.Length];
                oldFileNbt[0] = NbtReader.TagCompound;
                oldFileNbt[1] = 0;
                oldFileNbt[2] = 0;
                Buffer.BlockCopy(oldPayload, 0, oldFileNbt, 3, oldPayload.Length);

                try
                {
                    WriteFileAtomically(oldPdPath, NbtReader.GzipBytes(oldFileNbt));
                    bool gzVerify;
                    byte[] verifyOld = NbtReader.ReadNbtFile(oldPdPath, out gzVerify);
                    int vs = NbtReader.RootPayloadStart(verifyOld);
                    int ve = NbtReader.Skip(verifyOld, vs, NbtReader.TagCompound);
                    string gotOldHash = NbtReader.Sha256Hex(verifyOld, vs, ve - vs);
                    if (gotOldHash != NbtReader.Sha256Hex(oldPayload))
                    {
                        throw new IOException("回读旧房主 playerdata SHA-256 不一致。");
                    }
                    result.OldHostSyncPerformed = true;
                    result.OldHostPlayerDataBackupPath = oldBakPath;
                    result.OldHostPlayerDataCreated = !oldExisted;
                    result.Log.Add("已将旧房主 Data.Player 同步回写至 " + Path.GetFileName(oldPdPath) +
                        (oldExisted ? ("（原文件备份：" + Path.GetFileName(oldBakPath) + "）") : "（新建）"));
                }
                catch (Exception ex)
                {
                    result.Log.Add("回写旧房主 playerdata 失败：" + ex.Message);
                    if (oldExisted && !string.IsNullOrEmpty(oldBakPath) && File.Exists(oldBakPath))
                    {
                        try
                        {
                            File.Copy(oldBakPath, oldPdPath, true);
                        }
                        catch (Exception) { }
                    }
                    return result;
                }
            }

            // 拼接新的 level.dat
            byte[] nbtOnly = new byte[levelNbtEnd];
            Buffer.BlockCopy(levelBytes, 0, nbtOnly, 0, levelNbtEnd);
            byte[] trailer = new byte[levelBytes.Length - levelNbtEnd];
            Buffer.BlockCopy(levelBytes, levelNbtEnd, trailer, 0, trailer.Length);

            byte[] newNbt;
            int oldPlayerLen = 0;
            if (playerTag != null)
            {
                oldPlayerLen = playerTag.End - playerTag.Start;
                newNbt = NbtReader.ReplaceRange(nbtOnly, playerTag.Start, playerTag.End, payload);
            }
            else
            {
                byte[] name = Encoding.UTF8.GetBytes("Player");
                byte[] insert = new byte[payload.Length + 3 + name.Length];
                insert[0] = NbtReader.TagCompound;
                insert[1] = 0;
                insert[2] = (byte)name.Length;
                Buffer.BlockCopy(name, 0, insert, 3, name.Length);
                Buffer.BlockCopy(payload, 0, insert, 3 + name.Length, payload.Length);
                newNbt = NbtReader.ReplaceRange(nbtOnly, dataTag.Start, dataTag.Start, insert);
                result.Log.Add("level.dat 原先缺少 Data.Player，将新建该标签。");
            }

            if (trailer.Length == 8)
            {
                int backLe = BitConverter.ToInt32(trailer, 4);
                if (backLe == levelNbtEnd)
                {
                    Array.Copy(BitConverter.GetBytes(newNbt.Length), 0, trailer, 4, 4);
                }
                else if (NbtReader.ReadInt(trailer, 4) == levelNbtEnd)
                {
                    byte[] be = new byte[4];
                    be[0] = (byte)(newNbt.Length >> 24);
                    be[1] = (byte)(newNbt.Length >> 16);
                    be[2] = (byte)(newNbt.Length >> 8);
                    be[3] = (byte)newNbt.Length;
                    Array.Copy(be, 0, trailer, 4, 4);
                }
            }

            byte[] newFileNbt = NbtReader.Concat(newNbt, trailer);

            string levelBackupPath = UniqueBackupFile(
                Path.Combine(snap.WorldDir, "level.dat.bak-" + stamp));
            result.LevelBackupPath = levelBackupPath;
            try
            {
                File.Copy(snap.LevelPath, levelBackupPath, false);
            }
            catch (Exception ex)
            {
                result.Log.Add("备份 level.dat 失败：" + ex.Message);
                return result;
            }

            try
            {
                WriteFileAtomically(snap.LevelPath, NbtReader.GzipBytes(newFileNbt));
            }
            catch (Exception ex)
            {
                result.Log.Add("写入 level.dat 失败：" + ex.Message);
                result.Log.Add("原备份位于：" + levelBackupPath);
                return result;
            }

            // 回读 SHA-256 与其余标签逐字节校验
            bool verified = false;
            string detail;
            try
            {
                bool gz4;
                byte[] rb = NbtReader.ReadNbtFile(snap.LevelPath, out gz4);
                int rStart = NbtReader.RootPayloadStart(rb);
                int rEnd = NbtReader.Skip(rb, rStart, NbtReader.TagCompound);
                List<NbtTag> rt = NbtReader.Children(rb, rStart);
                NbtTag dt = NbtReader.Find(rt, "Data");
                List<NbtTag> dk = NbtReader.Children(rb, dt.Start);
                NbtTag pt = NbtReader.Find(dk, "Player");
                if (pt == null)
                {
                    detail = "写入后找不到 Data.Player";
                }
                else
                {
                    string gotHash = NbtReader.Sha256Hex(rb, pt.Start, pt.End - pt.Start);
                    string wantHash = NbtReader.Sha256Hex(payload);
                    bool same = string.Equals(gotHash, wantHash, StringComparison.Ordinal);
                    bool layoutOk = rEnd == rb.Length - trailer.Length;
                    bool headOk = true;
                    bool tailOk = true;
                    if (playerTag != null)
                    {
                        headOk = NbtReader.RegionEquals(rb, 0, pt.Start, levelBytes, 0, playerTag.Start);
                        int tailLen = levelNbtEnd - playerTag.End;
                        tailOk = NbtReader.RegionEquals(rb, pt.End, tailLen, levelBytes, playerTag.End, tailLen);
                    }
                    verified = same && layoutOk && headOk && tailOk;
                    detail = "SHA-256 " + (same ? "一致" : "不一致") +
                        "，其余标签 " + (headOk && tailOk ? "未变" : "有变化") +
                        "，结构 " + (layoutOk ? "完整" : "异常");
                }
            }
            catch (Exception ex)
            {
                detail = "回读校验失败：" + ex.Message;
            }

            result.Success = true;
            result.Verified = verified;
            result.VerificationDetail = detail;
            result.Log.Add("Data.Player 替换范围：" +
                (playerTag != null ? (oldPlayerLen + " 字节 -> ") : "新建 ") +
                payload.Length + " 字节");
            result.Log.Add("level.dat 备份：" + levelBackupPath);
            result.Log.Add("校验结果：" + detail);

            // 写入统一备份清单以支持一键还原
            string manifestRoot = options.BackupRoot;
            if (string.IsNullOrEmpty(manifestRoot))
            {
                if (options.Workspace != null && !string.IsNullOrEmpty(options.Workspace.VersionRoot))
                {
                    manifestRoot = Path.Combine(options.Workspace.VersionRoot, ".mc-host-switcher-backups");
                }
                else
                {
                    manifestRoot = Path.Combine(snap.WorldDir, ".mc-host-switcher-backups");
                }
            }
            string manifestDir = CreateUniqueDirectory(manifestRoot, stamp + "_host-replace");
            result.ManifestBackupDir = manifestDir;
            List<string> manifest = new List<string>();
            manifest.Add("Type=HostReplace");
            manifest.Add("Timestamp=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            manifest.Add("WorldDir=" + snap.WorldDir);
            manifest.Add("WorldName=" + snap.WorldName);
            manifest.Add("LevelBackupPath=" + levelBackupPath);
            manifest.Add("OldHostUuid=" + (snap.HostUuid ?? string.Empty));
            manifest.Add("NewHostUuid=" + selectedEffectiveUuid);
            manifest.Add("OldHostSyncPerformed=" + (result.OldHostSyncPerformed ? "1" : "0"));
            manifest.Add("OldHostPlayerDataPath=" + (snap.OldHostPlayerDataPath ?? string.Empty));
            manifest.Add("OldHostPlayerDataBackupPath=" + (result.OldHostPlayerDataBackupPath ?? string.Empty));
            manifest.Add("OldHostPlayerDataCreated=" + (result.OldHostPlayerDataCreated ? "1" : "0"));
            File.WriteAllLines(
                Path.Combine(manifestDir, "backup_manifest.txt"),
                manifest.ToArray(),
                new UTF8Encoding(false));

            return result;
        }

        public HostReplaceResult SyncCurrentHostToPlayerData(
            string worldDir,
            WorkspaceContext ctx,
            string backupRoot)
        {
            HostReplaceResult result = new HostReplaceResult();
            if (string.IsNullOrEmpty(worldDir))
            {
                result.Log.Add("存档路径为空。");
                return result;
            }

            WorldHostSnapshot snap = InspectWorld(worldDir, ctx);
            if (snap.Errors.Count > 0)
            {
                result.Log.AddRange(snap.Errors);
                return result;
            }
            if (!snap.HasPlayerTag)
            {
                result.Log.Add("level.dat 中没有 Data.Player，无需/无法同步。");
                return result;
            }
            if (string.IsNullOrEmpty(snap.HostUuid))
            {
                result.Log.Add("无法识别 level.dat 中当前房主的 UUID。");
                return result;
            }
            if (snap.OldHostSyncStatus == OldHostSyncStatus.Matches)
            {
                result.Success = true;
                result.Verified = true;
                result.OldHostSyncPerformed = false;
                result.VerificationDetail = "已一致，无需同步";
                result.Log.Add("level.dat 的 Data.Player 与 playerdata/" + snap.HostUuid + ".dat 已完全一致，无需同步。");
                return result;
            }

            byte[] levelBytes;
            NbtTag playerTag;
            try
            {
                bool gzLevel;
                levelBytes = NbtReader.ReadNbtFile(snap.LevelPath, out gzLevel);
                int levelRootStart = NbtReader.RootPayloadStart(levelBytes);
                NbtReader.Skip(levelBytes, levelRootStart, NbtReader.TagCompound);
                List<NbtTag> rootTags = NbtReader.Children(levelBytes, levelRootStart);
                NbtTag dataTag = NbtReader.Find(rootTags, "Data");
                List<NbtTag> dataTags = NbtReader.Children(levelBytes, dataTag.Start);
                playerTag = NbtReader.Find(dataTags, "Player");
                if (playerTag == null || playerTag.Type != NbtReader.TagCompound)
                {
                    result.Log.Add("level.dat 中找不到有效的 Data.Player。");
                    return result;
                }
            }
            catch (Exception ex)
            {
                result.Log.Add("读取 level.dat 失败：" + ex.Message);
                return result;
            }

            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string pdPath = Path.Combine(snap.PlayerDataDir, snap.HostUuid + ".dat");
            bool existed = File.Exists(pdPath);
            string bakPath = null;
            if (existed)
            {
                bakPath = UniqueBackupFile(pdPath + ".bak-" + stamp);
                try
                {
                    File.Copy(pdPath, bakPath, false);
                }
                catch (Exception ex)
                {
                    result.Log.Add("备份原 playerdata 失败：" + ex.Message);
                    return result;
                }
            }

            byte[] payload = new byte[playerTag.End - playerTag.Start];
            Buffer.BlockCopy(levelBytes, playerTag.Start, payload, 0, payload.Length);
            byte[] fileNbt = new byte[3 + payload.Length];
            fileNbt[0] = NbtReader.TagCompound;
            fileNbt[1] = 0;
            fileNbt[2] = 0;
            Buffer.BlockCopy(payload, 0, fileNbt, 3, payload.Length);

            try
            {
                WriteFileAtomically(pdPath, NbtReader.GzipBytes(fileNbt));
                bool gzVerify;
                byte[] verifyBytes = NbtReader.ReadNbtFile(pdPath, out gzVerify);
                int vs = NbtReader.RootPayloadStart(verifyBytes);
                int ve = NbtReader.Skip(verifyBytes, vs, NbtReader.TagCompound);
                string gotHash = NbtReader.Sha256Hex(verifyBytes, vs, ve - vs);
                string wantHash = NbtReader.Sha256Hex(payload);
                if (!string.Equals(gotHash, wantHash, StringComparison.Ordinal))
                {
                    throw new IOException("回读 playerdata SHA-256 与 level.dat 不一致。");
                }
            }
            catch (Exception ex)
            {
                result.Log.Add("同步写入 playerdata 失败：" + ex.Message);
                try
                {
                    if (existed && !string.IsNullOrEmpty(bakPath) && File.Exists(bakPath))
                    {
                        File.Copy(bakPath, pdPath, true);
                    }
                    else if (!existed && File.Exists(pdPath))
                    {
                        File.Delete(pdPath);
                    }
                }
                catch (Exception) { }
                return result;
            }

            string manifestRoot = backupRoot;
            if (string.IsNullOrEmpty(manifestRoot))
            {
                if (ctx != null && !string.IsNullOrEmpty(ctx.VersionRoot))
                {
                    manifestRoot = Path.Combine(ctx.VersionRoot, ".mc-host-switcher-backups");
                }
                else
                {
                    manifestRoot = Path.Combine(snap.WorldDir, ".mc-host-switcher-backups");
                }
            }
            string manifestDir = CreateUniqueDirectory(manifestRoot, stamp + "_host-sync-only");
            List<string> manifest = new List<string>();
            manifest.Add("Type=HostSyncOnly");
            manifest.Add("Timestamp=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            manifest.Add("WorldDir=" + snap.WorldDir);
            manifest.Add("WorldName=" + snap.WorldName);
            manifest.Add("HostUuid=" + snap.HostUuid);
            manifest.Add("HostName=" + (snap.HostName ?? string.Empty));
            manifest.Add("OldHostPlayerDataPath=" + pdPath);
            manifest.Add("OldHostPlayerDataBackupPath=" + (bakPath ?? string.Empty));
            manifest.Add("OldHostPlayerDataCreated=" + (!existed ? "1" : "0"));
            File.WriteAllLines(
                Path.Combine(manifestDir, "backup_manifest.txt"),
                manifest.ToArray(),
                new UTF8Encoding(false));

            result.Success = true;
            result.Verified = true;
            result.OldHostSyncPerformed = true;
            result.OldHostPlayerDataBackupPath = bakPath;
            result.OldHostPlayerDataCreated = !existed;
            result.ManifestBackupDir = manifestDir;
            result.VerificationDetail = "SHA-256 一致";
            result.Log.Add("已将当前房主 Data.Player 同步至 " + Path.GetFileName(pdPath) +
                (existed ? ("（原文件备份：" + Path.GetFileName(bakPath) + "）") : "（新建）"));
            result.Log.Add("回读校验：SHA-256 一致");
            return result;
        }

        public static string FormatPlayerSummaryLine(PlayerNbtSummary summary)
        {
            if (summary == null)
            {
                return "(无数据)";
            }
            string lv = summary.HasXpLevel ? ("Lv." + summary.XpLevel) : "-";
            string inv = summary.HasInventory ? (summary.InventoryCount + " 格") : "-";
            string dim = string.IsNullOrEmpty(summary.Dimension) ? "未知" : summary.Dimension;
            string pos = summary.HasPos
                ? string.Format(CultureInfo.InvariantCulture, "{0:F0}, {1:F0}, {2:F0}", summary.PosX, summary.PosY, summary.PosZ)
                : "-";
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
            FileInfo fi = new FileInfo(path);
            rec.Size = fi.Length;
            rec.Modified = fi.LastWriteTime;
            rec.DataVersion = -1;
            rec.Dimension = "未知";

            string fallbackName = nameCache.Lookup(rec.FileUuid);
            if (!string.IsNullOrEmpty(fallbackName))
            {
                rec.PlayerName = fallbackName;
            }

            try
            {
                bool gz;
                byte[] pb = NbtReader.ReadNbtFile(path, out gz);
                int ps = NbtReader.RootPayloadStart(pb);
                NbtReader.Skip(pb, ps, NbtReader.TagCompound);
                List<NbtTag> keys = NbtReader.Children(pb, ps);
                PlayerNbtSummary summary = NbtReader.TryExtractPlayerSummary(pb, keys);
                rec.InnerUuid = summary.InnerUuid;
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
                rec.IsCurrentHost = !string.IsNullOrEmpty(currentHostUuid) &&
                    !string.IsNullOrEmpty(rec.EffectiveUuid) &&
                    string.Equals(rec.EffectiveUuid, currentHostUuid, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                rec.ParseOk = false;
            }
            return rec;
        }

        private static void WriteFileAtomically(string path, byte[] bytes)
        {
            string tmpPath = path + ".tmp";
            try
            {
                File.WriteAllBytes(tmpPath, bytes);
                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tmpPath, path, null);
                    }
                    catch (Exception)
                    {
                        File.Delete(path);
                        File.Move(tmpPath, path);
                    }
                }
                else
                {
                    File.Move(tmpPath, path);
                }
            }
            catch (Exception)
            {
                try
                {
                    if (File.Exists(tmpPath))
                    {
                        File.Delete(tmpPath);
                    }
                }
                catch (Exception) { }
                throw;
            }
        }

        private static string UniqueBackupFile(string basePath)
        {
            if (!File.Exists(basePath))
            {
                return basePath;
            }
            int dup = 2;
            while (File.Exists(basePath + "-" + dup))
            {
                dup++;
            }
            return basePath + "-" + dup;
        }

        private static string CreateUniqueDirectory(string root, string baseName)
        {
            Directory.CreateDirectory(root);
            string path = Path.Combine(root, baseName);
            int dup = 2;
            while (Directory.Exists(path))
            {
                path = Path.Combine(root, baseName + "_" + dup);
                dup++;
            }
            Directory.CreateDirectory(path);
            return path;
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
