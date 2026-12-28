using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Threading;

namespace MCHostSwitcher.Core
{
    public sealed class RegionFileEntry
    {
        public string FilePath { get; set; }
        public int RegionX { get; set; }
        public int RegionZ { get; set; }
        public long FileLength { get; set; }
    }

    public sealed class BlockStateEntry
    {
        public string Name { get; set; }
        /// <summary>
        /// Exact CompoundTag payload bytes (excluding root 0x0A + root name length, including closing 0x00).
        /// </summary>
        public byte[] RawCompoundPayload { get; set; }
        public string CanonicalKey { get; set; }
        public bool IsGrassBlockDefault { get; set; }
        public bool IsWater { get; set; }
        public bool IsWaterlogged { get; set; }

        public static readonly BlockStateEntry Air = CreateSimple("minecraft:air");
        public static readonly BlockStateEntry Water = CreateSimple("minecraft:water");
        public static readonly BlockStateEntry GrassBlock = CreateSimple("minecraft:grass_block");

        public static BlockStateEntry CreateSimple(string name)
        {
            byte[] nameBytes = System.Text.Encoding.UTF8.GetBytes(name ?? "minecraft:air");
            // TAG_String "Name" + length + bytes + TAG_End
            byte[] payload = new byte[1 + 2 + 4 + 2 + nameBytes.Length + 1];
            int p = 0;
            payload[p++] = NbtReader.TagString;
            payload[p++] = 0;
            payload[p++] = 4;
            payload[p++] = (byte)'N';
            payload[p++] = (byte)'a';
            payload[p++] = (byte)'m';
            payload[p++] = (byte)'e';
            payload[p++] = (byte)((nameBytes.Length >> 8) & 0xFF);
            payload[p++] = (byte)(nameBytes.Length & 0xFF);
            Buffer.BlockCopy(nameBytes, 0, payload, p, nameBytes.Length);
            p += nameBytes.Length;
            payload[p] = NbtReader.TagEnd;

            BlockStateEntry entry = new BlockStateEntry();
            entry.Name = name ?? "minecraft:air";
            entry.RawCompoundPayload = payload;
            entry.CanonicalKey = entry.Name;
            entry.IsGrassBlockDefault = string.Equals(entry.Name, "minecraft:grass_block", StringComparison.Ordinal);
            entry.IsWater = string.Equals(entry.Name, "minecraft:water", StringComparison.Ordinal);
            entry.IsWaterlogged = false;
            return entry;
        }
    }

    public sealed class AnvilSection
    {
        public int SectionY { get; set; }
        public BlockStateEntry[] BlockPalette { get; set; }
        public long[] BlockData { get; set; }
        public int BlockBitsPerEntry { get; set; }
        public int BlockEntriesPerLong { get; set; }
        public ulong BlockMask { get; set; }

        public string[] BiomePalette { get; set; }
        public long[] BiomeData { get; set; }
        public int BiomeBitsPerEntry { get; set; }
        public int BiomeEntriesPerLong { get; set; }
        public ulong BiomeMask { get; set; }

        public byte[] BlockLight { get; set; }
        public byte[] SkyLight { get; set; }

        public bool HasValidBlockStates
        {
            get { return BlockPalette != null && BlockPalette.Length > 0; }
        }

        public bool HasNonAirBlocks
        {
            get
            {
                if (BlockPalette == null || BlockPalette.Length == 0)
                {
                    return false;
                }
                if (BlockPalette.Length == 1)
                {
                    string n = BlockPalette[0].Name;
                    return !string.Equals(n, "minecraft:air", StringComparison.Ordinal) &&
                           !string.Equals(n, "minecraft:cave_air", StringComparison.Ordinal) &&
                           !string.Equals(n, "minecraft:void_air", StringComparison.Ordinal);
                }
                return true;
            }
        }

        public int GetBlockPaletteIndex(int x, int localY, int z)
        {
            if (BlockPalette == null || BlockPalette.Length <= 1 || BlockData == null || BlockEntriesPerLong <= 0)
            {
                return 0;
            }
            int index = (localY << 8) | (z << 4) | x;
            int longIdx = index / BlockEntriesPerLong;
            if (longIdx < 0 || longIdx >= BlockData.Length)
            {
                return 0;
            }
            int bitOff = (index - longIdx * BlockEntriesPerLong) * BlockBitsPerEntry;
            int paletteIdx = (int)(((ulong)BlockData[longIdx] >> bitOff) & BlockMask);
            if (paletteIdx < 0 || paletteIdx >= BlockPalette.Length)
            {
                return 0;
            }
            return paletteIdx;
        }

        public BlockStateEntry GetBlockState(int x, int localY, int z)
        {
            if (BlockPalette == null || BlockPalette.Length == 0)
            {
                return BlockStateEntry.Air;
            }
            return BlockPalette[GetBlockPaletteIndex(x, localY, z)];
        }

