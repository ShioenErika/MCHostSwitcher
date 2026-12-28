using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace MCHostSwitcher.Core
{
    public sealed class PlayerNameCache
    {
        private readonly Dictionary<string, string> uuidToName;

        public PlayerNameCache()
        {
            uuidToName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        public string Warning { get; private set; }

        public int Count
        {
            get { return uuidToName.Count; }
        }

        public static bool DetectIsUserCacheArray(string jsonPath)
        {
            if (string.IsNullOrEmpty(jsonPath) || !File.Exists(jsonPath))
            {
                return true;
            }
            string text = File.ReadAllText(jsonPath, Encoding.UTF8);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\uFEFF')
                {
                    continue;
                }
                return c == '[';
            }
            return true;
        }

        public string Lookup(string uuid)
        {
            if (string.IsNullOrEmpty(uuid))
            {
                return null;
            }
            string canonical = NormalizeUuid(uuid);
            string name;
            if (uuidToName.TryGetValue(canonical, out name))
            {
                return name;
            }
            return null;
        }

        public static PlayerNameCache LoadFromFiles(string userCachePath, string usernameCachePath)
        {
            PlayerNameCache cache = new PlayerNameCache();

            // 先读 usernamecache.json 作为兜底
            if (!string.IsNullOrEmpty(usernameCachePath) && File.Exists(usernameCachePath))
            {
                try
                {
                    string json = File.ReadAllText(usernameCachePath, Encoding.UTF8);
                    Dictionary<string, string> map = MiniJson.ParseStringMap(json);
                    foreach (KeyValuePair<string, string> kv in map)
                    {
                        if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                        {
                            cache.uuidToName[NormalizeUuid(kv.Key)] = kv.Value.Trim();
                        }
                    }
                }
                catch (Exception)
                {
                    cache.Warning = "昵称缓存读取失败，请检查文件格式。仍可使用完整 UUID 核对角色。";
                }
            }

            // 再读 usercache.json（最新登录记录优先覆盖）
            if (!string.IsNullOrEmpty(userCachePath) && File.Exists(userCachePath))
            {
                try
                {
                    string json = File.ReadAllText(userCachePath, Encoding.UTF8);
                    List<Dictionary<string, string>> items = MiniJson.ParseObjectArray(json);
                    for (int i = items.Count - 1; i >= 0; i--)
                    {
                        Dictionary<string, string> obj = items[i];
                        string uuid;
                        string name;
                        if (obj.TryGetValue("uuid", out uuid) &&
                            obj.TryGetValue("name", out name) &&
                            !string.IsNullOrWhiteSpace(uuid) &&
                            !string.IsNullOrWhiteSpace(name))
                        {
                            cache.uuidToName[NormalizeUuid(uuid)] = name.Trim();
                        }
                    }
                }
                catch (Exception)
                {
                    cache.Warning = "昵称缓存读取失败，请检查文件格式。仍可使用完整 UUID 核对角色。";
                }
            }

            return cache;
        }

        private static string NormalizeUuid(string raw)
        {
            string trimmed = raw.Trim();
            Guid g;
            if (Guid.TryParse(trimmed, out g))
            {
                return g.ToString().ToLowerInvariant();
            }
            return trimmed.ToLowerInvariant();
        }

        /// <summary>
        /// 零依赖轻量 JSON 解析器，仅解析 usercache.json 数组对象与 usernamecache.json 键值对。
        /// </summary>
        private static class MiniJson
        {
            public static Dictionary<string, string> ParseStringMap(string json)
            {
                Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                int idx = 0;
                SkipWhitespace(json, ref idx);
                if (idx >= json.Length || json[idx] != '{' || !json.TrimEnd().EndsWith("}"))
                    throw new FormatException();
                idx++;
                while (idx < json.Length)
                {
                    SkipWhitespace(json, ref idx);
                    if (idx >= json.Length || json[idx] == '}')
                    {
                        break;
                    }
                    string key = ReadJsonString(json, ref idx);
                    if (key == null) throw new FormatException();
                    SkipWhitespace(json, ref idx);
                    if (idx < json.Length && json[idx] == ':')
                    {
                        idx++;
                    }
                    SkipWhitespace(json, ref idx);
                    string val = ReadJsonValueAsString(json, ref idx);
                    if (key != null && val != null)
                    {
                        map[key] = val;
                    }
                    SkipWhitespace(json, ref idx);
                    if (idx < json.Length && json[idx] == ',')
                    {
                        idx++;
                    }
                }
                return map;
            }

            public static List<Dictionary<string, string>> ParseObjectArray(string json)
            {
                List<Dictionary<string, string>> list = new List<Dictionary<string, string>>();
                int idx = 0;
                SkipWhitespace(json, ref idx);
                if (idx >= json.Length || json[idx] != '[' || !json.TrimEnd().EndsWith("]"))
                    throw new FormatException();
                idx++;
                while (idx < json.Length)
                {
                    SkipWhitespace(json, ref idx);
                    if (idx >= json.Length || json[idx] == ']')
                    {
                        break;
                    }
                    if (json[idx] == '{')
                    {
                        list.Add(ParseFlatObject(json, ref idx));
                    }
                    else
                    {
                        throw new FormatException();
                    }
                    SkipWhitespace(json, ref idx);
                    if (idx < json.Length && json[idx] == ',')
                    {
                        idx++;
                    }
                }
                return list;
            }

            private static Dictionary<string, string> ParseFlatObject(string json, ref int idx)
            {
                Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (idx >= json.Length || json[idx] != '{') throw new FormatException();
                idx++;
                while (idx < json.Length)
                {
                    SkipWhitespace(json, ref idx);
                    if (idx >= json.Length || json[idx] == '}')
                    {
                        idx++;
                        break;
                    }
                    string key = ReadJsonString(json, ref idx);
                    if (key == null) throw new FormatException();
                    SkipWhitespace(json, ref idx);
                    if (idx < json.Length && json[idx] == ':')
                    {
                        idx++;
                    }
                    SkipWhitespace(json, ref idx);
                    string val = ReadJsonValueAsString(json, ref idx);
                    if (key != null && val != null)
                    {
                        map[key] = val;
                    }
                    SkipWhitespace(json, ref idx);
                    if (idx < json.Length && json[idx] == ',')
                    {
                        idx++;
                    }
                }
                return map;
            }

            private static void SkipWhitespace(string s, ref int idx)
            {
                while (idx < s.Length)
                {
                    char c = s[idx];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\uFEFF')
                    {
                        idx++;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            private static string ReadJsonString(string s, ref int idx)
            {
                SkipWhitespace(s, ref idx);
                if (idx >= s.Length || s[idx] != '"')
                {
                    return null;
                }
                idx++;
                StringBuilder sb = new StringBuilder();
                while (idx < s.Length)
                {
                    char c = s[idx++];
                    if (c == '"')
                    {
                        return sb.ToString();
                    }
                    if (c == '\\' && idx < s.Length)
                    {
                        char esc = s[idx++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (idx + 4 <= s.Length)
                                {
                                    string hex = s.Substring(idx, 4);
                                    int code;
                                    if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                    {
                                        sb.Append((char)code);
                                    }
                                    idx += 4;
                                }
                                break;
                            default:
                                sb.Append(esc);
                                break;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                return sb.ToString();
            }

            private static string ReadJsonValueAsString(string s, ref int idx)
            {
                SkipWhitespace(s, ref idx);
                if (idx >= s.Length)
                {
                    return null;
                }
                if (s[idx] == '"')
                {
                    return ReadJsonString(s, ref idx);
                }
                SkipUnknownValue(s, ref idx);
                return null;
            }

            private static void SkipUnknownValue(string s, ref int idx)
            {
                SkipWhitespace(s, ref idx);
                if (idx >= s.Length)
                {
                    return;
                }
                char c = s[idx];
                if (c == '"')
                {
                    ReadJsonString(s, ref idx);
                    return;
                }
                if (c == '{')
                {
                    int depth = 1;
                    idx++;
                    while (idx < s.Length && depth > 0)
                    {
                        if (s[idx] == '"') ReadJsonString(s, ref idx);
                        else
                        {
                            if (s[idx] == '{') depth++;
                            else if (s[idx] == '}') depth--;
                            idx++;
                        }
                    }
                    return;
                }
                if (c == '[')
                {
                    int depth = 1;
                    idx++;
                    while (idx < s.Length && depth > 0)
                    {
                        if (s[idx] == '"') ReadJsonString(s, ref idx);
                        else
                        {
                            if (s[idx] == '[') depth++;
                            else if (s[idx] == ']') depth--;
                            idx++;
                        }
                    }
                    return;
                }
                while (idx < s.Length && s[idx] != ',' && s[idx] != '}' && s[idx] != ']')
                {
                    idx++;
                }
            }
        }
    }
}
