using System;
using System.Collections.Generic;
using System.Threading;

namespace MCHostSwitcher.Core
{
    public sealed class ScannedOverlay
    {
        public BlockStateEntry State { get; set; }
        public byte Opacity { get; set; }
        public byte Light { get; set; }
    }

    public sealed class ScannedPixel
    {
        public BlockStateEntry State { get; set; }
        public int Height { get; set; }
        public int TopHeight { get; set; }
        public byte Light { get; set; }
        public string Biome { get; set; }
        public ScannedOverlay[] Overlays { get; set; }
    }

    public sealed class ScannedTile
    {
        public int LocalChunkX { get; set; }
        public int LocalChunkZ { get; set; }
        public ScannedPixel[,] Pixels { get; private set; }

        public ScannedTile(int localChunkX, int localChunkZ)
        {
            LocalChunkX = localChunkX;
            LocalChunkZ = localChunkZ;
            Pixels = new ScannedPixel[16, 16];
        }
    }

    public sealed class ScannedRegion
    {
        public int RegionX { get; set; }
        public int RegionZ { get; set; }
        public bool HasCeiling { get; set; }
        public ScannedTile[,] Tiles { get; private set; }
        public bool LegacyOnly { get; internal set; }
        public bool UsesV8ChunkFormat { get; internal set; }
        public int MaxChunkDataVersion { get; internal set; }
        public int LoadedTileCount { get; set; }

        public ScannedRegion(int regionX, int regionZ, bool hasCeiling)
        {
            RegionX = regionX;
            RegionZ = regionZ;
            HasCeiling = hasCeiling;
            Tiles = new ScannedTile[32, 32];
        }
    }

    public static class BlockClassifier
    {
        private static readonly HashSet<string> InvisibleBlocks = new HashSet<string>(StringComparer.Ordinal)
        {
            "minecraft:air",
            "minecraft:cave_air",
            "minecraft:void_air",
            "minecraft:barrier",
            "minecraft:structure_void",
            "minecraft:light",
            "minecraft:moving_piston"
        };

        private static readonly HashSet<string> ExactOverlayOpacity2 = new HashSet<string>(StringComparer.Ordinal)
        {
            "minecraft:water",
            "minecraft:bubble_column",
            "minecraft:ice",
            "minecraft:frosted_ice"
        };

        private static readonly HashSet<string> ExactOverlayOpacity1 = new HashSet<string>(StringComparer.Ordinal)
        {
            "minecraft:glass",
            "minecraft:tinted_glass",
            "minecraft:glass_pane",
            "minecraft:grass",
            "minecraft:tall_grass",
            "minecraft:fern",
            "minecraft:large_fern",
            "minecraft:dead_bush",
            "minecraft:seagrass",
            "minecraft:tall_seagrass",
            "minecraft:kelp",
            "minecraft:kelp_plant",
            "minecraft:lily_pad",
            "minecraft:vine",
            "minecraft:glow_lichen",
            "minecraft:snow",
            "minecraft:cobweb",
            "minecraft:sugar_cane",
            "minecraft:bamboo",
            "minecraft:bamboo_sapling",
            "minecraft:torch",
            "minecraft:wall_torch",
            "minecraft:soul_torch",
            "minecraft:soul_wall_torch",
            "minecraft:redstone_torch",
            "minecraft:redstone_wall_torch",
            "minecraft:lantern",
            "minecraft:soul_lantern",
            "minecraft:chain",
            "minecraft:iron_bars",
            "minecraft:fire",
            "minecraft:soul_fire",
            "minecraft:red_mushroom",
            "minecraft:brown_mushroom",
            "minecraft:crimson_fungus",
            "minecraft:warped_fungus",
            "minecraft:crimson_roots",
            "minecraft:warped_roots",
            "minecraft:nether_sprouts",
            "minecraft:weeping_vines",
            "minecraft:weeping_vines_plant",
            "minecraft:twisting_vines",
            "minecraft:twisting_vines_plant",
            "minecraft:cave_vines",
            "minecraft:cave_vines_plant",
            "minecraft:hanging_roots",
            "minecraft:spore_blossom",
            "minecraft:pink_petals",
            "minecraft:sweet_berry_bush",
            "minecraft:ladder",
            "minecraft:scaffolding",
            "minecraft:rail",
            "minecraft:powered_rail",
            "minecraft:detector_rail",
            "minecraft:activator_rail",
            "minecraft:dandelion",
            "minecraft:poppy",
            "minecraft:blue_orchid",
            "minecraft:allium",
            "minecraft:azure_bluet",
            "minecraft:red_tulip",
            "minecraft:orange_tulip",
            "minecraft:white_tulip",
            "minecraft:pink_tulip",
            "minecraft:oxeye_daisy",
            "minecraft:cornflower",
            "minecraft:lily_of_the_valley",
            "minecraft:wither_rose",
            "minecraft:sunflower",
            "minecraft:lilac",
            "minecraft:rose_bush",
            "minecraft:peony",
            "minecraft:torchflower",
            "minecraft:pitcher_plant"
        };

