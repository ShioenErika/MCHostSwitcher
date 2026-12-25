using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MCHostSwitcher.Core
{
    internal sealed class TextConfig
    {
        private TextConfig()
        {
            Lines = new List<string>();
        }

        public List<string> Lines { get; private set; }
        public string NewLine { get; private set; }
        public bool EndsWithNewLine { get; private set; }
        private Encoding Encoding { get; set; }

        public static TextConfig CreateDefault(string newLine)
        {
            TextConfig document = new TextConfig();
            document.Encoding = new UTF8Encoding(false);
            document.NewLine = string.IsNullOrEmpty(newLine) ? "\r\n" : newLine;
            document.EndsWithNewLine = true;
            return document;
        }

        public static TextConfig Read(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            Encoding encoding;
            int offset = 0;

            if (bytes.Length >= 3 &&
                bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                encoding = new UTF8Encoding(true);
                offset = 3;
            }
            else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                encoding = new UnicodeEncoding(false, true);
                offset = 2;
            }
            else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                encoding = new UnicodeEncoding(true, true);
                offset = 2;
            }
            else
            {
                encoding = new UTF8Encoding(false);
            }

            string text = encoding.GetString(bytes, offset, bytes.Length - offset);
            TextConfig document = new TextConfig();
            document.Encoding = encoding;
            document.NewLine = DetectNewLine(text);
            document.EndsWithNewLine =
                text.EndsWith("\r\n", StringComparison.Ordinal) ||
                text.EndsWith("\n", StringComparison.Ordinal) ||
                text.EndsWith("\r", StringComparison.Ordinal);

            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            string[] parts = normalized.Split('\n');
            int count = parts.Length;
            if (count > 0 && parts[count - 1].Length == 0)
            {
                count--;
            }
            for (int i = 0; i < count; i++)
            {
                document.Lines.Add(parts[i]);
            }
            return document;
        }

        public void Write(string path)
        {
            File.WriteAllBytes(path, ToBytes());
        }

        public byte[] ToBytes()
        {
            string text = string.Join(NewLine, Lines.ToArray());
            if (EndsWithNewLine)
            {
                text += NewLine;
            }

            byte[] preamble = Encoding.GetPreamble();
            byte[] body = Encoding.GetBytes(text);
            byte[] result = new byte[preamble.Length + body.Length];
            Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
            Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
            return result;
        }

        public void RemoveExactLines(params string[] values)
        {
            HashSet<string> removals = new HashSet<string>(
                values,
                StringComparer.Ordinal);
            Lines.RemoveAll(delegate(string line)
            {
                return removals.Contains(line.Trim());
            });
        }

        public void RemoveLinesStartingWith(string prefix)
        {
            Lines.RemoveAll(delegate(string line)
            {
                return line.TrimStart().StartsWith(prefix, StringComparison.Ordinal);
            });
        }

        public void RemoveLinesStartingWithAny(params string[] prefixes)
        {
            Lines.RemoveAll(delegate(string line)
            {
                string trimmed = line.TrimStart();
                for (int i = 0; i < prefixes.Length; i++)
                {
                    if (trimmed.StartsWith(prefixes[i], StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
                return false;
            });
        }

        public void SetOrInsertKey(string keyPrefix, string fullLine, string insertAfterSectionHeader)
        {
            int firstIdx = -1;
            for (int i = 0; i < Lines.Count; i++)
            {
                if (Lines[i].TrimStart().StartsWith(keyPrefix, StringComparison.Ordinal))
                {
                    if (firstIdx < 0)
                    {
                        Lines[i] = fullLine;
                        firstIdx = i;
                    }
                    else
                    {
                        Lines.RemoveAt(i);
                        i--;
                    }
                }
            }
            if (firstIdx >= 0)
            {
                return;
            }

            if (!string.IsNullOrEmpty(insertAfterSectionHeader))
            {
                for (int i = 0; i < Lines.Count; i++)
                {
                    if (Lines[i].Trim().StartsWith(insertAfterSectionHeader, StringComparison.OrdinalIgnoreCase))
                    {
                        Lines.Insert(i + 1, fullLine);
                        return;
                    }
                }
            }
            Lines.Insert(0, fullLine);
        }

        public void InsertMinimapConnections(List<string> connectionLines)
        {
            if (connectionLines == null || connectionLines.Count == 0)
            {
                return;
            }

            int ignoreHeightmapsIdx = -1;
            int otherSectionIdx = -1;
            int dimTypesIdx = -1;

            for (int i = 0; i < Lines.Count; i++)
            {
                string trimmed = Lines[i].Trim();
                if (otherSectionIdx < 0 &&
                    trimmed.StartsWith("//other config options", StringComparison.OrdinalIgnoreCase))
                {
                    otherSectionIdx = i;
                }
                if (ignoreHeightmapsIdx < 0 &&
                    trimmed.StartsWith("ignoreHeightmaps:", StringComparison.Ordinal))
                {
                    ignoreHeightmapsIdx = i;
                }
                if (dimTypesIdx < 0 &&
                    trimmed.StartsWith("//dimension types", StringComparison.OrdinalIgnoreCase))
                {
                    dimTypesIdx = i;
                }
            }

            if (ignoreHeightmapsIdx >= 0)
            {
                Lines.InsertRange(ignoreHeightmapsIdx + 1, connectionLines);
                return;
            }

            if (otherSectionIdx >= 0)
            {
                int insertAt = otherSectionIdx + 1;
                Lines.Insert(insertAt, "ignoreHeightmaps:false");
                Lines.InsertRange(insertAt + 1, connectionLines);
                return;
            }

            if (dimTypesIdx >= 0)
            {
                List<string> block = new List<string>();
                block.Add("//other config options");
                block.Add("ignoreHeightmaps:false");
                block.AddRange(connectionLines);
                block.Add(string.Empty);
                Lines.InsertRange(dimTypesIdx, block);
                return;
            }

            if (Lines.Count > 0 && Lines[Lines.Count - 1].Trim().Length > 0)
            {
                Lines.Add(string.Empty);
            }
            Lines.Add("//other config options");
            Lines.Add("ignoreHeightmaps:false");
            Lines.AddRange(connectionLines);
        }

        private static string DetectNewLine(string text)
        {
            if (text.IndexOf("\r\n", StringComparison.Ordinal) >= 0)
            {
                return "\r\n";
            }
            if (text.IndexOf('\n') >= 0)
            {
                return "\n";
            }
            if (text.IndexOf('\r') >= 0)
            {
                return "\r";
            }
            return "\r\n";
        }
    }
}