        public string GetBiome(int x, int localY, int z)
        {
            if (BiomePalette == null || BiomePalette.Length == 0)
            {
                return null;
            }
            if (BiomePalette.Length == 1 || BiomeData == null || BiomeEntriesPerLong <= 0)
            {
                return BiomePalette[0];
            }
            int index = ((localY >> 2) << 4) | ((z >> 2) << 2) | (x >> 2);
            int longIdx = index / BiomeEntriesPerLong;
            if (longIdx < 0 || longIdx >= BiomeData.Length)
            {
                return BiomePalette[0];
            }
            int bitOff = (index - longIdx * BiomeEntriesPerLong) * BiomeBitsPerEntry;
            int paletteIdx = (int)(((ulong)BiomeData[longIdx] >> bitOff) & BiomeMask);
            if (paletteIdx < 0 || paletteIdx >= BiomePalette.Length)
            {
                return BiomePalette[0];
            }
            return BiomePalette[paletteIdx];
        }

        public byte GetBlockLight(int x, int localY, int z)
        {
            if (BlockLight == null || BlockLight.Length != 2048)
            {
                return 0;
            }
            int index = (localY << 8) | (z << 4) | x;
            return GetNibble(BlockLight, index);
        }

        public byte GetSkyLight(int x, int localY, int z)
        {
            if (SkyLight == null || SkyLight.Length != 2048)
            {
                return 0;
            }
            int index = (localY << 8) | (z << 4) | x;
            return GetNibble(SkyLight, index);
        }

        public static byte GetNibble(byte[] arr, int index)
        {
            int byteIdx = index >> 1;
            if (byteIdx < 0 || byteIdx >= arr.Length)
            {
                return 0;
            }
            byte val = arr[byteIdx];
            return (byte)((index & 1) == 0 ? (val & 0x0F) : ((val >> 4) & 0x0F));
        }

        public static int CeilLog2(int value)
        {
            if (value <= 1)
            {
                return 0;
            }
            int bits = 0;
            int v = value - 1;
            while (v > 0)
            {
                v >>= 1;
                bits++;
            }
            return bits;
        }
    }

    public sealed class AnvilChunk
    {
        public int DataVersion { get; set; }
        public string Status { get; set; }
        public int XPos { get; set; }
        public int ZPos { get; set; }
        public int YPos { get; set; }
        public bool HasYPos { get; set; }
        public List<AnvilSection> Sections { get; private set; }

        public AnvilChunk()
        {
            Sections = new List<AnvilSection>();
        }
    }

    public sealed class AnvilRegionReadSummary
    {
        public int TotalSlotsPresent { get; set; }
        public int LoadedChunks { get; set; }
        public int SkippedIncompleteChunks { get; set; }
        public int CorruptedChunks { get; set; }
        public List<string> Errors { get; private set; }

        public AnvilRegionReadSummary()
        {
            Errors = new List<string>();
        }
    }

