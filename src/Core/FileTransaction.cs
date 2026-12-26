using System;
using System.Collections.Generic;
using System.IO;

namespace MCHostSwitcher.Core
{
    internal sealed class FileTransaction
    {
        private readonly List<Action> undoActions = new List<Action>();

        internal MapBackup Journal;
        internal string BackupFolder;
        private void Log(string op, string src, string dst)
        {
            if (Journal!=null) Journal.Record(op,src,dst);
        }

        public void MoveDirectory(string source, string destination)
        {
            if (!Directory.Exists(source))
            {
                return;
            }
            if (Directory.Exists(destination))
            {
                throw new IOException("目标目录已存在：" + destination);
            }
            string destParent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(destParent) && !Directory.Exists(destParent))
            {
                CreateDirectory(destParent);
            }

            Log("D",source,destination);
            Directory.Move(source, destination);
            undoActions.Add(delegate
            {
                if (Directory.Exists(destination) && !Directory.Exists(source))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(source));
                    Directory.Move(destination, source);
                }
            });
        }

        public void MoveFile(string source, string destination)
        {
            if (!File.Exists(source))
            {
                return;
            }
            if (File.Exists(destination))
            {
                throw new IOException("目标文件已存在：" + destination);
            }
            string destParent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(destParent) && !Directory.Exists(destParent))
            {
                CreateDirectory(destParent);
            }

            Log("F",source,destination);
            File.Move(source, destination);
            undoActions.Add(delegate
            {
                if (File.Exists(destination) && !File.Exists(source))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(source));
                    File.Move(destination, source);
                }
            });
        }

        public void WriteFile(string path, byte[] content)
        {
            bool existed = File.Exists(path);
            byte[] original = existed ? File.ReadAllBytes(path) : null;
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            if (Journal != null)
            {
                string bak=null;
                if(existed)
                {
                    bak=Path.Combine(BackupFolder,"undo",Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(Path.GetDirectoryName(bak));
                    File.WriteAllBytes(bak,original);
                    if (BackupPaths.Digest(bak)!=BackupPaths.Digest(path)) throw new IOException("源文件发生变化。");
                }
                Log(existed ? "W" : "N",path,bak);
            }
            BackupPaths.Atomic(path, content);
            undoActions.Add(delegate
            {
                if (existed)
                {
                    BackupPaths.Atomic(path, original);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }
            });
        }

        public void CreateDirectory(string path)
        {
            if (string.IsNullOrEmpty(path) || Directory.Exists(path))
            {
                return;
            }
            List<string> created = new List<string>();
            string cur = Path.GetFullPath(path);
            while (!string.IsNullOrEmpty(cur) && !Directory.Exists(cur))
            {
                created.Add(cur);
                DirectoryInfo parent = Directory.GetParent(cur);
                cur = parent == null ? null : parent.FullName;
            }
            for(int n=created.Count-1;n>=0;n--) Log("C",created[n],null);
            Directory.CreateDirectory(path);
            undoActions.Add(delegate
            {
                for (int i = 0; i < created.Count; i++)
                {
                    if (Directory.Exists(created[i]) &&
                        Directory.GetFileSystemEntries(created[i]).Length == 0)
                    {
                        Directory.Delete(created[i]);
                    }
                }
            });
        }

        public void DeleteEmptyDirectory(string path)
        {
            if (!Directory.Exists(path) || Directory.GetFileSystemEntries(path).Length != 0)
            {
                return;
            }
            Log("E",path,null);
            Directory.Delete(path);
            undoActions.Add(delegate
            {
                if (!Directory.Exists(path))
                {
                    Directory.CreateDirectory(path);
                }
            });
        }

        public void Rollback()
        {
            List<Exception> failures = new List<Exception>();
            for (int i = undoActions.Count - 1; i >= 0; i--)
            {
                try
                {
                    undoActions[i]();
                }
                catch (Exception ex)
                {
                    failures.Add(ex);
                }
            }
            undoActions.Clear();

            if (failures.Count > 0)
            {
                throw new AggregateException("回滚未能完整完成。", failures);
            }
        }
    }
}
