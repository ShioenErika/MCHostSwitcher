using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace MCHostSwitcher.Core
{
    public sealed class XaeroRegionWriteResult
    {
        public bool Written { get; set; }
        public string OutputZipPath { get; set; }
        public int LoadedTileCount { get; set; }
        public int BlockPaletteCount { get; set; }
        public int BiomePaletteCount { get; set; }
        public long RawByteCount { get; set; }
    }

    /// <summary>
    /// Writes Xaero World Map region.xaero v4.8, v6.8, v7.8, or v8.8
    /// into standard &lt;rx&gt;_&lt;rz&gt;.zip archives with single entry "region.xaero".
    /// </summary>
    public static class XaeroRegionWriter
    {
        public const int LegacyFormatVersion = 262152; // (4 << 16) | 8
        public const int FormatVersion = 393224; // (6 << 16) | 8
        public const int V7FormatVersion = 458760; // (7 << 16) | 8
        public const int V8FormatVersion = 524296; // (8 << 16) | 8
        public const int DataVersion118 = 2860;
        public const int DataVersion1215 = 4325;
        public const int DataVersion263 = 5023;
        public const byte HeaderMarker = 0xFF;
        public const byte WorldInterpretationVersion = 1;
        public const int SurfaceCaveStart = int.MaxValue;
        public const byte DefaultCaveDepth = 32;

        private const int FlagNotGrass = 1;
        private const int FlagHasOverlays = 2;
        private const int FlagHasBiome = 1048576;
        private const int FlagNewBlockPalette = 2097152;
        private const int FlagNewBiomePalette = 4194304;
        private const int FlagDifferentTopHeight = 16777216;

        private const int OverlayFlagNotWater = 1;
        private const int OverlayFlagNewBlockPalette = 1024;

        public static XaeroRegionWriteResult WriteRegionZip(ScannedRegion region, string outputZipPath, int? formatVersion = null)
        {
            XaeroRegionWriteResult stats = new XaeroRegionWriteResult();
            stats.OutputZipPath = outputZipPath;
            if (region == null || region.LoadedTileCount <= 0)
            {
                return stats;
            }

            string dir = Path.GetDirectoryName(outputZipPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            byte[] raw = EncodeRegionBytes(region, stats, formatVersion);
            stats.RawByteCount = raw.Length;

            string tempPath = outputZipPath + ".tmp";
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }

                using (FileStream fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Create, false))
                {
                    ZipArchiveEntry entry = zip.CreateEntry("region.xaero", CompressionLevel.Optimal);
                    using (Stream entryStream = entry.Open())
                    {
                        entryStream.Write(raw, 0, raw.Length);
                    }
                }

                if (File.Exists(outputZipPath))
                {
                    File.Delete(outputZipPath);
                }
                File.Move(tempPath, outputZipPath);
                stats.Written = true;
                return stats;
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                throw;
            }
        }

        public static int SelectOfflineFormatVersion(ScannedRegion scanned, int worldDataVersion)
        {
            int maxChunkDv = scanned != null ? scanned.MaxChunkDataVersion : 0;
            int effectiveDv = Math.Max(worldDataVersion, maxChunkDv);
            if ((scanned != null && scanned.UsesV8ChunkFormat) || effectiveDv >= DataVersion263)
            {
                return V8FormatVersion;
            }
            if (effectiveDv >= DataVersion1215)
            {
                return V7FormatVersion;
            }
            if (scanned != null && scanned.LegacyOnly && worldDataVersion < DataVersion118 && maxChunkDv < DataVersion118)
            {
                return LegacyFormatVersion;
            }
            return FormatVersion;
        }

        public static byte[] EncodeRegionBytes(ScannedRegion region, XaeroRegionWriteResult stats,
            int? formatVersion = null)
        {
            int version = formatVersion ?? SelectOfflineFormatVersion(region, -1);
            if (version != LegacyFormatVersion && version != FormatVersion &&
                version != V7FormatVersion && version != V8FormatVersion)
                throw new ArgumentOutOfRangeException("formatVersion");
            bool useV8Keys = version == V8FormatVersion;
            Dictionary<string, int> blockPalette = new Dictionary<string, int>(StringComparer.Ordinal);
            Dictionary<string, int> biomePalette = new Dictionary<string, int>(StringComparer.Ordinal);

            using (MemoryStream ms = new MemoryStream(262144))
            {
                ms.WriteByte(HeaderMarker);
                WriteIntBE(ms, version);

                int loadedTiles = 0;
                for (int chunkX = 0; chunkX < 8; chunkX++)
                {
                    for (int chunkZ = 0; chunkZ < 8; chunkZ++)
                    {
                        bool anyTile = false;
                        for (int tx = 0; tx < 4 && !anyTile; tx++)
                        {
                            for (int tz = 0; tz < 4; tz++)
                            {
                                if (region.Tiles[chunkX * 4 + tx, chunkZ * 4 + tz] != null)
                                {
                                    anyTile = true;
                                    break;
                                }
                            }
                        }
                        if (!anyTile)
                        {
                            continue;
                        }

                        ms.WriteByte((byte)((chunkX << 4) | chunkZ));

                        for (int tx = 0; tx < 4; tx++)
                        {
                            for (int tz = 0; tz < 4; tz++)
                            {
                                ScannedTile tile = region.Tiles[chunkX * 4 + tx, chunkZ * 4 + tz];
                                if (tile == null)
                                {
                                    WriteIntBE(ms, -1);
                                    continue;
                                }

                                loadedTiles++;
                                for (int bx = 0; bx < 16; bx++)
                                {
                                    for (int bz = 0; bz < 16; bz++)
                                    {
                                        ScannedPixel px = tile.Pixels[bx, bz];
                                        WritePixel(ms, px, blockPalette, biomePalette, useV8Keys);
                                    }
                                }

                                ms.WriteByte(WorldInterpretationVersion);
                                WriteIntBE(ms, SurfaceCaveStart);
                                ms.WriteByte(DefaultCaveDepth);
                            }
                        }
                    }
                }

                if (stats != null)
                {
                    stats.LoadedTileCount = loadedTiles;
                    stats.BlockPaletteCount = blockPalette.Count;
                    stats.BiomePaletteCount = biomePalette.Count;
                }
                return ms.ToArray();
            }
        }

        private static void WritePixel(
            Stream s,
            ScannedPixel px,
            Dictionary<string, int> blockPalette,
            Dictionary<string, int> biomePalette,
            bool useV8Keys)
        {
            BlockStateEntry state = (px != null && px.State != null) ? px.State : BlockStateEntry.Air;
            bool isGrass = state.IsGrassBlockDefault;
            bool hasOverlays = px != null && px.Overlays != null && px.Overlays.Length > 0;
            string biome = (px != null && !string.IsNullOrEmpty(px.Biome)) ? px.Biome : null;
            int height = px != null ? px.Height : 0;
            if (height < -2048) height = -2048;
            if (height > 2047) height = 2047;
            int topHeight = px != null ? px.TopHeight : height;
            int light = px != null ? (px.Light & 0xF) : 0;

            // v6.8 stores topHeight as a single unsigned byte when different from height
            bool writeTopHeight = (topHeight != height && topHeight >= 0 && topHeight <= 255);

            int parameters = 0;
            int blockPalIdx = -1;
            bool isNewBlock = false;
            if (!isGrass)
            {
                parameters |= FlagNotGrass;
                if (blockPalette.TryGetValue(state.CanonicalKey, out blockPalIdx))
                {
                    isNewBlock = false;
                }
                else
                {
                    isNewBlock = true;
                    parameters |= FlagNewBlockPalette;
                }
            }

            if (hasOverlays)
            {
                parameters |= FlagHasOverlays;
            }

            parameters |= (light << 8);
            parameters |= ((height & 0xFF) << 12);
            parameters |= (((height >> 8) & 0xF) << 25);

            if (writeTopHeight)
            {
                parameters |= FlagDifferentTopHeight;
            }

            int biomePalIdx = -1;
            bool isNewBiome = false;
            if (biome != null)
            {
                parameters |= FlagHasBiome;
                if (biomePalette.TryGetValue(biome, out biomePalIdx))
                {
                    isNewBiome = false;
                }
                else
                {
                    isNewBiome = true;
                    parameters |= FlagNewBiomePalette;
                }
            }

            WriteIntBE(s, parameters);

            if (!isGrass)
            {
                if (isNewBlock)
                {
                    WriteUnnamedCompoundNbt(s, NormalizeBlockStatePayload(state, useV8Keys));
                    blockPalette[state.CanonicalKey] = blockPalette.Count;
                }
                else
                {
                    WriteIntBE(s, blockPalIdx);
                }
            }

            if (writeTopHeight)
            {
                s.WriteByte((byte)topHeight);
            }

            if (hasOverlays)
            {
                int ovCount = px.Overlays.Length;
                if (ovCount > 255) ovCount = 255;
                s.WriteByte((byte)ovCount);
                for (int i = 0; i < ovCount; i++)
                {
                    WriteOverlay(s, px.Overlays[i], blockPalette, useV8Keys);
                }
            }

            if (biome != null)
            {
                if (isNewBiome)
                {
                    WriteJavaUtf(s, biome);
                    biomePalette[biome] = biomePalette.Count;
                }
                else
                {
                    WriteIntBE(s, biomePalIdx);
                }
            }
        }

        private static void WriteOverlay(Stream s, ScannedOverlay ov, Dictionary<string, int> blockPalette, bool useV8Keys)
        {
            BlockStateEntry state = (ov != null && ov.State != null) ? ov.State : BlockStateEntry.Water;
            bool isWater = state.IsWater;
            int opacity = ov != null ? ov.Opacity : 1;
            if (opacity < 1) opacity = 1;
            if (opacity > 15) opacity = 15;
            int light = ov != null ? (ov.Light & 0xF) : 0;

            int op = 0;
            int palIdx = -1;
            bool isNew = false;
            if (!isWater)
            {
                op |= OverlayFlagNotWater;
                if (blockPalette.TryGetValue(state.CanonicalKey, out palIdx))
                {
                    isNew = false;
                }
                else
                {
                    isNew = true;
                    op |= OverlayFlagNewBlockPalette;
                }
            }
            op |= (light << 4);
            op |= (opacity << 11);

            WriteIntBE(s, op);

            if (!isWater)
            {
                if (isNew)
                {
                    WriteUnnamedCompoundNbt(s, NormalizeBlockStatePayload(state, useV8Keys));
                    blockPalette[state.CanonicalKey] = blockPalette.Count;
                }
                else
                {
                    WriteIntBE(s, palIdx);
                }
            }
        }

        private static byte[] NormalizeBlockStatePayload(BlockStateEntry state, bool useV8Keys)
        {
            string targetNameKey = useV8Keys ? "id" : "Name";
            string targetPropsKey = useV8Keys ? "properties" : "Properties";
            string blockName = (state != null && !string.IsNullOrEmpty(state.Name)) ? state.Name : "minecraft:air";
            byte[] raw = state != null ? state.RawCompoundPayload : null;

            NbtTag propsTag = null;
            if (raw != null && raw.Length > 0)
            {
                List<NbtTag> fields = NbtReader.Children(raw, 0);
                if (fields.Count == 1 && fields[0].Name.Length == 0 && fields[0].Type == NbtReader.TagString)
                {
                    string wrapped = NbtReader.ReadString(raw, fields[0].Start);
                    if (!string.IsNullOrEmpty(wrapped))
                    {
                        blockName = wrapped;
                    }
                }
                else
                {
                    NbtTag nTag = NbtReader.Find(fields, "id") ?? NbtReader.Find(fields, "Name");
                    if (nTag != null && nTag.Type == NbtReader.TagString)
                    {
                        string parsedName = NbtReader.ReadString(raw, nTag.Start);
                        if (!string.IsNullOrEmpty(parsedName))
                        {
                            blockName = parsedName;
                        }
                    }

                    NbtTag pTag = NbtReader.Find(fields, "properties") ?? NbtReader.Find(fields, "Properties");
                    if (pTag != null && pTag.Type == NbtReader.TagCompound && pTag.End - pTag.Start > 1)
                    {
                        propsTag = pTag;
                    }

                    bool hasExactName = nTag != null && string.Equals(nTag.Name, targetNameKey, StringComparison.Ordinal) &&
                        NbtReader.Find(fields, useV8Keys ? "Name" : "id") == null;
                    bool hasExactProps = (propsTag == null &&
                        NbtReader.Find(fields, "Properties") == null &&
                        NbtReader.Find(fields, "properties") == null) ||
                        (propsTag != null && string.Equals(propsTag.Name, targetPropsKey, StringComparison.Ordinal) &&
                        NbtReader.Find(fields, useV8Keys ? "Properties" : "properties") == null);
                    bool hasEmptyKey = NbtReader.Find(fields, string.Empty) != null;
                    if (hasExactName && hasExactProps && !hasEmptyKey && fields.Count == (propsTag != null ? 2 : 1))
                    {
                        return raw;
                    }
                }
            }

            byte[] keyBytes = Encoding.UTF8.GetBytes(targetNameKey);
            byte[] valBytes = Encoding.UTF8.GetBytes(blockName);
            int propsPayloadLen = propsTag != null ? (propsTag.End - propsTag.Start) : 0;
            byte[] propsKeyBytes = propsTag != null ? Encoding.UTF8.GetBytes(targetPropsKey) : null;

            int totalLen = 1 + 2 + keyBytes.Length + 2 + valBytes.Length + 1;
            if (propsTag != null)
            {
                totalLen += 1 + 2 + propsKeyBytes.Length + propsPayloadLen;
            }

            byte[] output = new byte[totalLen];
            int p = 0;
            output[p++] = NbtReader.TagString;
            output[p++] = (byte)((keyBytes.Length >> 8) & 0xFF);
            output[p++] = (byte)(keyBytes.Length & 0xFF);
            Buffer.BlockCopy(keyBytes, 0, output, p, keyBytes.Length);
            p += keyBytes.Length;
            output[p++] = (byte)((valBytes.Length >> 8) & 0xFF);
            output[p++] = (byte)(valBytes.Length & 0xFF);
            Buffer.BlockCopy(valBytes, 0, output, p, valBytes.Length);
            p += valBytes.Length;

            if (propsTag != null)
            {
                output[p++] = NbtReader.TagCompound;
                output[p++] = (byte)((propsKeyBytes.Length >> 8) & 0xFF);
                output[p++] = (byte)(propsKeyBytes.Length & 0xFF);
                Buffer.BlockCopy(propsKeyBytes, 0, output, p, propsKeyBytes.Length);
                p += propsKeyBytes.Length;
                Buffer.BlockCopy(raw, propsTag.Start, output, p, propsPayloadLen);
                p += propsPayloadLen;
            }

            output[p] = NbtReader.TagEnd;
            return output;
        }

        private static void WriteUnnamedCompoundNbt(Stream s, byte[] rawCompoundPayload)
        {
            s.WriteByte(NbtReader.TagCompound);
            s.WriteByte(0);
            s.WriteByte(0);
            s.Write(rawCompoundPayload, 0, rawCompoundPayload.Length);
        }

        private static void WriteJavaUtf(Stream s, string value)
        {
            byte[] utf = Encoding.UTF8.GetBytes(value ?? string.Empty);
            if (utf.Length > 65535)
            {
                throw new InvalidDataException("UTF-8 字符串超出 Java writeUTF 长度限制：" + utf.Length);
            }
            s.WriteByte((byte)((utf.Length >> 8) & 0xFF));
            s.WriteByte((byte)(utf.Length & 0xFF));
            s.Write(utf, 0, utf.Length);
        }

        private static void WriteIntBE(Stream s, int value)
        {
            s.WriteByte((byte)((value >> 24) & 0xFF));
            s.WriteByte((byte)((value >> 16) & 0xFF));
            s.WriteByte((byte)((value >> 8) & 0xFF));
            s.WriteByte((byte)(value & 0xFF));
        }
    }
}
