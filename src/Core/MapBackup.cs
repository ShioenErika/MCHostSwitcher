using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace MCHostSwitcher.Core
{
    internal static class BackupPaths
    {
        public static bool Safe(string p)
        {
            try
            {
                for (string s = Path.GetFullPath(p); s != null; s = Path.GetDirectoryName(s))
                {
                    try { if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) != 0) return false; }
                    catch (FileNotFoundException) {}
                    catch (DirectoryNotFoundException) {}
                }
                return true;
            }
            catch { return false; }
        }

        public static bool Name(string n)
        {
            return !string.IsNullOrWhiteSpace(n) && n == n.Trim() && !n.EndsWith(".") &&
                n.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }

        public static void CheckTree(string path)
        {
            if (!Safe(path)) throw new IOException("目录含链接或不可访问：" + path);
            if (Directory.Exists(path)) CheckChildren(path);
        }

        private static void CheckChildren(string dir)
        {
            foreach (var item in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            {
                if ((item.Attributes & FileAttributes.ReparsePoint) != 0 || !Name(item.Name))
                    throw new IOException("无法安全处理路径：" + item.FullName);
                if (item is DirectoryInfo) CheckChildren(item.FullName);
            }
        }

        internal static string Digest(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(stream));
        }

        // Include empty layers. A missing directory differs from an empty one.
        internal static string Tree(string dir)
        {
            if (!Directory.Exists(dir)) return "-";
            CheckTree(dir);
            var lines = new StringBuilder();
            foreach (string p in Directory.GetFileSystemEntries(dir, "*", SearchOption.AllDirectories).OrderBy(s => s, StringComparer.Ordinal))
                lines.Append(p.Substring(dir.Length)).Append('|').Append(File.Exists(p) ? Digest(p) : "dir").Append('\n');
            return NbtReader.Sha256Hex(Encoding.UTF8.GetBytes(lines.ToString()));
        }

        internal static void Atomic(string file, byte[] data)
        {
            var tmp = file + "." + Guid.NewGuid().ToString("N").Substring(0,8);
            try
            {
                using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { fs.Write(data, 0, data.Length); fs.Flush(true); }
                if (File.Exists(file)) File.Replace(tmp, file, null);
                else File.Move(tmp, file);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }

    // Journal records paths relative to the selected xaero root. The manifest is the commit marker.
    internal sealed class MapBackup
    {
        readonly string root, dir, manifest, journal;
        readonly List<string> fields = new List<string>();
        readonly string source, target, sourceMini, targetMini;
        readonly bool mini, copy;
        readonly XaeroLayout layout;

        public MapBackup(string folder, ConversionOptions o, ValidationResult v)
        {
            layout = v.Layout;
            root = layout.Root;
            dir = folder;
            manifest = Path.Combine(dir, "backup_manifest.txt");
            journal = Path.Combine(dir, "moves.log");
            source = o.SaveName;
            target = v.TargetSaveName;
            sourceMini = string.IsNullOrEmpty(v.SourceMinimapSaveName) ? source : v.SourceMinimapSaveName;
            targetMini = string.IsNullOrEmpty(v.TargetMinimapSaveName) ? target : v.TargetMinimapSaveName;
            mini = o.IncludeMinimapWaypoints && Directory.Exists(Path.Combine(layout.MinimapRoot,sourceMini));
            copy = o.OutputMode == ConversionOutputMode.CopyPreserveSource;
            fields.Add("Schema=2");
            fields.Add("Layout=" + layout.Kind);
            fields.Add("Type=Xaero" + o.Direction);
            fields.Add("SourceSave=" + source);
            fields.Add("TargetSave=" + target);
            if (mini && !string.Equals(sourceMini, source, StringComparison.Ordinal))
                fields.Add("SourceMinimapSave=" + sourceMini);
            if (mini && !string.Equals(targetMini, target, StringComparison.Ordinal))
                fields.Add("TargetMinimapSave=" + targetMini);
            fields.Add("Timestamp=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff",System.Globalization.CultureInfo.InvariantCulture));
            fields.Add("HasMinimap=" + (mini ? "1" : "0"));
            fields.Add("OutputMode=" + (copy ? "Copy" : "InPlace"));
            fields.Add("WorldId=" + v.EffectiveWorldId);
            fields.Add("SourceWorldId=" + v.DetectedWorldId);
            fields.Add("TargetWorldId=" + v.EffectiveWorldId);
            fields.Add("WorldIdChanged=" + (v.DetectedWorldId != v.EffectiveWorldId ? "1" : "0"));
            fields.Add("Before=" + State(layout, source, sourceMini, mini));
            fields.Add("Previous=" + State(layout, target, targetMini, mini));
            File.WriteAllText(journal, "");
            Status("Committing");
        }

        internal static string State(XaeroLayout layout, string wmSave, string mmSave, bool mini)
        {
            return BackupPaths.Tree(Path.Combine(layout.WorldMapRoot,wmSave)) + (mini ? ":" + BackupPaths.Tree(Path.Combine(layout.MinimapRoot,mmSave)) : "");
        }

        internal void Status(string state)
        {
            BackupPaths.Atomic(manifest, Encoding.UTF8.GetBytes(string.Join("\n", fields) + "\nStatus=" + state + "\n"));
        }

        string Relative(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            string path = Path.GetFullPath(p);
            if (!path.StartsWith(root + "\\",StringComparison.OrdinalIgnoreCase)) throw new IOException("操作路径不在当前地图目录。");
            return path.Substring(root.Length+1);
        }

        internal void Record(string op, string a, string b)
        {
            string line = op + "|" + Relative(a) + "|" + Relative(b) + "\n";
            using (var f = new FileStream(journal,FileMode.Append,FileAccess.Write,FileShare.Read))
            { var bytes = Encoding.UTF8.GetBytes(line); f.Write(bytes,0,bytes.Length); f.Flush(true); }
        }

        static string BackupDigest(string folder, XaeroLayout layout)
        {
            return BackupPaths.Digest(Path.Combine(folder,"moves.log")) + ":" +
                string.Join(":",new[]{layout.MapKey,layout.MiniKey,"replaced-target","undo"}.Select(n=>BackupPaths.Tree(Path.Combine(folder,n))));
        }

        internal void Complete()
        {
            string after = State(layout,target,targetMini,mini);
            if (after.Contains("-") || State(new XaeroLayout(Path.Combine(dir,"replaced-target"),layout.Kind),target,targetMini,mini) != fields.First(l=>l.StartsWith("Previous=")).Substring(9))
                throw new IOException("目标或被替换的地图未完整写入。");
            fields.Add("After="+after);
            fields.Add("BackupHash="+BackupDigest(dir,layout));
            fields.Add("Seal="+NbtReader.Sha256Hex(Encoding.UTF8.GetBytes(string.Join("\n",fields))));
            Status("Complete");
        }

        static string MiniName(BackupRecord r, string key, string fallback)
        {
            string val = r.GetFirst(key);
            return string.IsNullOrEmpty(val) ? fallback : val;
        }

        static XaeroLayout RecordLayout(BackupRecord r)
        {
            string value = r.GetFirst("Layout");
            bool split = value == "LegacySplit";
            if (!split && !string.IsNullOrEmpty(value) && value != "UnifiedModern" && value != "Unified")
                throw new IOException("备份布局无效。");
            string root = r.Workspace.XaeroRoot;
            if (!string.IsNullOrEmpty(r.Workspace.VersionRoot) && r.Workspace.Layout != null)
                root = split ? r.Workspace.VersionRoot : Path.Combine(r.Workspace.VersionRoot, "xaero");
            if (string.IsNullOrEmpty(root)) throw new IOException("未选择地图目录。");
            return new XaeroLayout(root, split ? XaeroLayoutKind.LegacySplit : XaeroLayoutKind.UnifiedModern);
        }

        static string Resolve(BackupRecord r, XaeroLayout layout, string rel)
        {
            string root = layout.Root;
            string[] parts = rel.Split('\\');
            if (parts.Length < 2 || parts.Any(n=>!BackupPaths.Name(n))) throw new IOException("清单包含无效路径。");
            string full = Path.Combine(root,rel);
            string src = r.GetFirst("SourceSave"), dst = r.GetFirst("TargetSave");
            string srcMini = MiniName(r, "SourceMinimapSave", src), dstMini = MiniName(r, "TargetMinimapSave", dst);
            bool map = (parts[0]==layout.MapKey && (parts[1]==src || parts[1]==dst)) ||
                (parts[0]==layout.MiniKey && (parts[1]==srcMini || parts[1]==dstMini));
            if ((!map && !full.StartsWith(r.BackupDir+"\\",StringComparison.OrdinalIgnoreCase)) || !BackupPaths.Safe(full))
                throw new IOException("清单路径与当前地图不匹配。");
            return full;
        }

        public static string Check(BackupRecord r)
        {
            var layout = RecordLayout(r);
            string root = layout.Root;
            string src = r.GetFirst("SourceSave"), dst = r.GetFirst("TargetSave");
            string srcMini = MiniName(r, "SourceMinimapSave", src), dstMini = MiniName(r, "TargetMinimapSave", dst);
            bool mini = r.GetFirst("HasMinimap")=="1";
            if (string.IsNullOrEmpty(root) || !BackupPaths.Name(src) || !BackupPaths.Name(dst) ||
                !BackupPaths.Name(srcMini) || !BackupPaths.Name(dstMini) ||
                !string.Equals(Path.GetDirectoryName(r.BackupDir),layout.BackupRoot,StringComparison.OrdinalIgnoreCase))
                throw new IOException("当前目录与备份不符。");
            string[] lines = File.ReadAllLines(r.ManifestPath);
            if (lines.Length < 3 || lines.Last()!="Status=Complete" ||
                lines[lines.Length-2]!="Seal="+NbtReader.Sha256Hex(Encoding.UTF8.GetBytes(string.Join("\n",lines.Take(lines.Length-2)))))
                throw new IOException("备份清单损坏。");
            if (BackupDigest(r.BackupDir,layout)!=r.GetFirst("BackupHash")) throw new IOException("备份缺件或内容已变化，未移动现有地图。");
            if (State(layout,dst,dstMini,mini)!=r.GetFirst("After")) throw new IOException("目标地图已产生新数据或缺失，请先另存当前地图，停止自动还原。");
            if (r.GetFirst("OutputMode")!="Copy" && (Directory.Exists(Path.Combine(layout.WorldMapRoot,src)) ||
                (mini && Directory.Exists(Path.Combine(layout.MinimapRoot,srcMini))))) throw new IOException("原 world-map / minimap 位置已被占用。");
            return layout.Label + "地图目录：" + root + "\n" + dst + (r.GetFirst("OutputMode")=="Copy" ? " 将移入备份，恢复原目标状态" : " → " + src + "，并恢复原目标状态");
        }

        public static RestoreResult Restore(BackupRecord r)
        {
            var layout = RecordLayout(r);
            string root=layout.Root, src=r.GetFirst("SourceSave"), dst=r.GetFirst("TargetSave");
            string srcMini = MiniName(r, "SourceMinimapSave", src), dstMini = MiniName(r, "TargetMinimapSave", dst);
            bool mini=r.GetFirst("HasMinimap")=="1", copy=r.GetFirst("OutputMode")=="Copy";
            var tx=new FileTransaction();
            byte[] original=File.ReadAllBytes(r.ManifestPath);
            var prefix=Encoding.UTF8.GetString(original).Replace("Status=Complete\n","");
            BackupPaths.Atomic(r.ManifestPath,Encoding.UTF8.GetBytes(prefix+"Status=Restoring\n"));
            try
            {
                if (copy)
                {
                    string path=Path.Combine(root,layout.MapKey,dst);
                    tx.MoveDirectory(path,Path.Combine(r.BackupDir,"_restored_copy_target",layout.MapKey,dst));
                    string old=Path.Combine(r.BackupDir,"replaced-target",layout.MapKey,dst);
                    if (Directory.Exists(old)) tx.MoveDirectory(old,path);
                    if (mini)
                    {
                        string mPath=Path.Combine(root,layout.MiniKey,dstMini);
                        tx.MoveDirectory(mPath,Path.Combine(r.BackupDir,"_restored_copy_target",layout.MiniKey,dstMini));
                        string mOld=Path.Combine(r.BackupDir,"replaced-target",layout.MiniKey,dstMini);
                        if (Directory.Exists(mOld)) tx.MoveDirectory(mOld,mPath);
                    }
                }
                else
                {
                    foreach (var line in File.ReadAllLines(Path.Combine(r.BackupDir,"moves.log")).Reverse())
                    {
                        var parts=line.Split('|');
                        var a=Resolve(r,layout,parts[1]);
                        var b=parts[2]=="" ? null : Resolve(r,layout,parts[2]);
                        switch(parts[0])
                        {
                            case "D": tx.MoveDirectory(b,a); break;
                            case "F": tx.MoveFile(b,a); break;
                            case "W": tx.WriteFile(a,File.ReadAllBytes(b)); break;
                            case "N": tx.MoveFile(a,Path.Combine(r.BackupDir,"generated",Guid.NewGuid().ToString("N"))); break;
                            case "E": tx.CreateDirectory(a); break;
                            case "C": tx.DeleteEmptyDirectory(a); break;
                            default: throw new IOException("无法识别的移动操作。");
                        }
                    }
                }
                if ((!copy && State(layout,src,srcMini,mini)!=r.GetFirst("Before")) || State(layout,dst,dstMini,mini)!=r.GetFirst("Previous"))
                    throw new IOException("还原后地图清单与原记录不符。");
                BackupPaths.Atomic(r.ManifestPath,Encoding.UTF8.GetBytes(prefix+"Status=Restored\nRestored=1\n"));
                r.IsRestored=true;
                return new RestoreResult { Success=true, Message="地图还原及内容校验完成。" };
            }
            catch
            {
                tx.Rollback();
                BackupPaths.Atomic(r.ManifestPath,original);
                throw;
            }
        }
    }
}