        private static readonly string[] OverlaySuffixes = new string[]
        {
            "_leaves",
            "_stained_glass",
            "_stained_glass_pane",
            "_glass",
            "_glass_pane",
            "_sapling",
            "_fence",
            "_fence_gate",
            "_door",
            "_trapdoor",
            "_sign",
            "_hanging_sign",
            "_carpet",
            "_flower",
            "_blossom",
            "_vine",
            "_vines",
            "_grass",
            "_fern",
            "_bars",
            "_lantern",
            "_torch"
        };

        public static bool IsAirOrInvisible(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return true;
            }
            if (InvisibleBlocks.Contains(name))
            {
                return true;
            }
            return name.EndsWith("_air", StringComparison.Ordinal);
        }

        public static bool IsTranslucentOverlay(string name, out byte opacity)
        {
            opacity = 0;
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }
            // Lava is opaque & glowing on Xaero World Map
            if (string.Equals(name, "minecraft:lava", StringComparison.Ordinal))
            {
                return false;
            }
            if (ExactOverlayOpacity2.Contains(name))
            {
                opacity = 2;
                return true;
            }
            if (ExactOverlayOpacity1.Contains(name))
            {
                opacity = 1;
                return true;
            }
            for (int i = 0; i < OverlaySuffixes.Length; i++)
            {
                if (name.EndsWith(OverlaySuffixes[i], StringComparison.Ordinal))
                {
                    opacity = 1;
                    return true;
                }
            }
            return false;
        }

        public static bool IsSolidForCeiling(BlockStateEntry state)
        {
            if (state == null || IsAirOrInvisible(state.Name))
            {
                return false;
            }
            if (string.Equals(state.Name, "minecraft:lava", StringComparison.Ordinal))
            {
                return false;
            }
            byte unused;
            if (IsTranslucentOverlay(state.Name, out unused))
            {
                return false;
            }
            return true;
        }
    }

    public static class ChunkSurfaceScanner
    {
        private const int MaxOverlays = 10;

        public static string GetFallbackBiomeForDimension(string xaeroDimFolder)
        {
            if (string.Equals(xaeroDimFolder, "DIM-1", StringComparison.OrdinalIgnoreCase))
            {
                return "minecraft:nether_wastes";
            }
            if (string.Equals(xaeroDimFolder, "DIM1", StringComparison.OrdinalIgnoreCase))
            {
                return "minecraft:the_end";
            }
            return "minecraft:plains";
        }

        public static ScannedRegion ScanMcaFile(
            string mcaPath,
            int regionX,
            int regionZ,
            bool hasCeiling,
            string xaeroDimFolder,
            CancellationToken cancellationToken,
            out AnvilRegionReadSummary readSummary)
        {
            ScannedRegion region = new ScannedRegion(regionX, regionZ, hasCeiling);
            string fallbackBiome = GetFallbackBiomeForDimension(xaeroDimFolder);

            readSummary = AnvilRegionReader.ReadRegionChunks(
                mcaPath,
                delegate(int localCx, int localCz, AnvilChunk chunk)
                {
                    bool legacy = chunk.LegacySections && chunk.DataVersion < 2860;
                    region.LegacyOnly = legacy && (region.LoadedTileCount == 0 || region.LegacyOnly);
                    if (chunk.UsesV8ChunkFormat)
                    {
                        region.UsesV8ChunkFormat = true;
                    }
                    if (chunk.DataVersion > region.MaxChunkDataVersion)
                    {
                        region.MaxChunkDataVersion = chunk.DataVersion;
                    }
                    ScannedTile tile = ScanChunk(chunk, localCx, localCz, hasCeiling, fallbackBiome);
                    region.Tiles[localCx, localCz] = tile;
                    region.LoadedTileCount++;
                },
                cancellationToken);

            return region;
        }

        public static ScannedTile ScanChunk(
            AnvilChunk chunk,
            int localChunkX,
            int localChunkZ,
            bool hasCeiling,
            string fallbackBiome)
        {
            ScannedTile tile = new ScannedTile(localChunkX, localChunkZ);
            List<AnvilSection> sections = chunk.Sections;

            int minY = chunk.HasYPos ? chunk.YPos * 16 : 0;
            if (sections.Count > 0)
            {
                int lowestSecY = sections[sections.Count - 1].SectionY * 16;
                if (!chunk.HasYPos || lowestSecY < minY)
                {
                    minY = lowestSecY;
                }
            }

            // Build fast lookup dictionary for biome queries by SectionY
            Dictionary<int, AnvilSection> secByY = new Dictionary<int, AnvilSection>(sections.Count);
            for (int i = 0; i < sections.Count; i++)
            {
                secByY[sections[i].SectionY] = sections[i];
            }

            List<ScannedOverlay> overlayBuf = new List<ScannedOverlay>(MaxOverlays);
            bool skipCeiling = hasCeiling;

            for (int bx = 0; bx < 16; bx++)
            {
                for (int bz = 0; bz < 16; bz++)
                {
                    overlayBuf.Clear();
                    byte blockLightAbove = 0;
                    byte skyLightAbove = skipCeiling ? (byte)0 : (byte)15;
                    int topHeight = int.MinValue;
                    bool shouldEnterGround = skipCeiling;
                    bool underAir = true;
                    bool found = false;

                    ScannedPixel px = new ScannedPixel();

                    for (int sIdx = 0; sIdx < sections.Count && !found; sIdx++)
                    {
                        AnvilSection sec = sections[sIdx];
                        bool hasBlocks = sec.HasNonAirBlocks;
                        bool hasBlockLight = sec.BlockLight != null;
                        bool hasSkyLight = skipCeiling && sec.SkyLight != null;

                        // Optimization: empty section with no light arrays when not inside ceiling cavity search
                        if (!hasBlocks && !hasBlockLight && !hasSkyLight)
                        {
                            if (skipCeiling && !shouldEnterGround && !underAir)
                            {
                                underAir = true;
                            }
                            continue;
                        }

                        int secBaseY = sec.SectionY * 16;
                        for (int ly = 15; ly >= 0; ly--)
                        {
                            int worldY = secBaseY + ly;
                            BlockStateEntry state = hasBlocks ? sec.GetBlockState(bx, ly, bz) : BlockStateEntry.Air;
                            string name = state.Name;

                            if (skipCeiling)
                            {
                                if (shouldEnterGround)
                                {
                                    if (BlockClassifier.IsSolidForCeiling(state))
                                    {
                                        shouldEnterGround = false;
                                        underAir = false;
                                    }
                                    UpdateLightAbove(sec, bx, ly, bz, hasBlockLight, hasSkyLight, ref blockLightAbove, ref skyLightAbove);
                                    continue;
                                }
                                if (!underAir)
                                {
                                    if (BlockClassifier.IsAirOrInvisible(name))
                                    {
                                        underAir = true;
                                        UpdateLightAbove(sec, bx, ly, bz, hasBlockLight, hasSkyLight, ref blockLightAbove, ref skyLightAbove);
                                        continue;
                                    }
                                    byte transOp;
                                    if (state.IsWaterlogged || BlockClassifier.IsTranslucentOverlay(name, out transOp))
                                    {
                                        underAir = true;
                                    }
                                    else
                                    {
                                        UpdateLightAbove(sec, bx, ly, bz, hasBlockLight, hasSkyLight, ref blockLightAbove, ref skyLightAbove);
                                        continue;
                                    }
                                }
                            }

                            // Waterlogged blocks emit a water overlay above the block itself
                            if (state.IsWaterlogged && !state.IsWater)
                            {
                                if (worldY > topHeight)
                                {
                                    topHeight = worldY;
                                }
                                byte wlLight = skipCeiling
                                    ? (byte)Math.Max(blockLightAbove, skyLightAbove)
                                    : blockLightAbove;
                                PushOverlay(overlayBuf, BlockStateEntry.Water, 2, wlLight);
                            }

                            if (BlockClassifier.IsAirOrInvisible(name))
                            {
                                UpdateLightAbove(sec, bx, ly, bz, hasBlockLight, hasSkyLight, ref blockLightAbove, ref skyLightAbove);
                                continue;
                            }

                            byte overlayOpacity;
                            if (BlockClassifier.IsTranslucentOverlay(name, out overlayOpacity))
                            {
                                if (worldY > topHeight)
                                {
                                    topHeight = worldY;
                                }
                                byte oLight = overlayBuf.Count == 0 && skipCeiling
                                    ? (byte)Math.Max(blockLightAbove, skyLightAbove)
                                    : blockLightAbove;
                                PushOverlay(overlayBuf, state, overlayOpacity, oLight);
                                UpdateLightAbove(sec, bx, ly, bz, hasBlockLight, hasSkyLight, ref blockLightAbove, ref skyLightAbove);
                                continue;
                            }

                            // First opaque surface block reached
                            if (worldY > topHeight)
                            {
                                topHeight = worldY;
                            }
                            byte finalLight = (skipCeiling && overlayBuf.Count == 0)
                                ? (byte)Math.Max(blockLightAbove, skyLightAbove)
                                : blockLightAbove;

                            px.State = state;
                            px.Height = worldY;
                            px.TopHeight = topHeight;
                            px.Light = finalLight;
                            px.Biome = LookupBiome(chunk, secByY, bx, topHeight, bz, fallbackBiome);
                            if (overlayBuf.Count > 0)
                            {
                                px.Overlays = overlayBuf.ToArray();
                            }
                            found = true;
                            break;
                        }
                    }

                    if (!found)
                    {
                        px.State = BlockStateEntry.Air;
                        px.Height = minY;
                        px.TopHeight = topHeight == int.MinValue ? minY : topHeight;
                        px.Light = 0;
                        px.Biome = LookupBiome(chunk, secByY, bx, minY, bz, fallbackBiome);
                    }

                    tile.Pixels[bx, bz] = px;
                }
            }

            return tile;
        }

        private static void UpdateLightAbove(
            AnvilSection sec,
            int bx,
            int ly,
            int bz,
            bool hasBlockLight,
            bool hasSkyLight,
            ref byte blockLightAbove,
            ref byte skyLightAbove)
        {
            if (hasBlockLight)
            {
                blockLightAbove = sec.GetBlockLight(bx, ly, bz);
            }
            if (hasSkyLight)
            {
                skyLightAbove = sec.GetSkyLight(bx, ly, bz);
            }
        }

        private static void PushOverlay(List<ScannedOverlay> list, BlockStateEntry state, byte opacity, byte light)
        {
            if (list.Count > 0)
            {
                ScannedOverlay last = list[list.Count - 1];
                if (string.Equals(last.State.CanonicalKey, state.CanonicalKey, StringComparison.Ordinal))
                {
                    int next = last.Opacity + opacity;
                    last.Opacity = (byte)(next > 15 ? 15 : next);
                    return;
                }
            }
            if (list.Count >= MaxOverlays)
            {
                ScannedOverlay last = list[list.Count - 1];
                int next = last.Opacity + opacity;
                last.Opacity = (byte)(next > 15 ? 15 : next);
                return;
            }
            ScannedOverlay ov = new ScannedOverlay();
            ov.State = state;
            ov.Opacity = (byte)(opacity < 1 ? 1 : (opacity > 15 ? 15 : opacity));
            ov.Light = light;
            list.Add(ov);
        }

        // OldFormatSupport.biomesById (World Map 1.47.3, MC 26.3), before biome renames.
        private static readonly Dictionary<int, string> LegacyBiomeNames = new Dictionary<int, string>
        {
            { 0, "minecraft:ocean" }, { 1, "minecraft:plains" },
            { 2, "minecraft:desert" }, { 3, "minecraft:mountains" },
            { 4, "minecraft:forest" }, { 5, "minecraft:taiga" },
            { 6, "minecraft:swamp" }, { 7, "minecraft:river" },
            { 8, "minecraft:nether_wastes" }, { 9, "minecraft:the_end" },
            { 10, "minecraft:frozen_ocean" }, { 11, "minecraft:frozen_river" },
            { 12, "minecraft:snowy_tundra" }, { 13, "minecraft:snowy_mountains" },
            { 14, "minecraft:mushroom_fields" }, { 15, "minecraft:mushroom_field_shore" },
            { 16, "minecraft:beach" }, { 17, "minecraft:desert_hills" },
            { 18, "minecraft:wooded_hills" }, { 19, "minecraft:taiga_hills" },
            { 20, "minecraft:mountain_edge" }, { 21, "minecraft:jungle" },
            { 22, "minecraft:jungle_hills" }, { 23, "minecraft:jungle_edge" },
            { 24, "minecraft:deep_ocean" }, { 25, "minecraft:stone_shore" },
            { 26, "minecraft:snowy_beach" }, { 27, "minecraft:birch_forest" },
            { 28, "minecraft:birch_forest_hills" }, { 29, "minecraft:dark_forest" },
            { 30, "minecraft:snowy_taiga" }, { 31, "minecraft:snowy_taiga_hills" },
            { 32, "minecraft:giant_tree_taiga" }, { 33, "minecraft:giant_tree_taiga_hills" },
            { 34, "minecraft:wooded_mountains" }, { 35, "minecraft:savanna" },
            { 36, "minecraft:savanna_plateau" }, { 37, "minecraft:badlands" },
            { 38, "minecraft:wooded_badlands_plateau" }, { 39, "minecraft:badlands_plateau" },
            { 40, "minecraft:small_end_islands" }, { 41, "minecraft:end_midlands" },
            { 42, "minecraft:end_highlands" }, { 43, "minecraft:end_barrens" },
            { 44, "minecraft:warm_ocean" }, { 45, "minecraft:lukewarm_ocean" },
            { 46, "minecraft:cold_ocean" }, { 47, "minecraft:deep_warm_ocean" },
            { 48, "minecraft:deep_lukewarm_ocean" }, { 49, "minecraft:deep_cold_ocean" },
            { 50, "minecraft:deep_frozen_ocean" }, { 127, "minecraft:the_void" },
            { 129, "minecraft:sunflower_plains" }, { 130, "minecraft:desert_lakes" },
            { 131, "minecraft:gravelly_mountains" }, { 132, "minecraft:flower_forest" },
            { 133, "minecraft:taiga_mountains" }, { 134, "minecraft:swamp_hills" },
            { 140, "minecraft:ice_spikes" }, { 149, "minecraft:modified_jungle" },
            { 151, "minecraft:modified_jungle_edge" }, { 155, "minecraft:tall_birch_forest" },
            { 156, "minecraft:tall_birch_hills" }, { 157, "minecraft:dark_forest_hills" },
            { 158, "minecraft:snowy_taiga_mountains" }, { 160, "minecraft:giant_spruce_taiga" },
            { 161, "minecraft:giant_spruce_taiga_hills" }, { 162, "minecraft:modified_gravelly_mountains" },
            { 163, "minecraft:shattered_savanna" }, { 164, "minecraft:shattered_savanna_plateau" },
            { 165, "minecraft:eroded_badlands" }, { 166, "minecraft:modified_wooded_badlands_plateau" },
            { 167, "minecraft:modified_badlands_plateau" }, { 168, "minecraft:bamboo_jungle" },
            { 169, "minecraft:bamboo_jungle_hills" }, { 170, "minecraft:soul_sand_valley" },
            { 171, "minecraft:crimson_forest" }, { 172, "minecraft:warped_forest" },
            { 173, "minecraft:basalt_deltas" }, { 174, "minecraft:dripstone_caves" },
            { 175, "minecraft:lush_caves" }, { 177, "minecraft:meadow" },
            { 178, "minecraft:grove" }, { 179, "minecraft:snowy_slopes" },
            { 180, "minecraft:snowcapped_peaks" }, { 181, "minecraft:lofty_peaks" },
            { 182, "minecraft:stony_peaks" },
        };

        internal static string LegacyBiome(int[] biomes, int x, int y, int z, string fallback)
        {
            y = Math.Max(0, Math.Min(255, y));
            int index = biomes.Length == 256 ? z * 16 + x :
                ((y >> 2) & 63) * 16 + ((z >> 2) & 3) * 4 + ((x >> 2) & 3);
            string biome;
            return LegacyBiomeNames.TryGetValue(biomes[index], out biome) ? biome : fallback;
        }

        private static string LookupBiome(
            AnvilChunk chunk,
            Dictionary<int, AnvilSection> secByY,
            int bx,
            int worldY,
            int bz,
            string fallbackBiome)
        {
            if (chunk.LegacyBiomes != null)
                return LegacyBiome(chunk.LegacyBiomes, bx, worldY, bz, fallbackBiome);
            List<AnvilSection> sortedSections = chunk.Sections;
            int secY = worldY >> 4;
            AnvilSection sec;
            if (secByY.TryGetValue(secY, out sec) && sec.BiomePalette != null && sec.BiomePalette.Length > 0)
            {
                int localY = worldY & 15;
                string b = sec.GetBiome(bx, localY, bz);
                if (!string.IsNullOrEmpty(b))
                {
                    return b;
                }
            }

            // Fallback to any nearby section containing biome data
            AnvilSection closest = null;
            int bestDist = int.MaxValue;
            for (int i = 0; i < sortedSections.Count; i++)
            {
                AnvilSection candidate = sortedSections[i];
                if (candidate.BiomePalette == null || candidate.BiomePalette.Length == 0)
                {
                    continue;
                }
                int dist = Math.Abs(candidate.SectionY - secY);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    closest = candidate;
                }
            }
            if (closest != null)
            {
                int ly = closest.SectionY > secY ? 0 : 15;
                string b = closest.GetBiome(bx, ly, bz);
                if (!string.IsNullOrEmpty(b))
                {
                    return b;
                }
            }

            return fallbackBiome;
        }
    }
}
