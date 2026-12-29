using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace MCHostSwitcher.Core
{
    public enum WorkspaceMode
    {
        NotFound,
        FullVersionRoot,
        SaveOnly,
        XaeroOnly
    }

    public sealed class WorkspaceContext
    {
        public string InputPath { get; set; }
        public string VersionRoot { get; set; }
        public string SavesRoot { get; set; }
        public string StandaloneSavePath { get; set; }
        public string XaeroRoot { get; set; }
        public XaeroLayout Layout { get; set; }
        public string XaeroNotice { get; set; }
        public string LayoutLabel { get { return Layout == null ? (HasXaero ? "统一目录" : "无地图") : Layout.Label; } }
        public string UserCachePath { get; set; }
        public string UsernameCachePath { get; set; }
        public string ServersDatPath { get; set; }
        public string InitialSelectedSave { get; set; }
        public WorkspaceMode Mode { get; set; }

        public bool HasSaves
        {
            get
            {
                return (!string.IsNullOrEmpty(SavesRoot) && Directory.Exists(SavesRoot)) ||
                    (!string.IsNullOrEmpty(StandaloneSavePath) && Directory.Exists(StandaloneSavePath));
            }
        }

        public bool HasXaero
        {
            get
            {
                return !string.IsNullOrEmpty(XaeroRoot) && Directory.Exists(XaeroRoot);
            }
        }

        public string DisplayRoot
        {
            get
            {
                if (!string.IsNullOrEmpty(VersionRoot)) return VersionRoot;
                if (!string.IsNullOrEmpty(StandaloneSavePath)) return StandaloneSavePath;
                if (!string.IsNullOrEmpty(XaeroRoot)) return XaeroRoot;
                return InputPath ?? string.Empty;
            }
        }

        public string ModeLabel
        {
            get
            {
                switch (Mode)
                {
                    case WorkspaceMode.FullVersionRoot: return "版本根目录";
                    case WorkspaceMode.SaveOnly: return "仅存档目录";
                    case WorkspaceMode.XaeroOnly: return "仅 Xaero 目录";
                    default: return "未定位";
                }
            }
        }
    }

    public static class WorkspaceLocator
    {
        public static WorkspaceContext Resolve(string startDir)
        {
            WorkspaceContext ctx = new WorkspaceContext();
            ctx.Mode = WorkspaceMode.NotFound;
            if (string.IsNullOrWhiteSpace(startDir))
            {
                return ctx;
            }

            string normalized = TrimDir(Path.GetFullPath(startDir.Trim()));
            ctx.InputPath = normalized;
            if (File.Exists(normalized) && string.Equals(Path.GetFileName(normalized), "xaerowaypoints.txt", StringComparison.OrdinalIgnoreCase))
                normalized = GetParentDir(normalized);
            string container = GetParentDir(normalized);
            string parentName = Path.GetFileName(container);
            if (string.Equals(parentName, "config", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Path.GetFileName(normalized), "xaero", StringComparison.OrdinalIgnoreCase))
                normalized = GetParentDir(container);
            else if ((string.Equals(parentName, "mods", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(parentName, "config", StringComparison.OrdinalIgnoreCase)) &&
                string.Equals(Path.GetFileName(normalized), "XaeroWorldMap", StringComparison.OrdinalIgnoreCase))
                normalized = GetParentDir(container);
            else if ((string.Equals(Path.GetFileName(normalized), "mods", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(Path.GetFileName(normalized), "config", StringComparison.OrdinalIgnoreCase)) &&
                     container != null && XaeroLayout.Ancient(container))
                normalized = container;
            if (!Directory.Exists(normalized))
            {
                return ctx;
            }

            // Resolve a dropped role folder to its exact parent save, never a sibling.
            string leaf = Path.GetFileName(normalized);
            string owner = GetParentDir(normalized);
            if (string.Equals(leaf, "data", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Path.GetFileName(owner), "players", StringComparison.OrdinalIgnoreCase))
            {
                owner = GetParentDir(owner);
                leaf = "players";
            }
            if ((string.Equals(leaf, "players", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(leaf, "playerdata", StringComparison.OrdinalIgnoreCase)) &&
                !File.Exists(Path.Combine(normalized, "level.dat")) && !LooksLikeVersionRoot(normalized))
            {
                if (string.IsNullOrEmpty(owner) || !BackupPaths.Safe(normalized) ||
                    !File.Exists(Path.Combine(owner, "level.dat"))) return ctx;
                normalized = owner;
            }

            // 1. 本身是版本根目录
            if (LooksLikeVersionRoot(normalized))
            {
                return BuildFromVersionRoot(normalized, null, ctx);
            }

            // 2. 本身是单个世界存档（包含 level.dat 或 playerdata）
            if (LooksLikeWorldSave(normalized))
            {
                string saveName = Path.GetFileName(normalized);
                string parent = GetParentDir(normalized);
                if (!string.IsNullOrEmpty(parent) &&
                    string.Equals(Path.GetFileName(parent), "saves", StringComparison.OrdinalIgnoreCase))
                {
                    string grandParent = GetParentDir(parent);
                    if (!string.IsNullOrEmpty(grandParent) && Directory.Exists(grandParent))
                    {
                        return BuildFromVersionRoot(grandParent, saveName, ctx);
                    }
                }
                ctx.Mode = WorkspaceMode.SaveOnly;
                ctx.StandaloneSavePath = normalized;
                ctx.InitialSelectedSave = saveName;
                return ctx;
            }

            // 3. 本身是 saves 目录
            if (string.Equals(Path.GetFileName(normalized), "saves", StringComparison.OrdinalIgnoreCase))
            {
                string parent = GetParentDir(normalized);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                {
                    return BuildFromVersionRoot(parent, null, ctx);
                }
            }

            // 4. 本身是 xaero 目录（包含 world-map 或 minimap）
            if (LooksLikeXaeroRoot(normalized))
            {
                string parent = GetParentDir(normalized);
                if (!string.IsNullOrEmpty(parent) && LooksLikeVersionRoot(parent))
                {
                    return BuildFromVersionRoot(parent, null, ctx);
                }
                ctx.Mode = WorkspaceMode.XaeroOnly;
                ctx.XaeroRoot = normalized;
                ctx.Layout = new XaeroLayout(normalized, XaeroLayoutKind.UnifiedModern);
                return ctx;
            }

            // 5. 向上回溯 1-2 级查找版本根目录
            string ancestor = normalized;
            for (int depth = 1; depth <= 2; depth++)
            {
                ancestor = GetParentDir(ancestor);
                if (string.IsNullOrEmpty(ancestor))
                {
                    break;
                }
                if (LooksLikeVersionRoot(ancestor))
                {
                    return BuildFromVersionRoot(ancestor, null, ctx);
                }
            }

            return ctx;
        }

        public static List<string> DiscoverLauncherVersionRoots(string baseDir)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> results = new List<string>();
            List<string> rootsToScan = new List<string>();

            if (!string.IsNullOrWhiteSpace(baseDir))
            {
                try
                {
                    string cur = TrimDir(Path.GetFullPath(baseDir));
                    for (int i = 0; i <= 2 && !string.IsNullOrEmpty(cur); i++)
                    {
                        rootsToScan.Add(cur);
                        cur = GetParentDir(cur);
                    }
                }
                catch (Exception)
                {
                }
            }

            // 常见默认 .minecraft 位置
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appData))
            {
                rootsToScan.Add(Path.Combine(appData, ".minecraft"));
            }

            foreach (string scanRoot in rootsToScan)
            {
                if (!Directory.Exists(scanRoot))
                {
                    continue;
                }
                AddIfVersionRoot(scanRoot, seen, results);
                ScanVersionsContainer(Path.Combine(scanRoot, "versions"), seen, results);
                ScanVersionsContainer(Path.Combine(scanRoot, ".minecraft", "versions"), seen, results);

                // 扫描同级子目录中是否存在包含 saves/xaero 的版本文件夹（如 .minecraft\versions\<整合包名>\）
                try
                {
                    foreach (string sub in Directory.GetDirectories(scanRoot))
                    {
                        string name = Path.GetFileName(sub);
                        if (string.Equals(name, "versions", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(name, "saves", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(name, "xaero", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(name, "mods", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(name, "PCL", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        AddIfVersionRoot(sub, seen, results);
                        ScanVersionsContainer(Path.Combine(sub, "versions"), seen, results);
                    }
                }
                catch (Exception)
                {
                }
            }

            results.Sort(StringComparer.CurrentCultureIgnoreCase);
            return results;
        }

        public static bool IsMinecraftJavaRunning()
        {
            try
            {
                Process[] procs = Process.GetProcessesByName("javaw");
                return procs != null && procs.Length > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static WorkspaceContext BuildFromVersionRoot(
            string versionRoot,
            string initialSave,
            WorkspaceContext ctx)
        {
            ctx.Mode = WorkspaceMode.FullVersionRoot;
            ctx.VersionRoot = versionRoot;
            ctx.InitialSelectedSave = initialSave;

            string saves = Path.Combine(versionRoot, "saves");
            if (Directory.Exists(saves))
            {
                ctx.SavesRoot = saves;
            }

            ctx.Layout = XaeroLayout.Detect(versionRoot);
            if (ctx.Layout != null) ctx.XaeroRoot = ctx.Layout.Root;
            if (XaeroLayout.Ancient(versionRoot))
                ctx.XaeroNotice = "发现极老版 Xaero 数据（仅只读提示），请先在游戏内升级或手动整理。";

            string uc = Path.Combine(versionRoot, "usercache.json");
            if (File.Exists(uc))
            {
                ctx.UserCachePath = uc;
            }

            string unc = Path.Combine(versionRoot, "usernamecache.json");
            if (File.Exists(unc))
            {
                ctx.UsernameCachePath = unc;
            }

            string sd = Path.Combine(versionRoot, "servers.dat");
            if (File.Exists(sd))
            {
                ctx.ServersDatPath = sd;
            }

            return ctx;
        }

        private static void ScanVersionsContainer(
            string versionsDir,
            HashSet<string> seen,
            List<string> results)
        {
            if (!Directory.Exists(versionsDir))
            {
                return;
            }
            try
            {
                foreach (string dir in Directory.GetDirectories(versionsDir))
                {
                    AddIfVersionRoot(dir, seen, results);
                }
            }
            catch (Exception)
            {
            }
        }

        private static void AddIfVersionRoot(
            string dir,
            HashSet<string> seen,
            List<string> results)
        {
            try
            {
                string full = TrimDir(Path.GetFullPath(dir));
                if (!seen.Contains(full) && LooksLikeVersionRoot(full))
                {
                    seen.Add(full);
                    results.Add(full);
                }
            }
            catch (Exception)
            {
            }
        }

        private static bool LooksLikeVersionRoot(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return false;
            }
            if (string.Equals(Path.GetFileName(dir), "mods", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetFileName(dir), "config", StringComparison.OrdinalIgnoreCase)) return false;
            string saves = Path.Combine(dir, "saves");
            string xaero = Path.Combine(dir, "xaero");
            if (Directory.Exists(saves) || Directory.Exists(xaero) || XaeroLayout.HasSplit(dir) || XaeroLayout.Ancient(dir))
            {
                return true;
            }
            return File.Exists(Path.Combine(dir, "usercache.json")) ||
                File.Exists(Path.Combine(dir, "usernamecache.json")) ||
                File.Exists(Path.Combine(dir, "servers.dat"));
        }

        private static bool LooksLikeWorldSave(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return false;
            }
            return File.Exists(Path.Combine(dir, "level.dat")) ||
                Directory.Exists(Path.Combine(dir, "playerdata"));
        }

        private static bool LooksLikeXaeroRoot(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return false;
            }
            return Directory.Exists(Path.Combine(dir, "world-map")) ||
                Directory.Exists(Path.Combine(dir, "minimap"));
        }

        private static string GetParentDir(string path)
        {
            try
            {
                DirectoryInfo info = Directory.GetParent(TrimDir(path));
                return info == null ? null : TrimDir(info.FullName);
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static string TrimDir(string dir)
        {
            if (string.IsNullOrEmpty(dir))
            {
                return string.Empty;
            }
            if (dir.Length > 3 && (dir.EndsWith("\\") || dir.EndsWith("/")))
            {
                return dir.TrimEnd('\\', '/');
            }
            return dir;
        }
    }
}
