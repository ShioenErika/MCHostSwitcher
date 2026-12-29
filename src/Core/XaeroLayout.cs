using System;
using System.IO;

namespace MCHostSwitcher.Core
{
    public enum XaeroLayoutKind { UnifiedModern, LegacySplit, MixedConflict }

    // Root is the common journal anchor: xaero/ for modern, the game directory for split.
    public sealed class XaeroLayout
    {
        public XaeroLayoutKind Kind { get; private set; }
        public string Root { get; private set; }
        public string GameRoot { get; private set; }
        public bool Split { get { return Kind == XaeroLayoutKind.LegacySplit; } }
        public string MapKey { get { return Split ? "XaeroWorldMap" : "world-map"; } }
        public string MiniKey { get { return Split ? "XaeroWaypoints" : "minimap"; } }
        public string WorldMapRoot { get { return Path.Combine(Root, MapKey); } }
        public string MinimapRoot { get { return Path.Combine(Root, MiniKey); } }
        public string BackupRoot { get { return Path.Combine(Root, ".xaero-converter-backups"); } }
        public string Label { get { return Kind == XaeroLayoutKind.MixedConflict ? "混合冲突" : Split ? "经典双根" : "统一目录"; } }

        internal XaeroLayout(string root, XaeroLayoutKind kind)
        {
            Root = WorkspaceLocator.TrimDir(Path.GetFullPath(root));
            Kind = kind;
            GameRoot = kind == XaeroLayoutKind.UnifiedModern ? Path.GetDirectoryName(Root) : Root;
        }

        internal static bool HasSplit(string game)
        {
            return Directory.Exists(Path.Combine(game, "XaeroWorldMap")) ||
                Directory.Exists(Path.Combine(game, "XaeroWaypoints"));
        }

        internal static bool Ancient(string game)
        {
            return File.Exists(Path.Combine(game, "config", "xaerowaypoints.txt")) ||
                Directory.Exists(Path.Combine(game, "mods", "XaeroWorldMap")) ||
                Directory.Exists(Path.Combine(game, "config", "XaeroWorldMap"));
        }

        // Ignore empty shells and incomplete writes. Never follow links while probing.
        private static bool Active(string path)
        {
            if (!Directory.Exists(path)) return false;
            if (!BackupPaths.Safe(path)) return true;
            foreach (var item in new DirectoryInfo(path).EnumerateFileSystemInfos())
            {
                if ((item.Attributes & FileAttributes.ReparsePoint) != 0) return true;
                if (item is DirectoryInfo)
                {
                    if (Active(item.FullName)) return true;
                }
                else if (!item.Name.EndsWith(".temp", StringComparison.OrdinalIgnoreCase) && item.Name != ".lock")
                    return true;
            }
            return false;
        }

        public static XaeroLayout Detect(string game)
        {
            var modern = new XaeroLayout(Path.Combine(game, "xaero"), XaeroLayoutKind.UnifiedModern);
            if (!HasSplit(game)) return Directory.Exists(modern.Root) ? modern : null;
            var legacy = new XaeroLayout(game, XaeroLayoutKind.LegacySplit);
            if (!Active(modern.WorldMapRoot) && !Active(modern.MinimapRoot)) return legacy;
            if (!Active(legacy.WorldMapRoot) && !Active(legacy.MinimapRoot)) return modern;
            return new XaeroLayout(game, XaeroLayoutKind.MixedConflict);
        }

        public static XaeroLayout Resolve(string root, XaeroLayoutKind? choice)
        {
            if (string.IsNullOrWhiteSpace(root)) return null;
            root = WorkspaceLocator.TrimDir(Path.GetFullPath(root));
            string leaf = Path.GetFileName(root);
            XaeroLayout found;
            if (string.Equals(leaf, "mods", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(leaf, "config", StringComparison.OrdinalIgnoreCase)) return null;
            if (HasSplit(root)) found = Detect(root);
            else if (string.Equals(leaf, "xaero", StringComparison.OrdinalIgnoreCase))
                found = Detect(Path.GetDirectoryName(root));
            else if (Directory.Exists(Path.Combine(root, "xaero")))
                found = Detect(root);
            else
                found = new XaeroLayout(root, XaeroLayoutKind.UnifiedModern);
            if (found == null || !choice.HasValue || choice == found.Kind) return found;
            if (found.Kind != XaeroLayoutKind.MixedConflict ||
                (choice != XaeroLayoutKind.UnifiedModern && choice != XaeroLayoutKind.LegacySplit))
                throw new IOException("布局已变化，请重新选择地图目录。");
            return new XaeroLayout(choice == XaeroLayoutKind.LegacySplit ? found.GameRoot :
                Path.Combine(found.GameRoot, "xaero"), choice.Value);
        }
    }
}
