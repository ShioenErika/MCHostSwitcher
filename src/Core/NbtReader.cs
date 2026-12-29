using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace MCHostSwitcher.Core
{
    public sealed class NbtException : Exception
    {
        public NbtException(string message) : base(message) { }
    }

    public sealed class NbtTag
    {
        public string Name;
        public int Type;
        public int Start;
        public int End;
    }

    public enum UuidKind
    {
        Unknown,
        StandardOfflineV3,
        Pcl2OfflineV3,
        OtherOfflineV3,
        OnlineOrRandomV4,
        OtherVersion
    }

    public sealed class PlayerNbtSummary
    {
        public string InnerUuid { get; set; }
        public bool IsLegacyUuid { get; set; }
        public string UuidVersionLabel { get; set; }
        public int DataVersion { get; set; }
        public int XpLevel { get; set; }
        public bool HasXpLevel { get; set; }
        public string Dimension { get; set; }
        public bool HasPos { get; set; }
        public double PosX { get; set; }
        public double PosY { get; set; }
        public double PosZ { get; set; }
        public int InventoryCount { get; set; }
        public bool HasInventory { get; set; }

        public PlayerNbtSummary()
        {
            DataVersion = -1;
            Dimension = "未知";
            UuidVersionLabel = "未知";
        }
    }

    public sealed class ServerEntry
    {
        public string Name { get; set; }
        public string RawIp { get; set; }
    }

    public static class NbtReader
    {
        public const int TagEnd = 0;
        public const int TagByte = 1;
        public const int TagShort = 2;
        public const int TagInt = 3;
        public const int TagLong = 4;
        public const int TagFloat = 5;
        public const int TagDouble = 6;
        public const int TagByteArray = 7;
        public const int TagString = 8;
        public const int TagList = 9;
        public const int TagCompound = 10;
        public const int TagIntArray = 11;
        public const int TagLongArray = 12;

        public static byte[] ReadNbtFile(string path, out bool gzipped)
        {
            byte[] raw = File.ReadAllBytes(path);
            if (raw.Length < 3)
            {
                throw new NbtException("文件太小");
            }
            gzipped = raw[0] == 0x1f && raw[1] == 0x8b;
            byte[] data;
            if (gzipped)
            {
                using (MemoryStream ms = new MemoryStream(raw))
                using (GZipStream gz = new GZipStream(ms, CompressionMode.Decompress))
                using (MemoryStream outp = new MemoryStream())
                {
                    byte[] buf = new byte[81920];
                    int n;
                    while ((n = gz.Read(buf, 0, buf.Length)) > 0)
                    {
                        outp.Write(buf, 0, n);
                    }
                    data = outp.ToArray();
                }
            }
            else
            {
                data = raw;
            }
            if (data.Length < 3 || data[0] != TagCompound)
            {
                throw new NbtException("不是有效的 NBT 复合标签文件");
            }
            return data;
        }

        public static byte[] GzipBytes(byte[] data)
        {
            using (MemoryStream outp = new MemoryStream())
            {
                using (GZipStream gz = new GZipStream(outp, CompressionMode.Compress, true))
                {
                    gz.Write(data, 0, data.Length);
                }
                return outp.ToArray();
            }
        }

        public static int RootPayloadStart(byte[] b)
        {
            if (b == null || b.Length < 3 || b[0] != TagCompound)
            {
                throw new NbtException("根标签不是复合标签");
            }
            int nameLen = ReadUShort(b, 1);
            int start = 3 + nameLen;
            if (start > b.Length)
            {
                throw new NbtException("结构损坏：根标签名越界");
            }
            return start;
        }

        public static List<NbtTag> Children(byte[] b, int payloadStart)
        {
            List<NbtTag> list = new List<NbtTag>();
            int i = payloadStart;
            while (true)
            {
                if (i < 0 || i >= b.Length)
                {
                    throw new NbtException("结构损坏：复合标签未闭合");
                }
                int type = b[i];
                if (type == TagEnd)
                {
                    break;
                }
                int nameLen = ReadUShort(b, i + 1);
                if (i + 3 + nameLen > b.Length)
                {
                    throw new NbtException("结构损坏：标签名越界");
                }
                string name = Encoding.UTF8.GetString(b, i + 3, nameLen);
                int start = i + 3 + nameLen;
                int end = Skip(b, start, type);
                NbtTag t = new NbtTag();
                t.Name = name;
                t.Type = type;
                t.Start = start;
                t.End = end;
                list.Add(t);
                i = end;
            }
            return list;
        }

        public static NbtTag Find(List<NbtTag> tags, string name)
        {
            if (tags == null)
            {
                return null;
            }
            for (int i = 0; i < tags.Count; i++)
            {
                if (string.Equals(tags[i].Name, name, StringComparison.Ordinal))
                {
                    return tags[i];
                }
            }
            return null;
        }

        public static int Skip(byte[] b, int i, int type)
        {
            return Skip(b, i, type, 0);
        }

        private static int Skip(byte[] b, int i, int type, int depth)
        {
            if (depth > 128) throw new NbtException("NBT 嵌套过深，已停止读取。");
            if (i < 0 || i > b.Length)
            {
                throw new NbtException("结构损坏：偏移越界");
            }
            switch (type)
            {
                case TagByte:
                    if (i + 1 > b.Length) throw new NbtException("结构损坏：Byte 越界");
                    return i + 1;
                case TagShort:
                    if (i + 2 > b.Length) throw new NbtException("结构损坏：Short 越界");
                    return i + 2;
                case TagInt:
                case TagFloat:
                    if (i + 4 > b.Length) throw new NbtException("结构损坏：Int/Float 越界");
                    return i + 4;
                case TagLong:
                case TagDouble:
                    if (i + 8 > b.Length) throw new NbtException("结构损坏：Long/Double 越界");
                    return i + 8;
                case TagByteArray:
                    {
                        int n = ReadInt(b, i);
                        if (n < 0 || i + 4 + (long)n > b.Length)
                        {
                            throw new NbtException("结构损坏：字节数组越界");
                        }
                        return i + 4 + n;
                    }
                case TagString:
                    {
                        int n = ReadUShort(b, i);
                        if (i + 2 + n > b.Length)
                        {
                            throw new NbtException("结构损坏：字符串越界");
                        }
                        return i + 2 + n;
                    }
                case TagList:
                    {
                        if (i + 5 > b.Length)
                        {
                            throw new NbtException("结构损坏：列表头越界");
                        }
                        int elem = (sbyte)b[i];
                        int n = ReadInt(b, i + 1);
                        if (n < 0)
                        {
                            throw new NbtException("结构损坏：列表长度异常");
                        }
                        int p = i + 5;
                        for (int k = 0; k < n; k++)
                        {
                            p = Skip(b, p, elem, depth + 1);
                        }
                        return p;
                    }
                case TagCompound:
                    {
                        int p = i;
                        while (true)
                        {
                            if (p < 0 || p >= b.Length)
                            {
                                throw new NbtException("结构损坏：复合标签未闭合");
                            }
                            int c = b[p];
                            if (c == TagEnd)
                            {
                                return p + 1;
                            }
                            int nameLen = ReadUShort(b, p + 1);
                            if (p + 3 + nameLen > b.Length)
                            {
                                throw new NbtException("结构损坏：子标签名越界");
                            }
                            p = Skip(b, p + 3 + nameLen, c, depth + 1);
                        }
                    }
                case TagIntArray:
                    {
                        int n = ReadInt(b, i);
                        if (n < 0 || i + 4 + 4L * n > b.Length)
                        {
                            throw new NbtException("结构损坏：整型数组越界");
                        }
                        return i + 4 + 4 * n;
                    }
                case TagLongArray:
                    {
                        int n = ReadInt(b, i);
                        if (n < 0 || i + 4 + 8L * n > b.Length)
                        {
                            throw new NbtException("结构损坏：长整型数组越界");
                        }
                        return i + 4 + 8 * n;
                    }
                default:
                    throw new NbtException("未知标签类型 " + type);
            }
        }

        public static sbyte ReadSByte(byte[] b, int i)
        {
            if (i < 0 || i + 1 > b.Length)
            {
                throw new NbtException("结构损坏：数据越界");
            }
            return (sbyte)b[i];
        }

        public static short ReadShort(byte[] b, int i)
        {
            return (short)ReadUShort(b, i);
        }

        public static ushort ReadUShort(byte[] b, int i)
        {
            if (i < 0 || i + 2 > b.Length)
            {
                throw new NbtException("结构损坏：数据越界");
            }
            return (ushort)((b[i] << 8) | b[i + 1]);
        }

        public static int ReadInt(byte[] b, int i)
        {
            if (i < 0 || i + 4 > b.Length)
            {
                throw new NbtException("结构损坏：数据越界");
            }
            return (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];
        }

        public static long ReadLong(byte[] b, int i)
        {
            if (i < 0 || i + 8 > b.Length)
            {
                throw new NbtException("结构损坏：数据越界");
            }
            long hi = (uint)ReadInt(b, i);
            long lo = (uint)ReadInt(b, i + 4);
            return (hi << 32) | lo;
        }

        public static float ReadFloat(byte[] b, int i)
        {
            if (i < 0 || i + 4 > b.Length)
            {
                throw new NbtException("结构损坏：数据越界");
            }
            byte[] tmp = new byte[4];
            tmp[0] = b[i + 3];
            tmp[1] = b[i + 2];
            tmp[2] = b[i + 1];
            tmp[3] = b[i];
            return BitConverter.ToSingle(tmp, 0);
        }

        public static double ReadDouble(byte[] b, int i)
        {
            if (i < 0 || i + 8 > b.Length)
            {
                throw new NbtException("结构损坏：数据越界");
            }
            byte[] tmp = new byte[8];
            for (int k = 0; k < 8; k++)
            {
                tmp[k] = b[i + 7 - k];
            }
            return BitConverter.ToDouble(tmp, 0);
        }

        public static byte[] ReadByteArray(byte[] b, int i)
        {
            int n = ReadInt(b, i);
            if (n < 0 || i + 4 + (long)n > b.Length)
            {
                throw new NbtException("结构损坏：字节数组越界");
            }
            byte[] arr = new byte[n];
            if (n > 0)
            {
                Buffer.BlockCopy(b, i + 4, arr, 0, n);
            }
            return arr;
        }

        public static long[] ReadLongArray(byte[] b, int i)
        {
            int n = ReadInt(b, i);
            if (n < 0 || i + 4 + 8L * n > b.Length)
            {
                throw new NbtException("结构损坏：长整型数组越界");
            }
            long[] arr = new long[n];
            int p = i + 4;
            for (int k = 0; k < n; k++)
            {
                arr[k] = ReadLong(b, p);
                p += 8;
            }
            return arr;
        }

        public static List<int> ReadListElementStarts(byte[] b, int listPayloadStart, out int elemType, out int count)
        {
            if (listPayloadStart < 0 || listPayloadStart + 5 > b.Length)
            {
                throw new NbtException("结构损坏：列表头越界");
            }
            elemType = (sbyte)b[listPayloadStart];
            count = ReadInt(b, listPayloadStart + 1);
            if (count < 0)
            {
                throw new NbtException("结构损坏：列表长度异常");
            }
            List<int> starts = new List<int>(count);
            int p = listPayloadStart + 5;
            for (int k = 0; k < count; k++)
            {
                starts.Add(p);
                p = Skip(b, p, elemType);
            }
            return starts;
        }

        public static string ReadString(byte[] b, int i)
        {
            int len = ReadUShort(b, i);
            if (i + 2 + len > b.Length)
            {
                throw new NbtException("结构损坏：字符串越界");
            }
            return Encoding.UTF8.GetString(b, i + 2, len);
        }

        public static string UuidFromIntArray(byte[] b, int intArrayPayload)
        {
            int n = ReadInt(b, intArrayPayload);
            if (n != 4)
            {
                throw new NbtException("UUID 数组长度异常：" + n);
            }
            uint i0 = (uint)ReadInt(b, intArrayPayload + 4);
            uint i1 = (uint)ReadInt(b, intArrayPayload + 8);
            uint i2 = (uint)ReadInt(b, intArrayPayload + 12);
            uint i3 = (uint)ReadInt(b, intArrayPayload + 16);
            return UuidFromFourUints(i0, i1, i2, i3);
        }

        public static string UuidFromMostLeast(long most, long least)
        {
            uint i0 = (uint)((ulong)most >> 32);
            uint i1 = (uint)((ulong)most & 0xFFFFFFFFUL);
            uint i2 = (uint)((ulong)least >> 32);
            uint i3 = (uint)((ulong)least & 0xFFFFFFFFUL);
            return UuidFromFourUints(i0, i1, i2, i3);
        }

        private static string UuidFromFourUints(uint i0, uint i1, uint i2, uint i3)
        {
            Guid g = new Guid(
                (int)i0,
                (short)(i1 >> 16),
                (short)(i1 & 0xFFFF),
                (byte)(i2 >> 24),
                (byte)(i2 >> 16),
                (byte)(i2 >> 8),
                (byte)i2,
                (byte)(i3 >> 24),
                (byte)(i3 >> 16),
                (byte)(i3 >> 8),
                (byte)i3);
            return g.ToString().ToLowerInvariant();
        }

        public static bool TryReadUuid(
            byte[] data,
            List<NbtTag> tags,
            out string uuid,
            out bool isLegacyUuid)
        {
            uuid = null;
            isLegacyUuid = false;

            NbtTag uuidTag = Find(tags, "UUID");
            if (uuidTag != null && uuidTag.Type == TagIntArray && uuidTag.End - uuidTag.Start >= 20)
            {
                try
                {
                    uuid = UuidFromIntArray(data, uuidTag.Start);
                    isLegacyUuid = false;
                    return true;
                }
                catch (Exception)
                {
                }
            }

            NbtTag mostTag = Find(tags, "UUIDMost");
            NbtTag leastTag = Find(tags, "UUIDLeast");
            if (mostTag != null && mostTag.Type == TagLong &&
                leastTag != null && leastTag.Type == TagLong)
            {
                try
                {
                    long most = ReadLong(data, mostTag.Start);
                    long least = ReadLong(data, leastTag.Start);
                    uuid = UuidFromMostLeast(most, least);
                    isLegacyUuid = true;
                    return true;
                }
                catch (Exception)
                {
                }
            }

            return false;
        }

        public static bool TryNormalizeUuid(string raw, out string normalized)
        {
            normalized = null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }
            string s = raw.Trim();
            Guid g;
            if (!Guid.TryParseExact(s, "D", out g) && !Guid.TryParseExact(s, "N", out g))
            {
                return false;
            }
            normalized = g.ToString("D").ToLowerInvariant();
            return true;
        }

        public static byte[] UuidToBigEndianBytes(string uuid)
        {
            string normalized;
            if (!TryNormalizeUuid(uuid, out normalized))
            {
                throw new ArgumentException("无效的 UUID：" + uuid, "uuid");
            }
            string hex = normalized.Replace("-", string.Empty);
            byte[] result = new byte[16];
            for (int i = 0; i < 16; i++)
            {
                result[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            }
            return result;
        }

        public static string ComputeStandardOfflineUuid(string playerName)
        {
            if (string.IsNullOrEmpty(playerName))
            {
                throw new ArgumentException("玩家昵称不能为空。", "playerName");
            }
            byte[] input = Encoding.UTF8.GetBytes("OfflinePlayer:" + playerName);
            using (MD5 md5 = MD5.Create())
            {
                byte[] hash = md5.ComputeHash(input);
                hash[6] = (byte)((hash[6] & 0x0f) | 0x30);
                hash[8] = (byte)((hash[8] & 0x3f) | 0x80);
                uint i0 = (uint)ReadInt(hash, 0);
                uint i1 = (uint)ReadInt(hash, 4);
                uint i2 = (uint)ReadInt(hash, 8);
                uint i3 = (uint)ReadInt(hash, 12);
                return UuidFromFourUints(i0, i1, i2, i3);
            }
        }

        public static UuidKind ClassifyUuid(string uuid, string playerName)
        {
            string canonical;
            if (!TryNormalizeUuid(uuid, out canonical))
            {
                return UuidKind.Unknown;
            }
            char ver = canonical[14];
            if (ver == '4')
            {
                return UuidKind.OnlineOrRandomV4;
            }
            if (ver == '3')
            {
                if (!string.IsNullOrEmpty(playerName))
                {
                    string expected = ComputeStandardOfflineUuid(playerName);
                    if (string.Equals(canonical, expected, StringComparison.Ordinal))
                    {
                        return UuidKind.StandardOfflineV3;
                    }
                }
                if (canonical.StartsWith("00000000-0000-3", StringComparison.Ordinal))
                {
                    return UuidKind.Pcl2OfflineV3;
                }
                return UuidKind.OtherOfflineV3;
            }
            if ((ver >= '0' && ver <= '9') || (ver >= 'a' && ver <= 'f'))
            {
                return UuidKind.OtherVersion;
            }
            return UuidKind.Unknown;
        }

        public static string GetUuidVersionLabel(string uuid)
        {
            return GetUuidVersionLabel(uuid, null);
        }

        public static string GetUuidVersionLabel(string uuid, string playerName)
        {
            UuidKind kind = ClassifyUuid(uuid, playerName);
            switch (kind)
            {
                case UuidKind.StandardOfflineV3:
                    return "标准离线 (v3)";
                case UuidKind.Pcl2OfflineV3:
                    return "PCL2 离线 (v3)";
                case UuidKind.OtherOfflineV3:
                    return "离线/名称哈希 (v3)";
                case UuidKind.OnlineOrRandomV4:
                    return "正版/随机 (v4)";
                case UuidKind.OtherVersion:
                    string canonical;
                    if (TryNormalizeUuid(uuid, out canonical))
                    {
                        return "v" + canonical[14];
                    }
                    return "未知";
                default:
                    return "未知";
            }
        }

        public static string GetUuidKindDescription(string uuid, string playerName)
        {
            UuidKind kind = ClassifyUuid(uuid, playerName);
            switch (kind)
            {
                case UuidKind.StandardOfflineV3:
                    return "标准离线 (v3)：与 Minecraft 原版离线公式 OfflinePlayer:<昵称> 精确匹配";
                case UuidKind.Pcl2OfflineV3:
                    return "PCL2 离线 (v3)：符合 PCL2 启动器前导零自定义格式（00000000-0000-3xxx-...）";
                case UuidKind.OtherOfflineV3:
                    return "离线/名称哈希 (v3)：v3 名称哈希，但未命中当前昵称的标准离线公式（可能因昵称未知、大小写不同或其他启动器/外置哈希）";
                case UuidKind.OnlineOrRandomV4:
                    return "正版/随机 (v4)：常见于正版账号，也可能来自部分外置登录/皮肤站";
                case UuidKind.OtherVersion:
                    string canonical;
                    return TryNormalizeUuid(uuid, out canonical)
                        ? ("其他 UUID 版本（v" + canonical[14] + "）")
                        : "未知 UUID 版本";
                default:
                    return "未知 UUID 格式";
            }
        }

        public static PlayerNbtSummary TryExtractPlayerSummary(byte[] data, List<NbtTag> tags)
        {
            PlayerNbtSummary summary = new PlayerNbtSummary();

            string uuid;
            bool isLegacy;
            if (TryReadUuid(data, tags, out uuid, out isLegacy))
            {
                summary.InnerUuid = uuid;
                summary.IsLegacyUuid = isLegacy;
                summary.UuidVersionLabel = GetUuidVersionLabel(uuid);
            }

            NbtTag dvTag = Find(tags, "DataVersion");
            if (dvTag != null && dvTag.Type == TagInt)
            {
                summary.DataVersion = ReadInt(data, dvTag.Start);
            }

            NbtTag xpTag = Find(tags, "XpLevel");
            if (xpTag != null && xpTag.Type == TagInt)
            {
                summary.XpLevel = ReadInt(data, xpTag.Start);
                summary.HasXpLevel = true;
            }

            NbtTag dimTag = Find(tags, "Dimension");
            if (dimTag != null)
            {
                if (dimTag.Type == TagString)
                {
                    summary.Dimension = ReadString(data, dimTag.Start);
                }
                else if (dimTag.Type == TagInt)
                {
                    int dimInt = ReadInt(data, dimTag.Start);
                    if (dimInt == 0)
                    {
                        summary.Dimension = "minecraft:overworld (0)";
                    }
                    else if (dimInt == -1)
                    {
                        summary.Dimension = "minecraft:the_nether (-1)";
                    }
                    else if (dimInt == 1)
                    {
                        summary.Dimension = "minecraft:the_end (1)";
                    }
                    else
                    {
                        summary.Dimension = "DIM" + dimInt.ToString(CultureInfo.InvariantCulture);
                    }
                }
            }

            NbtTag posTag = Find(tags, "Pos");
            if (posTag != null && posTag.Type == TagList && posTag.End - posTag.Start >= 5)
            {
                int elemType = data[posTag.Start];
                int count = ReadInt(data, posTag.Start + 1);
                if (count == 3 && elemType == TagDouble && posTag.Start + 5 + 24 <= posTag.End)
                {
                    summary.PosX = ReadDouble(data, posTag.Start + 5);
                    summary.PosY = ReadDouble(data, posTag.Start + 13);
                    summary.PosZ = ReadDouble(data, posTag.Start + 21);
                    summary.HasPos = true;
                }
                else if (count == 3 && elemType == TagFloat && posTag.Start + 5 + 12 <= posTag.End)
                {
                    summary.PosX = ReadFloat(data, posTag.Start + 5);
                    summary.PosY = ReadFloat(data, posTag.Start + 9);
                    summary.PosZ = ReadFloat(data, posTag.Start + 13);
                    summary.HasPos = true;
                }
            }

            NbtTag invTag = Find(tags, "Inventory");
            if (invTag != null && invTag.Type == TagList && invTag.End - invTag.Start >= 5)
            {
                summary.InventoryCount = ReadInt(data, invTag.Start + 1);
                summary.HasInventory = true;
            }

            return summary;
        }

        public static List<ServerEntry> ReadServersDat(string serversDatPath)
        {
            List<ServerEntry> result = new List<ServerEntry>();
            if (string.IsNullOrEmpty(serversDatPath) || !File.Exists(serversDatPath))
            {
                return result;
            }
            try
            {
                bool gz;
                byte[] data = ReadNbtFile(serversDatPath, out gz);
                int rootStart = RootPayloadStart(data);
                Skip(data, rootStart, TagCompound);
                List<NbtTag> rootTags = Children(data, rootStart);
                NbtTag serversTag = Find(rootTags, "servers");
                if (serversTag == null || serversTag.Type != TagList || serversTag.End - serversTag.Start < 5)
                {
                    return result;
                }
                int elemType = data[serversTag.Start];
                int count = ReadInt(data, serversTag.Start + 1);
                if (elemType != TagCompound || count <= 0)
                {
                    return result;
                }
                int p = serversTag.Start + 5;
                for (int i = 0; i < count; i++)
                {
                    int entryEnd = Skip(data, p, TagCompound);
                    List<NbtTag> fields = Children(data, p);
                    NbtTag nameTag = Find(fields, "name");
                    NbtTag ipTag = Find(fields, "ip");
                    string ip = (ipTag != null && ipTag.Type == TagString) ? ReadString(data, ipTag.Start) : string.Empty;
                    string name = (nameTag != null && nameTag.Type == TagString) ? ReadString(data, nameTag.Start) : string.Empty;
                    if (!string.IsNullOrWhiteSpace(ip))
                    {
                        ServerEntry entry = new ServerEntry();
                        entry.Name = name;
                        entry.RawIp = ip.Trim();
                        result.Add(entry);
                    }
                    p = entryEnd;
                }
            }
            catch (Exception)
            {
                // 忽略损坏或非标准 servers.dat
            }
            return result;
        }

        public static byte[] ReplaceRange(byte[] b, int start, int end, byte[] insert)
        {
            byte[] r = new byte[b.Length - (end - start) + insert.Length];
            Buffer.BlockCopy(b, 0, r, 0, start);
            Buffer.BlockCopy(insert, 0, r, start, insert.Length);
            Buffer.BlockCopy(b, end, r, start + insert.Length, b.Length - end);
            return r;
        }

        public static byte[] Concat(byte[] a, byte[] b)
        {
            byte[] r = new byte[a.Length + b.Length];
            Buffer.BlockCopy(a, 0, r, 0, a.Length);
            Buffer.BlockCopy(b, 0, r, a.Length, b.Length);
            return r;
        }

        public static bool RegionEquals(byte[] a, int aOff, int len, byte[] b, int bOff, int lenB)
        {
            if (len != lenB)
            {
                return false;
            }
            if (aOff < 0 || bOff < 0 || aOff + len > a.Length || bOff + len > b.Length)
            {
                return false;
            }
            for (int i = 0; i < len; i++)
            {
                if (a[aOff + i] != b[bOff + i])
                {
                    return false;
                }
            }
            return true;
        }

        public static string Sha256Hex(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(data);
                StringBuilder sb = new StringBuilder(h.Length * 2);
                foreach (byte x in h)
                {
                    sb.Append(x.ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }

        public static string Sha256Hex(byte[] data, int offset, int count)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(data, offset, count);
                StringBuilder sb = new StringBuilder(h.Length * 2);
                foreach (byte x in h)
                {
                    sb.Append(x.ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }
    }
}
