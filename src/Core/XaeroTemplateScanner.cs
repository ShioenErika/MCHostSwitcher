using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MCHostSwitcher.Core
{
    public sealed class MultiplayerTemplate
    {
        public string FolderName { get; set; }
        public string ServerSuffix { get; set; }
        public string ServerDisplayName { get; set; }
        public string DetectedWorldId { get; set; }
        public bool ExistsOnDisk { get; set; }
        public bool IsEmptySlot { get; set; }
        public int DimensionCount { get; set; }
        public int ZipCount { get; set; }

        public string DisplayLabel
        {
            get
            {
                List<string> parts = new List<string>();
                if (ExistsOnDisk)
                {
                    parts.Add(FolderName);
                }
                else
                {
                    parts.Add("servers.dat: " + ServerSuffix);
                }

                if (!string.IsNullOrEmpty(ServerDisplayName))
                {
                    parts.Add(ServerDisplayName);
                }
                if (!string.IsNullOrEmpty(DetectedWorldId))
                {
                    parts.Add("世界ID=" + DetectedWorldId);
                }
                if (ExistsOnDisk)
                {
                    parts.Add(IsEmptySlot ? "空档/待替换" : (ZipCount + " 个地图块"));
                }
                else
                {
                    parts.Add("未连服生成空档");
                }
                return string.Join("  |  ", parts.ToArray());
            }
        }

        public override string ToString()
        {
            return DisplayLabel;
        }
    }

    public static class XaeroTemplateScanner
    {
        /// <summary>
        /// 从世界存档根目录的 xaeromap.txt 读取服务端世界 ID（格式：id:&lt;32位有符号整数&gt;）。
        /// </summary>
        public static bool TryReadWorldIdFromSave(string worldSaveDir, out string worldId)
        {
            worldId = null;
            if (string.IsNullOrWhiteSpace(worldSaveDir))
            {
                return false;
            }
            string path = Path.Combine(worldSaveDir, "xaeromap.txt");
            if (!File.Exists(path))
            {
                return false;
            }
            try
            {
                string[] lines = File.ReadAllLines(path, System.Text.Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 ||
                        line.StartsWith("//", StringComparison.Ordinal) ||
                        line.StartsWith("#", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    if (line.StartsWith("id:", StringComparison.OrdinalIgnoreCase))
                    {
                        string candidate = line.Substring(3).Trim();
                        if (XaeroConversionService.IsSignedInteger(candidate))
                        {
                            worldId = candidate;
                            return true;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // 忽略读取异常
            }
            return false;
        }

        /// <summary>
        /// 按 Xaero MapProcessor.getMainId(5)（1.40.11–1.47.5）真实字节码规则清洗地址：
        /// ① 去端口 → ② 去除末尾点 → ③ 移除 IPv6 方括号 → ④ 冒号转点 → ⑤ Trim 并将新产生的末尾点（如 IPv6 ::）逐个替换为逗号。
        /// </summary>
        public static string FormatXaeroServerSuffix(string rawIp)
        {
            if (string.IsNullOrWhiteSpace(rawIp))
            {
                return string.Empty;
            }
            string s = rawIp.Trim();

            int firstColon = s.IndexOf(':');
            int lastColon = s.LastIndexOf(':');
            int portIdx = -1;
            if (firstColon != lastColon)
            {
                int bracketPort = s.LastIndexOf("]:", StringComparison.Ordinal);
                if (bracketPort >= 0)
                {
                    portIdx = bracketPort + 1;
                }
            }
            else if (firstColon > 0)
            {
                portIdx = firstColon;
            }

            if (portIdx > 0)
            {
                s = s.Substring(0, portIdx);
            }

            s = s.TrimEnd('.');
            s = s.Replace("[", string.Empty).Replace("]", string.Empty);
            s = s.Replace(':', '.');
            s = s.Trim();
            string trimmed = s.TrimEnd('.');
            return trimmed + new string(',', s.Length - trimmed.Length);
        }

        private static IEnumerable<string> LegacyServerSuffixAliases(string rawIp)
        {
            if (string.IsNullOrWhiteSpace(rawIp)) yield break;
            string s = rawIp.Trim();
            int firstColon = s.IndexOf(':');
            int lastColon = s.LastIndexOf(':');
            if (firstColon == lastColon) yield break;
            int bracketPort = s.LastIndexOf("]:", StringComparison.Ordinal);
            if (bracketPort >= 0) s = s.Substring(0, bracketPort + 1);
            s = s.TrimEnd('.');
            yield return s.Replace(':', '\u00A7'); // v2 (1.38.8)
            yield return s.Replace("[", string.Empty).Replace("]", string.Empty).Replace(':', '\u00A7'); // v3 (1.39.0-1.39.2)
        }

        public static List<MultiplayerTemplate> ScanMultiplayerTemplates(
            string xaeroRoot,
            string serversDatPath, XaeroLayoutKind? choice = null)
        {
            List<MultiplayerTemplate> result = new List<MultiplayerTemplate>();
            Dictionary<string, MultiplayerTemplate> bySuffix =
                new Dictionary<string, MultiplayerTemplate>(StringComparer.OrdinalIgnoreCase);

            List<ServerEntry> servers = NbtReader.ReadServersDat(serversDatPath);
            Dictionary<string, string> suffixToServerName =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (ServerEntry entry in servers)
            {
                string suffix = FormatXaeroServerSuffix(entry.RawIp);
                if (!string.IsNullOrEmpty(suffix) && !suffixToServerName.ContainsKey(suffix))
                {
                    suffixToServerName[suffix] = entry.Name ?? string.Empty;
                }
                foreach (string legacyAlias in LegacyServerSuffixAliases(entry.RawIp))
                {
                    if (!string.IsNullOrEmpty(legacyAlias) && !suffixToServerName.ContainsKey(legacyAlias))
                    {
                        suffixToServerName[legacyAlias] = entry.Name ?? string.Empty;
                    }
                }
            }

            var layout = XaeroLayout.Resolve(xaeroRoot, choice);
            if (layout != null && layout.Kind != XaeroLayoutKind.MixedConflict)
            {
                string worldMapRoot = layout.WorldMapRoot;
                string minimapRoot = layout.MinimapRoot;
                if (Directory.Exists(worldMapRoot))
                {
                    string[] dirs = Directory.GetDirectories(worldMapRoot, "Multiplayer_*");
                    Array.Sort(dirs, StringComparer.CurrentCultureIgnoreCase);
                    foreach (string dir in dirs)
                    {
                        string folderName = Path.GetFileName(dir);
                        string suffix = folderName.Substring("Multiplayer_".Length);
                        MultiplayerTemplate tpl = new MultiplayerTemplate();
                        tpl.FolderName = folderName;
                        tpl.ServerSuffix = suffix;
                        tpl.ExistsOnDisk = true;

                        string displayName;
                        if (suffixToServerName.TryGetValue(suffix, out displayName))
                        {
                            tpl.ServerDisplayName = displayName;
                        }

                        string[] dims = Directory.GetDirectories(dir);
                        tpl.DimensionCount = dims.Length;
                        int zipCount = 0;
                        var candidateIds = new HashSet<string>(StringComparer.Ordinal);
                        var activeIds = new HashSet<string>(StringComparer.Ordinal);

                        foreach (string dim in dims)
                        {
                            foreach (string mwDir in Directory.GetDirectories(dim, "mw$*"))
                            {
                                string id = Path.GetFileName(mwDir).Substring(3);
                                if (XaeroNameCodec.ValidId(id)) candidateIds.Add(id);
                                try
                                {
                                    foreach (string region in MapPolicy.Regions(mwDir))
                                    {
                                        if (new FileInfo(region).Length == 0) continue;
                                        zipCount++;
                                        if (XaeroNameCodec.ValidId(id)) activeIds.Add(id);
                                    }
                                }
                                catch (Exception)
                                {
                                }
                            }
                        }

                        // 若 world-map 尚未生成 mw$，尝试从 minimap 的 mw$<id>_*.txt 提取
                        if (candidateIds.Count == 0 && Directory.Exists(minimapRoot))
                        {
                            string mmSave = Path.Combine(minimapRoot, folderName);
                            if (Directory.Exists(mmSave))
                            {
                                foreach (string mmDim in Directory.GetDirectories(mmSave, "dim%*"))
                                {
                                    foreach (string wpFile in Directory.GetFiles(mmDim, "mw$*.txt"))
                                    {
                                        string fn = Path.GetFileNameWithoutExtension(wpFile);
                                        int underscore = fn.IndexOf('_');
                                        string id = underscore > 3 ? fn.Substring(3, underscore - 3) : fn.Substring(3);
                                        if (XaeroNameCodec.ValidId(id)) candidateIds.Add(id);
                                    }
                                }
                            }
                        }

                        var ids = activeIds.Count > 0 ? activeIds : candidateIds;
                        tpl.DetectedWorldId = ids.Count == 1 ? ids.Single() : null;
                        tpl.ZipCount = zipCount;
                        tpl.IsEmptySlot = zipCount <= 4;
                        result.Add(tpl);
                        bySuffix[suffix] = tpl;
                    }
                }
            }

            // 附带 servers.dat 中尚未生成本地空档的条目
            foreach (ServerEntry entry in servers)
            {
                string suffix = FormatXaeroServerSuffix(entry.RawIp);
                if (string.IsNullOrEmpty(suffix) || bySuffix.ContainsKey(suffix))
                {
                    continue;
                }
                bool matchedLegacyOnDisk = false;
                foreach (string legacyAlias in LegacyServerSuffixAliases(entry.RawIp))
                {
                    if (bySuffix.ContainsKey(legacyAlias))
                    {
                        matchedLegacyOnDisk = true;
                        break;
                    }
                }
                if (matchedLegacyOnDisk)
                {
                    continue;
                }
                MultiplayerTemplate tpl = new MultiplayerTemplate();
                tpl.FolderName = "Multiplayer_" + suffix;
                tpl.ServerSuffix = suffix;
                tpl.ServerDisplayName = entry.Name ?? string.Empty;
                tpl.ExistsOnDisk = false;
                tpl.IsEmptySlot = true;
                result.Add(tpl);
                bySuffix[suffix] = tpl;
            }

            return result;
        }
    }
}
