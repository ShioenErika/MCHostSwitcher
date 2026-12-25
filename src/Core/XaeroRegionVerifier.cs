using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace MCHostSwitcher.Core
{
    public sealed class XaeroRegionVerifyResult
    {
        public bool IsValid { get; set; }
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
        public static XaeroRegionVerifyResult VerifyZip(string zipPath)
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
                using (FileStream fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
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
                    using (Stream es = entry.Open())
                    using (MemoryStream ms = new MemoryStream())
                    {
                        es.CopyTo(ms);
                        return VerifyBytes(ms.ToArray(), zipPath);
                    }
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
            XaeroRegionVerifyResult result = new XaeroRegionVerifyResult();
            result.SourceLabel = label ?? "memory";
            if (raw == null || raw.Length < 5)
            {
                result.ErrorMessage = "region.xaero 数据过短（< 5 字节）。";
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

                if (ver <= 0 || major > 6 || minor > 8 || (major == 0 && minor == 0))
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
                                            string blockName = ReadAndValidateBlockNbt(raw, ref pos);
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
                                                    string ovName = ReadAndValidateBlockNbt(raw, ref pos);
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

        private static string ReadAndValidateBlockNbt(byte[] raw, ref int pos)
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
            NbtTag nameTag = NbtReader.Find(fields, "Name");
            if (nameTag == null || nameTag.Type != NbtReader.TagString)
            {
                throw new InvalidDataException("方块 NBT 缺少 Name 字符串标签 @ offset " + compoundStart);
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
