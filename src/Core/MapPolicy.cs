using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace MCHostSwitcher.Core
{
    internal static class MapPolicy
    {
        static readonly Regex Region = new Regex(@"^-?[0-9]+_-?[0-9]+\.(zip|xaero)$",RegexOptions.IgnoreCase);
        static bool IsRegion(string file) { return Region.IsMatch(Path.GetFileName(file)); }
        static bool IsArchive(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext==".zip" || ext==".xaero";
        }

        internal static IEnumerable<string> Regions(string folder)
        {
            foreach(string f in Directory.GetFiles(folder,"*",SearchOption.AllDirectories))
            {
                if(!IsArchive(f)) continue;
                string[] parts=f.Substring(folder.Length+1).Split('\\');
                int layer;
                if(!IsRegion(f) || !(parts.Length==1 || (parts.Length==3 && parts[0]=="caves" && int.TryParse(parts[1],out layer))))
                    throw new IOException("无法判断区域文件归属，请核对："+f);
                yield return f;
            }
        }

        public static bool HasNative(string dimension,ValidationResult v,CancellationToken token)
        {
            string dir=Path.Combine(dimension,"cm$converted");
            if(!Directory.Exists(dir)) return false;
            int good=0, bad=0;
            foreach(string p in Regions(dir))
            {
                token.ThrowIfCancellationRequested();
                var vr=XaeroRegionVerifier.VerifyZip(p);
                if(!vr.IsValid || vr.LoadedTileCount==0)
                {
                    bad++;
                    v.Warnings.Add("无效原生区域："+p);
                }
                else good++;
            }
            if(bad!=0 && good!=0) v.Errors.Add("原生地图含部分损坏的区域，请先修复或重新转换："+dimension);
            if(good==0) v.Warnings.Add(Path.GetFileName(dimension)+" 原生目录没有可用区域，将尝试补图或跳过。");
            return good>0;
        }

        public static void Validate(ConversionOptions o,ValidationResult v,string src,string mm)
        {
            if(!BackupPaths.Name(v.TargetSaveName)) throw new IOException("目标名称无效。");
            string root=v.EffectiveOutputXaeroRoot;
            string dst=Path.Combine(root,"world-map",v.TargetSaveName);
            BackupPaths.CheckTree(dst);
            if(mm!=null) BackupPaths.CheckTree(Path.Combine(root,"minimap",v.TargetSaveName));
            if(!v.IsCustomExport)
            {
                if(!BackupPaths.Safe(Path.Combine(root,".xaero-converter-backups"))) throw new IOException("备份目录不可用。");
                var ctx=new WorkspaceContext{XaeroRoot=root};
                foreach(var r in new BackupRestoreService().ListRecentBackups(ctx))
                    if(r.Pending && new[]{o.SaveName,v.TargetSaveName}.Any(n=>new[]{r.GetFirst("SourceSave"),r.GetFirst("TargetSave")}.Contains(n,StringComparer.OrdinalIgnoreCase)))
                        throw new IOException("存在中断记录，请先检查："+r.BackupDir);
            }
            if(o.Direction==ConversionDirection.GuestToHost)
            {
                string save=Path.Combine(Path.GetDirectoryName(root),"saves",v.TargetSaveName);
                string actual;
                bool found=File.Exists(Path.Combine(save,"level.dat")) && Directory.Exists(Path.Combine(save,"region"));
                if(!found || (XaeroTemplateScanner.TryReadWorldIdFromSave(save,out actual) && actual!=v.DetectedWorldId))
                {
                    string msg="未核验目标世界或 ID 不匹配，请保留原图并核对："+save;
                    if(o.OutputMode==ConversionOutputMode.InPlaceMove) v.Errors.Add(msg);
                    else v.Warnings.Add(msg);
                }
                foreach(string dim in Directory.GetDirectories(src))
                    foreach(string mw in Directory.GetDirectories(dim,"mw$*")) Regions(mw).Count();
            }
            if(o.Direction==ConversionDirection.HostToGuest)
            {
                foreach(string dim in Directory.GetDirectories(src))
                {
                    string cm=Path.Combine(dim,"cm$converted");
                    if(Directory.Exists(cm))
                    {
                        foreach(string name in new[]{"cache","cache_1",".lock"})
                        {
                            string a=Path.Combine(dim,name);
                            string b=Path.Combine(cm,name);
                            if((Directory.Exists(a)||File.Exists(a)) && (Directory.Exists(b)||File.Exists(b)))
                            {
                                string msg=Path.GetFileName(dim)+" 的维度根目录与 cm$converted 同时存在 "+name+"，请先核对冲突。";
                                if(o.OutputMode==ConversionOutputMode.InPlaceMove) v.Errors.Add(msg);
                                else v.Warnings.Add(msg);
                            }
                        }
                    }
                    string caves=Path.Combine(dim,"caves");
                    if(Directory.Exists(caves)) foreach(var f in Directory.GetFiles(caves,"*",SearchOption.AllDirectories))
                    {
                        if(IsArchive(f))
                        {
                            int layer;
                            if(!IsRegion(f) || f.Substring(caves.Length+1).Split('\\').Length!=2 ||
                                !int.TryParse(Path.GetFileName(Path.GetDirectoryName(f)),out layer))
                                throw new IOException("无法识别洞穴区域："+f);
                        }
                        else if(File.Exists(Path.Combine(dim,"cm$converted",f.Substring(dim.Length+1))))
                            throw new IOException("缓存与原生目录有同名文件："+f);
                    }
                }
            }
            long size=BackupRestoreService.ComputeDirectorySizeBytes(src)+BackupRestoreService.ComputeDirectorySizeBytes(mm);
            long need=(o.OutputMode==ConversionOutputMode.CopyPreserveSource?size:0)+v.TotalOfflineMcaFiles*262144L;
            v.Details.Add("目标："+dst);
            v.Details.Add("额外空间估算："+BackupRestoreService.FormatByteSize(need)+"，补图与备份实际用量可能变化");
            string volume=Path.GetPathRoot(root);
            if(volume.Length==3 && new DriveInfo(volume).AvailableFreeSpace<need) v.Errors.Add("目标磁盘可用空间不足。");
            v.Fingerprint=Fingerprint(o,v,src,mm,dst);
            if(o.PreviewFingerprint!=null && o.PreviewFingerprint!=v.Fingerprint) v.Errors.Add("源数据或目标发生变化，请重新预览。");
        }

        static string Fingerprint(ConversionOptions o,ValidationResult v,params string[] dirs)
        {
            var b=new System.Text.StringBuilder();
            b.AppendLine(v.EffectiveWorldId).AppendLine(v.ResolvedWorldSaveDir);
            foreach(var d in dirs.Concat(new[]{o.IncludeMinimapWaypoints?Path.Combine(v.EffectiveOutputXaeroRoot,"minimap",v.TargetSaveName):null}))
            {
                b.AppendLine(d);
                if(!Directory.Exists(d)) continue;
                b.AppendLine("exists");
                foreach(var f in Directory.GetFiles(d,"*",SearchOption.AllDirectories).OrderBy(s=>s,StringComparer.Ordinal))
                {
                    var info=new FileInfo(f);
                    b.AppendLine(f).Append(info.Length).Append('|').AppendLine(info.LastWriteTimeUtc.Ticks.ToString());
                }
            }
            foreach(var plan in v.OfflineGeneratableDimensions)
                foreach(var r in plan.RegionFiles) b.AppendLine(r.FilePath).AppendLine(File.GetLastWriteTimeUtc(r.FilePath).Ticks.ToString());
            return NbtReader.Sha256Hex(System.Text.Encoding.UTF8.GetBytes(b.ToString()));
        }

        // Only cache files and the layer layout accompany a default world save.
        internal static void Caves(string src,string dst,FileTransaction tx,string archive,CancellationToken token,Action<string,string> tick)
        {
            if(!Directory.Exists(src)) return;
            if(tx==null) Directory.CreateDirectory(dst); else tx.CreateDirectory(dst);
            foreach(string f in Directory.GetFiles(src))
            {
                token.ThrowIfCancellationRequested();
                string name=Path.GetFileName(f);
                if(IsRegion(f))
                {
                    if(tx!=null) tx.MoveFile(f,Path.Combine(archive,name));
                    continue;
                }
                if(tx!=null) tx.MoveFile(f,Path.Combine(dst,name));
                else { File.Copy(f,Path.Combine(dst,name),false); tick("caves",name); }
            }
            foreach(string sub in Directory.GetDirectories(src))
            {
                string name=Path.GetFileName(sub);
                Caves(sub,Path.Combine(dst,name),tx,archive==null?null:Path.Combine(archive,name),token,tick);
            }
            if(tx!=null) tx.DeleteEmptyDirectory(src);
        }

        public static void CheckPackage(string path, string sourceXaeroRoot, bool includeMinimap)
        {
            BackupPaths.CheckTree(path);
            if(!includeMinimap)
            {
                if(Directory.Exists(Path.Combine(path,"minimap")) || Directory.Exists(Path.Combine(path,"xaero","minimap")))
                    throw new IOException("未勾选航点时分享目录不应包含 minimap 目录。");
            }
            string srcNorm = string.IsNullOrEmpty(sourceXaeroRoot) ? null : sourceXaeroRoot.TrimEnd('\\','/');
            string srcSlash = srcNorm == null ? null : srcNorm.Replace('\\','/');
            foreach(string f in Directory.GetFiles(path,"*",SearchOption.AllDirectories))
            {
                string name=Path.GetFileName(f);
                if(f==Path.Combine(path,"使用说明.txt")) continue;
                if(IsRegion(f) || name==".lock" || name.EndsWith(".xwmc") || name.EndsWith(".outdated")) continue;
                if(name!="dimension_config.txt" && name!="server_config.txt" && name!="config.txt" && !Regex.IsMatch(name,@"^mw\$-?[0-9]+_1\.txt$"))
                    throw new IOException("分享目录含未识别的文件："+name);
                string text = File.ReadAllText(f);
                if(Regex.IsMatch(text,@"(?<![a-zA-Z0-9_])[a-zA-Z]:\\|(?<=^|[\s""'=])[a-zA-Z]:/|\\\\[^\\\r\n]+\\") ||
                    (srcNorm!=null && (text.IndexOf(srcNorm,StringComparison.OrdinalIgnoreCase)>=0 ||
                        text.IndexOf(srcSlash,StringComparison.OrdinalIgnoreCase)>=0)))
                    throw new IOException("分享文件可能含本地路径："+name);
            }
        }
    }
}