    public static class DimensionRegionLocator
    {
        private static readonly Regex RegionFileRegex = new Regex(
            @"^r\.(-?[0-9]+)\.(-?[0-9]+)\.mca$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex DimFolderRegex = new Regex(
            @"^DIM(-?[0-9]+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string ResolveRegionDirectory(string worldSaveDir, string xaeroDimFolder)
        {
            if (string.IsNullOrWhiteSpace(worldSaveDir) || string.IsNullOrWhiteSpace(xaeroDimFolder))
            {
                return null;
            }
            string vanilla = string.Equals(xaeroDimFolder, "null", StringComparison.OrdinalIgnoreCase) ? "overworld" :
                string.Equals(xaeroDimFolder, "DIM-1", StringComparison.OrdinalIgnoreCase) ? "the_nether" :
                string.Equals(xaeroDimFolder, "DIM1", StringComparison.OrdinalIgnoreCase) ? "the_end" : null;
            if (vanilla != null)
            {
                string modern = Path.Combine(worldSaveDir, "dimensions", "minecraft", vanilla, "region");
                string old = vanilla == "overworld" ? Path.Combine(worldSaveDir, "region") :
                    Path.Combine(worldSaveDir, xaeroDimFolder, "region");
                if (!BackupPaths.Safe(modern) || !BackupPaths.Safe(old)) return null;
                if (!Directory.Exists(modern)) return old;
                if (Directory.Exists(old) && Directory.EnumerateFiles(old, "r.*.*.mca").Any() &&
                    Directory.EnumerateFiles(modern, "r.*.*.mca").Any())
                    throw new IOException("新旧区域目录同时存在地形数据，请核对世界：" + vanilla);
                return Directory.Exists(old) && Directory.EnumerateFiles(old, "r.*.*.mca").Any() ? old : modern;
            }
            if (DimFolderRegex.IsMatch(xaeroDimFolder))
            {
                return Path.Combine(worldSaveDir, xaeroDimFolder, "region");
            }

            int dollarIdx = xaeroDimFolder.IndexOf('$');
            if (dollarIdx <= 0 || dollarIdx >= xaeroDimFolder.Length - 1)
            {
                return null;
            }

            string ns = xaeroDimFolder.Substring(0, dollarIdx);
            string pathEncoded = xaeroDimFolder.Substring(dollarIdx + 1);
            string[] segments = pathEncoded.Split(new char[] { '%' }, StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                return null;
            }

            string current = Path.Combine(worldSaveDir, "dimensions", ns);
            for (int i = 0; i < segments.Length; i++)
            {
                current = Path.Combine(current, segments[i]);
            }
            return Path.Combine(current, "region");
        }

        public static bool TryParseRegionFileName(string fileName, out int regionX, out int regionZ)
        {
            regionX = 0;
            regionZ = 0;
            if (string.IsNullOrEmpty(fileName))
            {
                return false;
            }
            Match m = RegionFileRegex.Match(fileName);
            if (!m.Success)
            {
                return false;
            }
            return int.TryParse(m.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out regionX) &&
                   int.TryParse(m.Groups[2].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out regionZ);
        }

        public static List<RegionFileEntry> FindNonEmptyRegionFiles(string regionDir)
        {
            List<RegionFileEntry> results = new List<RegionFileEntry>();
            if (string.IsNullOrEmpty(regionDir) || !Directory.Exists(regionDir))
            {
                return results;
            }
            string[] files = Directory.GetFiles(regionDir, "r.*.*.mca");
            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                int rx, rz;
                if (!TryParseRegionFileName(Path.GetFileName(file), out rx, out rz))
                {
                    continue;
                }
                FileInfo fi = new FileInfo(file);
                if (fi.Length <= 8192)
                {
                    continue;
                }
                RegionFileEntry entry = new RegionFileEntry();
                entry.FilePath = file;
                entry.RegionX = rx;
                entry.RegionZ = rz;
                entry.FileLength = fi.Length;
                results.Add(entry);
            }
            results.Sort(delegate(RegionFileEntry a, RegionFileEntry b)
            {
                int cmp = a.RegionX.CompareTo(b.RegionX);
                return cmp != 0 ? cmp : a.RegionZ.CompareTo(b.RegionZ);
            });
            return results;
        }

