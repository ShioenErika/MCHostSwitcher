using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace MCHostSwitcher.Core
{
    public enum RegionVerificationLevel { FullDecode, PassthroughNewerVersion }

    public sealed class XaeroRegionVerifyResult
    {
        public bool IsValid { get; set; }
        public RegionVerificationLevel Level { get; internal set; }
        public string SourceLabel { get; set; }
        public string ErrorMessage { get; set; }
        public int RawVersion { get; set; }
        public int MajorVersion { get; set; }
        public int MinorVersion { get; set; }
        public int RawByteLength { get; set; }
        public int BytesConsumed { get; set; }
        public int TileChunkCount { get; set; }
        public int LoadedTileCount { get; set; }
        public int EmptyTileCount { get; set; }
        public int BlockPaletteCount { get; set; }
        public int BiomePaletteCount { get; set; }
        public int OverlayCount { get; set; }
        public int MinHeight { get; set; }
        public int MaxHeight { get; set; }
        public bool[,] LoadedTileMask { get; private set; }
        public double[,] TileMeanHeights { get; private set; }
        public HashSet<string> BiomesSeen { get; private set; }
        public List<string> SampleBlocks { get; private set; }
        public List<string> SampleBiomes { get; private set; }

        public XaeroRegionVerifyResult()
        {
            MinHeight = int.MaxValue;
            MaxHeight = int.MinValue;
            LoadedTileMask = new bool[32, 32];
            TileMeanHeights = new double[32, 32];
            BiomesSeen = new HashSet<string>(StringComparer.Ordinal);
            SampleBlocks = new List<string>();
            SampleBiomes = new List<string>();
        }
    }

    public static class XaeroRegionVerifier
    {
        // Framework ZipArchive does not expose or verify CRC-32. Check the single
        // central record, its local header and Java's optional data descriptor.
        private static readonly uint[] CrcTable = BuildCrcTable();

        private static uint[] BuildCrcTable()
        {
            uint[] table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint c = i;
                for (int bit = 0; bit < 8; bit++)
                    c = (c >> 1) ^ ((c & 1) != 0 ? 0xedb88320u : 0u);
                table[i] = c;
            }
            return table;
        }

        private static void CheckContainer(Stream fs, ZipArchiveEntry entry, byte[] data)
        {
            uint crc = 0xffffffffu;
            foreach (byte b in data) crc = CrcTable[(crc ^ b) & 255] ^ (crc >> 8);
            crc ^= 0xffffffffu;
            var error = new InvalidDataException("ZIP 目录、长度或 CRC-32 校验失败。");
            using (var reader = new BinaryReader(fs, Encoding.UTF8, true))
            {
                long start = Math.Max(0, fs.Length - 65557);
                fs.Position = start;
                byte[] tail = reader.ReadBytes((int)(fs.Length - start));
                int i = tail.Length - 22;
                while (i >= 0 && !(BitConverter.ToUInt32(tail, i) == 0x06054b50 &&
                    i + 22 + BitConverter.ToUInt16(tail, i + 20) == tail.Length)) i--;
                if (i < 0 || BitConverter.ToUInt32(tail, i + 4) != 0 ||
                    BitConverter.ToUInt32(tail, i + 8) != 0x00010001) throw error;
                long cd = BitConverter.ToUInt32(tail, i + 16);
                if (cd + BitConverter.ToUInt32(tail, i + 12) != start + i) throw error;
                fs.Position = cd;
                byte[] header = reader.ReadBytes(46);
                if (BitConverter.ToUInt32(header, 0) != 0x02014b50 ||
                    BitConverter.ToUInt32(header, 42) != 0 ||
                    BitConverter.ToUInt32(header, 16) != crc ||
                    cd + 46 + BitConverter.ToUInt16(header, 28) + BitConverter.ToUInt16(header, 30) +
                        BitConverter.ToUInt16(header, 32) != start + i) throw error;
                fs.Position = 0;
                if (reader.ReadUInt32() != 0x04034b50) throw error;
                fs.Position = 6;
                ushort flags = reader.ReadUInt16();
                if ((flags & 1) != 0 || flags != BitConverter.ToUInt16(header, 8) ||
                    reader.ReadUInt16() != BitConverter.ToUInt16(header, 10)) throw error;
                // Bit 3 permits zero placeholders in the local header.
                if ((flags & 8) != 0)
                {
                    fs.Position = 14;
                    uint localCrc = reader.ReadUInt32();
                    if (localCrc != 0 && localCrc != crc) throw error;
                }
                fs.Position = 26;
                int nameLength = reader.ReadUInt16(), extra = reader.ReadUInt16();
                if (Encoding.ASCII.GetString(reader.ReadBytes(nameLength)) != "region.xaero") throw error;
                long end = fs.Position + extra + entry.CompressedLength;
                if ((flags & 8) == 0)
                {
                    if (end != cd) throw error;
                    fs.Position = 14;
                }
                else
                {
                    fs.Position = end;
                    if (cd - end == 16 && reader.ReadUInt32() != 0x08074b50) throw error;
                    if (cd - fs.Position != 12) throw error;
                }
                if (reader.ReadUInt32() != crc || reader.ReadUInt32() != entry.CompressedLength ||
                    reader.ReadUInt32() != data.Length) throw error;
            }
        }

        public static XaeroRegionVerifyResult VerifyNative(string path)
        {
            if (!string.Equals(Path.GetExtension(path), ".xaero", StringComparison.OrdinalIgnoreCase))
                return VerifyZip(path, true);
            try
            {
                using (var input = File.OpenRead(path))
                using (var reader = new BinaryReader(input))
                    return VerifyBytes(reader.ReadBytes(checked((int)input.Length)), path);
            }
            catch (Exception e) { return new XaeroRegionVerifyResult { SourceLabel = path, ErrorMessage = e.Message }; }
        }

        public static XaeroRegionVerifyResult VerifyZip(string zipPath)
        {
            return VerifyZip(zipPath, false);
        }

        private static XaeroRegionVerifyResult VerifyZip(string zipPath, bool native)
        {
            XaeroRegionVerifyResult result = new XaeroRegionVerifyResult();
            result.SourceLabel = zipPath;
            if (string.IsNullOrEmpty(zipPath) || !File.Exists(zipPath))
            {
                result.ErrorMessage = "ZIP 文件不存在：" + zipPath;
                return result;
            }

            try
            {
                using (FileStream fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    if (zip.Entries.Count != 1)
                    {
                        result.ErrorMessage = "ZIP 条目数量异常：期望 1 (region.xaero)，实际 " + zip.Entries.Count;
                        return result;
                    }
                    ZipArchiveEntry entry = zip.GetEntry("region.xaero");
                    if (entry == null)
                    {
                        result.ErrorMessage = "ZIP 中缺少 region.xaero 条目。";
                        return result;
                    }
                    byte[] bytes;
                    using (Stream es = entry.Open())
                    using (var output = new MemoryStream())
                    {
                        // Never preallocate from the untrusted central-directory length.
                        var buffer = new byte[32768];
                        int n;
                        while ((n = es.Read(buffer, 0, buffer.Length)) != 0)
                        {
                            if (output.Length + n > entry.Length) throw new InvalidDataException("ZIP 解压长度超限。");
                            output.Write(buffer, 0, n);
                        }
                        if (output.Length != entry.Length) throw new InvalidDataException("ZIP 解压长度不符。");
                        bytes = output.ToArray();
                    }
                    CheckContainer(fs, entry, bytes);
                    return VerifyBytes(bytes, zipPath, native);
                }
            }
            catch (Exception ex)
            {
                result.ErrorMessage = "ZIP 读取失败：" + ex.Message;
                return result;
            }
        }

        public static XaeroRegionVerifyResult VerifyBytes(byte[] raw, string label)
        {
            return VerifyBytes(raw, label, false);
        }

        private static XaeroRegionVerifyResult VerifyBytes(byte[] raw, string label, bool native)
        {
            XaeroRegionVerifyResult result = new XaeroRegionVerifyResult();
            result.SourceLabel = label ?? "memory";
            if (raw == null || raw.Length <= 5)
            {
                result.ErrorMessage = "region.xaero 缺少文件头或有效载荷。";
                return result;
            }
            result.RawByteLength = raw.Length;

            try
            {
                int pos = 0;
                byte marker = ReadByte(raw, ref pos);
                if (marker != 0xFF)
                {
                    result.ErrorMessage = "无效文件头标记：期望 0xFF，实际 0x" + marker.ToString("X2");
                    return result;
                }

                int ver = ReadIntBE(raw, ref pos);
                int minor = ver & 0xFFFF;
                int major = (ver >> 16) & 0xFFFF;
                result.RawVersion = ver;
                result.MajorVersion = major;
                result.MinorVersion = minor;

                if (native && ver > 0 && (major > 8 || minor > 8))
                {
                    result.Level = RegionVerificationLevel.PassthroughNewerVersion;
                    result.BytesConsumed = pos;
                    result.IsValid = true;
                    return result;
                }

                if (ver <= 0 || major > 8 || minor > 8 || (major == 0 && minor == 0))
                {
                    result.ErrorMessage = "不支持的 region.xaero 版本：" + ver + " (" + major + "." + minor + ")";
                    return result;
                }

                bool hasCaveLayerFlag = false;
                if (major == 2 && minor >= 5)
                {
                    hasCaveLayerFlag = ReadByte(raw, ref pos) == 1;
                }

                List<string> blockPalette = new List<string>();
                List<string> biomePalette = new List<string>();
                bool[,] seenTileChunks = new bool[8, 8];

                while (pos < raw.Length)
                {
                    byte chunkCoord = ReadByte(raw, ref pos);
                    int cx = (chunkCoord >> 4) & 0xF;
                    int cz = chunkCoord & 0xF;
                    if (cx >= 8 || cz >= 8)
                    {
                        throw new InvalidDataException("TileChunk 坐标越界：(" + cx + "," + cz + ") @ offset " + (pos - 1));
                    }
                    if (seenTileChunks[cx, cz])
                    {
                        throw new InvalidDataException("重复的 TileChunk 坐标：(" + cx + "," + cz + ")");
                    }
                    seenTileChunks[cx, cz] = true;
                    result.TileChunkCount++;

                    for (int tx = 0; tx < 4; tx++)
                    {
                        for (int tz = 0; tz < 4; tz++)
                        {
                            int firstParam = ReadIntBE(raw, ref pos);
                            if (firstParam == -1)
                            {
                                result.EmptyTileCount++;
                                continue;
                            }

                            int localCx = cx * 4 + tx;
                            int localCz = cz * 4 + tz;
                            result.LoadedTileMask[localCx, localCz] = true;
                            result.LoadedTileCount++;
                            long heightSum = 0;

                            for (int bx = 0; bx < 16; bx++)
                            {
                                for (int bz = 0; bz < 16; bz++)
                                {
                                    int p = (bx == 0 && bz == 0) ? firstParam : ReadIntBE(raw, ref pos);

                                    // Block state
                                    if ((p & 1) != 0)
                                    {
                                        if (major == 0)
                                        {
                                            ReadIntBE(raw, ref pos);
                                        }
                                        else if ((p & 2097152) != 0)
                                        {
                                            string blockName = ReadAndValidateBlockNbt(raw, ref pos, major);
                                            blockPalette.Add(blockName);
                                            if (result.SampleBlocks.Count < 16)
                                            {
                                                result.SampleBlocks.Add(blockName);
                                            }
                                        }
                                        else
                                        {
                                            int idx = ReadIntBE(raw, ref pos);
                                            if (idx < 0 || idx >= blockPalette.Count)
                                            {
                                                throw new InvalidDataException(
                                                    "方块调色板索引越界：" + idx + " (palette=" + blockPalette.Count + ") @ offset " + (pos - 4));
                                            }
                                        }
                                    }

                                    // Height
                                    int h;
                                    if ((p & 64) != 0)
                                    {
                                        h = ReadByte(raw, ref pos);
                                    }
                                    else
                                    {
                                        int shift = minor >= 4 ? 25 : 24;
                                        int rawH = ((p >> 12) & 255) | (((p >> shift) & 15) << 8);
                                        h = (rawH << 20) >> 20;
                                    }
                                    heightSum += h;
                                    if (h < result.MinHeight) result.MinHeight = h;
                                    if (h > result.MaxHeight) result.MaxHeight = h;

                                    // TopHeight
                                    if (minor >= 4 && (p & 16777216) != 0)
                                    {
                                        ReadByte(raw, ref pos);
                                    }

                                    // Overlays
                                    bool legacyColor = minor < 5 || (major <= 2 && !hasCaveLayerFlag);
                                    if ((p & 2) != 0)
                                    {
                                        int ovCount = ReadByte(raw, ref pos);
                                        result.OverlayCount += ovCount;
                                        for (int k = 0; k < ovCount; k++)
                                        {
                                            int op = ReadIntBE(raw, ref pos);
                                            if ((op & 1) != 0)
                                            {
                                                if (major == 0)
                                                {
                                                    ReadIntBE(raw, ref pos);
                                                }
                                                else if ((op & 1024) != 0)
                                                {
                                                    string ovName = ReadAndValidateBlockNbt(raw, ref pos, major);
                                                    blockPalette.Add(ovName);
                                                }
                                                else
                                                {
                                                    int oIdx = ReadIntBE(raw, ref pos);
                                                    if (oIdx < 0 || oIdx >= blockPalette.Count)
                                                    {
                                                        throw new InvalidDataException(
                                                            "Overlay 方块调色板索引越界：" + oIdx + " (palette=" + blockPalette.Count + ") @ offset " + (pos - 4));
                                                    }
                                                }
                                            }
                                            if (minor < 1 && (op & 2) != 0)
                                            {
                                                ReadIntBE(raw, ref pos);
                                            }
                                            int colorMode = legacyColor ? ((op >> 8) & 3) : 0;
                                            if (colorMode == 2 || (op & 4) != 0)
                                            {
                                                ReadIntBE(raw, ref pos);
                                            }
                                            if (minor < 8 && (op & 8) != 0)
                                            {
                                                ReadIntBE(raw, ref pos);
                                            }
                                        }
                                    }

                                    int pColorMode = legacyColor ? ((p >> 2) & 3) : 0;
                                    if (pColorMode == 3)
                                    {
                                        ReadIntBE(raw, ref pos);
                                    }

                                    // Biome
                                    if ((pColorMode != 0 && pColorMode != 3) || (p & 1048576) != 0)
                                    {
                                        if (major < 4)
                                        {
                                            int bmByte = ReadByte(raw, ref pos);
                                            if (minor >= 3 && bmByte >= 255)
                                            {
                                                ReadIntBE(raw, ref pos);
                                            }
                                        }
                                        else if ((p & 4194304) != 0)
                                        {
                                            string biomeName;
                                            if ((p & 8388608) != 0)
                                            {
                                                biomeName = "legacy_id:" + ReadIntBE(raw, ref pos);
                                            }
                                            else
                                            {
                                                biomeName = ReadJavaUtf(raw, ref pos);
                                            }
                                            biomePalette.Add(biomeName);
                                            result.BiomesSeen.Add(biomeName);
                                            if (result.SampleBiomes.Count < 16)
                                            {
                                                result.SampleBiomes.Add(biomeName);
                                            }
                                        }
                                        else
                                        {
                                            int bIdx = ReadIntBE(raw, ref pos);
                                            if (bIdx < 0 || bIdx >= biomePalette.Count)
                                            {
                                                throw new InvalidDataException(
                                                    "群系调色板索引越界：" + bIdx + " (palette=" + biomePalette.Count + ") @ offset " + (pos - 4));
                                            }
                                        }
                                    }

                                    if (minor == 2 && (p & 16) != 0)
                                    {
                                        ReadByte(raw, ref pos);
                                    }
                                }
                            }

                            result.TileMeanHeights[localCx, localCz] = heightSum / 256.0;

                            if (minor >= 4)
                            {
                                ReadByte(raw, ref pos); // worldInterpretationVersion
                            }
                            if (minor >= 6)
                            {
                                ReadIntBE(raw, ref pos); // writtenCaveStart
                                if (minor >= 7)
                                {
                                    ReadByte(raw, ref pos); // writtenCaveDepth
                                }
                            }
                        }
                    }
                }

                result.BytesConsumed = pos;
                result.BlockPaletteCount = blockPalette.Count;
                result.BiomePaletteCount = biomePalette.Count;

                if (pos != raw.Length)
                {
                    result.ErrorMessage = "未精确消费到流尾：pos=" + pos + ", length=" + raw.Length;
                    return result;
                }

                result.IsValid = true;
                return result;
            }
            catch (Exception ex)
            {
                result.ErrorMessage = ex.Message;
                return result;
            }
        }

        private static string ReadAndValidateBlockNbt(byte[] raw, ref int pos, int major)
        {
            byte rootType = ReadByte(raw, ref pos);
            if (rootType != NbtReader.TagCompound)
            {
                throw new InvalidDataException("方块 NBT 根类型异常：期望 10，实际 " + rootType + " @ offset " + (pos - 1));
            }
            ushort rootNameLen = ReadUShortBE(raw, ref pos);
            if (pos + rootNameLen > raw.Length)
            {
                throw new EndOfStreamException("方块 NBT 根名称越界");
            }
            pos += rootNameLen;

            int compoundStart = pos;
            int compoundEnd = NbtReader.Skip(raw, compoundStart, NbtReader.TagCompound);
            List<NbtTag> fields = NbtReader.Children(raw, compoundStart);
            if (NbtReader.Find(fields, string.Empty) != null)
            {
                throw new InvalidDataException("方块 NBT 包含未规范化的异构包装键 @ offset " + compoundStart);
            }
            string key = major >= 8 ? "id" : "Name";
            NbtTag nameTag = NbtReader.Find(fields, key);
            if (nameTag == null || nameTag.Type != NbtReader.TagString)
            {
                throw new InvalidDataException("方块 NBT 缺少 " + key + " 字符串标签 @ offset " + compoundStart);
            }
            string wrongPropsKey = major >= 8 ? "Properties" : "properties";
            if (NbtReader.Find(fields, wrongPropsKey) != null)
            {
                throw new InvalidDataException("方块 NBT 属性键与版本不匹配：" + wrongPropsKey + " @ offset " + compoundStart);
            }
            string propsKey = major >= 8 ? "properties" : "Properties";
            NbtTag propsTag = NbtReader.Find(fields, propsKey);
            if (propsTag != null && propsTag.Type != NbtReader.TagCompound)
            {
                throw new InvalidDataException("方块 NBT 属性标签类型异常：" + propsKey + " @ offset " + compoundStart);
            }
            string blockName = NbtReader.ReadString(raw, nameTag.Start);
            pos = compoundEnd;
            return blockName;
        }

        private static byte ReadByte(byte[] raw, ref int pos)
        {
            if (pos >= raw.Length)
            {
                throw new EndOfStreamException("数据意外截断 @ offset " + pos);
            }
            return raw[pos++];
        }

        private static ushort ReadUShortBE(byte[] raw, ref int pos)
        {
            if (pos + 2 > raw.Length)
            {
                throw new EndOfStreamException("UShort 意外截断 @ offset " + pos);
            }
            ushort v = (ushort)((raw[pos] << 8) | raw[pos + 1]);
            pos += 2;
            return v;
        }

        private static int ReadIntBE(byte[] raw, ref int pos)
        {
            if (pos + 4 > raw.Length)
            {
                throw new EndOfStreamException("Int32 意外截断 @ offset " + pos);
            }
            int v = (raw[pos] << 24) | (raw[pos + 1] << 16) | (raw[pos + 2] << 8) | raw[pos + 3];
            pos += 4;
            return v;
        }

        private static string ReadJavaUtf(byte[] raw, ref int pos)
        {
            ushort len = ReadUShortBE(raw, ref pos);
            if (pos + len > raw.Length)
            {
                throw new EndOfStreamException("Java UTF 字符串截断 @ offset " + pos);
            }
            string s = Encoding.UTF8.GetString(raw, pos, len);
            pos += len;
            return s;
        }
    }
}
