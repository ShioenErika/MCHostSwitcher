using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace MCHostSwitcher.Core
{
    // A world transaction always records L and P, but commits only files marked for writing.
    internal sealed class HostBackup
    {
        private sealed class Part
        {
            internal string Name, Path;
            internal byte[] Before, After;
            internal bool Write, CreatedParent, Reference, Deferred;
            internal Part(string world, string name, string expected)
            {
                Name = name;
                Path = System.IO.Path.Combine(world, name);
                Before = Read(Path);
                After = Before;
                if (expected != null && Hash(Before) != expected) throw Changed(Path);
            }
        }

        private const string Folder = ".mc-host-switcher-backups";
        private const string Manifest = "backup_manifest.txt";
        private const string Original = "original/";
        private readonly string world, dir;
        private readonly List<Part> parts = new List<Part>();
        private string metadata;
        private static readonly object Gate = new object();
        internal static Action<string> OnStep { get; set; } // Failure injection for the standalone tests.

        private HostBackup(string world, string dir) { this.world = world; this.dir = dir; }

        internal static bool Same(string a, string b)
        {
            return !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) &&
                string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        internal static string Root(string worldDir, WorkspaceContext ctx)
        {
            string path = Path.GetFullPath(worldDir).TrimEnd('\\');
            string name = Path.GetFileName(path);
            if (!BackupPaths.Name(name)) throw new IOException("世界名称无效。");
            if (!string.IsNullOrEmpty(ctx.VersionRoot) && Same(Path.GetDirectoryName(path), Path.Combine(ctx.VersionRoot, "saves")))
                return Path.GetFullPath(Path.Combine(ctx.VersionRoot, Folder));
            if (Same(path, ctx.StandaloneSavePath) && !name.Equals(Folder, StringComparison.OrdinalIgnoreCase))
                return Path.Combine(Path.GetDirectoryName(path), Folder, name);
            throw new IOException("世界与当前选定的目录不匹配。");
        }

        internal static void CheckPath(string path)
        {
            if (!BackupPaths.Safe(path)) throw new IOException("路径不可访问或包含链接，已停止。 " + path);
        }

        internal static byte[] Read(string path)
        {
            CheckPath(path);
            if (Directory.Exists(path)) throw new IOException("文件位置被目录占用。 " + path);
            if (!File.Exists(path)) return null;
            if (new FileInfo(path).Length > 64 * 1024 * 1024) throw new IOException("文件超过 64 MiB。 " + path);
            return File.ReadAllBytes(path);
        }

        internal static string Hash(byte[] bytes) { return bytes == null ? "-" : NbtReader.Sha256Hex(bytes); }

        private static IOException Changed(string path)
        {
            return new IOException("文件缺失或内容已变化，请刷新预览并核对。 " + path);
        }

        private static string SafeMeta(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Replace("\r", string.Empty).Replace("\n", string.Empty).Replace("=", ":");
        }

        private static string PlayerPath(string uuid) { return "playerdata/" + uuid + ".dat"; }

        internal static void Execute(WorldHostSnapshot snap, PlayerRecord candidate, HostReplaceOptions options,
            WorkspaceContext ctx, HostReplaceResult result)
        {
            lock (Gate)
            {
                string root = Root(snap.WorldDir, ctx);
                CheckPath(root);
                if (!string.IsNullOrEmpty(options.BackupRoot) && !Same(root, options.BackupRoot))
                    throw new IOException("备份只能保存在当前目录对应的工具备份区。 " + root);
                bool only = options.Action == HostAction.Sync;
                bool replace = options.Action == HostAction.Replace;
                bool writeP = options.Action != HostAction.RestoreSelf && options.SyncOldHostToPlayerData && snap.NeedsOldHostSyncPrompt;
                string id = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" +
                    Guid.NewGuid().ToString("N").Substring(0, 12) + (only ? "_host-sync-only" : "_host-replace");
                string dir = Path.Combine(root, id);
                HostBackup tx = new HostBackup(snap.WorldDir, dir);
                Part l = new Part(tx.world, "level.dat", snap.LevelHash);
                Part p = !snap.HasPlayerTag ? null : new Part(tx.world, PlayerPath(snap.HostUuid), snap.OldFileHash ?? "-");
                Part n = replace ? new Part(tx.world, PlayerPath(candidate.FileUuid), candidate.FileHash) : null;
                HostData level = HostData.Level(l.Before);
                if (WorldLayout.IsReferenceWorld(level,tx.world)) throw Changed(l.Path);
                HostData source = only ? null : HostData.PlayerFile((n ?? p).Before, candidate);
                if (p != null)
                {
                    if (writeP) { p.Write = true; p.After = level.ToPlayerFile(); }
                    tx.parts.Add(p);
                }
                if (!only) { l.Write = true; l.After = level.WithPlayer(source); }
                tx.parts.Add(l);
                if (n != null) { n.Reference = true; tx.parts.Add(n); }

                string next = only ? snap.HostUuid : candidate.FileUuid;
                tx.metadata = string.Join("\n", new string[] {
                    "Schema=2", "Type=" + (only ? "HostSyncOnly" : "HostReplace"),
                    "Timestamp=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                    "Action=" + options.Action, "RootKind=" + (string.IsNullOrEmpty(ctx.VersionRoot) ? "Standalone" : "Version"),
                    "WorldName=" + snap.WorldName, "OperationId=" + id,
                    "OldHostUuid=" + snap.HostUuid, "HostUuid=" + snap.HostUuid, "NewHostUuid=" + next,
                    "HostName=" + SafeMeta(snap.HostName),
                    "Choice=" + (writeP ? "UseLocal" : options.Action == HostAction.RestoreSelf ? "RestoreSelf" :
                        snap.NeedsOldHostSyncPrompt ? "KeepPlayerFile" : "NoConflict"),
                    "OldHostSyncPerformed=" + (writeP ? "1" : "0"),
                    "OldHostPlayerDataCreated=" + (writeP && p.Before == null ? "1" : "0"),
                    "OldHostPlayerDataPath=" + (p == null ? "" : p.Name),
                    "OldHostPlayerDataBackupPath=" + (p == null || p.Before == null ? "" : Original + p.Name),
                    "LevelBackupPath=" + Original + l.Name,
                    "LevelBefore=" + Hash(l.Before), "LevelAfter=" + Hash(l.After),
                    "PlayerBefore=" + Hash(p == null ? null : p.Before), "PlayerAfter=" + Hash(p == null ? null : p.After),
                    "Reference=" + (n == null ? "" : n.Name), "ReferenceHash=" + Hash(n == null ? null : n.Before)
                }) + "\n";

                result.ManifestBackupDir = dir;
                tx.Commit(false, delegate
                {
                    if (writeP)
                    {
                        HostData updated = HostData.PlayerFile(Read(p.Path), null);
                        if (updated.Summary.InnerUuid != snap.HostUuid || Hash(updated.Player) != snap.HostPlayerPayloadSha256)
                            throw new IOException("同步后的玩家文件校验失败。");
                    }
                    if (!only) level.VerifyLevel(Read(l.Path), source);
                });

                result.Success = result.Verified = true;
                result.LevelBackupPath = Path.Combine(dir, Original, l.Name);
                result.OldHostSyncPerformed = writeP;
                result.OldHostPlayerDataCreated = writeP && p.Before == null;
                if (p != null && p.Before != null) result.OldHostPlayerDataBackupPath = Path.Combine(dir, Original, p.Name);
                result.VerificationDetail = "已核对 UUID、角色载荷、NBT 和文件哈希。";
                result.Log.Add(result.VerificationDetail);
                result.Log.Add("本次备份 " + dir);
            }
        }

        private string rosterHash;

        internal static void ExecuteBinding(WorldHostSnapshot snap, string next, HostReplaceOptions options,
            WorkspaceContext ctx, HostReplaceResult result)
        {
            lock (Gate)
            {
                string root = Root(snap.WorldDir, ctx);
                CheckPath(root);
                if (!string.IsNullOrEmpty(options.BackupRoot) && !Same(root,options.BackupRoot))
                    throw new IOException("请选择当前世界对应的备份目录。");
                string id = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" +
                    Guid.NewGuid().ToString("N").Substring(0,12) + (next == null ? "_unbind" : "_bind");
                var tx = new HostBackup(snap.WorldDir,Path.Combine(root,id));
                var part = new Part(tx.world,"level.dat",snap.LevelHash);
                var level = HostData.Level(part.Before);
                if (level.Binding != snap.HostUuid || level.Player != null) throw Changed(part.Path);
                part.Write = true;
                part.After = level.WithBinding(next);
                level.VerifyBinding(part.After,next);
                tx.parts.Add(part);
                tx.rosterHash = snap.RosterHash;
                tx.metadata = string.Join("\n", new string[] {
                    "Schema=3", "Type=" + (next == null ? "HostUnbind" : "HostBind"),
                    "Timestamp=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                    "RootKind=" + (string.IsNullOrEmpty(ctx.VersionRoot) ? "Standalone" : "Version"),
                    "WorldName=" + snap.WorldName, "OperationId=" + id, "Layout=players/data",
                    "OldHostUuid=" + snap.HostUuid, "NewHostUuid=" + next,
                    "LevelBackupPath=" + Original + part.Name, "LevelBefore=" + snap.LevelHash,
                    "LevelAfter=" + Hash(part.After), "RosterHash=" + snap.RosterHash,
                    "WorldPathHash=" + PathHash(tx.world)
                }) + "\n";
                result.ManifestBackupDir = tx.dir;
                tx.Commit(false, delegate { level.VerifyBinding(Read(part.Path), next); });
                result.Success = result.Verified = true;
                result.LevelBackupPath = Path.Combine(tx.dir,Original,part.Name);
                result.VerificationDetail = "已核对房主引用、其余 NBT、角色文件清单及哈希。未写入玩家文件。";
                result.Log.Add(result.VerificationDetail);
                result.Log.Add("本次备份 " + tx.dir);
            }
        }

        internal static void ExecutePlayerMigration(
            WorldHostSnapshot snap,
            PlayerRecord source,
            PlayerRecord existingTarget,
            string targetUuid,
            PlayerMigrateOptions options,
            WorkspaceContext ctx,
            PlayerMigrateResult result)
        {
            lock (Gate)
            {
                string root = Root(snap.WorldDir, ctx);
                CheckPath(root);
                if (!string.IsNullOrEmpty(options.BackupRoot) && !Same(root, options.BackupRoot))
                    throw new IOException("备份只能保存在当前目录对应的工具备份区。 " + root);

                string srcUuid = source.FileUuid.ToLowerInvariant();
                string dstUuid = targetUuid.ToLowerInvariant();
                if (string.Equals(srcUuid, dstUuid, StringComparison.Ordinal))
                    throw new IOException("源玩家与目标 UUID 相同，无需转换。");

                string id = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" +
                    Guid.NewGuid().ToString("N").Substring(0, 12) + "_player-migrate";
                HostBackup tx = new HostBackup(snap.WorldDir, Path.Combine(root, id));

                Part levelPart = new Part(tx.world, "level.dat", snap.LevelHash);
                levelPart.Reference = true;
                HostData level = HostData.Level(levelPart.Before);
                bool isModern = WorldLayout.IsReferenceWorld(level, tx.world);
                if (isModern != snap.IsModern) throw Changed(levelPart.Path);

                bool removeSource = options.RemoveSourceFiles;
                if (removeSource)
                {
                    if (!isModern && level.Player != null &&
                        string.Equals(level.Summary.InnerUuid, srcUuid, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("源角色是当前 level.dat 绑定的房主，禁止在迁移后直接移除源文件。");
                    if (isModern && !string.IsNullOrEmpty(level.Binding) &&
                        string.Equals(level.Binding, srcUuid, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("源角色是当前 singleplayer_uuid 绑定的房主，禁止在迁移后直接移除源文件。");
                }

                string srcDatRel = WorldLayout.PlayerDataRelative(isModern, srcUuid);
                string srcAdvRel = WorldLayout.AdvancementsRelative(isModern, srcUuid);
                string srcStatRel = WorldLayout.StatsRelative(isModern, srcUuid);
                string dstDatRel = WorldLayout.PlayerDataRelative(isModern, dstUuid);
                string dstAdvRel = WorldLayout.AdvancementsRelative(isModern, dstUuid);
                string dstStatRel = WorldLayout.StatsRelative(isModern, dstUuid);

                string dstAdvHash = existingTarget != null ? existingTarget.AdvancementsHash : snap.OrphanAdvancementsHash(dstUuid);
                string dstStatHash = existingTarget != null ? existingTarget.StatsHash : snap.OrphanStatsHash(dstUuid);
                if (dstAdvHash == null || dstStatHash == null || source.AdvancementsHash == null || source.StatsHash == null)
                    throw new IOException("无法核验玩家进度或统计文件，请检查文件权限并刷新预览。");
                Part srcDat = new Part(tx.world, srcDatRel, source.FileHash);
                Part srcAdv = new Part(tx.world, srcAdvRel, source.AdvancementsHash);
                Part srcStat = new Part(tx.world, srcStatRel, source.StatsHash);
                Part dstDat = new Part(tx.world, dstDatRel, existingTarget != null ? existingTarget.FileHash : "-");
                Part dstAdv = new Part(tx.world, dstAdvRel, dstAdvHash);
                Part dstStat = new Part(tx.world, dstStatRel, dstStatHash);

                HostData srcData = HostData.PlayerFile(srcDat.Before, null);
                if (!string.Equals(srcData.Summary.InnerUuid, srcUuid, StringComparison.Ordinal))
                    throw Changed(srcDat.Path);
                if (isModern && srcData.Summary.IsLegacyUuid)
                    throw new IOException("新版角色缺少整数数组 UUID，无法迁移。");

                byte[] rewrittenDat = srcData.WithPlayerUuid(dstUuid);
                srcData.VerifyPlayerUuidRewrite(rewrittenDat, dstUuid);

                dstDat.Write = true;
                dstDat.After = rewrittenDat;

                bool advSynced = false;
                bool advCleared = false;
                if (srcAdv.Before != null)
                {
                    dstAdv.Write = true;
                    dstAdv.After = srcAdv.Before;
                    advSynced = true;
                }
                else if (dstAdv.Before != null)
                {
                    dstAdv.Write = true;
                    dstAdv.After = null;
                    advCleared = true;
                }

                bool statSynced = false;
                bool statCleared = false;
                if (srcStat.Before != null)
                {
                    dstStat.Write = true;
                    dstStat.After = srcStat.Before;
                    statSynced = true;
                }
                else if (dstStat.Before != null)
                {
                    dstStat.Write = true;
                    dstStat.After = null;
                    statCleared = true;
                }

                if (removeSource)
                {
                    srcDat.Write = true;
                    srcDat.After = null;
                    srcDat.Deferred = true;
                    if (srcAdv.Before != null)
                    {
                        srcAdv.Write = true;
                        srcAdv.After = null;
                        srcAdv.Deferred = true;
                    }
                    if (srcStat.Before != null)
                    {
                        srcStat.Write = true;
                        srcStat.After = null;
                        srcStat.Deferred = true;
                    }
                }

                tx.parts.Add(dstDat);
                tx.parts.Add(dstAdv);
                tx.parts.Add(dstStat);
                tx.parts.Add(srcDat);
                tx.parts.Add(srcAdv);
                tx.parts.Add(srcStat);
                tx.parts.Add(levelPart);

                string dstName = existingTarget != null ? existingTarget.PlayerName : string.Empty;
                tx.metadata = string.Join("\n", new string[] {
                    "Schema=4",
                    "Type=PlayerMigrate",
                    "Timestamp=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                    "RootKind=" + (string.IsNullOrEmpty(ctx.VersionRoot) ? "Standalone" : "Version"),
                    "WorldName=" + snap.WorldName,
                    "OperationId=" + id,
                    "Layout=" + (isModern ? "players/data" : "playerdata"),
                    "WorldPathHash=" + PathHash(tx.world),
                    "SourceUuid=" + srcUuid,
                    "TargetUuid=" + dstUuid,
                    "SourceName=" + SafeMeta(source.PlayerName),
                    "TargetName=" + SafeMeta(dstName),
                    "RemoveSource=" + (removeSource ? "1" : "0"),
                    "TargetExisted=" + (dstDat.Before != null ? "1" : "0"),
                    "SrcDatPath=" + srcDat.Name,
                    "SrcDatBefore=" + Hash(srcDat.Before),
                    "SrcDatAfter=" + Hash(srcDat.After),
                    "SrcAdvPath=" + srcAdv.Name,
                    "SrcAdvBefore=" + Hash(srcAdv.Before),
                    "SrcAdvAfter=" + Hash(srcAdv.After),
                    "SrcStatPath=" + srcStat.Name,
                    "SrcStatBefore=" + Hash(srcStat.Before),
                    "SrcStatAfter=" + Hash(srcStat.After),
                    "DstDatPath=" + dstDat.Name,
                    "DstDatBefore=" + Hash(dstDat.Before),
                    "DstDatAfter=" + Hash(dstDat.After),
                    "DstAdvPath=" + dstAdv.Name,
                    "DstAdvBefore=" + Hash(dstAdv.Before),
                    "DstAdvAfter=" + Hash(dstAdv.After),
                    "DstStatPath=" + dstStat.Name,
                    "DstStatBefore=" + Hash(dstStat.Before),
                    "DstStatAfter=" + Hash(dstStat.After)
                }) + "\n";

                result.SourceUuid = srcUuid;
                result.TargetUuid = dstUuid;
                result.TargetExisted = dstDat.Before != null;
                result.RemoveSourcePerformed = removeSource;
                result.AdvancementsSynced = advSynced;
                result.AdvancementsClearedStale = advCleared;
                result.StatsSynced = statSynced;
                result.StatsClearedStale = statCleared;
                result.ManifestBackupDir = tx.dir;

                Action verifyTarget = delegate
                {
                    byte[] writtenDat = Read(dstDat.Path);
                    if (Hash(writtenDat) != Hash(dstDat.After)) throw Changed(dstDat.Path);
                    srcData.VerifyPlayerUuidRewrite(writtenDat, dstUuid);
                    if (Hash(Read(dstAdv.Path)) != Hash(dstAdv.After)) throw Changed(dstAdv.Path);
                    if (Hash(Read(dstStat.Path)) != Hash(dstStat.After)) throw Changed(dstStat.Path);
                };

                tx.Commit(false, verifyTarget, verifyTarget);

                result.Success = result.Verified = true;
                result.VerificationDetail = "已核对目标 .dat 内部 UUID（" + dstUuid + "）、其余 NBT 字段、压缩格式与全部进度/统计 SHA-256。";
                result.Log.Add("玩家数据迁移完成：" + srcUuid + " → " + dstUuid + (removeSource ? "（校验通过后已移除源角色文件）" : "（已完整保留源角色文件）"));
                result.Log.Add("目标档案：" + dstDat.Path + (dstDat.Before != null ? "（已备份并覆盖原目标）" : "（新建）"));
                result.Log.Add("进度同步：" + (advSynced ? "已同步 advancements" : advCleared ? "源无进度，已备份并清理目标旧残留 advancements" : "源与目标均无 advancements"));
                result.Log.Add("统计同步：" + (statSynced ? "已同步 stats" : statCleared ? "源无统计，已备份并清理目标旧残留 stats" : "源与目标均无 stats"));
                result.Log.Add(result.VerificationDetail);
                result.Log.Add("本次备份 " + tx.dir);
            }
        }

        private static string PathHash(string world)
        {
            return Hash(Encoding.UTF8.GetBytes(Path.GetFullPath(world).TrimEnd('\\').ToUpperInvariant()));
        }

        private void CheckRoster()
        {
            if (rosterHash != null && rosterHash != WorldLayout.CurrentDigest(world))
                throw new IOException("角色文件或名单已变化，无法继续。请重新核对当前世界。");
        }

        private string PrepareBindingRestore(BackupRecord r)
        {
            if (r.GetFirst("WorldPathHash") != PathHash(world) || r.GetFirst("Layout") != "players/data")
                throw Changed(dir);
            var part = new Part(world, "level.dat", null);
            if (part.Before == null || Hash(part.Before) != r.GetFirst("LevelAfter"))
                throw new IOException("世界已变化。请用当前世界重新交接，不能覆盖为旧世界设置。");
            rosterHash = r.GetFirst("RosterHash");
            CheckRoster();
            part.After = OriginalFile(part.Name,r.GetFirst("LevelBefore"));
            var original = HostData.Level(part.After);
            var current = HostData.Level(part.Before);
            if ((original.Binding ?? "") != r.GetFirst("OldHostUuid") ||
                (current.Binding ?? "") != r.GetFirst("NewHostUuid") ||
                (current.Binding == null) != (r.Type == BackupRecordType.HostUnbind) ||
                original.Binding == current.Binding || !WorldLayout.IsReferenceWorld(current,world)) throw Changed(dir);
            original.VerifyBinding(part.Before,current.Binding);
            part.Write = true;
            parts.Add(part);
            return "仅还原本次操作前的 level.dat，不改玩家文件。\n" + part.Path +
                "\n还原后的绑定：" + (original.Binding ?? "未绑定，按登录账号读取") +
                "\n还原前将另存当前文件至 " + Path.Combine(dir,"undo");
        }

        private string PreparePlayerMigrateRestore(BackupRecord r)
        {
            if (r.GetFirst("WorldPathHash") != PathHash(world))
                throw Changed(dir);
            HostData currentLevel = HostData.Level(Read(Path.Combine(world, "level.dat")));
            bool isModern = WorldLayout.IsReferenceWorld(currentLevel, world);
            string expectedLayout = isModern ? "players/data" : "playerdata";
            if (r.GetFirst("Layout") != expectedLayout)
                throw Changed(dir);

            string srcUuid, dstUuid;
            if (!NbtReader.TryNormalizeUuid(r.GetFirst("SourceUuid"), out srcUuid) ||
                !NbtReader.TryNormalizeUuid(r.GetFirst("TargetUuid"), out dstUuid) ||
                srcUuid == Guid.Empty.ToString() || dstUuid == Guid.Empty.ToString() ||
                string.Equals(srcUuid, dstUuid, StringComparison.Ordinal))
                throw Changed(dir);

            string[,] specs = new string[,] {
                { "DstDat", WorldLayout.PlayerDataRelative(isModern, dstUuid) },
                { "DstAdv", WorldLayout.AdvancementsRelative(isModern, dstUuid) },
                { "DstStat", WorldLayout.StatsRelative(isModern, dstUuid) },
                { "SrcDat", WorldLayout.PlayerDataRelative(isModern, srcUuid) },
                { "SrcAdv", WorldLayout.AdvancementsRelative(isModern, srcUuid) },
                { "SrcStat", WorldLayout.StatsRelative(isModern, srcUuid) }
            };

            List<string> lines = new List<string>();
            lines.Add("还原玩家数据迁移：" + srcUuid + " → " + dstUuid +
                (r.GetFirst("RemoveSource") == "1" ? "（含恢复已移除的源角色文件）" : "（复制模式）"));

            int writeCount = 0;
            for (int i = 0; i < specs.GetLength(0); i++)
            {
                string prefix = specs[i, 0];
                string expectedRel = specs[i, 1];
                string recordedRel = r.GetFirst(prefix + "Path");
                string beforeHash = r.GetFirst(prefix + "Before");
                string afterHash = r.GetFirst(prefix + "After");
                if (recordedRel != expectedRel || string.IsNullOrEmpty(beforeHash) || string.IsNullOrEmpty(afterHash))
                    throw Changed(dir);

                byte[] originalBytes = OriginalFile(expectedRel, beforeHash);
                Part part = new Part(world, expectedRel, null);
                if (Hash(part.Before) != afterHash)
                    throw new IOException("玩家文件或进度/统计在迁移后已被外部修改或缺失，为防覆盖新进度已拒绝自动还原。 " + part.Path);

                if (beforeHash != afterHash)
                {
                    part.Write = true;
                    part.After = originalBytes;
                    writeCount++;
                    lines.Add((originalBytes == null ? "移除本次新建文件 " : "还原原始文件 ") + part.Path);
                }
                parts.Add(part);
            }

            if (writeCount == 0) throw Changed(dir);
            lines.Add("还原前将另存当前受影响文件至 " + Path.Combine(dir, "undo"));
            return string.Join("\n", lines.ToArray());
        }

        private static HostBackup PrepareRestore(BackupRecord r, out string plan)
        {
            string name = r.GetFirst("WorldName");
            WorkspaceContext ctx = r.Workspace;
            if (!BackupPaths.Name(name) || ctx == null || r.Legacy || !r.IsHost ||
                r.GetFirst("Status") != "Complete" || r.IsRestored) throw new IOException("无法识别有效的房主备份。");
            bool standalone = string.IsNullOrEmpty(ctx.VersionRoot);
            string world = standalone ? ctx.StandaloneSavePath : Path.Combine(ctx.VersionRoot, "saves", name);
            if (world == null || Path.GetFileName(world) != name ||
                r.GetFirst("RootKind") != (standalone ? "Standalone" : "Version") ||
                !Same(Path.GetDirectoryName(r.BackupDir), Root(world, ctx)) ||
                Path.GetFileName(r.BackupDir) != r.GetFirst("OperationId"))
                throw new IOException("备份与当前目录不匹配。");
            HostBackup tx = new HostBackup(world, r.BackupDir);
            string text = File.ReadAllText(Path.Combine(tx.dir, Manifest), Encoding.UTF8);
            const string marker = "Status=Complete\n";
            if (!text.EndsWith(marker, StringComparison.Ordinal)) throw Changed(tx.dir);
            tx.metadata = text.Substring(0, text.Length - marker.Length);
            foreach (string line in text.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int i = line.IndexOf('=');
                if (i <= 0 || r.GetAll(line.Substring(0, i)).Count != 1 || r.GetFirst(line.Substring(0, i)) != line.Substring(i + 1))
                    throw Changed(tx.dir);
            }
            tx.CheckMetadata();

            if (r.IsBinding)
            {
                plan = tx.PrepareBindingRestore(r);
                return tx;
            }
            if (r.IsPlayerMigrate)
            {
                plan = tx.PreparePlayerMigrateRestore(r);
                return tx;
            }

            bool only = r.Type == BackupRecordType.HostSyncOnly;
            bool writeP = r.GetFirst("OldHostSyncPerformed") == "1";
            string old = r.GetFirst("OldHostUuid"), next = r.GetFirst("NewHostUuid");
            Part l = new Part(world, "level.dat", null);
            byte[] originalL = tx.OriginalFile("level.dat", r.GetFirst("LevelBefore"));
            HostData level = HostData.Level(originalL);
            HostData current = HostData.Level(l.Before);
            if (WorldLayout.IsReferenceWorld(current,world))
                throw new IOException("新版世界不能通过旧版房主记录还原。");
            if ((level.Summary == null ? "" : level.Summary.InnerUuid) != old ||
                (only && !writeP) || (writeP && old.Length == 0)) throw Changed(tx.dir);
            bool sameSeed = current.Seed != null && current.Seed == level.Seed;
            bool changedLevel = Hash(l.Before) != r.GetFirst("LevelAfter");
            List<string> lines = new List<string>();
            if (!only)
            {
                if (changedLevel && (!sameSeed || current.Summary == null || current.Summary.InnerUuid != next))
                    throw new IOException("世界内容已变化，无法核对同一世界与房主，拒绝自动还原。");
                l.Write = true;
                l.After = originalL;
                lines.Add("覆盖整份世界设置和房主进度，区块、成就与其他玩家不会一起回退。\n" + l.Path);
                if (changedLevel) lines.Add("注意：世界已产生新进度。");
            }
            tx.parts.Add(l);
            if (old.Length != 0)
            {
                string relative = PlayerPath(old);
                byte[] oldP = tx.OriginalFile(relative, r.GetFirst("PlayerBefore"));
                if (writeP)
                {
                    Part p = new Part(world, relative, null);
                    if (Hash(p.Before) != r.GetFirst("PlayerAfter"))
                    {
                        if (p.Before == null || (changedLevel && !sameSeed) ||
                            HostData.PlayerFile(p.Before, null).Summary.InnerUuid != old)
                            throw new IOException("玩家文件变化且无法可靠核对归属。 " + p.Path);
                        lines.Add("注意：玩家文件已产生新进度。");
                    }
                    p.Write = true;
                    p.After = oldP;
                    tx.parts.Add(p);
                    lines.Add((oldP == null ? "移走本次新建文件 " : "还原玩家文件 ") + p.Path);
                }
            }
            if (only) lines.Add("保留当前 level.dat，不改房主和世界设置。");
            lines.Add("还原前将另存当前受影响文件至 " + Path.Combine(tx.dir, "undo"));
            plan = string.Join("\n", lines);
            return tx;
        }

        internal static string Validate(BackupRecord record)
        {
            string plan;
            PrepareRestore(record, out plan);
            return plan;
        }

        internal static RestoreResult Restore(BackupRecord record)
        {
            lock (Gate)
            {
                string plan;
                HostBackup tx = PrepareRestore(record, out plan);
                tx.Commit(true, null);
                record.IsRestored = true;
                return new RestoreResult { Success = true, Message = "已还原并逐文件核对 SHA-256。\n" + plan };
            }
        }

        private byte[] OriginalFile(string name, string expected)
        {
            string path = Path.Combine(dir, Original, name);
            byte[] bytes = Read(path);
            if (Hash(bytes) != expected) throw Changed(path);
            return bytes;
        }

        private void CheckMetadata()
        {
            string path = Path.Combine(dir, "checksums.txt");
            if (File.ReadAllText(path, Encoding.UTF8) != Hash(Encoding.UTF8.GetBytes(metadata)) + "\n" + metadata)
                throw Changed(path);
        }

        private static void Store(string path, byte[] bytes)
        {
            CheckPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            BackupPaths.Atomic(path, bytes);
            if (Hash(Read(path)) != Hash(bytes)) throw Changed(path);
        }

        private void Status(string status)
        {
            string text = metadata + "Status=" + status + "\n" + (status == "Restored" ? "Restored=1\n" : "");
            Store(Path.Combine(dir, Manifest), Encoding.UTF8.GetBytes(text));
        }

        private void Journal(string step)
        {
            if (OnStep != null) OnStep(step);
            string path = Path.Combine(dir, "operation.log");
            CheckPath(path);
            string log = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";
            Store(path, Encoding.UTF8.GetBytes(log + DateTime.UtcNow.ToString("O") + " " + step + "\n"));
        }

        private void Preflight()
        {
            string root = Path.GetDirectoryName(dir);
            CheckPath(root);
            if (Directory.Exists(root))
            {
                foreach (string d in Directory.GetDirectories(root))
                {
                    string manifest = Path.Combine(d, Manifest);
                    if (!BackupPaths.Safe(manifest) || !File.Exists(manifest)) continue;
                    string[] lines = File.ReadAllLines(manifest, Encoding.UTF8);
                    if ((lines.Contains("Schema=2") || lines.Contains("Schema=3") || lines.Contains("Schema=4")) && lines.Contains("WorldName=" + Path.GetFileName(world), StringComparer.OrdinalIgnoreCase) &&
                        !lines.Contains("Status=Complete") && !lines.Contains("Status=RolledBack") && !lines.Contains("Status=Restored"))
                        throw new IOException("此世界有未完成操作，需先检查备份记录。 " + d);
                }
            }
            long required = 128 * 1024;
            foreach (Part part in parts)
            {
                if (part.Before != null)
                {
                    required += part.Before.Length;
                    using (File.Open(part.Path, FileMode.Open, part.Write ? FileAccess.ReadWrite : FileAccess.Read, FileShare.None)) { }
                }
                if (part.Write && part.After != null) required += part.After.Length;
                if (Hash(Read(part.Path)) != Hash(part.Before)) throw Changed(part.Path);
            }
            if (new DriveInfo(Path.GetPathRoot(world)).AvailableFreeSpace < required)
                throw new IOException("存档所在磁盘空间不足，无法安全备份与替换。");
        }

        private void Commit(bool restore, Action verify)
        {
            Commit(restore, verify, null);
        }

        private void Commit(bool restore, Action verify, Action verifyBeforeDeferred)
        {
            string session = Path.Combine(world, "session.lock");
            CheckPath(session);
            using (FileStream sessionLock = File.Exists(session) ?
                File.Open(session, FileMode.Open, FileAccess.ReadWrite, FileShare.None) :
                new FileStream(session,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose))
            {
                Preflight();
                CheckRoster();
                foreach (var part in parts)
                    if (Hash(Read(part.Path)) != Hash(part.Before)) throw Changed(part.Path);
                if (!restore)
                {
                    if (Directory.Exists(dir)) throw new IOException("备份目录已存在。");
                    Directory.CreateDirectory(dir);
                    Status("Preparing");
                }
                string archive = restore ? "undo/" + Guid.NewGuid().ToString("N").Substring(0, 8) : Original;
                List<Part> attempted = new List<Part>();
                try
                {
                    if (!restore)
                    {
                        Store(Path.Combine(dir, "checksums.txt"),
                            Encoding.UTF8.GetBytes(Hash(Encoding.UTF8.GetBytes(metadata)) + "\n" + metadata));
                    }
                    foreach (Part part in parts)
                    {
                        if (part.Reference || (restore && !part.Write)) continue;
                        if (part.Before != null) Store(Path.Combine(dir, archive, part.Name), part.Before);
                        Journal("backup " + archive + "/" + part.Name + " " + Hash(part.Before));
                    }
                    CheckMetadata();
                    Status(restore ? "Restoring" : "Committing");
                    Action<Part> applyPart = delegate(Part part)
                    {
                        Journal("intent " + part.Name);
                        CheckRoster();
                        if (Hash(Read(part.Path)) != Hash(part.Before)) throw Changed(part.Path);
                        attempted.Add(part);
                        string parent = Path.GetDirectoryName(part.Path);
                        part.CreatedParent = !Directory.Exists(parent);
                        if (part.After == null)
                        {
                            string removedPath = Path.Combine(dir, archive, "removed", part.Name);
                            if (File.Exists(removedPath))
                            {
                                removedPath = Path.Combine(dir, archive, "removed",
                                    Guid.NewGuid().ToString("N").Substring(0, 8) + "_" + Path.GetFileName(part.Name));
                            }
                            Directory.CreateDirectory(Path.GetDirectoryName(removedPath));
                            File.Move(part.Path, removedPath);
                        }
                        else Store(part.Path, part.After);
                        Journal("applied " + part.Name);
                    };
                    foreach (Part part in parts.Where(p => p.Write && !p.Deferred))
                    {
                        applyPart(part);
                    }
                    if (verifyBeforeDeferred != null)
                    {
                        Journal("verify-target");
                        foreach (Part part in parts.Where(p => p.Write && !p.Deferred))
                        {
                            if (Hash(Read(part.Path)) != Hash(part.After)) throw Changed(part.Path);
                        }
                        verifyBeforeDeferred();
                    }
                    foreach (Part part in parts.Where(p => p.Write && p.Deferred))
                    {
                        applyPart(part);
                    }
                    Journal("verify");
                    foreach (Part part in parts)
                    {
                        if (Hash(Read(part.Path)) != Hash(part.After)) throw Changed(part.Path);
                        if (part.Before != null && !part.Reference && (!restore || part.Write))
                        {
                            string path = Path.Combine(dir, archive, part.Name);
                            if (Hash(Read(path)) != Hash(part.Before)) throw Changed(path);
                        }
                    }
                    CheckRoster();
                    if (verify != null) verify();
                    CheckMetadata();
                    Journal("verified");
                    Status(restore ? "Restored" : "Complete");
                }
                catch (Exception ex)
                {
                    List<string> failures = new List<string>();
                    attempted.Reverse();
                    foreach (Part part in attempted)
                    {
                        try
                        {
                            string hash = Hash(Read(part.Path));
                            if (hash != Hash(part.Before))
                            {
                                if (hash != Hash(part.After)) throw Changed(part.Path);
                                if (part.Before != null) Store(part.Path, part.Before);
                                else File.Move(part.Path, Path.Combine(dir, "rolled-back-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".dat"));
                            }
                            if (Hash(Read(part.Path)) != Hash(part.Before)) throw Changed(part.Path);
                            string parent = Path.GetDirectoryName(part.Path);
                            if (part.CreatedParent && Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any())
                                Directory.Delete(parent);
                        }
                        catch (Exception e) { failures.Add(part.Path + " " + e.Message); }
                    }
                    try { Journal("failed " + ex.Message); }
                    catch (Exception e) { failures.Add("日志写入失败 " + e.Message); }
                    try { Status(failures.Count > 0 ? "NeedsRecovery" : restore ? "Complete" : "RolledBack"); }
                    catch (Exception e) { failures.Add("清单写入失败 " + e.Message); }
                    throw new IOException(ex.Message + "\n" +
                        (failures.Count == 0 ? "本次改动已撤销。" : "还需恢复。\n" + string.Join("\n", failures)) + "\n" + dir, ex);
                }
            }
        }
    }
}
