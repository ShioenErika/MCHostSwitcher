using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MCHostSwitcher.Core
{
    internal static class WorldLayout
    {
        // Only VersionWarning uses these baselines. They never select an editor or gate a write.
        private const int ReferenceBaseline = 4786;
        private const int LastReviewedDataVersion = 5141;
        internal static string ModernDirectory(string world) { return Path.Combine(world, "players", "data"); }
        internal static string PlayerDataDirectory(string world, bool modern) { return modern ? ModernDirectory(world) : Path.Combine(world, "playerdata"); }
        internal static string AdvancementsDirectory(string world, bool modern) { return modern ? Path.Combine(world, "players", "advancements") : Path.Combine(world, "advancements"); }
        internal static string StatsDirectory(string world, bool modern) { return modern ? Path.Combine(world, "players", "stats") : Path.Combine(world, "stats"); }
        internal static string PlayerDataRelative(bool modern, string uuid) { return (modern ? "players/data/" : "playerdata/") + uuid + ".dat"; }
        internal static string AdvancementsRelative(bool modern, string uuid) { return (modern ? "players/advancements/" : "advancements/") + uuid + ".json"; }
        internal static string StatsRelative(bool modern, string uuid) { return (modern ? "players/stats/" : "stats/") + uuid + ".json"; }

        internal static IEnumerable<string> Files(string directory)
        {
            HostBackup.CheckPath(directory);
            if (File.Exists(directory)) throw new IOException("玩家目录被文件占用：" + directory);
            if (!Directory.Exists(directory)) yield break;
            foreach (string file in Directory.EnumerateFiles(directory))
            {
                Guid id;
                if (!string.Equals(Path.GetExtension(file), ".dat", StringComparison.OrdinalIgnoreCase) ||
                    !Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "D", out id)) continue;
                HostBackup.CheckPath(file);
                yield return file;
            }
        }

        internal static bool IsReferenceWorld(HostData level, string world)
        {
            string modern = ModernDirectory(world);
            string legacy = Path.Combine(world, "playerdata");
            bool modernFiles = Files(modern).Any();
            bool legacyFiles = Files(legacy).Any();
            bool reference = level.Binding != null || modernFiles;
            bool embedded = level.Player != null || legacyFiles;
            if (reference && embedded)
                throw new IOException("新旧房主字段或玩家文件同时存在，请检查世界升级状态，勿合并玩家目录。");
            if (reference || embedded) return reference;

            // A valid unbound world may have no players yet. Never infer a writable
            // layout from the version alone, or count historical .dat_old files as roles.
            bool hasModern = Directory.Exists(modern);
            if (hasModern != Directory.Exists(legacy)) return hasModern;
            throw new IOException("没有明确的房主字段或唯一的玩家目录，无法安全判断存档结构。");
        }

        internal static string VersionWarning(HostData level, bool modern)
        {
            string reason = null;
            if (level.VersionConflict) reason = "世界的两个数据版本标记不一致";
            else if (level.Snapshot || (!string.IsNullOrEmpty(level.Series) && level.Series != "main"))
                reason = "快照或非主线版本尚未验证";
            else if (level.Version <= 0) reason = "缺少有效的数据版本号";
            else if (level.Version > LastReviewedDataVersion) reason = "游戏数据版本较新，尚未验证";
            else if ((level.Version >= ReferenceBaseline) != modern ||
                     (modern && (level.VersionName ?? "").StartsWith("1.", StringComparison.Ordinal)) ||
                     (!modern && (level.VersionName ?? "").StartsWith("26.", StringComparison.Ordinal)))
                reason = "版本标记与玩家数据结构不一致";
            return reason == null ? null : reason + "。按" + (modern ? "新版" : "旧版") + "结构处理，请先保留完整世界副本。";
        }

        // Every role is a possible recipient. Track membership as well as the file contents.
        internal static string Digest(IEnumerable<KeyValuePair<string,string>> roles)
        {
            var text = new StringBuilder();
            foreach (var role in roles.OrderBy(x=>x.Key, StringComparer.Ordinal))
                text.Append(role.Key).Append('=').Append(role.Value).Append('\n');
            return HostBackup.Hash(Encoding.UTF8.GetBytes(text.ToString()));
        }

        internal static string CurrentDigest(string world)
        {
            if (Files(Path.Combine(world, "playerdata")).Any())
                throw new IOException("检测到旧版玩家数据，请重新核对世界。");
            return Digest(Files(ModernDirectory(world)).Select(p=>
                new KeyValuePair<string,string>(Path.GetFileName(p),HostBackup.Hash(HostBackup.Read(p)))));
        }
    }
}
