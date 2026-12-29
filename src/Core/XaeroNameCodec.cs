using System;
using System.IO;
using System.Text.RegularExpressions;

namespace MCHostSwitcher.Core
{
    public static class XaeroNameCodec
    {
        private static bool Reserved(string s)
        {
            return s.StartsWith("Multiplayer_", StringComparison.Ordinal) || s.StartsWith("Realms_", StringComparison.Ordinal);
        }

        public static string EncodeWorldFolderName(string name)
        {
            string s = (name ?? "").Replace("_", "^us^");
            if (Reserved(s)) s = "^e^" + s;
            return s.Replace("[", "%lb%").Replace("]", "%rb%");
        }

        // Bytecode-verified against MinimapWorldContainerUtil.convertWorldFolderToContainerNode
        // and WaypointsManager.getMainContainer (1.16.5-26.4.1): Minimap uses %us% instead of ^us^.
        public static string EncodeMinimapWorldName(string name)
        {
            return (name ?? "").Replace("_", "%us%").Replace("/", "%fs%").Replace("\\", "%bs%")
                .Replace("[", "%lb%").Replace("]", "%rb%");
        }

        public static string EncodeMinimapMultiplayerName(string serverSuffix)
        {
            return "Multiplayer_" + (serverSuffix ?? "").Replace("_", "%us%").Replace("/", "%fs%").Replace("\\", "%bs%");
        }

        public static string ResolveMinimapSourceName(string minimapRoot, string worldMapSaveName, ConversionDirection direction)
        {
            if (string.IsNullOrEmpty(worldMapSaveName)) return string.Empty;
            string canonical = worldMapSaveName;
            if (direction == ConversionDirection.HostToGuest || !Reserved(worldMapSaveName))
            {
                canonical = EncodeMinimapWorldName(DecodeWorldFolderName(worldMapSaveName));
            }
            else if (worldMapSaveName.StartsWith("Multiplayer_", StringComparison.Ordinal))
            {
                canonical = EncodeMinimapMultiplayerName(worldMapSaveName.Substring("Multiplayer_".Length));
            }
            if (!string.IsNullOrEmpty(minimapRoot))
            {
                if (BackupPaths.Name(canonical) && Directory.Exists(Path.Combine(minimapRoot, canonical)))
                    return canonical;
                if (BackupPaths.Name(worldMapSaveName) && Directory.Exists(Path.Combine(minimapRoot, worldMapSaveName)))
                    return worldMapSaveName;
            }
            return canonical;
        }

        public static string DecodeWorldFolderName(string name)
        {
            string s = (name ?? "").Replace("%rb%", "]").Replace("%lb%", "[");
            if (s.StartsWith("^e^", StringComparison.Ordinal) && Reserved(s.Substring(3))) s = s.Substring(3);
            return s.Replace("^us^", "_");
        }

        internal static string FindSave(string saves, string name)
        {
            if (string.IsNullOrEmpty(saves) || !BackupPaths.Name(name)) return null;
            string literal = Path.Combine(saves, name);
            if (Directory.Exists(literal)) return literal;
            string decoded = DecodeWorldFolderName(name);
            return BackupPaths.Name(decoded) ? Path.Combine(saves, decoded) : null;
        }

        public static bool ValidId(string id)
        {
            return !string.IsNullOrEmpty(id) && Regex.IsMatch(id, @"\A[a-zA-Z,$0-9-]+\z");
        }
    }
}