        public static string ResolveDimensionTypeId(
            string worldSaveDir,
            string xaeroRoot,
            string saveName,
            string xaeroDimFolder)
        {
            // 1. Check world-map/<save>/<dim>/dimension_config.txt
            if (!string.IsNullOrEmpty(xaeroRoot) && !string.IsNullOrEmpty(saveName) && !string.IsNullOrEmpty(xaeroDimFolder))
            {
                string dimCfg = Path.Combine(xaeroRoot, "world-map", saveName, xaeroDimFolder, "dimension_config.txt");
                if (File.Exists(dimCfg))
                {
                    try
                    {
                        foreach (string line in File.ReadAllLines(dimCfg))
                        {
                            string t = line.Trim();
                            if (t.StartsWith("dimensionTypeId:", StringComparison.Ordinal))
                            {
                                string val = t.Substring("dimensionTypeId:".Length).Trim();
                                if (!string.IsNullOrEmpty(val))
                                {
                                    return val;
                                }
                            }
                        }
                    }
                    catch (Exception) { }
                }

                // 2. Check minimap/<save>/config.txt
                string mmCfg = Path.Combine(xaeroRoot, "minimap", saveName, "config.txt");
                if (File.Exists(mmCfg))
                {
                    string wmKey = XaeroConversionService.GetWorldMapConnectionDimKey(xaeroDimFolder);
                    string prefix = "dimensionType:" + wmKey + ":";
                    try
                    {
                        foreach (string line in File.ReadAllLines(mmCfg))
                        {
                            string t = line.Trim();
                            if (t.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                            {
                                string encodedType = t.Substring(prefix.Length).Trim();
                                if (!string.IsNullOrEmpty(encodedType))
                                {
                                    return encodedType.Replace('$', ':');
                                }
                            }
                        }
                    }
                    catch (Exception) { }
                }
            }

            // 3. Check level.dat WorldGenSettings.dimensions.<colonId>.type
            bool inlineCeiling;
            string levelType = ReadLevelDatDimensionType(worldSaveDir, xaeroDimFolder, out inlineCeiling);
            if (!string.IsNullOrEmpty(levelType))
            {
                return levelType;
            }

            // 4. Vanilla defaults & fallback to colon-separated dimension id
            if (string.Equals(xaeroDimFolder, "null", StringComparison.OrdinalIgnoreCase))
            {
                return "minecraft:overworld";
            }
            if (string.Equals(xaeroDimFolder, "DIM-1", StringComparison.OrdinalIgnoreCase))
            {
                return "minecraft:the_nether";
            }
            if (string.Equals(xaeroDimFolder, "DIM1", StringComparison.OrdinalIgnoreCase))
            {
                return "minecraft:the_end";
            }
            return XaeroFolderToColonId(xaeroDimFolder);
        }

        public static bool DetectHasCeiling(
            string worldSaveDir,
            string xaeroRoot,
            string saveName,
            string xaeroDimFolder,
            out string reason)
        {
            reason = string.Empty;
            if (string.Equals(xaeroDimFolder, "DIM-1", StringComparison.OrdinalIgnoreCase))
            {
                reason = "下界维度 (DIM-1)";
                return true;
            }

            bool inlineCeiling;
            string levelType = ReadLevelDatDimensionType(worldSaveDir, xaeroDimFolder, out inlineCeiling);
            if (inlineCeiling)
            {
                reason = "level.dat has_ceiling=1";
                return true;
            }

            string dimType = ResolveDimensionTypeId(worldSaveDir, xaeroRoot, saveName, xaeroDimFolder);
            if (string.Equals(dimType, "minecraft:the_nether", StringComparison.OrdinalIgnoreCase) ||
                dimType.EndsWith(":the_nether", StringComparison.OrdinalIgnoreCase) ||
                dimType.IndexOf("nether", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                reason = "dimensionType=" + dimType;
                return true;
            }

            if (!string.IsNullOrEmpty(levelType) &&
                levelType.IndexOf("nether", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                reason = "level.dat type=" + levelType;
                return true;
            }

            return false;
        }

        public static bool DetectBedrockCeilingFromMca(string mcaPath)
        {
            if (string.IsNullOrEmpty(mcaPath) || !File.Exists(mcaPath))
            {
                return false;
            }

            int sampledChunks = 0;
            int totalColumns = 0;
            int bedrockCeilingColumns = 0;

            try
            {
                AnvilRegionReader.ReadRegionChunks(
                    mcaPath,
                    delegate(int localCx, int localCz, AnvilChunk chunk)
                    {
                        if (sampledChunks >= 16 || chunk.Sections.Count == 0)
                        {
                            return;
                        }
                        sampledChunks++;
                        for (int bx = 0; bx < 16; bx += 4)
                        {
                            for (int bz = 0; bz < 16; bz += 4)
                            {
                                totalColumns++;
                                bool sawBedrockRoof = false;
                                bool sawSolid = false;
                                int bedrockY = int.MinValue;
                                for (int sIdx = 0; sIdx < chunk.Sections.Count; sIdx++)
                                {
                                    AnvilSection sec = chunk.Sections[sIdx];
                                    if (!sec.HasNonAirBlocks)
                                    {
                                        continue;
                                    }
                                    for (int ly = 15; ly >= 0; ly--)
                                    {
                                        BlockStateEntry st = sec.GetBlockState(bx, ly, bz);
                                        int wy = sec.SectionY * 16 + ly;
                                        if (!sawSolid)
                                        {
                                            if (st.Name == "minecraft:bedrock")
                                            {
                                                sawSolid = true;
                                                sawBedrockRoof = true;
                                                bedrockY = wy;
                                            }
                                            else if (!BlockClassifier.IsAirOrInvisible(st.Name))
                                            {
                                                sawSolid = true;
                                                break;
                                            }
                                        }
                                        else if (sawBedrockRoof)
                                        {
                                            if (bedrockY - wy > 6)
                                            {
                                                break;
                                            }
                                            if (BlockClassifier.IsAirOrInvisible(st.Name))
                                            {
                                                bedrockCeilingColumns++;
                                                goto NextCol;
                                            }
                                        }
                                    }
                                    if (sawSolid && !sawBedrockRoof)
                                    {
                                        break;
                                    }
                                }
                            NextCol:;
                            }
                        }
                    },
                    CancellationToken.None);
            }
            catch (Exception)
            {
                return false;
            }

            return totalColumns >= 16 && (bedrockCeilingColumns * 100 >= totalColumns * 60);
        }

        private static string XaeroFolderToColonId(string xaeroDimFolder)
        {
            if (string.IsNullOrEmpty(xaeroDimFolder))
            {
                return string.Empty;
            }
            return xaeroDimFolder.Replace('$', ':').Replace('%', '/');
        }

        private static string ReadLevelDatDimensionType(
            string worldSaveDir,
            string xaeroDimFolder,
            out bool inlineHasCeiling)
        {
            inlineHasCeiling = false;
            if (string.IsNullOrEmpty(worldSaveDir) || string.IsNullOrEmpty(xaeroDimFolder))
            {
                return null;
            }
            string levelDatPath = Path.Combine(worldSaveDir, "level.dat");
            if (!File.Exists(levelDatPath))
            {
                return null;
            }
            string colonId = XaeroConversionService.GetWorldMapConnectionDimKey(xaeroDimFolder).Replace('$', ':');
            try
            {
                bool gz;
                byte[] nbt = NbtReader.ReadNbtFile(levelDatPath, out gz);
                int rootStart = NbtReader.RootPayloadStart(nbt);
                List<NbtTag> rootTags = NbtReader.Children(nbt, rootStart);
                NbtTag dataTag = NbtReader.Find(rootTags, "Data");
                if (dataTag == null || dataTag.Type != NbtReader.TagCompound) return null;
                List<NbtTag> dataTags = NbtReader.Children(nbt, dataTag.Start);
                NbtTag wgsTag = NbtReader.Find(dataTags, "WorldGenSettings");
                if (wgsTag == null || wgsTag.Type != NbtReader.TagCompound) return null;
                List<NbtTag> wgsTags = NbtReader.Children(nbt, wgsTag.Start);
                NbtTag dimsTag = NbtReader.Find(wgsTags, "dimensions");
                if (dimsTag == null || dimsTag.Type != NbtReader.TagCompound) return null;
                List<NbtTag> dimsTags = NbtReader.Children(nbt, dimsTag.Start);
                NbtTag dimEntry = NbtReader.Find(dimsTags, colonId);
                if (dimEntry == null || dimEntry.Type != NbtReader.TagCompound) return null;
                List<NbtTag> entryTags = NbtReader.Children(nbt, dimEntry.Start);
                NbtTag typeTag = NbtReader.Find(entryTags, "type");
                if (typeTag == null) return null;
                if (typeTag.Type == NbtReader.TagString)
                {
                    return NbtReader.ReadString(nbt, typeTag.Start);
                }
                if (typeTag.Type == NbtReader.TagCompound)
                {
                    List<NbtTag> typeFields = NbtReader.Children(nbt, typeTag.Start);
                    NbtTag ceilTag = NbtReader.Find(typeFields, "has_ceiling");
                    if (ceilTag != null && ceilTag.Type == NbtReader.TagByte && nbt[ceilTag.Start] != 0)
                    {
                        inlineHasCeiling = true;
                    }
                }
            }
            catch (Exception)
            {
                // Ignore corrupt level.dat metadata
            }
            return null;
        }
    }

    public static class AnvilRegionReader
    {
        private static readonly HashSet<string> AcceptedStatuses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "features",
            "initialize_light",
            "light",
            "spawn",
            "full",
            "liquid_carvers",
            "heightmaps",
            "postprocessed"
        };

        public static AnvilRegionReadSummary ReadRegionChunks(
            string mcaPath,
            Action<int, int, AnvilChunk> onChunk,
            CancellationToken cancellationToken)
        {
            AnvilRegionReadSummary summary = new AnvilRegionReadSummary();
            if (string.IsNullOrEmpty(mcaPath) || !File.Exists(mcaPath))
            {
                return summary;
            }

            using (FileStream fs = new FileStream(mcaPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536))
            {
                long fileLen = fs.Length;
                if (fileLen < 8192)
                {
                    return summary;
                }

                byte[] header = new byte[4096];
                int readHeader = ReadFully(fs, header, 0, 4096);
                if (readHeader < 4096)
                {
                    return summary;
                }

                byte[] sectorBuffer = null;
                for (int slot = 0; slot < 1024; slot++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    int hOff = slot * 4;
                    int offsetSectors = (header[hOff] << 16) | (header[hOff + 1] << 8) | header[hOff + 2];
                    int sectorCount = header[hOff + 3];
                    if (offsetSectors == 0 || sectorCount == 0)
                    {
                        continue;
                    }

                    summary.TotalSlotsPresent++;
                    int localCx = slot & 31;
                    int localCz = slot >> 5;

                    long byteOffset = (long)offsetSectors * 4096L;
                    long maxSectorBytes = (long)sectorCount * 4096L;
                    if (byteOffset < 8192 || byteOffset + 5 > fileLen)
                    {
                        summary.CorruptedChunks++;
                        if (summary.Errors.Count < 16)
                        {
                            summary.Errors.Add("区块 (" + localCx + "," + localCz + ") 扇区偏移越界：" + byteOffset);
                        }
                        continue;
                    }

                    try
                    {
                        fs.Seek(byteOffset, SeekOrigin.Begin);
                        byte[] lenHdr = new byte[5];
                        if (ReadFully(fs, lenHdr, 0, 5) < 5)
                        {
                            throw new InvalidDataException("区块头不完整");
                        }
                        int chunkDataLen = NbtReader.ReadInt(lenHdr, 0);
                        int compressionType = lenHdr[4];
                        if (chunkDataLen <= 1 || byteOffset + 4 + chunkDataLen > fileLen)
                        {
                            throw new InvalidDataException("区块数据长度异常：" + chunkDataLen);
                        }
                        if (maxSectorBytes > 0 && chunkDataLen + 4 > maxSectorBytes && chunkDataLen > 16 * 1024 * 1024)
                        {
                            throw new InvalidDataException("区块声明长度超出扇区容量");
                        }

                        int payloadLen = chunkDataLen - 1;
                        if (sectorBuffer == null || sectorBuffer.Length < payloadLen)
                        {
                            sectorBuffer = new byte[Math.Max(payloadLen, 65536)];
                        }
                        if (ReadFully(fs, sectorBuffer, 0, payloadLen) < payloadLen)
                        {
                            throw new InvalidDataException("区块载荷截断");
                        }

                        byte[] nbtBytes = DecompressChunk(sectorBuffer, 0, payloadLen, compressionType);
                        AnvilChunk chunk = ParseChunkNbt(nbtBytes);
                        if (chunk == null)
                        {
                            summary.SkippedIncompleteChunks++;
                            continue;
                        }

                        summary.LoadedChunks++;
                        if (onChunk != null)
                        {
                            onChunk(localCx, localCz, chunk);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        summary.CorruptedChunks++;
                        if (summary.Errors.Count < 16)
                        {
                            summary.Errors.Add("区块 (" + localCx + "," + localCz + ") 解码失败：" + ex.Message);
                        }
                    }
                }
            }

            return summary;
        }

        private static int ReadFully(Stream stream, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = stream.Read(buffer, offset + total, count - total);
                if (n <= 0)
                {
                    break;
                }
                total += n;
            }
            return total;
        }

        public static byte[] DecompressChunk(byte[] src, int offset, int length, int compressionType)
        {
            if (compressionType == 1)
            {
                using (MemoryStream ms = new MemoryStream(src, offset, length))
                using (GZipStream gz = new GZipStream(ms, CompressionMode.Decompress))
                using (MemoryStream outp = new MemoryStream())
                {
                    gz.CopyTo(outp);
                    return outp.ToArray();
                }
            }
            if (compressionType == 2)
            {
                if (length < 2)
                {
                    throw new InvalidDataException("Zlib 数据过短");
                }
                byte cmf = src[offset];
                byte flg = src[offset + 1];
                if ((cmf & 0x0F) != 8)
                {
                    throw new InvalidDataException("不支持的 Zlib 压缩方法：" + (cmf & 0x0F));
                }
                if ((((cmf << 8) | flg) % 31) != 0)
                {
                    throw new InvalidDataException("Zlib 头校验和无效");
                }
                if ((flg & 0x20) != 0)
                {
                    throw new InvalidDataException("不支持带 FDICT 预设字典的 Zlib 区块");
                }
                using (MemoryStream ms = new MemoryStream(src, offset + 2, length - 2))
                using (DeflateStream ds = new DeflateStream(ms, CompressionMode.Decompress))
                using (MemoryStream outp = new MemoryStream())
                {
                    ds.CopyTo(outp);
                    return outp.ToArray();
                }
            }
            if (compressionType == 3)
            {
                byte[] copy = new byte[length];
                Buffer.BlockCopy(src, offset, copy, 0, length);
                return copy;
            }
            throw new InvalidDataException("不支持的区块压缩类型：" + compressionType);
        }

        public static AnvilChunk ParseChunkNbt(byte[] nbt)
        {
            if (nbt == null || nbt.Length < 4 || nbt[0] != NbtReader.TagCompound)
            {
                throw new NbtException("区块 NBT 根标签无效");
            }
            int rootStart = NbtReader.RootPayloadStart(nbt);
            List<NbtTag> rootTags = NbtReader.Children(nbt, rootStart);

            // Check chunk generation status (matches Xaero WorldDataReader)
            string status = ReadChunkStatus(nbt, rootTags);
            if (!IsAcceptedStatus(status))
            {
                return null;
            }

            AnvilChunk chunk = new AnvilChunk();
            chunk.Status = status;

            NbtTag dvTag = NbtReader.Find(rootTags, "DataVersion");
            if (dvTag != null && dvTag.Type == NbtReader.TagInt)
            {
                chunk.DataVersion = NbtReader.ReadInt(nbt, dvTag.Start);
            }
            NbtTag xTag = NbtReader.Find(rootTags, "xPos");
            if (xTag != null && xTag.Type == NbtReader.TagInt)
            {
                chunk.XPos = NbtReader.ReadInt(nbt, xTag.Start);
            }
            NbtTag zTag = NbtReader.Find(rootTags, "zPos");
            if (zTag != null && zTag.Type == NbtReader.TagInt)
            {
                chunk.ZPos = NbtReader.ReadInt(nbt, zTag.Start);
            }
            NbtTag yTag = NbtReader.Find(rootTags, "yPos");
            if (yTag != null && yTag.Type == NbtReader.TagInt)
            {
                chunk.YPos = NbtReader.ReadInt(nbt, yTag.Start);
                chunk.HasYPos = true;
            }

            NbtTag sectionsTag = NbtReader.Find(rootTags, "sections");
            if (sectionsTag != null && sectionsTag.Type == NbtReader.TagList)
            {
                int elemType, count;
                List<int> elemStarts = NbtReader.ReadListElementStarts(nbt, sectionsTag.Start, out elemType, out count);
                if (elemType == NbtReader.TagCompound)
                {
                    for (int i = 0; i < count; i++)
                    {
                        List<NbtTag> secTags = NbtReader.Children(nbt, elemStarts[i]);
                        AnvilSection section = ParseSection(nbt, secTags);
                        if (section != null)
                        {
                            chunk.Sections.Add(section);
                        }
                    }
                }
            }

            // Sort descending by SectionY for top-down surface scanning
            chunk.Sections.Sort(delegate(AnvilSection a, AnvilSection b)
            {
                return b.SectionY.CompareTo(a.SectionY);
            });

            return chunk;
        }

        private static string ReadChunkStatus(byte[] nbt, List<NbtTag> rootTags)
        {
            NbtTag bzrTag = NbtReader.Find(rootTags, "below_zero_retrogen");
            if (bzrTag != null && bzrTag.Type == NbtReader.TagCompound)
            {
                List<NbtTag> bzrFields = NbtReader.Children(nbt, bzrTag.Start);
                NbtTag targetStatus = NbtReader.Find(bzrFields, "target_status");
                if (targetStatus != null && targetStatus.Type == NbtReader.TagString)
                {
                    return NbtReader.ReadString(nbt, targetStatus.Start);
                }
            }
            NbtTag statusTag = NbtReader.Find(rootTags, "Status");
            if (statusTag != null && statusTag.Type == NbtReader.TagString)
            {
                return NbtReader.ReadString(nbt, statusTag.Start);
            }
            return string.Empty;
        }

        private static bool IsAcceptedStatus(string status)
        {
            if (string.IsNullOrEmpty(status))
            {
                return false;
            }
            string s = status;
            int colon = s.IndexOf(':');
            if (colon >= 0 && colon + 1 < s.Length)
            {
                s = s.Substring(colon + 1);
            }
            return AcceptedStatuses.Contains(s);
        }

        private static AnvilSection ParseSection(byte[] nbt, List<NbtTag> secTags)
        {
            NbtTag yTag = NbtReader.Find(secTags, "Y");
            if (yTag == null)
            {
                return null;
            }

            AnvilSection sec = new AnvilSection();
            if (yTag.Type == NbtReader.TagByte)
            {
                sec.SectionY = NbtReader.ReadSByte(nbt, yTag.Start);
            }
            else if (yTag.Type == NbtReader.TagShort)
            {
                sec.SectionY = NbtReader.ReadShort(nbt, yTag.Start);
            }
            else if (yTag.Type == NbtReader.TagInt)
            {
                sec.SectionY = NbtReader.ReadInt(nbt, yTag.Start);
            }
            else
            {
                return null;
            }

            // block_states
            NbtTag bsTag = NbtReader.Find(secTags, "block_states");
            if (bsTag != null && bsTag.Type == NbtReader.TagCompound)
            {
                List<NbtTag> bsFields = NbtReader.Children(nbt, bsTag.Start);
                NbtTag palTag = NbtReader.Find(bsFields, "palette");
                if (palTag != null && palTag.Type == NbtReader.TagList)
                {
                    int elemType, count;
                    List<int> palStarts = NbtReader.ReadListElementStarts(nbt, palTag.Start, out elemType, out count);
                    if (elemType == NbtReader.TagCompound && count > 0)
                    {
                        BlockStateEntry[] palette = new BlockStateEntry[count];
                        for (int i = 0; i < count; i++)
                        {
                            int s = palStarts[i];
                            int e = NbtReader.Skip(nbt, s, NbtReader.TagCompound);
                            palette[i] = ParseBlockStateEntry(nbt, s, e);
                        }
                        sec.BlockPalette = palette;

                        NbtTag dataTag = NbtReader.Find(bsFields, "data");
                        if (count > 1 && dataTag != null && dataTag.Type == NbtReader.TagLongArray)
                        {
                            long[] data = NbtReader.ReadLongArray(nbt, dataTag.Start);
                            int bits = ResolveBitsPerEntry(count, data.Length, 4096, 4);
                            if (bits > 0)
                            {
                                sec.BlockData = data;
                                sec.BlockBitsPerEntry = bits;
                                sec.BlockEntriesPerLong = 64 / bits;
                                sec.BlockMask = (1UL << bits) - 1UL;
                            }
                        }
                    }
                }
            }

            // biomes (MC 1.18+: minimum 1 bit, NOT 4!)
            NbtTag bioTag = NbtReader.Find(secTags, "biomes");
            if (bioTag != null && bioTag.Type == NbtReader.TagCompound)
            {
                List<NbtTag> bioFields = NbtReader.Children(nbt, bioTag.Start);
                NbtTag palTag = NbtReader.Find(bioFields, "palette");
                if (palTag != null && palTag.Type == NbtReader.TagList)
                {
                    int elemType, count;
                    List<int> palStarts = NbtReader.ReadListElementStarts(nbt, palTag.Start, out elemType, out count);
                    if (elemType == NbtReader.TagString && count > 0)
                    {
                        string[] palette = new string[count];
                        for (int i = 0; i < count; i++)
                        {
                            palette[i] = NbtReader.ReadString(nbt, palStarts[i]);
                        }
                        sec.BiomePalette = palette;

                        NbtTag dataTag = NbtReader.Find(bioFields, "data");
                        if (count > 1 && dataTag != null && dataTag.Type == NbtReader.TagLongArray)
                        {
                            long[] data = NbtReader.ReadLongArray(nbt, dataTag.Start);
                            int bits = ResolveBitsPerEntry(count, data.Length, 64, 1);
                            if (bits > 0)
                            {
                                sec.BiomeData = data;
                                sec.BiomeBitsPerEntry = bits;
                                sec.BiomeEntriesPerLong = 64 / bits;
                                sec.BiomeMask = (1UL << bits) - 1UL;
                            }
                        }
                    }
                }
            }

            // Light arrays
            NbtTag blTag = NbtReader.Find(secTags, "BlockLight");
            if (blTag != null && blTag.Type == NbtReader.TagByteArray)
            {
                byte[] bl = NbtReader.ReadByteArray(nbt, blTag.Start);
                if (bl.Length == 2048)
                {
                    sec.BlockLight = bl;
                }
            }
            NbtTag slTag = NbtReader.Find(secTags, "SkyLight");
            if (slTag != null && slTag.Type == NbtReader.TagByteArray)
            {
                byte[] sl = NbtReader.ReadByteArray(nbt, slTag.Start);
                if (sl.Length == 2048)
                {
                    sec.SkyLight = sl;
                }
            }

            return sec;
        }

        private static int ResolveBitsPerEntry(int paletteCount, int actualLongs, int totalEntries, int minBits)
        {
            int bits = Math.Max(minBits, AnvilSection.CeilLog2(paletteCount));
            int entriesPerLong = 64 / bits;
            int expectedLongs = (totalEntries + entriesPerLong - 1) / entriesPerLong;
            if (actualLongs == expectedLongs)
            {
                return bits;
            }
            for (int b = minBits; b <= 16; b++)
            {
                int epl = 64 / b;
                if (epl <= 0) continue;
                int exp = (totalEntries + epl - 1) / epl;
                if (actualLongs == exp)
                {
                    return b;
                }
            }
            return 0;
        }

        private static BlockStateEntry ParseBlockStateEntry(byte[] nbt, int compoundStart, int compoundEnd)
        {
            List<NbtTag> fields = NbtReader.Children(nbt, compoundStart);
            NbtTag nameTag = NbtReader.Find(fields, "Name");
            string name = (nameTag != null && nameTag.Type == NbtReader.TagString)
                ? NbtReader.ReadString(nbt, nameTag.Start)
                : "minecraft:air";

            NbtTag propsTag = NbtReader.Find(fields, "Properties");
            bool hasProps = propsTag != null && propsTag.Type == NbtReader.TagCompound;
            bool isWaterlogged = false;
            bool isSnowy = false;

            if (hasProps)
            {
                List<NbtTag> props = NbtReader.Children(nbt, propsTag.Start);
                NbtTag wl = NbtReader.Find(props, "waterlogged");
                if (wl != null && wl.Type == NbtReader.TagString)
                {
                    isWaterlogged = string.Equals(NbtReader.ReadString(nbt, wl.Start), "true", StringComparison.OrdinalIgnoreCase);
                }
                if (string.Equals(name, "minecraft:grass_block", StringComparison.Ordinal))
                {
                    NbtTag snowy = NbtReader.Find(props, "snowy");
                    if (snowy != null && snowy.Type == NbtReader.TagString)
                    {
                        isSnowy = string.Equals(NbtReader.ReadString(nbt, snowy.Start), "true", StringComparison.OrdinalIgnoreCase);
                    }
                }
            }

            int rawLen = compoundEnd - compoundStart;
            byte[] rawPayload = new byte[rawLen];
            Buffer.BlockCopy(nbt, compoundStart, rawPayload, 0, rawLen);

            BlockStateEntry entry = new BlockStateEntry();
            entry.Name = name;
            entry.RawCompoundPayload = rawPayload;
            entry.CanonicalKey = hasProps
                ? (name + "|" + Convert.ToBase64String(rawPayload))
                : name;
            entry.IsGrassBlockDefault = string.Equals(name, "minecraft:grass_block", StringComparison.Ordinal) && !isSnowy;
            entry.IsWater = string.Equals(name, "minecraft:water", StringComparison.Ordinal);
            entry.IsWaterlogged = isWaterlogged;
            return entry;
        }
    }
}
