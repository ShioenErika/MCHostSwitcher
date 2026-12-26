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
        readonly string source, target;
        readonly bool mini, copy;

        public MapBackup(string folder, ConversionOptions o, ValidationResult v)
        {
            root = Path.GetFullPath(o.XaeroRoot).TrimEnd('\\');
            dir = folder;
            manifest = Path.Combine(dir, "backup_manifest.txt");
            journal = Path.Combine(dir, "moves.log");
            source = o.SaveName;
            target = v.TargetSaveName;
            mini = o.IncludeMinimapWaypoints && Directory.Exists(Path.Combine(root,"minimap",source));
            copy = o.OutputMode == ConversionOutputMode.CopyPreserveSource;
            fields.Add("Schema=2");
            fields.Add("Type=Xaero" + o.Direction);
            fields.Add("SourceSave=" + source);
            fields.Add("TargetSave=" + target);
            fields.Add("Timestamp=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff",System.Globalization.CultureInfo.InvariantCulture));
            fields.Add("HasMinimap=" + (mini ? "1" : "0"));
            fields.Add("OutputMode=" + (copy ? "Copy" : "InPlace"));
            fields.Add("WorldId=" + v.EffectiveWorldId);
            fields.Add("SourceWorldId=" + v.DetectedWorldId);
            fields.Add("TargetWorldId=" + v.EffectiveWorldId);
            fields.Add("WorldIdChanged=" + (v.DetectedWorldId != v.EffectiveWorldId ? "1" : "0"));
            fields.Add("Before=" + State(root, source, mini));
            fields.Add("Previous=" + State(root, target, mini));
            File.WriteAllText(journal, "");
            Status("Committing");
        }

        internal static string State(string root, string save, bool mini)
        {
            return BackupPaths.Tree(Path.Combine(root,"world-map",save)) + (mini ? ":" + BackupPaths.Tree(Path.Combine(root,"minimap",save)) : "");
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

        static string BackupDigest(string folder)
        {
            return BackupPaths.Digest(Path.Combine(folder,"moves.log")) + ":" +
                string.Join(":",new[]{"world-map","minimap","replaced-target","undo"}.Select(n=>BackupPaths.Tree(Path.Combine(folder,n))));
        }

        internal void Complete()
        {
            string after = State(root,target,mini);
            if (after.Contains("-") || State(Path.Combine(dir,"replaced-target"),target,mini) != fields.First(l=>l.StartsWith("Previous=")).Substring(9))
                throw new IOException("目标或被替换的地图未完整写入。");
            fields.Add("After="+after);
            fields.Add("BackupHash="+BackupDigest(dir));
            fields.Add("Seal="+NbtReader.Sha256Hex(Encoding.UTF8.GetBytes(string.Join("\n",fields))));
            Status("Complete");
        }

        static string Resolve(BackupRecord r, string rel)
        {
            string root = r.Workspace.XaeroRoot.TrimEnd('\\');
            string[] parts = rel.Split('\\');
            if (parts.Length < 2 || parts.Any(n=>!BackupPaths.Name(n))) throw new IOException("清单包含无效路径。");
            string full = Path.Combine(root,rel);
            bool map = (parts[0]=="world-map" || parts[0]=="minimap") &&
                (parts[1]==r.GetFirst("SourceSave") || parts[1]==r.GetFirst("TargetSave"));
            if ((!map && !full.StartsWith(r.BackupDir+"\\",StringComparison.OrdinalIgnoreCase)) || !BackupPaths.Safe(full))
                throw new IOException("清单路径与当前地图不匹配。");
            return full;
        }

        public static string Check(BackupRecord r)
        {
            string root = r.Workspace.XaeroRoot;
            string src = r.GetFirst("SourceSave"), dst = r.GetFirst("TargetSave");
            bool mini = r.GetFirst("HasMinimap")=="1";
            if (string.IsNullOrEmpty(root) || !BackupPaths.Name(src) || !BackupPaths.Name(dst) ||
                !string.Equals(Path.GetDirectoryName(r.BackupDir),Path.Combine(root,".xaero-converter-backups"),StringComparison.OrdinalIgnoreCase))
                throw new IOException("当前目录与备份不符。");
            string[] lines = File.ReadAllLines(r.ManifestPath);
            if (lines.Length < 3 || lines.Last()!="Status=Complete" ||
                lines[lines.Length-2]!="Seal="+NbtReader.Sha256Hex(Encoding.UTF8.GetBytes(string.Join("\n",lines.Take(lines.Length-2)))))
                throw new IOException("备份清单损坏。");
            if (BackupDigest(r.BackupDir)!=r.GetFirst("BackupHash")) throw new IOException("备份缺件或内容已变化，未移动现有地图。");
            if (State(root,dst,mini)!=r.GetFirst("After")) throw new IOException("目标地图已产生新数据或缺失，请先另存当前地图，停止自动还原。");
            if (r.GetFirst("OutputMode")!="Copy" && (Directory.Exists(Path.Combine(root,"world-map",src)) ||
                (mini && Directory.Exists(Path.Combine(root,"minimap",src))))) throw new IOException("原 world-map / minimap 位置已被占用。");
            return "地图目录：" + root + "\n" + dst + (r.GetFirst("OutputMode")=="Copy" ? " 将移入备份，恢复原目标状态" : " → " + src + "，并恢复原目标状态");
        }

        public static RestoreResult Restore(BackupRecord r)
        {
            string root=r.Workspace.XaeroRoot, src=r.GetFirst("SourceSave"), dst=r.GetFirst("TargetSave");
            bool mini=r.GetFirst("HasMinimap")=="1", copy=r.GetFirst("OutputMode")=="Copy";
            var tx=new FileTransaction();
            byte[] original=File.ReadAllBytes(r.ManifestPath);
            var prefix=Encoding.UTF8.GetString(original).Replace("Status=Complete\n","");
            BackupPaths.Atomic(r.ManifestPath,Encoding.UTF8.GetBytes(prefix+"Status=Restoring\n"));
            try
            {
                if (copy)
                {
                    foreach (string kind in mini ? new[]{"world-map","minimap"} : new[]{"world-map"})
                    {
                        string path=Path.Combine(root,kind,dst);
                        tx.MoveDirectory(path,Path.Combine(r.BackupDir,"_restored_copy_target",kind,dst));
                        string old=Path.Combine(r.BackupDir,"replaced-target",kind,dst);
                        if (Directory.Exists(old)) tx.MoveDirectory(old,path);
                    }
                }
                else
                {
                    foreach (var line in File.ReadAllLines(Path.Combine(r.BackupDir,"moves.log")).Reverse())
                    {
                        var parts=line.Split('|');
                        var a=Resolve(r,parts[1]);
                        var b=parts[2]=="" ? null : Resolve(r,parts[2]);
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
                if ((!copy && State(root,src,mini)!=r.GetFirst("Before")) || State(root,dst,mini)!=r.GetFirst("Previous"))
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
