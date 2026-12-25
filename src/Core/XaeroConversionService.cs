using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MCHostSwitcher.Core
{
    public enum ConversionDirection
    {
        HostToGuest,
        GuestToHost,
        GuestToGuest
    }

    public enum ConversionOutputMode
    {
        CopyPreserveSource,
        InPlaceMove
    }

    public sealed class ConversionOptions
    {
        public string XaeroRoot { get; set; }
        public string SaveName { get; set; }
        public ConversionDirection Direction { get; set; }
        public ConversionOutputMode OutputMode { get; set; }
        public string CustomExportXaeroRoot { get; set; }
        public string WorldId { get; set; }
        public string ServerAddress { get; set; }
        public string TargetWorldName { get; set; }
        public bool AllowIncompleteDimensions { get; set; }
        public bool ReplaceExistingTarget { get; set; }
        public bool EnableOfflineMcaGeneration { get; set; }
        public string WorldSaveDir { get; set; }
        public int MaxDegreeOfParallelism { get; set; }
        public bool IncludeMinimapWaypoints { get; set; }
        public bool FilterDeathWaypoints { get; set; }
        public HashSet<string> SelectedOfflineDimensions { get; set; }

        public ConversionOptions()
        {
            OutputMode = ConversionOutputMode.InPlaceMove;
            MaxDegreeOfParallelism = Math.Max(1, Math.Min(4, Environment.ProcessorCount - 1));
            IncludeMinimapWaypoints = true;
            FilterDeathWaypoints = false;
        }
    }

    public sealed class OfflineDimensionPlan
    {
        public string DimensionName { get; set; }
        public string RegionDir { get; set; }
        public string DimensionTypeId { get; set; }
        public bool HasCeiling { get; set; }
        public string CeilingReason { get; set; }
        public List<RegionFileEntry> RegionFiles { get; private set; }

        public OfflineDimensionPlan()
        {
            RegionFiles = new List<RegionFileEntry>();
        }
    }

    public sealed class ConversionProgress
    {
        public int CompletedUnits { get; set; }
        public int TotalUnits { get; set; }
        public string CurrentDimension { get; set; }
        public string CurrentItem { get; set; }
        public string Message { get; set; }
    }

    public sealed class ValidationResult
    {
        public ValidationResult()
        {
            Errors = new List<string>();
            Warnings = new List<string>();
            Details = new List<string>();
            IncompleteDimensions = new List<string>();
            ConvertedDimensions = new List<string>();
            OfflineGeneratableDimensions = new List<OfflineDimensionPlan>();
            AllDiscoverableOfflineDimensions = new List<OfflineDimensionPlan>();
            MinimapWaypointDimensions = new List<string>();
            ResidualWaypointFiles = new List<string>();
        }

        public List<string> Errors { get; private set; }
        public List<string> Warnings { get; private set; }
        public List<string> Details { get; private set; }
        public List<string> IncompleteDimensions { get; private set; }
        public List<string> ConvertedDimensions { get; private set; }
        public List<OfflineDimensionPlan> OfflineGeneratableDimensions { get; private set; }
        public List<OfflineDimensionPlan> AllDiscoverableOfflineDimensions { get; private set; }
        public List<string> MinimapWaypointDimensions { get; private set; }
        public List<string> ResidualWaypointFiles { get; private set; }
        public string DetectedWorldId { get; set; }
        public string EffectiveWorldId { get; set; }
        public string WorldIdSource { get; set; }
        public string AutoDetectedSaveWorldId { get; set; }
        public string NormalizedServerSuffix { get; set; }
        public string TargetSaveName { get; set; }
        public string EffectiveOutputXaeroRoot { get; set; }
        public string ExportPackageRoot { get; set; }
        public bool IsCustomExport { get; set; }
        public string ResolvedWorldSaveDir { get; set; }
        public int TotalOfflineMcaFiles { get; set; }
        public bool MinimapMissing { get; set; }
        public bool TargetAlreadyExists { get; set; }
        public int PlannedWorldMapConnections { get; set; }
        public int PlannedMinimapConnections { get; set; }
        public int FilteredDeathWaypointCount { get; set; }

        public bool HasErrors
        {
            get { return Errors.Count > 0; }
        }
    }

    public sealed class ConversionResult
    {
        public bool Success { get; set; }
        public bool Cancelled { get; set; }
        public ConversionOutputMode OutputMode { get; set; }
        public string OutputXaeroRoot { get; set; }
        public string ExportPackageRoot { get; set; }
        public string ExportReadmePath { get; set; }
        public string TargetSaveName { get; set; }
        public bool IsCustomExport { get; set; }
        public string BackupPath { get; set; }
        public List<string> Log { get; private set; }
        public List<string> OfflineGeneratedDimensions { get; private set; }
        public int OfflineGeneratedZipCount { get; set; }
        public int OfflineCorruptedChunkCount { get; set; }
        public int FilteredDeathWaypointCount { get; set; }

        public ConversionResult()
        {
            Log = new List<string>();
            OfflineGeneratedDimensions = new List<string>();
        }
    }

    public sealed class XaeroConversionService
    {
        public const int LargeOfflineMcaWarningThreshold = 500;

        private static readonly Regex DimFolderRegex = new Regex(
            @"^DIM(-?[0-9]+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static bool IsXaeroDeathWaypointLine(string line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return false;
            }
            string trimmed = line.Trim();
            if (!trimmed.StartsWith("waypoint:", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            string[] parts = trimmed.Split(':');
            if (parts.Length < 9)
            {
                return false;
            }
            int waypointType;
            if (!int.TryParse(
                parts[8].Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out waypointType))
            {
                return false;
            }
            // Bytecode-verified against Xaeros_Minimap_25.0.0_Forge_1.20.jar WaypointPurpose:
            // 0=NORMAL, 1=DEATH (gui.xaero_deathpoint), 2=OLD_DEATH (gui.xaero_deathpoint_old), 3=DESTINATION
            return waypointType == 1 || waypointType == 2;
        }

        private static byte[] FilterDeathWaypointsFromFile(string filePath, out int removedCount)
        {
            removedCount = 0;
            TextConfig doc = TextConfig.Read(filePath);
            int before = doc.Lines.Count;
            doc.Lines.RemoveAll(delegate(string line)
            {
                return IsXaeroDeathWaypointLine(line);
            });
            removedCount = before - doc.Lines.Count;
            return doc.ToBytes();
        }

        private static int CountDeathWaypointsInFile(string filePath)
        {
            if (!File.Exists(filePath))
            {
                return 0;
            }
            try
            {
                TextConfig doc = TextConfig.Read(filePath);
                int count = 0;
                for (int i = 0; i < doc.Lines.Count; i++)
                {
                    if (IsXaeroDeathWaypointLine(doc.Lines[i]))
                    {
                        count++;
                    }
                }
                return count;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        public ValidationResult Validate(ConversionOptions options)
        {
            ValidationResult result = new ValidationResult();
            if (options == null)
            {
                result.Errors.Add("转换参数为空。");
                return result;
            }

            string xaeroRoot = options.XaeroRoot ?? string.Empty;
            string worldMapRoot = Path.Combine(xaeroRoot, "world-map");
            string minimapRoot = Path.Combine(xaeroRoot, "minimap");
            if (!Directory.Exists(worldMapRoot))
            {
                result.Errors.Add("找不到包含 world-map 的 xaero 目录。");
                return result;
            }

            string worldSave = Path.Combine(worldMapRoot, options.SaveName ?? string.Empty);
            if (string.IsNullOrWhiteSpace(options.SaveName) || !Directory.Exists(worldSave))
            {
                result.Errors.Add("world-map 中找不到所选存档。");
                return result;
            }

            bool hasMinimapRoot = Directory.Exists(minimapRoot);
            string minimapSave = Path.Combine(minimapRoot, options.SaveName ?? string.Empty);
            bool hasMinimapSave = hasMinimapRoot && Directory.Exists(minimapSave);
            bool processMinimap = options.IncludeMinimapWaypoints && hasMinimapSave;
            if (!options.IncludeMinimapWaypoints)
            {
                result.Details.Add("路径点控制：不包含 minimap（仅处理 world-map 大地图，完全不改动 minimap 目录）");
            }
            else if (!hasMinimapRoot)
            {
                result.MinimapMissing = true;
                result.Warnings.Add("未找到 minimap 目录，将仅转换 world-map（宽容模式）。");
            }
            else if (!hasMinimapSave)
            {
                result.MinimapMissing = true;
                result.Warnings.Add("minimap 中找不到同名存档，将仅转换 world-map（宽容模式）。");
            }

            if (options.Direction == ConversionDirection.HostToGuest)
            {
                ResolveOutputXaeroRoot(options, worldSave, processMinimap ? minimapSave : null, result);
                ValidateHostToGuest(options, worldSave, minimapSave, processMinimap, result);
            }
            else if (options.Direction == ConversionDirection.GuestToGuest)
            {
                ResolveOutputXaeroRoot(options, worldSave, processMinimap ? minimapSave : null, result);
                ValidateGuestToGuest(options, worldSave, minimapSave, processMinimap, result);
            }
            else
            {
                ResolveOutputXaeroRoot(options, worldSave, processMinimap ? minimapSave : null, result);
                ValidateGuestToHost(options, worldSave, minimapSave, processMinimap, result);
            }

            return result;
        }

        private static void ResolveOutputXaeroRoot(
            ConversionOptions options,
            string sourceWorld,
            string sourceMinimap,
            ValidationResult result)
        {
            string sourceRoot = WorkspaceLocator.TrimDir(Path.GetFullPath(options.XaeroRoot));
            bool isCopy = options.OutputMode == ConversionOutputMode.CopyPreserveSource;
            result.EffectiveOutputXaeroRoot = sourceRoot;
            result.ExportPackageRoot = null;
            result.IsCustomExport = false;

            if (!isCopy || string.IsNullOrWhiteSpace(options.CustomExportXaeroRoot))
            {
                return;
            }

            string rawExport = options.CustomExportXaeroRoot.Trim();
            string exportRoot;
            try
            {
                exportRoot = WorkspaceLocator.TrimDir(Path.GetFullPath(rawExport));
            }
            catch (Exception ex)
            {
                result.Errors.Add("导出目录路径无效：" + ex.Message);
                return;
            }

            if (File.Exists(exportRoot))
            {
                result.Errors.Add("导出目录不能是已存在的文件：" + exportRoot);
                return;
            }
            if (IsPathSameOrUnder(exportRoot, sourceWorld) ||
                (!string.IsNullOrEmpty(sourceMinimap) && IsPathSameOrUnder(exportRoot, sourceMinimap)))
            {
                result.Errors.Add("导出目录不能位于源存档目录内部（防止递归复制）。");
                return;
            }

            // 标准 xaero\ 层级输出：若用户所选目录已名为 xaero，则直接在其下输出，避免 xaero\xaero\ 套娃
            string effectiveXaeroRoot = string.Equals(
                Path.GetFileName(exportRoot),
                "xaero",
                StringComparison.OrdinalIgnoreCase)
                ? exportRoot
                : Path.Combine(exportRoot, "xaero");

            if (IsPathSameOrUnder(effectiveXaeroRoot, sourceWorld) ||
                (!string.IsNullOrEmpty(sourceMinimap) && IsPathSameOrUnder(effectiveXaeroRoot, sourceMinimap)))
            {
                result.Errors.Add("导出目录不能位于源存档目录内部（防止递归复制）。");
                return;
            }

            if (string.Equals(effectiveXaeroRoot, sourceRoot, StringComparison.OrdinalIgnoreCase))
            {
                result.EffectiveOutputXaeroRoot = sourceRoot;
                result.ExportPackageRoot = null;
                result.IsCustomExport = false;
            }
            else
            {
                result.EffectiveOutputXaeroRoot = effectiveXaeroRoot;
                result.ExportPackageRoot = exportRoot;
                result.IsCustomExport = true;
            }
        }

        private static void WriteCustomExportReadme(
            FileTransaction transaction,
            ValidationResult validation,
            bool includedMinimap,
            ConversionResult result)
        {
            if (!validation.IsCustomExport || string.IsNullOrEmpty(validation.ExportPackageRoot))
            {
                return;
            }
            string readmePath = Path.Combine(validation.ExportPackageRoot, "使用说明.txt");
            string contentDesc = includedMinimap
                ? "（含 world-map 大地图与 minimap 路径点）"
                : "（仅含 world-map 大地图，不会覆盖你原有的 minimap 路径点）";
            string text =
                "Xaero 地图分享包使用说明" + contentDesc + "\r\n" +
                "1. 完全退出 Minecraft 游戏。\r\n" +
                "2. 将本目录中的 xaero 文件夹复制到你的版本根目录（如 .minecraft\\ 或 .minecraft\\versions\\<整合包名>\\），选择合并/覆盖。\r\n" +
                "3. 启动游戏并进入对应服务器/存档即可查看地图。\r\n" +
                "提示：如果本目录本身就是 xaero 文件夹，请直接把整个 xaero 文件夹复制到版本根目录合并覆盖。\r\n";
            transaction.WriteFile(readmePath, new UTF8Encoding(false).GetBytes(text));
            result.ExportPackageRoot = validation.ExportPackageRoot;
            result.ExportReadmePath = readmePath;
            result.Log.Add("已生成导出说明文件：" + readmePath);
        }

        private static bool IsPathSameOrUnder(string candidate, string baseDir)
        {
            if (string.IsNullOrEmpty(candidate) || string.IsNullOrEmpty(baseDir))
            {
                return false;
            }
            string c = WorkspaceLocator.TrimDir(Path.GetFullPath(candidate));
            string b = WorkspaceLocator.TrimDir(Path.GetFullPath(baseDir));
            if (string.Equals(c, b, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            string prefix = b.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                Path.DirectorySeparatorChar;
            return c.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private static string ResolveAutoWorldSaveDir(ConversionOptions options)
        {
            if (!string.IsNullOrWhiteSpace(options.WorldSaveDir))
            {
                return WorkspaceLocator.TrimDir(options.WorldSaveDir.Trim());
            }
            if (string.IsNullOrWhiteSpace(options.XaeroRoot) || string.IsNullOrWhiteSpace(options.SaveName))
            {
                return null;
            }
            try
            {
                string trimmed = WorkspaceLocator.TrimDir(options.XaeroRoot);
                DirectoryInfo parent = Directory.GetParent(trimmed);
                if (parent != null)
                {
                    return Path.Combine(parent.FullName, "saves", options.SaveName);
                }
            }
            catch (Exception) { }
            return null;
        }

        private static void ValidateHostToGuest(
            ConversionOptions options,
            string worldSave,
            string minimapSave,
            bool hasMinimapSave,
            ValidationResult result)
        {
            bool isCopy = options.OutputMode == ConversionOutputMode.CopyPreserveSource;
            string outputXaeroRoot = !string.IsNullOrEmpty(result.EffectiveOutputXaeroRoot)
                ? result.EffectiveOutputXaeroRoot
                : (options.XaeroRoot ?? string.Empty);
            string outputWorldMapRoot = Path.Combine(outputXaeroRoot, "world-map");
            string outputMinimapRoot = Path.Combine(outputXaeroRoot, "minimap");

            string[] dimensions = Directory.GetDirectories(worldSave);
            if (dimensions.Length == 0)
            {
                result.Errors.Add("所选存档中没有维度目录。");
            }

            string worldSaveDir = ResolveAutoWorldSaveDir(options);
            bool hasWorldSaveDir = !string.IsNullOrEmpty(worldSaveDir) && Directory.Exists(worldSaveDir);
            if (options.EnableOfflineMcaGeneration && hasWorldSaveDir)
            {
                result.ResolvedWorldSaveDir = worldSaveDir;
            }

            // 尝试从存档根目录 xaeromap.txt 自动识别世界 ID
            string saveWorldId = null;
            if (hasWorldSaveDir && XaeroTemplateScanner.TryReadWorldIdFromSave(worldSaveDir, out saveWorldId))
            {
                result.AutoDetectedSaveWorldId = saveWorldId;
            }

            string manualWorldId = (options.WorldId ?? string.Empty).Trim();
            string effectiveWorldId;
            if (string.IsNullOrEmpty(manualWorldId) && !string.IsNullOrEmpty(saveWorldId))
            {
                effectiveWorldId = saveWorldId;
                result.WorldIdSource = "存档 xaeromap.txt";
                result.Details.Add("世界 ID 来源：存档 xaeromap.txt (" + saveWorldId + ")");
            }
            else
            {
                effectiveWorldId = manualWorldId;
                result.WorldIdSource = string.IsNullOrEmpty(manualWorldId) ? "未指定" : "手动/模板输入";
                if (!string.IsNullOrEmpty(saveWorldId) &&
                    IsSignedInteger(effectiveWorldId) &&
                    !string.Equals(effectiveWorldId, saveWorldId, StringComparison.Ordinal))
                {
                    result.Warnings.Add("手动填写的世界 ID (" + effectiveWorldId + ") 与存档 xaeromap.txt (" +
                        saveWorldId + ") 不一致，请确认是否为目标服务器 ID。");
                }
            }
            result.EffectiveWorldId = effectiveWorldId;

            // 服务器地址自动清洗
            string rawServer = (options.ServerAddress ?? string.Empty).Trim();
            string cleanedSuffix = XaeroTemplateScanner.FormatXaeroServerSuffix(rawServer);
            result.NormalizedServerSuffix = cleanedSuffix;
            string targetSaveName = "Multiplayer_" + cleanedSuffix;
            result.TargetSaveName = targetSaveName;

            if (!string.IsNullOrEmpty(cleanedSuffix))
            {
                if (!string.Equals(rawServer, cleanedSuffix, StringComparison.Ordinal))
                {
                    result.Details.Add("服务器地址自动清洗：" + rawServer + " → " + cleanedSuffix);
                }
                result.Details.Add("目标目录：" + targetSaveName +
                    (result.IsCustomExport ? ("（导出至 " + result.EffectiveOutputXaeroRoot + "）") : string.Empty));
            }
            result.Details.Add("输出模式：" + (isCopy
                ? (result.IsCustomExport ? "复制并导出到指定目录（源目录零改动）" : "复制输出（保留源存档不动）")
                : "原地转换（移动并改名）"));

            HashSet<string> incompleteSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> offlineSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> selectedOfflineFilter = options.SelectedOfflineDimensions != null
                ? new HashSet<string>(options.SelectedOfflineDimensions, StringComparer.OrdinalIgnoreCase)
                : null;
            bool anyMissingNative = false;

            foreach (string dimension in dimensions)
            {
                string dimensionName = Path.GetFileName(dimension);
                if (Directory.Exists(Path.Combine(dimension, "cm$converted")))
                {
                    result.ConvertedDimensions.Add(dimensionName);
                    continue;
                }

                anyMissingNative = true;
                if (options.EnableOfflineMcaGeneration && hasWorldSaveDir)
                {
                    string regionDir = DimensionRegionLocator.ResolveRegionDirectory(worldSaveDir, dimensionName);
                    List<RegionFileEntry> mcaFiles = DimensionRegionLocator.FindNonEmptyRegionFiles(regionDir);
                    if (mcaFiles.Count > 0)
                    {
                        string ceilReason;
                        bool hasCeiling = DimensionRegionLocator.DetectHasCeiling(
                            worldSaveDir, options.XaeroRoot, options.SaveName, dimensionName, out ceilReason);
                        if (!hasCeiling &&
                            !string.Equals(dimensionName, "null", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(dimensionName, "DIM1", StringComparison.OrdinalIgnoreCase))
                        {
                            if (DimensionRegionLocator.DetectBedrockCeilingFromMca(mcaFiles[0].FilePath))
                            {
                                hasCeiling = true;
                                ceilReason = "实测顶部基岩封顶";
                            }
                        }

                        OfflineDimensionPlan plan = new OfflineDimensionPlan();
                        plan.DimensionName = dimensionName;
                        plan.RegionDir = regionDir;
                        plan.DimensionTypeId = DimensionRegionLocator.ResolveDimensionTypeId(
                            worldSaveDir, options.XaeroRoot, options.SaveName, dimensionName);
                        plan.HasCeiling = hasCeiling;
                        plan.CeilingReason = ceilReason;
                        plan.RegionFiles.AddRange(mcaFiles);

                        result.AllDiscoverableOfflineDimensions.Add(plan);

                        bool isSelected = (selectedOfflineFilter == null) || selectedOfflineFilter.Contains(dimensionName);
                        if (isSelected)
                        {
                            result.OfflineGeneratableDimensions.Add(plan);
                            result.TotalOfflineMcaFiles += mcaFiles.Count;
                            offlineSet.Add(dimensionName);
                            continue;
                        }
                        else
                        {
                            result.IncompleteDimensions.Add(dimensionName);
                            incompleteSet.Add(dimensionName);
                            result.Warnings.Add(
                                dimensionName + "（" + mcaFiles.Count + " 个 .mca）未勾选离线生成，将按常规跳过大地图；minimap 航点将完整保留。");
                            continue;
                        }
                    }
                }

                result.IncompleteDimensions.Add(dimensionName);
                incompleteSet.Add(dimensionName);
                result.Warnings.Add(
                    dimensionName +
                    (options.EnableOfflineMcaGeneration
                        ? " 缺少 cm$converted 且未找到有效 .mca 区域，将仅备份跳过该大地图维度；minimap 航点将完整保留。"
                        : " 缺少 cm$converted（未在游戏内转换所有区域），将仅备份跳过该大地图维度；minimap 航点将完整保留。"));
            }

            if (result.OfflineGeneratableDimensions.Count > 0)
            {
                List<string> largeDimNames = new List<string>();
                foreach (OfflineDimensionPlan plan in result.OfflineGeneratableDimensions)
                {
                    if (plan.RegionFiles.Count > LargeOfflineMcaWarningThreshold)
                    {
                        largeDimNames.Add(plan.DimensionName + " (" + plan.RegionFiles.Count + ")");
                    }
                }
                if (result.TotalOfflineMcaFiles > LargeOfflineMcaWarningThreshold || largeDimNames.Count > 0)
                {
                    string largePart = largeDimNames.Count > 0
                        ? ("，其中超大维度：" + string.Join("、", largeDimNames.ToArray()))
                        : string.Empty;
                    result.Warnings.Add(
                        "⚠ 大体积离线生成预警：当前已勾选 " + result.TotalOfflineMcaFiles + " 个 .mca 区域文件（超过 " +
                        LargeOfflineMcaWarningThreshold + " 个阈值）" + largePart +
                        "。离线扫描可能需要较长时间并占用较多临时磁盘空间，建议取消勾选超大维度或先在游戏内点击「转换所有区域」。");
                }
            }

            if (options.EnableOfflineMcaGeneration && anyMissingNative && !hasWorldSaveDir)
            {
                result.Warnings.Add("已开启离线 .mca 生成，但未找到有效的本地世界存档目录：" +
                    (worldSaveDir ?? "(空)") + "。缺失维度将按跳过处理。");
            }

            if (dimensions.Length > 0 &&
                result.ConvertedDimensions.Count == 0 &&
                result.OfflineGeneratableDimensions.Count == 0)
            {
                result.Errors.Add(options.EnableOfflineMcaGeneration
                    ? "全部 world-map 维度都缺少 cm$converted，且未能从存档 .mca 匹配到任何可生成区域。"
                    : "全部 world-map 维度都缺少 cm$converted，无法生成联机地图。请先在游戏内点击「转换所有区域」，或勾选离线 .mca 自动生成。");
            }

            if (!IsSignedInteger(effectiveWorldId))
            {
                result.Errors.Add("世界 ID 必须是合法的 32 位有符号整数（支持负数）。");
            }
            if (!IsSafeFolderSuffix(cleanedSuffix))
            {
                result.Errors.Add("服务器地址为空或包含 Windows 文件夹不允许的字符。");
            }

            if (!result.IsCustomExport &&
                string.Equals(targetSaveName, options.SaveName, StringComparison.OrdinalIgnoreCase))
            {
                result.Errors.Add("目标存档名不能与当前存档名相同。");
            }
            else if (IsSafeFolderSuffix(cleanedSuffix))
            {
                bool targetWmExists = Directory.Exists(Path.Combine(outputWorldMapRoot, targetSaveName));
                bool targetMmExists = hasMinimapSave && Directory.Exists(Path.Combine(outputMinimapRoot, targetSaveName));
                if (targetWmExists || targetMmExists)
                {
                    result.TargetAlreadyExists = true;
                    if (!options.ReplaceExistingTarget)
                    {
                        result.Errors.Add("目标存档已存在：" + targetSaveName +
                            (result.IsCustomExport ? ("（位于导出目录 " + outputXaeroRoot + "）") : string.Empty) +
                            "（若需覆盖，可勾选「先备份并替换已有目标」）。");
                    }
                    else
                    {
                        result.Warnings.Add("目标存档 " + targetSaveName +
                            " 已存在，转换前将自动移入备份目录再替换。");
                    }
                }
            }

            if (!File.Exists(Path.Combine(worldSave, "server_config.txt")))
            {
                result.Errors.Add("world-map 存档缺少 server_config.txt。");
            }

            // 仅校验将参与转换的维度（跳过 IncompleteDimensions；离线维度缺 dimension_config.txt 将自动补全）
            foreach (string dimension in dimensions)
            {
                string dimensionName = Path.GetFileName(dimension);
                if (incompleteSet.Contains(dimensionName))
                {
                    continue;
                }

                if (!offlineSet.Contains(dimensionName))
                {
                    string dimensionConfig = Path.Combine(dimension, "dimension_config.txt");
                    if (!File.Exists(dimensionConfig))
                    {
                        result.Errors.Add(dimensionName + " 缺少 dimension_config.txt。");
                    }
                }

                if (!isCopy && IsSignedInteger(effectiveWorldId))
                {
                    string worldFolder = Path.Combine(dimension, "mw$" + effectiveWorldId);
                    if (Directory.Exists(worldFolder))
                    {
                        result.Errors.Add(dimensionName + " 已存在 mw$" + effectiveWorldId + " 文件夹。");
                    }
                }
            }

            // 解耦：校验 minimap 的全部 dim%*，绝不跳过 IncompleteDimensions 对应的航点！
            HashSet<string> minimapConnDims = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string dim in result.ConvertedDimensions)
            {
                minimapConnDims.Add(GetMinimapDimensionName(dim));
            }
            foreach (OfflineDimensionPlan plan in result.OfflineGeneratableDimensions)
            {
                minimapConnDims.Add(GetMinimapDimensionName(plan.DimensionName));
            }
            if (hasMinimapSave)
            {
                foreach (string dimension in Directory.GetDirectories(minimapSave, "dim%*"))
                {
                    string mmDimName = Path.GetFileName(dimension);
                    string waypoints = Path.Combine(dimension, "waypoints.txt");
                    string targetWaypoints = Path.Combine(dimension, "mw$" + effectiveWorldId + "_1.txt");
                    if (!File.Exists(waypoints))
                    {
                        result.Warnings.Add("minimap/" + mmDimName + " 没有 waypoints.txt，将跳过改名。");
                    }
                    else
                    {
                        result.MinimapWaypointDimensions.Add(mmDimName);
                        minimapConnDims.Add(mmDimName);
                        if (options.FilterDeathWaypoints)
                        {
                            result.FilteredDeathWaypointCount += CountDeathWaypointsInFile(waypoints);
                        }
                    }
                    if (!isCopy && IsSignedInteger(effectiveWorldId) && File.Exists(targetWaypoints))
                    {
                        result.Errors.Add("minimap/" + mmDimName + " 已存在 mw$" + effectiveWorldId + "_1.txt。");
                    }
                }
                if (options.FilterDeathWaypoints)
                {
                    result.Details.Add("死亡点过滤：预计移除 " + result.FilteredDeathWaypointCount + " 个自动死亡点（保留全部玩家自建航点）。");
                }
            }

            int wmCount = result.ConvertedDimensions.Count + result.OfflineGeneratableDimensions.Count;
            result.PlannedWorldMapConnections = wmCount * (wmCount - 1) / 2;
            int mmCount = hasMinimapSave ? minimapConnDims.Count : 0;
            result.PlannedMinimapConnections = mmCount * (mmCount - 1) / 2;
            result.Details.Add("原生 cm$converted 维度（保留原生）：" + result.ConvertedDimensions.Count + " 个");
            if (options.EnableOfflineMcaGeneration || result.OfflineGeneratableDimensions.Count > 0)
            {
                result.Details.Add("可离线 .mca 生成维度：" + result.OfflineGeneratableDimensions.Count +
                    " 个（共 " + result.TotalOfflineMcaFiles + " 个非空 .mca 区域）");
            }
            if (result.IncompleteDimensions.Count > 0)
            {
                result.Details.Add("无地图且无 .mca 维度（跳过大地图、保留航点）：" + result.IncompleteDimensions.Count + " 个");
            }
            result.Details.Add("预计生成 " + result.PlannedWorldMapConnections + " 条大地图 connection: 互联。");
            if (hasMinimapSave)
            {
                result.Details.Add("保留并转换 minimap 航点维度：" + result.MinimapWaypointDimensions.Count +
                    " 个，预计生成 " + result.PlannedMinimapConnections + " 条小地图 connection: 互联。");
            }
        }

        private static void ValidateGuestToHost(
            ConversionOptions options,
            string worldSave,
            string minimapSave,
            bool hasMinimapSave,
            ValidationResult result)
        {
            bool isCopy = options.OutputMode == ConversionOutputMode.CopyPreserveSource;
            string outputXaeroRoot = !string.IsNullOrEmpty(result.EffectiveOutputXaeroRoot)
                ? result.EffectiveOutputXaeroRoot
                : (options.XaeroRoot ?? string.Empty);
            string outputWorldMapRoot = Path.Combine(outputXaeroRoot, "world-map");
            string outputMinimapRoot = Path.Combine(outputXaeroRoot, "minimap");

            string targetName = GetTargetWorldName(options);
            result.TargetSaveName = targetName;
            if (!IsSafeFolderSuffix(targetName))
            {
                result.Errors.Add("新的世界名称不能为空或包含 Windows 文件夹不允许的字符。");
            }
            if (!result.IsCustomExport &&
                string.Equals(targetName, options.SaveName, StringComparison.OrdinalIgnoreCase))
            {
                result.Errors.Add("新的世界名称不能与当前存档名称相同。");
            }
            if (IsSafeFolderSuffix(targetName) &&
                (Directory.Exists(Path.Combine(outputWorldMapRoot, targetName)) ||
                (hasMinimapSave && Directory.Exists(Path.Combine(outputMinimapRoot, targetName)))))
            {
                result.TargetAlreadyExists = true;
                if (!options.ReplaceExistingTarget)
                {
                    result.Errors.Add("目标存档已存在：" + targetName +
                        (result.IsCustomExport ? ("（位于导出目录 " + outputXaeroRoot + "）") : string.Empty));
                }
                else
                {
                    result.Warnings.Add("目标存档 " + targetName + " 已存在，转换前将自动移入备份目录再替换。");
                }
            }

            result.Details.Add("输出模式：" + (isCopy
                ? (result.IsCustomExport ? "复制并导出到指定目录（源目录零改动）" : "复制输出（保留源存档不动）")
                : "原地转换（移动并改名）"));

            if (!File.Exists(Path.Combine(worldSave, "server_config.txt")))
            {
                result.Errors.Add("world-map 存档缺少 server_config.txt。");
            }

            string detectedId = null;
            string[] dimensions = Directory.GetDirectories(worldSave);
            if (dimensions.Length == 0)
            {
                result.Errors.Add("所选存档中没有维度目录。");
            }

            foreach (string dimension in dimensions)
            {
                string dimensionName = Path.GetFileName(dimension);
                string[] worldFolders = Directory.GetDirectories(dimension, "mw$*");
                if (worldFolders.Length == 0)
                {
                    result.Warnings.Add(dimensionName + " 没有 mw$ 数据，将跳过。");
                    continue;
                }
                if (worldFolders.Length > 1)
                {
                    result.Errors.Add(dimensionName + " 中存在多个 mw$ 世界文件夹。");
                    continue;
                }

                string worldFolder = worldFolders[0];
                string folderName = Path.GetFileName(worldFolder);
                string worldId = folderName.Substring(3);
                if (!IsSignedInteger(worldId))
                {
                    result.Errors.Add(dimensionName + " 的 mw$ 文件夹没有有效的整数世界 ID：" + folderName);
                }
                else if (detectedId == null)
                {
                    detectedId = worldId;
                }
                else if (!string.Equals(detectedId, worldId, StringComparison.Ordinal))
                {
                    result.Errors.Add(dimensionName + " 的世界 ID (" + worldId +
                        ") 与其他维度 (" + detectedId + ") 不一致。");
                }

                string dimensionConfig = Path.Combine(dimension, "dimension_config.txt");
                if (!File.Exists(dimensionConfig))
                {
                    result.Errors.Add(dimensionName + " 缺少 dimension_config.txt。");
                }

                CheckPromotionConflict(result, dimensionName, dimension, worldFolder, "cache");
                CheckPromotionConflict(result, dimensionName, dimension, worldFolder, "cache_1");
                CheckPromotionConflict(result, dimensionName, dimension, worldFolder, "caves");
                CheckPromotionConflict(result, dimensionName, dimension, worldFolder, ".lock");
            }

            result.DetectedWorldId = detectedId;
            result.EffectiveWorldId = detectedId;
            if (detectedId == null && !result.HasErrors)
            {
                result.Errors.Add("没有可转换的 mw$ 世界数据。");
            }

            if (hasMinimapSave && !string.IsNullOrEmpty(detectedId))
            {
                string exactPattern = "mw$" + detectedId + "_*.txt";
                foreach (string dimension in Directory.GetDirectories(minimapSave, "dim%*"))
                {
                    string mmDimName = Path.GetFileName(dimension);
                    string[] allMwFiles = Directory.GetFiles(dimension, "mw$*.txt");
                    List<string> exactMatches = new List<string>();
                    List<string> residuals = new List<string>();
                    string exactPrefix = "mw$" + detectedId + "_";

                    foreach (string file in allMwFiles)
                    {
                        string fn = Path.GetFileName(file);
                        if (fn.StartsWith(exactPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            exactMatches.Add(file);
                        }
                        else
                        {
                            residuals.Add(file);
                        }
                    }

                    if (exactMatches.Count == 0)
                    {
                        result.Warnings.Add("minimap/" + mmDimName + " 没有匹配 " + exactPattern + " 的航点文件，将跳过。");
                    }
                    else if (exactMatches.Count > 1)
                    {
                        result.Errors.Add("minimap/" + mmDimName + " 存在多个匹配 " + exactPattern + " 的航点文件。");
                    }
                    else
                    {
                        result.MinimapWaypointDimensions.Add(mmDimName);
                        if (options.FilterDeathWaypoints)
                        {
                            result.FilteredDeathWaypointCount += CountDeathWaypointsInFile(exactMatches[0]);
                        }
                    }

                    foreach (string res in residuals)
                    {
                        string label = mmDimName + "/" + Path.GetFileName(res);
                        result.ResidualWaypointFiles.Add(label);
                        result.Warnings.Add("发现无关残留航点文件：" + label +
                            (isCopy ? "，复制输出时将忽略而不写入目标存档（源目录不动）。" : "，转换时将移入备份而不混入目标存档。"));
                    }

                    if (!isCopy && File.Exists(Path.Combine(dimension, "waypoints.txt")))
                    {
                        result.Errors.Add("minimap/" + mmDimName + " 已存在 waypoints.txt。");
                    }
                }
                if (options.FilterDeathWaypoints)
                {
                    result.Details.Add("死亡点过滤：预计移除 " + result.FilteredDeathWaypointCount + " 个自动死亡点（保留全部玩家自建航点）。");
                }
            }
        }

        private static void ValidateGuestToGuest(
            ConversionOptions options,
            string worldSave,
            string minimapSave,
            bool processMinimap,
            ValidationResult result)
        {
            bool isCopy = options.OutputMode == ConversionOutputMode.CopyPreserveSource;
            string outputXaeroRoot = !string.IsNullOrEmpty(result.EffectiveOutputXaeroRoot)
                ? result.EffectiveOutputXaeroRoot
                : (options.XaeroRoot ?? string.Empty);
            string outputWorldMapRoot = Path.Combine(outputXaeroRoot, "world-map");
            string outputMinimapRoot = Path.Combine(outputXaeroRoot, "minimap");

            string rawServer = (options.ServerAddress ?? string.Empty).Trim();
            string cleanedSuffix = XaeroTemplateScanner.FormatXaeroServerSuffix(rawServer);
            result.NormalizedServerSuffix = cleanedSuffix;
            string targetSaveName = "Multiplayer_" + cleanedSuffix;
            result.TargetSaveName = targetSaveName;

            if (!IsSafeFolderSuffix(cleanedSuffix))
            {
                result.Errors.Add("新服务器地址为空或包含 Windows 文件夹不允许的字符。");
            }
            else
            {
                if (!string.Equals(rawServer, cleanedSuffix, StringComparison.Ordinal))
                {
                    result.Details.Add("新服务器地址自动清洗：" + rawServer + " → " + cleanedSuffix);
                }
                result.Details.Add("目标目录：" + targetSaveName +
                    (result.IsCustomExport ? ("（导出至 " + result.EffectiveOutputXaeroRoot + "）") : string.Empty));
            }
            result.Details.Add("输出模式：" + (isCopy
                ? (result.IsCustomExport ? "复制并导出到指定目录（源目录零改动）" : "复制输出（保留源存档不动）")
                : "原地迁移（移动并改名）"));

            if (!result.IsCustomExport &&
                string.Equals(targetSaveName, options.SaveName, StringComparison.OrdinalIgnoreCase))
            {
                result.Errors.Add("目标联机地址不能与当前源存档相同。");
            }
            else if (IsSafeFolderSuffix(cleanedSuffix))
            {
                bool targetWmExists = Directory.Exists(Path.Combine(outputWorldMapRoot, targetSaveName));
                bool targetMmExists = processMinimap && Directory.Exists(Path.Combine(outputMinimapRoot, targetSaveName));
                if (targetWmExists || targetMmExists)
                {
                    result.TargetAlreadyExists = true;
                    if (!options.ReplaceExistingTarget)
                    {
                        result.Errors.Add("目标存档已存在：" + targetSaveName +
                            (result.IsCustomExport ? ("（位于导出目录 " + outputXaeroRoot + "）") : string.Empty) +
                            "（若需覆盖，可勾选「先备份并替换已有目标」）。");
                    }
                    else
                    {
                        result.Warnings.Add("目标存档 " + targetSaveName + " 已存在，迁移前将自动移入备份目录再替换。");
                    }
                }
            }

            if (!File.Exists(Path.Combine(worldSave, "server_config.txt")))
            {
                result.Errors.Add("world-map 存档缺少 server_config.txt。");
            }

            string detectedId = null;
            string[] dimensions = Directory.GetDirectories(worldSave);
            if (dimensions.Length == 0)
            {
                result.Errors.Add("所选存档中没有维度目录。");
            }

            foreach (string dimension in dimensions)
            {
                string dimensionName = Path.GetFileName(dimension);
                string[] worldFolders = Directory.GetDirectories(dimension, "mw$*");
                if (worldFolders.Length == 0)
                {
                    result.Warnings.Add(dimensionName + " 没有 mw$ 数据，将原样保留/跳过改名。");
                    continue;
                }
                if (worldFolders.Length > 1)
                {
                    result.Errors.Add(dimensionName + " 中存在多个 mw$ 世界文件夹。");
                    continue;
                }

                string worldFolder = worldFolders[0];
                string folderName = Path.GetFileName(worldFolder);
                string worldId = folderName.Substring(3);
                if (!IsSignedInteger(worldId))
                {
                    result.Errors.Add(dimensionName + " 的 mw$ 文件夹没有有效的整数世界 ID：" + folderName);
                }
                else if (detectedId == null)
                {
                    detectedId = worldId;
                }
                else if (!string.Equals(detectedId, worldId, StringComparison.Ordinal))
                {
                    result.Errors.Add(dimensionName + " 的世界 ID (" + worldId +
                        ") 与其他维度 (" + detectedId + ") 不一致。");
                }
            }

            result.DetectedWorldId = detectedId;
            if (detectedId == null && !result.HasErrors)
            {
                result.Errors.Add("没有检测到有效的 mw$<世界ID> 目录（请确认源存档为 Multiplayer_* 联机地图）。");
            }

            string manualId = (options.WorldId ?? string.Empty).Trim();
            bool worldIdChanged = false;
            if (string.IsNullOrEmpty(manualId) ||
                (!string.IsNullOrEmpty(detectedId) && string.Equals(manualId, detectedId, StringComparison.Ordinal)))
            {
                result.EffectiveWorldId = detectedId;
                result.WorldIdSource = "沿用原世界 ID";
                if (!string.IsNullOrEmpty(detectedId))
                {
                    result.Details.Add("世界 ID 策略：沿用原世界 ID (" + detectedId + ")，完整保留全部 mw$、.zip、cache、caves 与 connection:。");
                }
            }
            else if (!IsSignedInteger(manualId))
            {
                result.EffectiveWorldId = manualId;
                result.WorldIdSource = "手动输入（无效）";
                result.Errors.Add("目标世界 ID 必须是合法的 32 位有符号整数（留空则沿用原 ID）。");
            }
            else
            {
                worldIdChanged = true;
                result.EffectiveWorldId = manualId;
                result.WorldIdSource = "改写为新世界 ID";
                result.Details.Add("世界 ID 策略：将 mw$" + detectedId + " 同步改写为 mw$" + manualId + "（含航点文件名与两份配置中的 connection:）。");

                if (!isCopy)
                {
                    foreach (string dimension in dimensions)
                    {
                        string dimName = Path.GetFileName(dimension);
                        if (Directory.Exists(Path.Combine(dimension, "mw$" + manualId)))
                        {
                            result.Errors.Add(dimName + " 已存在 mw$" + manualId + " 文件夹。");
                        }
                    }
                }
            }

            if (processMinimap && !string.IsNullOrEmpty(detectedId))
            {
                string exactPrefix = "mw$" + detectedId + "_";
                string newPrefix = "mw$" + result.EffectiveWorldId + "_";
                foreach (string dimension in Directory.GetDirectories(minimapSave, "dim%*"))
                {
                    string mmDimName = Path.GetFileName(dimension);
                    foreach (string file in Directory.GetFiles(dimension, "mw$*.txt"))
                    {
                        string fn = Path.GetFileName(file);
                        if (!fn.StartsWith(exactPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        result.MinimapWaypointDimensions.Add(mmDimName);
                        if (options.FilterDeathWaypoints)
                        {
                            result.FilteredDeathWaypointCount += CountDeathWaypointsInFile(file);
                        }
                        if (worldIdChanged && !isCopy)
                        {
                            string suffix = fn.Substring(exactPrefix.Length);
                            string newFn = newPrefix + suffix;
                            if (File.Exists(Path.Combine(dimension, newFn)))
                            {
                                result.Errors.Add("minimap/" + mmDimName + " 已存在目标航点文件：" + newFn);
                            }
                        }
                    }
                }
                if (options.FilterDeathWaypoints)
                {
                    result.Details.Add("死亡点过滤：预计移除 " + result.FilteredDeathWaypointCount + " 个自动死亡点（保留全部玩家自建航点）。");
                }
            }
        }

        private static TextConfig RewriteWorldIdInConfig(TextConfig cfg, string oldId, string newId)
        {
            if (cfg == null || string.IsNullOrEmpty(oldId) || string.IsNullOrEmpty(newId) ||
                string.Equals(oldId, newId, StringComparison.Ordinal))
            {
                return cfg;
            }
            // 使用 MatchEvaluator 防止 newId 以数字开头时被 Regex.Replace 当作分组反向引用
            Regex pattern = new Regex(@"mw\$" + Regex.Escape(oldId) + @"(?![0-9])", RegexOptions.Compiled);
            for (int i = 0; i < cfg.Lines.Count; i++)
            {
                string line = cfg.Lines[i];
                if (line.IndexOf("mw$" + oldId, StringComparison.Ordinal) >= 0)
                {
                    cfg.Lines[i] = pattern.Replace(line, delegate(Match m) { return "mw$" + newId; });
                }
            }
            return cfg;
        }

        public ConversionResult Execute(ConversionOptions options, Action<string> progress)
        {
            return Execute(options, progress, null, CancellationToken.None);
        }

        public ConversionResult Execute(
            ConversionOptions options,
            Action<string> progress,
            Action<ConversionProgress> detailedProgress,
            CancellationToken cancellationToken)
        {
            ConversionResult result = new ConversionResult();
            ValidationResult validation = Validate(options);
            if (validation.HasErrors)
            {
                result.Log.AddRange(validation.Errors);
                return result;
            }
            if (validation.IncompleteDimensions.Count > 0 &&
                !options.AllowIncompleteDimensions)
            {
                result.Log.Add("检测到缺少 cm$converted 的大地图维度，开始转换前必须先确认。");
                return result;
            }

            string label;
            if (options.Direction == ConversionDirection.HostToGuest)
            {
                label = "host-to-guest";
            }
            else if (options.Direction == ConversionDirection.GuestToGuest)
            {
                label = "guest-to-guest";
            }
            else
            {
                label = "guest-to-host";
            }
            string backupRootParent = validation.IsCustomExport
                ? validation.EffectiveOutputXaeroRoot
                : options.XaeroRoot;
            string backupPath = CreateBackupDirectoryInRoot(backupRootParent, label);
            string copyStagingRoot = Path.Combine(
                validation.EffectiveOutputXaeroRoot,
                "._xcs_" + Guid.NewGuid().ToString("N").Substring(0, 6));
            result.BackupPath = backupPath;
            result.OutputMode = options.OutputMode;
            result.OutputXaeroRoot = validation.EffectiveOutputXaeroRoot;
            result.ExportPackageRoot = validation.ExportPackageRoot;
            result.TargetSaveName = validation.TargetSaveName;
            result.IsCustomExport = validation.IsCustomExport;
            FileTransaction transaction = new FileTransaction();

            try
            {
                if (options.Direction == ConversionDirection.GuestToHost)
                {
                    if (options.OutputMode == ConversionOutputMode.CopyPreserveSource)
                    {
                        ExecuteGuestToHostCopy(options, validation, backupPath, copyStagingRoot, transaction, result, progress, detailedProgress, cancellationToken);
                    }
                    else
                    {
                        ExecuteGuestToHost(options, validation, backupPath, transaction, result, progress);
                    }
                }
                else if (options.Direction == ConversionDirection.GuestToGuest)
                {
                    if (options.OutputMode == ConversionOutputMode.CopyPreserveSource)
                    {
                        ExecuteGuestToGuestCopy(options, validation, backupPath, copyStagingRoot, transaction, result, progress, detailedProgress, cancellationToken);
                    }
                    else
                    {
                        ExecuteGuestToGuest(options, validation, backupPath, transaction, result, progress);
                    }
                }
                else
                {
                    if (options.OutputMode == ConversionOutputMode.CopyPreserveSource)
                    {
                        ExecuteHostToGuestCopy(options, validation, backupPath, copyStagingRoot, transaction, result, progress, detailedProgress, cancellationToken);
                    }
                    else
                    {
                        ExecuteHostToGuest(options, validation, backupPath, transaction, result, progress, detailedProgress, cancellationToken);
                    }
                }

                WriteLog(backupPath, result.Log);
                result.Success = true;
                Report(progress, result.Log, "转换完成。");
                return result;
            }
            catch (OperationCanceledException)
            {
                result.Cancelled = true;
                result.Log.Add("用户已取消转换。");
                TryDeleteDirectory(Path.Combine(backupPath, "_offline_staging"));
                TryDeleteDirectory(copyStagingRoot);
                try
                {
                    transaction.Rollback();
                    result.Log.Add("已清理临时文件并回滚本次文件操作。");
                }
                catch (Exception rollbackError)
                {
                    result.Log.Add("取消回滚未完整完成：" + rollbackError.Message);
                }
                WriteLog(backupPath, result.Log);
                return result;
            }
            catch (Exception ex)
            {
                result.Log.Add("转换失败：" + ex.Message);
                TryDeleteDirectory(Path.Combine(backupPath, "_offline_staging"));
                TryDeleteDirectory(copyStagingRoot);
                try
                {
                    transaction.Rollback();
                    result.Log.Add("已回滚本次文件操作。");
                }
                catch (Exception rollbackError)
                {
                    result.Log.Add("自动回滚未完整完成：" + rollbackError.Message);
                }
                WriteLog(backupPath, result.Log);
                return result;
            }
        }

        private static void GenerateOfflineDimensionsToStaging(
            ConversionOptions options,
            ValidationResult validation,
            string stagingOfflineRoot,
            ConversionResult result,
            Action<string> progress,
            Action<ConversionProgress> detailedProgress,
            CancellationToken cancellationToken,
            out Dictionary<string, int> offlineGeneratedZipCounts)
        {
            offlineGeneratedZipCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (validation.OfflineGeneratableDimensions.Count == 0)
            {
                return;
            }

            int totalUnits = validation.TotalOfflineMcaFiles;
            int completedUnits = 0;
            int totalOfflineZips = 0;
            int totalCorruptedChunks = 0;
            int maxDop = options.MaxDegreeOfParallelism > 0
                ? options.MaxDegreeOfParallelism
                : Math.Max(1, Math.Min(4, Environment.ProcessorCount - 1));
            ParallelOptions parallelOpts = new ParallelOptions();
            parallelOpts.MaxDegreeOfParallelism = maxDop;
            parallelOpts.CancellationToken = cancellationToken;

            Report(progress, result.Log,
                "开始离线从 .mca 生成 " + validation.OfflineGeneratableDimensions.Count + " 个缺失维度（共 " + totalUnits +
                " 个区域，并行度=" + maxDop + "）...");

            object logSync = new object();
            foreach (OfflineDimensionPlan plan in validation.OfflineGeneratableDimensions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string stagingDimDir = Path.Combine(stagingOfflineRoot, plan.DimensionName);
                Directory.CreateDirectory(stagingDimDir);
                int dimZipCount = 0;

                string ceilTag = plan.HasCeiling ? (" [天花板切面: " + plan.CeilingReason + "]") : string.Empty;
                Report(progress, result.Log, "离线扫描维度 " + plan.DimensionName + ceilTag +
                    "（" + plan.RegionFiles.Count + " 个 .mca）...");

                Parallel.ForEach(plan.RegionFiles, parallelOpts, delegate(RegionFileEntry mca)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    AnvilRegionReadSummary readSummary;
                    ScannedRegion scanned = ChunkSurfaceScanner.ScanMcaFile(
                        mca.FilePath,
                        mca.RegionX,
                        mca.RegionZ,
                        plan.HasCeiling,
                        plan.DimensionName,
                        cancellationToken,
                        out readSummary);

                    if (readSummary.CorruptedChunks > 0)
                    {
                        Interlocked.Add(ref totalCorruptedChunks, readSummary.CorruptedChunks);
                    }

                    if (scanned.LoadedTileCount > 0)
                    {
                        string zipName = mca.RegionX + "_" + mca.RegionZ + ".zip";
                        string zipPath = Path.Combine(stagingDimDir, zipName);
                        XaeroRegionWriteResult writeRes = XaeroRegionWriter.WriteRegionZip(scanned, zipPath);
                        if (writeRes.Written)
                        {
                            XaeroRegionVerifyResult vr = XaeroRegionVerifier.VerifyZip(zipPath);
                            if (!vr.IsValid)
                            {
                                throw new InvalidDataException(
                                    "离线生成的 " + plan.DimensionName + "/" + zipName +
                                    " 未通过回读校验：" + vr.ErrorMessage);
                            }
                            Interlocked.Increment(ref dimZipCount);
                            Interlocked.Increment(ref totalOfflineZips);
                        }
                    }

                    int done = Interlocked.Increment(ref completedUnits);
                    if (detailedProgress != null)
                    {
                        ConversionProgress cp = new ConversionProgress();
                        cp.CompletedUnits = done;
                        cp.TotalUnits = totalUnits;
                        cp.CurrentDimension = plan.DimensionName;
                        cp.CurrentItem = Path.GetFileName(mca.FilePath);
                        cp.Message = "离线生成 " + plan.DimensionName + " / " + cp.CurrentItem +
                            " (" + done + "/" + totalUnits + ")";
                        lock (logSync)
                        {
                            detailedProgress(cp);
                        }
                    }
                });

                offlineGeneratedZipCounts[plan.DimensionName] = dimZipCount;
                Report(progress, result.Log, "维度 " + plan.DimensionName +
                    " 离线生成并校验通过 " + dimZipCount + " 个 x_z.zip。");
            }

            result.OfflineGeneratedZipCount = totalOfflineZips;
            result.OfflineCorruptedChunkCount = totalCorruptedChunks;
            if (totalCorruptedChunks > 0)
            {
                result.Log.Add("提示：离线扫描共安全跳过 " + totalCorruptedChunks + " 个损坏区块。");
            }
        }

        private static void ExecuteHostToGuestCopy(
            ConversionOptions options,
            ValidationResult validation,
            string backupPath,
            string stagingRoot,
            FileTransaction transaction,
            ConversionResult result,
            Action<string> progress,
            Action<ConversionProgress> detailedProgress,
            CancellationToken cancellationToken)
        {
            string effectiveWorldId = validation.EffectiveWorldId;
            string sourceWorldMapRoot = Path.Combine(options.XaeroRoot, "world-map");
            string sourceMinimapRoot = Path.Combine(options.XaeroRoot, "minimap");
            string sourceWorld = Path.Combine(sourceWorldMapRoot, options.SaveName);
            string sourceMinimap = Path.Combine(sourceMinimapRoot, options.SaveName);
            bool hasMinimapSave = options.IncludeMinimapWaypoints && Directory.Exists(sourceMinimap);
            bool filterDeath = hasMinimapSave && options.FilterDeathWaypoints;

            string outputXaeroRoot = validation.EffectiveOutputXaeroRoot;
            string outputWorldMapRoot = Path.Combine(outputXaeroRoot, "world-map");
            string outputMinimapRoot = Path.Combine(outputXaeroRoot, "minimap");
            string targetSaveName = validation.TargetSaveName;
            string targetWorld = Path.Combine(outputWorldMapRoot, targetSaveName);
            string targetMinimap = Path.Combine(outputMinimapRoot, targetSaveName);

            HashSet<string> incompleteDimensions = new HashSet<string>(
                validation.IncompleteDimensions,
                StringComparer.OrdinalIgnoreCase);
            Dictionary<string, OfflineDimensionPlan> offlinePlans =
                new Dictionary<string, OfflineDimensionPlan>(StringComparer.OrdinalIgnoreCase);
            foreach (OfflineDimensionPlan plan in validation.OfflineGeneratableDimensions)
            {
                offlinePlans[plan.DimensionName] = plan;
            }

            string stagingOfflineRoot = Path.Combine(stagingRoot, "o");
            string stagingWorld = Path.Combine(stagingRoot, "w");
            string stagingMinimap = Path.Combine(stagingRoot, "m");

            // Phase 1: Offline .mca generation into staging
            Dictionary<string, int> offlineGeneratedZipCounts;
            GenerateOfflineDimensionsToStaging(
                options, validation, stagingOfflineRoot, result, progress, detailedProgress, cancellationToken,
                out offlineGeneratedZipCounts);

            cancellationToken.ThrowIfCancellationRequested();

            // Phase 2: Copy & transform into staging (ZERO writes to source directories!)
            string[] dimensions = Directory.GetDirectories(sourceWorld);
            int totalCopyFiles = CountHostToGuestCopyFiles(dimensions, incompleteDimensions, offlinePlans, sourceMinimap, hasMinimapSave);
            int copiedFiles = 0;

            Action<string, string> copyTick = delegate(string dim, string item)
            {
                int done = Interlocked.Increment(ref copiedFiles);
                if (detailedProgress != null && totalCopyFiles > 0)
                {
                    ConversionProgress cp = new ConversionProgress();
                    cp.CompletedUnits = done;
                    cp.TotalUnits = totalCopyFiles;
                    cp.CurrentDimension = dim;
                    cp.CurrentItem = item;
                    cp.Message = "复制 " + dim + " / " + item + " (" + done + "/" + totalCopyFiles + ")";
                    detailedProgress(cp);
                }
            };

            Report(progress, result.Log, "正在复制并转换地图到暂存区（源存档保持只读零改动）...");
            Directory.CreateDirectory(stagingWorld);

            List<string> manifest = new List<string>();
            manifest.Add("Type=XaeroHostToGuest");
            manifest.Add("OutputMode=Copy");
            manifest.Add("IsCustomExport=" + (validation.IsCustomExport ? "1" : "0"));
            manifest.Add("Timestamp=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            manifest.Add("XaeroRoot=" + options.XaeroRoot);
            manifest.Add("OutputXaeroRoot=" + outputXaeroRoot);
            manifest.Add("SourceSave=" + options.SaveName);
            manifest.Add("TargetSave=" + targetSaveName);
            manifest.Add("WorldId=" + effectiveWorldId);
            manifest.Add("HasMinimap=" + (hasMinimapSave ? "1" : "0"));
            manifest.Add("FilterDeathWaypoints=" + (filterDeath ? "1" : "0"));

            List<string> convertedWmDims = new List<string>();
            foreach (string dimension in dimensions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string dimensionName = Path.GetFileName(dimension);

                if (incompleteDimensions.Contains(dimensionName))
                {
                    manifest.Add("SkippedDim=" + dimensionName);
                    result.Log.Add("已跳过缺少 cm$converted 的大地图维度：" + dimensionName + "（源目录未动，minimap 航点将完整复制）");
                    continue;
                }

                string dstDim = Path.Combine(stagingWorld, dimensionName);
                string dstMw = Path.Combine(dstDim, "mw$" + effectiveWorldId);
                OfflineDimensionPlan offlinePlan;
                if (offlinePlans.TryGetValue(dimensionName, out offlinePlan))
                {
                    int zipCount = offlineGeneratedZipCounts.ContainsKey(dimensionName)
                        ? offlineGeneratedZipCounts[dimensionName]
                        : 0;
                    if (zipCount <= 0)
                    {
                        manifest.Add("SkippedDim=" + dimensionName);
                        result.Log.Add("离线扫描未从 " + dimensionName + " 得到有效区块，已跳过大地图维度（航点保留）。");
                        continue;
                    }

                    Directory.CreateDirectory(dstDim);
                    Directory.Move(Path.Combine(stagingOfflineRoot, dimensionName), dstMw);
                    CopyDirectoryIfPresent(Path.Combine(dimension, "cache"), Path.Combine(dstMw, "cache"), dimensionName, cancellationToken, copyTick);
                    CopyDirectoryIfPresent(Path.Combine(dimension, "cache_1"), Path.Combine(dstMw, "cache_1"), dimensionName, cancellationToken, copyTick);
                    CopyDirectoryIfPresent(Path.Combine(dimension, "caves"), Path.Combine(dstMw, "caves"), dimensionName, cancellationToken, copyTick);
                    CopyFileIfPresent(Path.Combine(dimension, ".lock"), Path.Combine(dstMw, ".lock"), dimensionName, cancellationToken, copyTick);

                    string srcDimCfg = Path.Combine(dimension, "dimension_config.txt");
                    string dstDimCfg = Path.Combine(dstDim, "dimension_config.txt");
                    if (File.Exists(srcDimCfg))
                    {
                        TextConfig existingCfg = TextConfig.Read(srcDimCfg);
                        existingCfg.RemoveExactLines("MWName:cm$converted:gui.xaero_converted_world_save");
                        existingCfg.Write(dstDimCfg);
                    }
                    else
                    {
                        TextConfig defaultCfg = TextConfig.CreateDefault("\r\n");
                        defaultCfg.Lines.Add("caveModeType:1");
                        defaultCfg.Lines.Add("dimensionTypeId:" + offlinePlan.DimensionTypeId);
                        defaultCfg.Write(dstDimCfg);
                        manifest.Add("CreatedDimensionConfig=" + dimensionName);
                    }

                    convertedWmDims.Add(dimensionName);
                    result.OfflineGeneratedDimensions.Add(dimensionName);
                    manifest.Add("OfflineGeneratedDim=" + dimensionName);
                    continue;
                }

                // 原生 cm$converted 维度复制
                Directory.CreateDirectory(dstDim);
                CopyDirectoryRecursive(Path.Combine(dimension, "cm$converted"), dstMw, dimensionName, cancellationToken, copyTick);
                CopyDirectoryIfPresent(Path.Combine(dimension, "cache"), Path.Combine(dstMw, "cache"), dimensionName, cancellationToken, copyTick);
                CopyDirectoryIfPresent(Path.Combine(dimension, "cache_1"), Path.Combine(dstMw, "cache_1"), dimensionName, cancellationToken, copyTick);
                CopyDirectoryIfPresent(Path.Combine(dimension, "caves"), Path.Combine(dstMw, "caves"), dimensionName, cancellationToken, copyTick);
                CopyFileIfPresent(Path.Combine(dimension, ".lock"), Path.Combine(dstMw, ".lock"), dimensionName, cancellationToken, copyTick);

                string nativeCfgPath = Path.Combine(dimension, "dimension_config.txt");
                TextConfig nativeCfg = TextConfig.Read(nativeCfgPath);
                nativeCfg.RemoveExactLines("MWName:cm$converted:gui.xaero_converted_world_save");
                nativeCfg.Write(Path.Combine(dstDim, "dimension_config.txt"));

                convertedWmDims.Add(dimensionName);
                manifest.Add("ConvertedDim=" + dimensionName);
            }

            if (convertedWmDims.Count == 0)
            {
                throw new InvalidOperationException("没有任何有效的原生或离线维度可供生成联机地图。");
            }

            convertedWmDims.Sort(StringComparer.Ordinal);
            List<string> wmConnections = BuildWorldMapConnections(convertedWmDims, effectiveWorldId);
            TextConfig serverConfig = TextConfig.Read(Path.Combine(sourceWorld, "server_config.txt"));
            serverConfig.RemoveLinesStartingWithAny("multiworldType:", "ignoreServerLevelId:", "connection:");
            serverConfig.Lines.Insert(0, "ignoreServerLevelId:false");
            serverConfig.Lines.Insert(0, "multiworldType:0");
            serverConfig.Lines.AddRange(wmConnections);
            serverConfig.Write(Path.Combine(stagingWorld, "server_config.txt"));
            result.Log.Add("已写入 " + wmConnections.Count + " 条 world-map connection: 互联记录。");

            if (hasMinimapSave)
            {
                Report(progress, result.Log, "正在复制并转换全部 minimap 航点与互联配置...");
                Directory.CreateDirectory(stagingMinimap);
                HashSet<string> mmConnDimSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string dim in convertedWmDims)
                {
                    mmConnDimSet.Add(GetMinimapDimensionName(dim));
                }

                foreach (string dimension in Directory.GetDirectories(sourceMinimap, "dim%*"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string mmDimName = Path.GetFileName(dimension);
                    string dstMmDim = Path.Combine(stagingMinimap, mmDimName);
                    Directory.CreateDirectory(dstMmDim);

                    foreach (string file in Directory.GetFiles(dimension))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        string fn = Path.GetFileName(file);
                        if (string.Equals(fn, "waypoints.txt", StringComparison.OrdinalIgnoreCase))
                        {
                            string destFileName = "mw$" + effectiveWorldId + "_1.txt";
                            string destPath = Path.Combine(dstMmDim, destFileName);
                            if (filterDeath)
                            {
                                int removed;
                                byte[] filtered = FilterDeathWaypointsFromFile(file, out removed);
                                File.WriteAllBytes(destPath, filtered);
                                result.FilteredDeathWaypointCount += removed;
                            }
                            else
                            {
                                File.Copy(file, destPath, true);
                            }
                            mmConnDimSet.Add(mmDimName);
                            manifest.Add("MinimapWaypoint=" + mmDimName + "|waypoints.txt|" + destFileName);
                            copyTick("minimap/" + mmDimName, destFileName);
                        }
                        else
                        {
                            File.Copy(file, Path.Combine(dstMmDim, fn), true);
                            copyTick("minimap/" + mmDimName, fn);
                        }
                    }
                    foreach (string subDir in Directory.GetDirectories(dimension))
                    {
                        CopyDirectoryRecursive(subDir, Path.Combine(dstMmDim, Path.GetFileName(subDir)),
                            "minimap/" + mmDimName, cancellationToken, copyTick);
                    }
                }

                List<string> mmConnDims = new List<string>(mmConnDimSet);
                mmConnDims.Sort(StringComparer.Ordinal);
                List<string> mmConnections = BuildMinimapConnections(mmConnDims, effectiveWorldId);

                string srcMmCfgPath = Path.Combine(sourceMinimap, "config.txt");
                TextConfig mmConfig = File.Exists(srcMmCfgPath)
                    ? TextConfig.Read(srcMmCfgPath)
                    : TextConfig.CreateDefault("\r\n");
                if (!File.Exists(srcMmCfgPath))
                {
                    mmConfig.Lines.Add("//waypoints config options");
                    mmConfig.Lines.Add("usingMultiworldDetection:false");
                    mmConfig.Lines.Add("ignoreServerLevelId:false");
                    mmConfig.Lines.Add("teleportationEnabled:true");
                    mmConfig.Lines.Add("usingDefaultTeleportCommand:true");
                    mmConfig.Lines.Add("sortType:NONE");
                    mmConfig.Lines.Add("sortReversed:false");
                    mmConfig.Lines.Add(string.Empty);
                    mmConfig.Lines.Add("//other config options");
                    mmConfig.Lines.Add("ignoreHeightmaps:false");
                }
                mmConfig.RemoveLinesStartingWithAny("defaultMultiworldId:", "connection:");
                mmConfig.SetOrInsertKey("usingMultiworldDetection:", "usingMultiworldDetection:false", "//waypoints config options");
                mmConfig.SetOrInsertKey("ignoreServerLevelId:", "ignoreServerLevelId:false", "//waypoints config options");
                mmConfig.InsertMinimapConnections(mmConnections);
                mmConfig.Write(Path.Combine(stagingMinimap, "config.txt"));
                result.Log.Add("已清洗 minimap/config.txt 并写入 " + mmConnections.Count + " 条小地图 connection: 互联记录。");
                if (filterDeath)
                {
                    result.Log.Add("已过滤 " + result.FilteredDeathWaypointCount + " 个自动死亡点（玩家自建航点完整保留）。");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            // Phase 3: Atomic commit to target directory
            if (options.ReplaceExistingTarget && Directory.Exists(targetWorld))
            {
                Report(progress, result.Log, "正在备份目标位置原有目录：" + targetSaveName + "...");
                transaction.MoveDirectory(targetWorld, Path.Combine(backupPath, "replaced-target", "world-map", targetSaveName));
                manifest.Add("ReplacedWorldTarget=1");
            }
            if (options.ReplaceExistingTarget && hasMinimapSave && Directory.Exists(targetMinimap))
            {
                transaction.MoveDirectory(targetMinimap, Path.Combine(backupPath, "replaced-target", "minimap", targetSaveName));
                manifest.Add("ReplacedMinimapTarget=1");
            }

            Report(progress, result.Log, "正在提交输出目录...");
            transaction.MoveDirectory(stagingWorld, targetWorld);
            if (hasMinimapSave)
            {
                transaction.MoveDirectory(stagingMinimap, targetMinimap);
            }
            TryDeleteDirectory(stagingRoot);

            WriteCustomExportReadme(transaction, validation, hasMinimapSave, result);

            File.WriteAllLines(
                Path.Combine(backupPath, "backup_manifest.txt"),
                manifest.ToArray(),
                new UTF8Encoding(false));

            if (validation.IsCustomExport)
            {
                Report(progress, result.Log, "已导出至：" + validation.ExportPackageRoot + "（含标准 xaero\\ 与 使用说明.txt，源存档未作任何修改）。");
            }
            else
            {
                Report(progress, result.Log, "主机转从机复制输出完成（源存档保持完好）。");
            }
        }

        private static void ExecuteGuestToHostCopy(
            ConversionOptions options,
            ValidationResult validation,
            string backupPath,
            string stagingRoot,
            FileTransaction transaction,
            ConversionResult result,
            Action<string> progress,
            Action<ConversionProgress> detailedProgress,
            CancellationToken cancellationToken)
        {
            string worldId = validation.DetectedWorldId;
            string sourceWorldMapRoot = Path.Combine(options.XaeroRoot, "world-map");
            string sourceMinimapRoot = Path.Combine(options.XaeroRoot, "minimap");
            string sourceWorld = Path.Combine(sourceWorldMapRoot, options.SaveName);
            string sourceMinimap = Path.Combine(sourceMinimapRoot, options.SaveName);
            bool hasMinimapSave = options.IncludeMinimapWaypoints && Directory.Exists(sourceMinimap);
            bool filterDeath = hasMinimapSave && options.FilterDeathWaypoints;

            string outputXaeroRoot = validation.EffectiveOutputXaeroRoot;
            string outputWorldMapRoot = Path.Combine(outputXaeroRoot, "world-map");
            string outputMinimapRoot = Path.Combine(outputXaeroRoot, "minimap");
            string targetName = validation.TargetSaveName;
            string targetWorld = Path.Combine(outputWorldMapRoot, targetName);
            string targetMinimap = Path.Combine(outputMinimapRoot, targetName);

            string stagingWorld = Path.Combine(stagingRoot, "w");
            string stagingMinimap = Path.Combine(stagingRoot, "m");

            string[] dimensions = Directory.GetDirectories(sourceWorld);
            int totalCopyFiles = CountGuestToHostCopyFiles(dimensions, sourceMinimap, hasMinimapSave, worldId);
            int copiedFiles = 0;

            Action<string, string> copyTick = delegate(string dim, string item)
            {
                int done = Interlocked.Increment(ref copiedFiles);
                if (detailedProgress != null && totalCopyFiles > 0)
                {
                    ConversionProgress cp = new ConversionProgress();
                    cp.CompletedUnits = done;
                    cp.TotalUnits = totalCopyFiles;
                    cp.CurrentDimension = dim;
                    cp.CurrentItem = item;
                    cp.Message = "复制 " + dim + " / " + item + " (" + done + "/" + totalCopyFiles + ")";
                    detailedProgress(cp);
                }
            };

            Report(progress, result.Log, "正在复制并转换为单人主机结构（源联机存档保持只读零改动）...");
            Directory.CreateDirectory(stagingWorld);

            List<string> manifest = new List<string>();
            manifest.Add("Type=XaeroGuestToHost");
            manifest.Add("OutputMode=Copy");
            manifest.Add("IsCustomExport=" + (validation.IsCustomExport ? "1" : "0"));
            manifest.Add("Timestamp=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            manifest.Add("XaeroRoot=" + options.XaeroRoot);
            manifest.Add("OutputXaeroRoot=" + outputXaeroRoot);
            manifest.Add("SourceSave=" + options.SaveName);
            manifest.Add("TargetSave=" + targetName);
            manifest.Add("WorldId=" + worldId);
            manifest.Add("HasMinimap=" + (hasMinimapSave ? "1" : "0"));
            manifest.Add("FilterDeathWaypoints=" + (filterDeath ? "1" : "0"));

            foreach (string dimension in dimensions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string dimensionName = Path.GetFileName(dimension);
                string dstDim = Path.Combine(stagingWorld, dimensionName);
                string[] worldFolders = Directory.GetDirectories(dimension, "mw$*");
                if (worldFolders.Length == 0)
                {
                    CopyDirectoryRecursive(dimension, dstDim, dimensionName, cancellationToken, copyTick);
                    continue;
                }

                string worldFolder = worldFolders[0];
                Directory.CreateDirectory(dstDim);
                CopyDirectoryIfPresent(Path.Combine(worldFolder, "cache"), Path.Combine(dstDim, "cache"), dimensionName, cancellationToken, copyTick);
                CopyDirectoryIfPresent(Path.Combine(worldFolder, "cache_1"), Path.Combine(dstDim, "cache_1"), dimensionName, cancellationToken, copyTick);
                CopyDirectoryIfPresent(Path.Combine(worldFolder, "caves"), Path.Combine(dstDim, "caves"), dimensionName, cancellationToken, copyTick);
                CopyFileIfPresent(Path.Combine(worldFolder, ".lock"), Path.Combine(dstDim, ".lock"), dimensionName, cancellationToken, copyTick);

                TextConfig dimCfg = TextConfig.Read(Path.Combine(dimension, "dimension_config.txt"));
                dimCfg.RemoveLinesStartingWith("MWName:mw$" + worldId + ":");
                dimCfg.Write(Path.Combine(dstDim, "dimension_config.txt"));
                manifest.Add("ConvertedDim=" + dimensionName);
            }

            TextConfig serverConfig = TextConfig.Read(Path.Combine(sourceWorld, "server_config.txt"));
            serverConfig.RemoveLinesStartingWithAny("multiworldType:", "ignoreServerLevelId:", "connection:");
            serverConfig.Write(Path.Combine(stagingWorld, "server_config.txt"));

            if (hasMinimapSave)
            {
                Directory.CreateDirectory(stagingMinimap);
                string exactPrefix = "mw$" + worldId + "_";
                foreach (string dimension in Directory.GetDirectories(sourceMinimap, "dim%*"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string mmDimName = Path.GetFileName(dimension);
                    string dstMmDim = Path.Combine(stagingMinimap, mmDimName);
                    Directory.CreateDirectory(dstMmDim);

                    foreach (string file in Directory.GetFiles(dimension))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        string fn = Path.GetFileName(file);
                        if (fn.StartsWith("mw$", StringComparison.OrdinalIgnoreCase) &&
                            fn.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                        {
                            if (fn.StartsWith(exactPrefix, StringComparison.OrdinalIgnoreCase))
                            {
                                string destWp = Path.Combine(dstMmDim, "waypoints.txt");
                                if (filterDeath)
                                {
                                    int removed;
                                    byte[] filtered = FilterDeathWaypointsFromFile(file, out removed);
                                    File.WriteAllBytes(destWp, filtered);
                                    result.FilteredDeathWaypointCount += removed;
                                }
                                else
                                {
                                    File.Copy(file, destWp, true);
                                }
                                manifest.Add("MinimapWaypoint=" + mmDimName + "|" + fn + "|waypoints.txt");
                                copyTick("minimap/" + mmDimName, "waypoints.txt");
                            }
                            else
                            {
                                result.Log.Add("已忽略无关残留航点（源目录未动）：" + mmDimName + "/" + fn);
                            }
                        }
                        else
                        {
                            File.Copy(file, Path.Combine(dstMmDim, fn), true);
                            copyTick("minimap/" + mmDimName, fn);
                        }
                    }
                    foreach (string subDir in Directory.GetDirectories(dimension))
                    {
                        CopyDirectoryRecursive(subDir, Path.Combine(dstMmDim, Path.GetFileName(subDir)),
                            "minimap/" + mmDimName, cancellationToken, copyTick);
                    }
                }

                string srcMmCfg = Path.Combine(sourceMinimap, "config.txt");
                if (File.Exists(srcMmCfg))
                {
                    TextConfig mmConfig = TextConfig.Read(srcMmCfg);
                    mmConfig.RemoveLinesStartingWithAny("connection:", "defaultMultiworldId:");
                    mmConfig.Write(Path.Combine(stagingMinimap, "config.txt"));
                }
                if (filterDeath)
                {
                    result.Log.Add("已过滤 " + result.FilteredDeathWaypointCount + " 个自动死亡点（玩家自建航点完整保留）。");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (options.ReplaceExistingTarget && Directory.Exists(targetWorld))
            {
                transaction.MoveDirectory(targetWorld, Path.Combine(backupPath, "replaced-target", "world-map", targetName));
                manifest.Add("ReplacedWorldTarget=1");
            }
            if (options.ReplaceExistingTarget && hasMinimapSave && Directory.Exists(targetMinimap))
            {
                transaction.MoveDirectory(targetMinimap, Path.Combine(backupPath, "replaced-target", "minimap", targetName));
                manifest.Add("ReplacedMinimapTarget=1");
            }

            Report(progress, result.Log, "正在提交输出目录...");
            transaction.MoveDirectory(stagingWorld, targetWorld);
            if (hasMinimapSave)
            {
                transaction.MoveDirectory(stagingMinimap, targetMinimap);
            }
            TryDeleteDirectory(stagingRoot);

            WriteCustomExportReadme(transaction, validation, hasMinimapSave, result);

            File.WriteAllLines(
                Path.Combine(backupPath, "backup_manifest.txt"),
                manifest.ToArray(),
                new UTF8Encoding(false));

            Report(progress, result.Log, "从机转主机复制输出完成（源联机存档保持完好）。");
        }

        private static void ExecuteGuestToGuestCopy(
            ConversionOptions options,
            ValidationResult validation,
            string backupPath,
            string stagingRoot,
            FileTransaction transaction,
            ConversionResult result,
            Action<string> progress,
            Action<ConversionProgress> detailedProgress,
            CancellationToken cancellationToken)
        {
            string sourceWorldId = validation.DetectedWorldId;
            string targetWorldId = validation.EffectiveWorldId;
            bool worldIdChanged = !string.Equals(sourceWorldId, targetWorldId, StringComparison.Ordinal);

            string sourceWorldMapRoot = Path.Combine(options.XaeroRoot, "world-map");
            string sourceMinimapRoot = Path.Combine(options.XaeroRoot, "minimap");
            string sourceWorld = Path.Combine(sourceWorldMapRoot, options.SaveName);
            string sourceMinimap = Path.Combine(sourceMinimapRoot, options.SaveName);
            bool hasMinimapSave = options.IncludeMinimapWaypoints && Directory.Exists(sourceMinimap);
            bool filterDeath = hasMinimapSave && options.FilterDeathWaypoints;

            string outputXaeroRoot = validation.EffectiveOutputXaeroRoot;
            string outputWorldMapRoot = Path.Combine(outputXaeroRoot, "world-map");
            string outputMinimapRoot = Path.Combine(outputXaeroRoot, "minimap");
            string targetName = validation.TargetSaveName;
            string targetWorld = Path.Combine(outputWorldMapRoot, targetName);
            string targetMinimap = Path.Combine(outputMinimapRoot, targetName);

            string stagingWorld = Path.Combine(stagingRoot, "w");
            string stagingMinimap = Path.Combine(stagingRoot, "m");

            string[] dimensions = Directory.GetDirectories(sourceWorld);
            int totalCopyFiles = CountGuestToGuestCopyFiles(dimensions, sourceMinimap, hasMinimapSave);
            int copiedFiles = 0;

            Action<string, string> copyTick = delegate(string dim, string item)
            {
                int done = Interlocked.Increment(ref copiedFiles);
                if (detailedProgress != null && totalCopyFiles > 0)
                {
                    ConversionProgress cp = new ConversionProgress();
                    cp.CompletedUnits = done;
                    cp.TotalUnits = totalCopyFiles;
                    cp.CurrentDimension = dim;
                    cp.CurrentItem = item;
                    cp.Message = "复制 " + dim + " / " + item + " (" + done + "/" + totalCopyFiles + ")";
                    detailedProgress(cp);
                }
            };

            Report(progress, result.Log, "正在复制并迁移从机联机地图（源目录保持只读零改动）...");
            Directory.CreateDirectory(stagingWorld);

            List<string> manifest = new List<string>();
            manifest.Add("Type=XaeroGuestToGuest");
            manifest.Add("OutputMode=Copy");
            manifest.Add("IsCustomExport=" + (validation.IsCustomExport ? "1" : "0"));
            manifest.Add("Timestamp=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            manifest.Add("XaeroRoot=" + options.XaeroRoot);
            manifest.Add("OutputXaeroRoot=" + outputXaeroRoot);
            manifest.Add("SourceSave=" + options.SaveName);
            manifest.Add("TargetSave=" + targetName);
            manifest.Add("SourceWorldId=" + sourceWorldId);
            manifest.Add("TargetWorldId=" + targetWorldId);
            manifest.Add("WorldId=" + targetWorldId);
            manifest.Add("WorldIdChanged=" + (worldIdChanged ? "1" : "0"));
            manifest.Add("HasMinimap=" + (hasMinimapSave ? "1" : "0"));
            manifest.Add("FilterDeathWaypoints=" + (filterDeath ? "1" : "0"));

            foreach (string dimension in dimensions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string dimensionName = Path.GetFileName(dimension);
                string dstDim = Path.Combine(stagingWorld, dimensionName);
                Directory.CreateDirectory(dstDim);

                string oldMwName = "mw$" + sourceWorldId;
                string newMwName = "mw$" + targetWorldId;
                foreach (string subDir in Directory.GetDirectories(dimension))
                {
                    string subName = Path.GetFileName(subDir);
                    string dstSubName = (worldIdChanged && string.Equals(subName, oldMwName, StringComparison.OrdinalIgnoreCase))
                        ? newMwName
                        : subName;
                    CopyDirectoryRecursive(subDir, Path.Combine(dstDim, dstSubName), dimensionName, cancellationToken, copyTick);
                }
                foreach (string file in Directory.GetFiles(dimension))
                {
                    string fn = Path.GetFileName(file);
                    string dstFile = Path.Combine(dstDim, fn);
                    if (worldIdChanged && string.Equals(fn, "dimension_config.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        TextConfig dimCfg = TextConfig.Read(file);
                        RewriteWorldIdInConfig(dimCfg, sourceWorldId, targetWorldId);
                        dimCfg.Write(dstFile);
                    }
                    else
                    {
                        File.Copy(file, dstFile, true);
                    }
                    copyTick(dimensionName, fn);
                }
                if (worldIdChanged && Directory.Exists(Path.Combine(dimension, oldMwName)))
                {
                    manifest.Add("RenamedDim=" + dimensionName);
                }
            }

            string srcServerCfgPath = Path.Combine(sourceWorld, "server_config.txt");
            if (File.Exists(srcServerCfgPath))
            {
                TextConfig serverCfg = TextConfig.Read(srcServerCfgPath);
                if (worldIdChanged)
                {
                    RewriteWorldIdInConfig(serverCfg, sourceWorldId, targetWorldId);
                }
                serverCfg.Write(Path.Combine(stagingWorld, "server_config.txt"));
            }

            if (hasMinimapSave)
            {
                Directory.CreateDirectory(stagingMinimap);
                string oldPrefix = "mw$" + sourceWorldId + "_";
                string newPrefix = "mw$" + targetWorldId + "_";
                foreach (string dimension in Directory.GetDirectories(sourceMinimap, "dim%*"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string mmDimName = Path.GetFileName(dimension);
                    string dstMmDim = Path.Combine(stagingMinimap, mmDimName);
                    Directory.CreateDirectory(dstMmDim);

                    foreach (string file in Directory.GetFiles(dimension))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        string fn = Path.GetFileName(file);
                        bool isMatch = fn.StartsWith(oldPrefix, StringComparison.OrdinalIgnoreCase) &&
                            fn.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);
                        string dstFn = (worldIdChanged && isMatch)
                            ? (newPrefix + fn.Substring(oldPrefix.Length))
                            : fn;
                        string dstPath = Path.Combine(dstMmDim, dstFn);
                        if (isMatch && filterDeath)
                        {
                            int removed;
                            byte[] filtered = FilterDeathWaypointsFromFile(file, out removed);
                            File.WriteAllBytes(dstPath, filtered);
                            result.FilteredDeathWaypointCount += removed;
                        }
                        else
                        {
                            File.Copy(file, dstPath, true);
                        }
                        if (isMatch)
                        {
                            manifest.Add("MinimapWaypoint=" + mmDimName + "|" + fn + "|" + dstFn);
                        }
                        copyTick("minimap/" + mmDimName, dstFn);
                    }
                    foreach (string subDir in Directory.GetDirectories(dimension))
                    {
                        CopyDirectoryRecursive(subDir, Path.Combine(dstMmDim, Path.GetFileName(subDir)),
                            "minimap/" + mmDimName, cancellationToken, copyTick);
                    }
                }

                string srcMmCfg = Path.Combine(sourceMinimap, "config.txt");
                if (File.Exists(srcMmCfg))
                {
                    TextConfig mmConfig = TextConfig.Read(srcMmCfg);
                    if (worldIdChanged)
                    {
                        RewriteWorldIdInConfig(mmConfig, sourceWorldId, targetWorldId);
                    }
                    mmConfig.Write(Path.Combine(stagingMinimap, "config.txt"));
                }
                if (filterDeath)
                {
                    result.Log.Add("已过滤 " + result.FilteredDeathWaypointCount + " 个自动死亡点（玩家自建航点完整保留）。");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (options.ReplaceExistingTarget && Directory.Exists(targetWorld))
            {
                transaction.MoveDirectory(targetWorld, Path.Combine(backupPath, "replaced-target", "world-map", targetName));
                manifest.Add("ReplacedWorldTarget=1");
            }
            if (options.ReplaceExistingTarget && hasMinimapSave && Directory.Exists(targetMinimap))
            {
                transaction.MoveDirectory(targetMinimap, Path.Combine(backupPath, "replaced-target", "minimap", targetName));
                manifest.Add("ReplacedMinimapTarget=1");
            }

            Report(progress, result.Log, "正在提交输出目录...");
            transaction.MoveDirectory(stagingWorld, targetWorld);
            if (hasMinimapSave)
            {
                transaction.MoveDirectory(stagingMinimap, targetMinimap);
            }
            TryDeleteDirectory(stagingRoot);

            WriteCustomExportReadme(transaction, validation, hasMinimapSave, result);

            File.WriteAllLines(
                Path.Combine(backupPath, "backup_manifest.txt"),
                manifest.ToArray(),
                new UTF8Encoding(false));

            if (validation.IsCustomExport)
            {
                Report(progress, result.Log, "已导出至：" + validation.ExportPackageRoot + "（含标准 xaero\\ 与 使用说明.txt，源存档未作任何修改）。");
            }
            else
            {
                Report(progress, result.Log, "从机换服迁移复制输出完成（源联机存档保持完好）。");
            }
        }

        private static void ExecuteHostToGuest(
            ConversionOptions options,
            ValidationResult validation,
            string backupPath,
            FileTransaction transaction,
            ConversionResult result,
            Action<string> progress,
            Action<ConversionProgress> detailedProgress,
            CancellationToken cancellationToken)
        {
            string effectiveWorldId = validation.EffectiveWorldId;
            string worldMapRoot = Path.Combine(options.XaeroRoot, "world-map");
            string minimapRoot = Path.Combine(options.XaeroRoot, "minimap");
            string sourceWorld = Path.Combine(worldMapRoot, options.SaveName);
            string sourceMinimap = Path.Combine(minimapRoot, options.SaveName);
            bool hasMinimapSave = options.IncludeMinimapWaypoints && Directory.Exists(sourceMinimap);
            bool filterDeath = hasMinimapSave && options.FilterDeathWaypoints;
            string targetSaveName = validation.TargetSaveName;
            string targetWorld = Path.Combine(worldMapRoot, targetSaveName);
            string targetMinimap = Path.Combine(minimapRoot, targetSaveName);
            HashSet<string> incompleteDimensions = new HashSet<string>(
                validation.IncompleteDimensions,
                StringComparer.OrdinalIgnoreCase);
            Dictionary<string, OfflineDimensionPlan> offlinePlans =
                new Dictionary<string, OfflineDimensionPlan>(StringComparer.OrdinalIgnoreCase);
            foreach (OfflineDimensionPlan plan in validation.OfflineGeneratableDimensions)
            {
                offlinePlans[plan.DimensionName] = plan;
            }

            // Phase 1: Offline .mca staging BEFORE mutating any user world-map/minimap files
            string stagingRoot = Path.Combine(backupPath, "_offline_staging");
            Dictionary<string, int> offlineGeneratedZipCounts;
            GenerateOfflineDimensionsToStaging(
                options, validation, stagingRoot, result, progress, detailedProgress, cancellationToken,
                out offlineGeneratedZipCounts);

            cancellationToken.ThrowIfCancellationRequested();

            // Phase 2: Backup & atomic FileTransaction commit
            Report(progress, result.Log, "正在备份配置与航点文件...");
            List<string> manifest = new List<string>();
            manifest.Add("Type=XaeroHostToGuest");
            manifest.Add("OutputMode=InPlace");
            manifest.Add("Timestamp=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            manifest.Add("XaeroRoot=" + options.XaeroRoot);
            manifest.Add("SourceSave=" + options.SaveName);
            manifest.Add("TargetSave=" + targetSaveName);
            manifest.Add("WorldId=" + effectiveWorldId);
            manifest.Add("HasMinimap=" + (hasMinimapSave ? "1" : "0"));
            manifest.Add("FilterDeathWaypoints=" + (filterDeath ? "1" : "0"));

            BackupFile(options.XaeroRoot, backupPath, Path.Combine(sourceWorld, "server_config.txt"));
            foreach (string dimension in Directory.GetDirectories(sourceWorld))
            {
                if (incompleteDimensions.Contains(Path.GetFileName(dimension)))
                {
                    continue;
                }
                BackupFile(options.XaeroRoot, backupPath, Path.Combine(dimension, "dimension_config.txt"));
            }
            if (hasMinimapSave)
            {
                BackupFile(options.XaeroRoot, backupPath, Path.Combine(sourceMinimap, "config.txt"));
                foreach (string dimension in Directory.GetDirectories(sourceMinimap, "dim%*"))
                {
                    BackupFile(options.XaeroRoot, backupPath, Path.Combine(dimension, "waypoints.txt"));
                }
            }

            List<string> convertedWmDims = new List<string>();
            string[] dimensions = Directory.GetDirectories(sourceWorld);
            int current = 0;
            foreach (string dimension in dimensions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                current++;
                string dimensionName = Path.GetFileName(dimension);
                Report(progress, result.Log, "正在提交维度 " + dimensionName +
                    " (" + current + "/" + dimensions.Length + ")...");

                if (incompleteDimensions.Contains(dimensionName))
                {
                    MoveDirectoryToBackup(options.XaeroRoot, backupPath, transaction, dimension);
                    manifest.Add("IncompleteDim=" + dimensionName);
                    result.Log.Add("已备份并跳过缺少 cm$converted 的大地图维度：" + dimensionName + "（minimap 航点已保留）");
                    continue;
                }

                OfflineDimensionPlan offlinePlan;
                if (offlinePlans.TryGetValue(dimensionName, out offlinePlan))
                {
                    string stagingDimDir = Path.Combine(stagingRoot, dimensionName);
                    int zipCount = offlineGeneratedZipCounts.ContainsKey(dimensionName)
                        ? offlineGeneratedZipCounts[dimensionName]
                        : 0;
                    if (zipCount <= 0)
                    {
                        TryDeleteDirectory(stagingDimDir);
                        MoveDirectoryToBackup(options.XaeroRoot, backupPath, transaction, dimension);
                        manifest.Add("IncompleteDim=" + dimensionName);
                        result.Log.Add("离线扫描未从 " + dimensionName + " 得到有效区块，已跳过大地图维度（航点保留）。");
                        continue;
                    }

                    string offlineWorldFolder = Path.Combine(dimension, "mw$" + effectiveWorldId);
                    transaction.MoveDirectory(stagingDimDir, offlineWorldFolder);
                    MoveDirectoryIfPresent(transaction, dimension, offlineWorldFolder, "cache");
                    MoveDirectoryIfPresent(transaction, dimension, offlineWorldFolder, "cache_1");
                    MoveDirectoryIfPresent(transaction, dimension, offlineWorldFolder, "caves");
                    MoveFileIfPresent(
                        transaction,
                        Path.Combine(dimension, ".lock"),
                        Path.Combine(offlineWorldFolder, ".lock"));

                    string dimCfgPath = Path.Combine(dimension, "dimension_config.txt");
                    if (File.Exists(dimCfgPath))
                    {
                        TextConfig existingCfg = TextConfig.Read(dimCfgPath);
                        existingCfg.RemoveExactLines("MWName:cm$converted:gui.xaero_converted_world_save");
                        transaction.WriteFile(dimCfgPath, existingCfg.ToBytes());
                    }
                    else
                    {
                        TextConfig defaultCfg = TextConfig.CreateDefault("\r\n");
                        defaultCfg.Lines.Add("caveModeType:1");
                        defaultCfg.Lines.Add("dimensionTypeId:" + offlinePlan.DimensionTypeId);
                        transaction.WriteFile(dimCfgPath, defaultCfg.ToBytes());
                        manifest.Add("CreatedDimensionConfig=" + dimensionName);
                    }

                    convertedWmDims.Add(dimensionName);
                    result.OfflineGeneratedDimensions.Add(dimensionName);
                    manifest.Add("OfflineGeneratedDim=" + dimensionName);
                    continue;
                }

                string worldFolder = Path.Combine(dimension, "mw$" + effectiveWorldId);
                transaction.MoveDirectory(Path.Combine(dimension, "cm$converted"), worldFolder);

                MoveDirectoryIfPresent(transaction, dimension, worldFolder, "cache");
                MoveDirectoryIfPresent(transaction, dimension, worldFolder, "cache_1");
                MoveDirectoryIfPresent(transaction, dimension, worldFolder, "caves");
                MoveFileIfPresent(
                    transaction,
                    Path.Combine(dimension, ".lock"),
                    Path.Combine(worldFolder, ".lock"));

                string dimensionConfigPath = Path.Combine(dimension, "dimension_config.txt");
                TextConfig dimensionConfig = TextConfig.Read(dimensionConfigPath);
                dimensionConfig.RemoveExactLines("MWName:cm$converted:gui.xaero_converted_world_save");
                transaction.WriteFile(dimensionConfigPath, dimensionConfig.ToBytes());

                convertedWmDims.Add(dimensionName);
                manifest.Add("ConvertedDim=" + dimensionName);
            }

            TryDeleteDirectory(stagingRoot);

            if (convertedWmDims.Count == 0)
            {
                throw new InvalidOperationException("没有任何有效的原生或离线维度可供生成联机地图。");
            }

            // 1. 更新 world-map/server_config.txt 并写入两两全连通 connection:
            Report(progress, result.Log, "正在写入 world-map 配置与全维度 connection: 互联...");
            convertedWmDims.Sort(StringComparer.Ordinal);
            List<string> wmConnections = BuildWorldMapConnections(convertedWmDims, effectiveWorldId);

            string serverConfigPath = Path.Combine(sourceWorld, "server_config.txt");
            TextConfig serverConfig = TextConfig.Read(serverConfigPath);
            serverConfig.RemoveLinesStartingWithAny("multiworldType:", "ignoreServerLevelId:", "connection:");
            serverConfig.Lines.Insert(0, "ignoreServerLevelId:false");
            serverConfig.Lines.Insert(0, "multiworldType:0");
            serverConfig.Lines.AddRange(wmConnections);
            transaction.WriteFile(serverConfigPath, serverConfig.ToBytes());
            result.Log.Add("已写入 " + wmConnections.Count + " 条 world-map connection: 互联记录。");

            // 2. 改名全部 minimap 航点（绝不删移任何航点目录）并清洗 minimap/config.txt
            if (hasMinimapSave)
            {
                Report(progress, result.Log, "正在转换全部 minimap 航点并写入互联...");
                HashSet<string> mmConnDimSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string dim in convertedWmDims)
                {
                    mmConnDimSet.Add(GetMinimapDimensionName(dim));
                }

                foreach (string dimension in Directory.GetDirectories(sourceMinimap, "dim%*"))
                {
                    string mmDimName = Path.GetFileName(dimension);
                    string sourceWaypoints = Path.Combine(dimension, "waypoints.txt");
                    if (File.Exists(sourceWaypoints))
                    {
                        string destFileName = "mw$" + effectiveWorldId + "_1.txt";
                        string destPath = Path.Combine(dimension, destFileName);
                        transaction.MoveFile(sourceWaypoints, destPath);
                        if (filterDeath)
                        {
                            int removed;
                            byte[] filtered = FilterDeathWaypointsFromFile(destPath, out removed);
                            if (removed > 0)
                            {
                                transaction.WriteFile(destPath, filtered);
                                result.FilteredDeathWaypointCount += removed;
                            }
                        }
                        mmConnDimSet.Add(mmDimName);
                        manifest.Add("MinimapWaypoint=" + mmDimName + "|waypoints.txt|" + destFileName);
                    }
                }

                List<string> mmConnDims = new List<string>(mmConnDimSet);
                mmConnDims.Sort(StringComparer.Ordinal);
                List<string> mmConnections = BuildMinimapConnections(mmConnDims, effectiveWorldId);

                string minimapConfigPath = Path.Combine(sourceMinimap, "config.txt");
                bool mmConfigExisted = File.Exists(minimapConfigPath);
                TextConfig mmConfig = mmConfigExisted
                    ? TextConfig.Read(minimapConfigPath)
                    : TextConfig.CreateDefault("\r\n");

                if (!mmConfigExisted)
                {
                    mmConfig.Lines.Add("//waypoints config options");
                    mmConfig.Lines.Add("usingMultiworldDetection:false");
                    mmConfig.Lines.Add("ignoreServerLevelId:false");
                    mmConfig.Lines.Add("teleportationEnabled:true");
                    mmConfig.Lines.Add("usingDefaultTeleportCommand:true");
                    mmConfig.Lines.Add("sortType:NONE");
                    mmConfig.Lines.Add("sortReversed:false");
                    mmConfig.Lines.Add(string.Empty);
                    mmConfig.Lines.Add("//other config options");
                    mmConfig.Lines.Add("ignoreHeightmaps:false");
                    manifest.Add("CreatedMinimapConfig=1");
                }

                mmConfig.RemoveLinesStartingWithAny("defaultMultiworldId:", "connection:");
                mmConfig.SetOrInsertKey("usingMultiworldDetection:", "usingMultiworldDetection:false", "//waypoints config options");
                mmConfig.SetOrInsertKey("ignoreServerLevelId:", "ignoreServerLevelId:false", "//waypoints config options");
                mmConfig.InsertMinimapConnections(mmConnections);
                transaction.WriteFile(minimapConfigPath, mmConfig.ToBytes());
                result.Log.Add("已清洗 minimap/config.txt 并写入 " + mmConnections.Count + " 条小地图 connection: 互联记录。");
            }

            // 3. 若勾选了替换已有联机空档，先把目标移入备份
            if (options.ReplaceExistingTarget && Directory.Exists(targetWorld))
            {
                Report(progress, result.Log, "正在备份已有联机空档：" + targetSaveName + "...");
                string replacedWm = Path.Combine(backupPath, "replaced-target", "world-map", targetSaveName);
                transaction.MoveDirectory(targetWorld, replacedWm);
                manifest.Add("ReplacedWorldTarget=1");
            }
            if (options.ReplaceExistingTarget && hasMinimapSave && Directory.Exists(targetMinimap))
            {
                string replacedMm = Path.Combine(backupPath, "replaced-target", "minimap", targetSaveName);
                transaction.MoveDirectory(targetMinimap, replacedMm);
                manifest.Add("ReplacedMinimapTarget=1");
            }

            // 4. 重命名源目录为目标目录
            Report(progress, result.Log, "正在改名存档文件夹...");
            transaction.MoveDirectory(sourceWorld, targetWorld);
            if (hasMinimapSave)
            {
                transaction.MoveDirectory(sourceMinimap, targetMinimap);
            }

            File.WriteAllLines(
                Path.Combine(backupPath, "backup_manifest.txt"),
                manifest.ToArray(),
                new UTF8Encoding(false));
            Report(progress, result.Log, "主机转从机完成。");
        }

        private static void ExecuteGuestToHost(
            ConversionOptions options,
            ValidationResult validation,
            string backupPath,
            FileTransaction transaction,
            ConversionResult result,
            Action<string> progress)
        {
            string worldId = validation.DetectedWorldId;
            string worldMapRoot = Path.Combine(options.XaeroRoot, "world-map");
            string minimapRoot = Path.Combine(options.XaeroRoot, "minimap");
            string sourceWorld = Path.Combine(worldMapRoot, options.SaveName);
            string sourceMinimap = Path.Combine(minimapRoot, options.SaveName);
            bool hasMinimapSave = options.IncludeMinimapWaypoints && Directory.Exists(sourceMinimap);
            bool filterDeath = hasMinimapSave && options.FilterDeathWaypoints;
            string targetName = GetTargetWorldName(options);
            string targetWorld = Path.Combine(worldMapRoot, targetName);
            string targetMinimap = Path.Combine(minimapRoot, targetName);

            List<string> manifest = new List<string>();
            manifest.Add("Type=XaeroGuestToHost");
            manifest.Add("Timestamp=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            manifest.Add("XaeroRoot=" + options.XaeroRoot);
            manifest.Add("SourceSave=" + options.SaveName);
            manifest.Add("TargetSave=" + targetName);
            manifest.Add("WorldId=" + worldId);
            manifest.Add("HasMinimap=" + (hasMinimapSave ? "1" : "0"));
            manifest.Add("FilterDeathWaypoints=" + (filterDeath ? "1" : "0"));

            Report(progress, result.Log, "正在备份配置、航点与 zip 数据...");
            BackupFile(options.XaeroRoot, backupPath, Path.Combine(sourceWorld, "server_config.txt"));
            string[] dimensions = Directory.GetDirectories(sourceWorld);
            foreach (string dimension in dimensions)
            {
                BackupFile(options.XaeroRoot, backupPath, Path.Combine(dimension, "dimension_config.txt"));
            }
            if (hasMinimapSave)
            {
                BackupFile(options.XaeroRoot, backupPath, Path.Combine(sourceMinimap, "config.txt"));
                string exactPrefixForBackup = "mw$" + worldId + "_";
                foreach (string dimension in Directory.GetDirectories(sourceMinimap, "dim%*"))
                {
                    foreach (string waypoint in Directory.GetFiles(dimension, "mw$*.txt"))
                    {
                        string fn = Path.GetFileName(waypoint);
                        if (fn.StartsWith(exactPrefixForBackup, StringComparison.OrdinalIgnoreCase))
                        {
                            BackupFile(options.XaeroRoot, backupPath, waypoint);
                        }
                    }
                }
            }

            int current = 0;
            foreach (string dimension in dimensions)
            {
                current++;
                string dimensionName = Path.GetFileName(dimension);
                string[] worldFolders = Directory.GetDirectories(dimension, "mw$*");
                if (worldFolders.Length == 0)
                {
                    continue;
                }
                string worldFolder = worldFolders[0];
                manifest.Add("ConvertedDim=" + dimensionName);
                Report(progress, result.Log, "正在转换维度 " + dimensionName +
                    " (" + current + "/" + dimensions.Length + ")...");

                foreach (string zip in Directory.GetFiles(worldFolder, "*.zip", SearchOption.AllDirectories))
                {
                    string relative = zip.Substring(options.XaeroRoot.Length)
                        .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string backupDestination = Path.Combine(backupPath, relative);
                    transaction.MoveFile(zip, backupDestination);
                    manifest.Add("MovedZip=" + relative);
                }

                MoveDirectoryToParent(transaction, dimension, worldFolder, "cache");
                MoveDirectoryToParent(transaction, dimension, worldFolder, "cache_1");
                MoveDirectoryToParent(transaction, dimension, worldFolder, "caves");
                MoveFileIfPresent(
                    transaction,
                    Path.Combine(worldFolder, ".lock"),
                    Path.Combine(dimension, ".lock"));

                if (Directory.Exists(worldFolder) &&
                    Directory.GetFileSystemEntries(worldFolder).Length == 0)
                {
                    transaction.DeleteEmptyDirectory(worldFolder);
                }
                else if (Directory.Exists(worldFolder))
                {
                    result.Log.Add("提示：" + dimensionName + " 的 mw$ 文件夹仍有未处理文件，已保留。");
                }

                string dimensionConfigPath = Path.Combine(dimension, "dimension_config.txt");
                TextConfig dimensionConfig = TextConfig.Read(dimensionConfigPath);
                dimensionConfig.RemoveLinesStartingWith("MWName:mw$" + worldId + ":");
                transaction.WriteFile(dimensionConfigPath, dimensionConfig.ToBytes());
            }

            Report(progress, result.Log, "正在清理服务器配置与残留 connection: 行...");
            string serverConfigPath = Path.Combine(sourceWorld, "server_config.txt");
            TextConfig serverConfig = TextConfig.Read(serverConfigPath);
            serverConfig.RemoveLinesStartingWithAny("multiworldType:", "ignoreServerLevelId:", "connection:");
            transaction.WriteFile(serverConfigPath, serverConfig.ToBytes());

            if (hasMinimapSave)
            {
                Report(progress, result.Log, "正在按 mw$" + worldId + "_*.txt 精确恢复航点并清理残留文件...");
                string exactPrefix = "mw$" + worldId + "_";
                foreach (string dimension in Directory.GetDirectories(sourceMinimap, "dim%*"))
                {
                    string mmDimName = Path.GetFileName(dimension);
                    string[] allMwFiles = Directory.GetFiles(dimension, "mw$*.txt");
                    List<string> exactMatches = new List<string>();

                    foreach (string file in allMwFiles)
                    {
                        string fn = Path.GetFileName(file);
                        if (fn.StartsWith(exactPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            exactMatches.Add(file);
                        }
                        else
                        {
                            string relative = file.Substring(options.XaeroRoot.Length)
                                .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                            string backupDest = Path.Combine(backupPath, relative);
                            transaction.MoveFile(file, backupDest);
                            manifest.Add("MovedResidual=" + relative);
                            result.Log.Add("已移出无关残留航点至备份：" + mmDimName + "/" + fn);
                        }
                    }

                    if (exactMatches.Count == 1)
                    {
                        string origName = Path.GetFileName(exactMatches[0]);
                        string destPath = Path.Combine(dimension, "waypoints.txt");
                        transaction.MoveFile(exactMatches[0], destPath);
                        if (filterDeath)
                        {
                            int removed;
                            byte[] filtered = FilterDeathWaypointsFromFile(destPath, out removed);
                            if (removed > 0)
                            {
                                transaction.WriteFile(destPath, filtered);
                                result.FilteredDeathWaypointCount += removed;
                            }
                        }
                        manifest.Add("MinimapWaypoint=" + mmDimName + "|" + origName + "|waypoints.txt");
                    }
                }

                string minimapConfigPath = Path.Combine(sourceMinimap, "config.txt");
                if (File.Exists(minimapConfigPath))
                {
                    TextConfig mmConfig = TextConfig.Read(minimapConfigPath);
                    mmConfig.RemoveLinesStartingWithAny("connection:", "defaultMultiworldId:");
                    transaction.WriteFile(minimapConfigPath, mmConfig.ToBytes());
                }
            }

            if (options.ReplaceExistingTarget && Directory.Exists(targetWorld))
            {
                transaction.MoveDirectory(targetWorld, Path.Combine(backupPath, "replaced-target", "world-map", targetName));
                manifest.Add("ReplacedWorldTarget=1");
            }
            if (options.ReplaceExistingTarget && hasMinimapSave && Directory.Exists(targetMinimap))
            {
                transaction.MoveDirectory(targetMinimap, Path.Combine(backupPath, "replaced-target", "minimap", targetName));
                manifest.Add("ReplacedMinimapTarget=1");
            }

            Report(progress, result.Log, "正在改名存档文件夹...");
            transaction.MoveDirectory(sourceWorld, targetWorld);
            if (hasMinimapSave)
            {
                transaction.MoveDirectory(sourceMinimap, targetMinimap);
            }

            File.WriteAllLines(
                Path.Combine(backupPath, "backup_manifest.txt"),
                manifest.ToArray(),
                new UTF8Encoding(false));
            Report(progress, result.Log, "从机转主机完成。");
        }

        private static void ExecuteGuestToGuest(
            ConversionOptions options,
            ValidationResult validation,
            string backupPath,
            FileTransaction transaction,
            ConversionResult result,
            Action<string> progress)
        {
            string sourceWorldId = validation.DetectedWorldId;
            string targetWorldId = validation.EffectiveWorldId;
            bool worldIdChanged = !string.Equals(sourceWorldId, targetWorldId, StringComparison.Ordinal);

            string worldMapRoot = Path.Combine(options.XaeroRoot, "world-map");
            string minimapRoot = Path.Combine(options.XaeroRoot, "minimap");
            string sourceWorld = Path.Combine(worldMapRoot, options.SaveName);
            string sourceMinimap = Path.Combine(minimapRoot, options.SaveName);
            bool hasMinimapSave = options.IncludeMinimapWaypoints && Directory.Exists(sourceMinimap);
            bool filterDeath = hasMinimapSave && options.FilterDeathWaypoints;
            string targetName = validation.TargetSaveName;
            string targetWorld = Path.Combine(worldMapRoot, targetName);
            string targetMinimap = Path.Combine(minimapRoot, targetName);

            List<string> manifest = new List<string>();
            manifest.Add("Type=XaeroGuestToGuest");
            manifest.Add("OutputMode=InPlace");
            manifest.Add("Timestamp=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            manifest.Add("XaeroRoot=" + options.XaeroRoot);
            manifest.Add("SourceSave=" + options.SaveName);
            manifest.Add("TargetSave=" + targetName);
            manifest.Add("SourceWorldId=" + sourceWorldId);
            manifest.Add("TargetWorldId=" + targetWorldId);
            manifest.Add("WorldId=" + targetWorldId);
            manifest.Add("WorldIdChanged=" + (worldIdChanged ? "1" : "0"));
            manifest.Add("HasMinimap=" + (hasMinimapSave ? "1" : "0"));
            manifest.Add("FilterDeathWaypoints=" + (filterDeath ? "1" : "0"));

            Report(progress, result.Log, "正在备份配置与航点文件...");
            string[] dimensions = Directory.GetDirectories(sourceWorld);
            if (worldIdChanged)
            {
                BackupFile(options.XaeroRoot, backupPath, Path.Combine(sourceWorld, "server_config.txt"));
                foreach (string dimension in dimensions)
                {
                    BackupFile(options.XaeroRoot, backupPath, Path.Combine(dimension, "dimension_config.txt"));
                }
            }
            string exactPrefix = "mw$" + sourceWorldId + "_";
            if (hasMinimapSave)
            {
                if (worldIdChanged)
                {
                    BackupFile(options.XaeroRoot, backupPath, Path.Combine(sourceMinimap, "config.txt"));
                }
                if (worldIdChanged || filterDeath)
                {
                    foreach (string dimension in Directory.GetDirectories(sourceMinimap, "dim%*"))
                    {
                        foreach (string file in Directory.GetFiles(dimension, "mw$*.txt"))
                        {
                            string fn = Path.GetFileName(file);
                            if (fn.StartsWith(exactPrefix, StringComparison.OrdinalIgnoreCase))
                            {
                                BackupFile(options.XaeroRoot, backupPath, file);
                            }
                        }
                    }
                }
            }

            if (worldIdChanged)
            {
                Report(progress, result.Log, "正在将 mw$" + sourceWorldId + " 同步改写为 mw$" + targetWorldId + "...");
                foreach (string dimension in dimensions)
                {
                    string dimName = Path.GetFileName(dimension);
                    string oldMw = Path.Combine(dimension, "mw$" + sourceWorldId);
                    string newMw = Path.Combine(dimension, "mw$" + targetWorldId);
                    if (Directory.Exists(oldMw))
                    {
                        transaction.MoveDirectory(oldMw, newMw);
                        manifest.Add("RenamedDim=" + dimName);
                    }
                    string dimCfgPath = Path.Combine(dimension, "dimension_config.txt");
                    if (File.Exists(dimCfgPath))
                    {
                        TextConfig dimCfg = TextConfig.Read(dimCfgPath);
                        RewriteWorldIdInConfig(dimCfg, sourceWorldId, targetWorldId);
                        transaction.WriteFile(dimCfgPath, dimCfg.ToBytes());
                    }
                }

                string serverCfgPath = Path.Combine(sourceWorld, "server_config.txt");
                if (File.Exists(serverCfgPath))
                {
                    TextConfig serverCfg = TextConfig.Read(serverCfgPath);
                    RewriteWorldIdInConfig(serverCfg, sourceWorldId, targetWorldId);
                    transaction.WriteFile(serverCfgPath, serverCfg.ToBytes());
                }
            }

            if (hasMinimapSave && (worldIdChanged || filterDeath))
            {
                string newPrefix = "mw$" + targetWorldId + "_";
                foreach (string dimension in Directory.GetDirectories(sourceMinimap, "dim%*"))
                {
                    string mmDimName = Path.GetFileName(dimension);
                    foreach (string file in Directory.GetFiles(dimension, "mw$*.txt"))
                    {
                        string fn = Path.GetFileName(file);
                        if (!fn.StartsWith(exactPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        if (worldIdChanged)
                        {
                            string newFn = newPrefix + fn.Substring(exactPrefix.Length);
                            string destPath = Path.Combine(dimension, newFn);
                            transaction.MoveFile(file, destPath);
                            if (filterDeath)
                            {
                                int removed;
                                byte[] filtered = FilterDeathWaypointsFromFile(destPath, out removed);
                                if (removed > 0)
                                {
                                    transaction.WriteFile(destPath, filtered);
                                    result.FilteredDeathWaypointCount += removed;
                                }
                            }
                            manifest.Add("MinimapWaypoint=" + mmDimName + "|" + fn + "|" + newFn);
                        }
                        else if (filterDeath)
                        {
                            int removed;
                            byte[] filtered = FilterDeathWaypointsFromFile(file, out removed);
                            if (removed > 0)
                            {
                                transaction.WriteFile(file, filtered);
                                result.FilteredDeathWaypointCount += removed;
                                manifest.Add("FilteredWaypoint=" + mmDimName + "|" + fn);
                            }
                        }
                    }
                }

                if (worldIdChanged)
                {
                    string mmCfgPath = Path.Combine(sourceMinimap, "config.txt");
                    if (File.Exists(mmCfgPath))
                    {
                        TextConfig mmCfg = TextConfig.Read(mmCfgPath);
                        RewriteWorldIdInConfig(mmCfg, sourceWorldId, targetWorldId);
                        transaction.WriteFile(mmCfgPath, mmCfg.ToBytes());
                    }
                }
                if (filterDeath)
                {
                    result.Log.Add("已过滤 " + result.FilteredDeathWaypointCount + " 个自动死亡点（玩家自建航点完整保留）。");
                }
            }

            if (options.ReplaceExistingTarget && Directory.Exists(targetWorld))
            {
                transaction.MoveDirectory(targetWorld, Path.Combine(backupPath, "replaced-target", "world-map", targetName));
                manifest.Add("ReplacedWorldTarget=1");
            }
            if (options.ReplaceExistingTarget && hasMinimapSave && Directory.Exists(targetMinimap))
            {
                transaction.MoveDirectory(targetMinimap, Path.Combine(backupPath, "replaced-target", "minimap", targetName));
                manifest.Add("ReplacedMinimapTarget=1");
            }

            Report(progress, result.Log, "正在迁移存档目录为 " + targetName + "...");
            transaction.MoveDirectory(sourceWorld, targetWorld);
            if (hasMinimapSave)
            {
                transaction.MoveDirectory(sourceMinimap, targetMinimap);
            }

            File.WriteAllLines(
                Path.Combine(backupPath, "backup_manifest.txt"),
                manifest.ToArray(),
                new UTF8Encoding(false));
            Report(progress, result.Log, "从机换服迁移完成。");
        }

        public static List<string> BuildWorldMapConnections(List<string> convertedWorldDimFolders, string worldId)
        {
            List<string> lines = new List<string>();
            if (convertedWorldDimFolders == null || convertedWorldDimFolders.Count < 2)
            {
                return lines;
            }
            for (int i = 0; i < convertedWorldDimFolders.Count; i++)
            {
                string keyA = GetWorldMapConnectionDimKey(convertedWorldDimFolders[i]);
                for (int j = i + 1; j < convertedWorldDimFolders.Count; j++)
                {
                    string keyB = GetWorldMapConnectionDimKey(convertedWorldDimFolders[j]);
                    lines.Add("connection:" + keyA + "/mw$" + worldId + ":" + keyB + "/mw$" + worldId);
                }
            }
            return lines;
        }

        public static List<string> BuildMinimapConnections(List<string> minimapDimFolders, string worldId)
        {
            List<string> lines = new List<string>();
            if (minimapDimFolders == null || minimapDimFolders.Count < 2)
            {
                return lines;
            }
            for (int i = 0; i < minimapDimFolders.Count; i++)
            {
                for (int j = i + 1; j < minimapDimFolders.Count; j++)
                {
                    lines.Add("connection:" + minimapDimFolders[i] + "/mw$" + worldId + ":" +
                        minimapDimFolders[j] + "/mw$" + worldId);
                }
            }
            return lines;
        }

        public static string GetWorldMapConnectionDimKey(string worldDimensionFolder)
        {
            if (string.Equals(worldDimensionFolder, "null", StringComparison.OrdinalIgnoreCase))
            {
                return "minecraft$overworld";
            }
            if (string.Equals(worldDimensionFolder, "DIM-1", StringComparison.OrdinalIgnoreCase))
            {
                return "minecraft$the_nether";
            }
            if (string.Equals(worldDimensionFolder, "DIM1", StringComparison.OrdinalIgnoreCase))
            {
                return "minecraft$the_end";
            }
            return worldDimensionFolder.Replace('%', '/');
        }

        public static string GetMinimapDimensionName(string worldDimensionName)
        {
            if (string.Equals(worldDimensionName, "null", StringComparison.OrdinalIgnoreCase))
            {
                return "dim%0";
            }
            Match match = DimFolderRegex.Match(worldDimensionName ?? string.Empty);
            if (match.Success)
            {
                return "dim%" + match.Groups[1].Value;
            }
            return "dim%" + worldDimensionName;
        }

        public static bool IsSignedInteger(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }
            int start = 0;
            if (value[0] == '-')
            {
                if (value.Length == 1)
                {
                    return false;
                }
                start = 1;
            }
            for (int i = start; i < value.Length; i++)
            {
                char c = value[i];
                if (c < '0' || c > '9')
                {
                    return false;
                }
            }
            int parsed;
            return int.TryParse(
                value,
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out parsed);
        }

        public bool DeleteBackup(string xaeroRoot, string backupPath)
        {
            string safeRoot = Path.GetFullPath(
                Path.Combine(xaeroRoot, ".xaero-converter-backups"));
            string target = Path.GetFullPath(backupPath);
            string prefix = safeRoot.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

            if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("只能删除转换器创建的备份目录。");
            }
            if (Directory.Exists(target))
            {
                Directory.Delete(target, true);
            }
            return !Directory.Exists(target);
        }

        public string[] GetSaveNames(string xaeroRoot)
        {
            string worldMapRoot = Path.Combine(xaeroRoot ?? string.Empty, "world-map");
            if (!Directory.Exists(worldMapRoot))
            {
                return new string[0];
            }

            string[] directories = Directory.GetDirectories(worldMapRoot);
            string[] names = new string[directories.Length];
            for (int i = 0; i < directories.Length; i++)
            {
                names[i] = Path.GetFileName(directories[i]);
            }
            Array.Sort(names, StringComparer.CurrentCultureIgnoreCase);
            return names;
        }

        private static void MoveDirectoryIfPresent(
            FileTransaction transaction,
            string sourceParent,
            string destinationParent,
            string name)
        {
            string source = Path.Combine(sourceParent, name);
            if (Directory.Exists(source))
            {
                transaction.MoveDirectory(source, Path.Combine(destinationParent, name));
            }
        }

        private static void MoveFileIfPresent(
            FileTransaction transaction,
            string source,
            string destination)
        {
            if (File.Exists(source))
            {
                transaction.MoveFile(source, destination);
            }
        }

        private static void MoveDirectoryToParent(
            FileTransaction transaction,
            string parent,
            string sourceFolder,
            string name)
        {
            string source = Path.Combine(sourceFolder, name);
            if (Directory.Exists(source))
            {
                transaction.MoveDirectory(source, Path.Combine(parent, name));
            }
        }

        private static void CheckPromotionConflict(
            ValidationResult result,
            string dimensionName,
            string dimension,
            string worldFolder,
            string name)
        {
            string source = Path.Combine(worldFolder, name);
            string destination = Path.Combine(dimension, name);
            bool sourceExists = Directory.Exists(source) || File.Exists(source);
            bool destinationExists = Directory.Exists(destination) || File.Exists(destination);
            if (sourceExists && destinationExists)
            {
                result.Errors.Add(dimensionName + " 同时存在 " + name + "，无法安全上移。");
            }
        }

        private static string GetTargetWorldName(ConversionOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.TargetWorldName))
            {
                return "新的世界";
            }
            return options.TargetWorldName.Trim();
        }

        private static int CountHostToGuestCopyFiles(
            string[] dimensions,
            HashSet<string> incompleteDimensions,
            Dictionary<string, OfflineDimensionPlan> offlinePlans,
            string sourceMinimap,
            bool hasMinimapSave)
        {
            int count = 0;
            foreach (string dimension in dimensions)
            {
                string dimName = Path.GetFileName(dimension);
                if (incompleteDimensions.Contains(dimName)) continue;
                if (!offlinePlans.ContainsKey(dimName))
                {
                    count += CountFilesInDir(Path.Combine(dimension, "cm$converted"));
                }
                count += CountFilesInDir(Path.Combine(dimension, "cache"));
                count += CountFilesInDir(Path.Combine(dimension, "cache_1"));
                count += CountFilesInDir(Path.Combine(dimension, "caves"));
                if (File.Exists(Path.Combine(dimension, ".lock"))) count++;
            }
            if (hasMinimapSave)
            {
                foreach (string mmDim in Directory.GetDirectories(sourceMinimap, "dim%*"))
                {
                    count += CountFilesInDir(mmDim);
                }
            }
            return count;
        }

        private static int CountGuestToHostCopyFiles(
            string[] dimensions,
            string sourceMinimap,
            bool hasMinimapSave,
            string worldId)
        {
            int count = 0;
            foreach (string dimension in dimensions)
            {
                string[] worldFolders = Directory.GetDirectories(dimension, "mw$*");
                if (worldFolders.Length == 0)
                {
                    count += CountFilesInDir(dimension);
                    continue;
                }
                string wf = worldFolders[0];
                count += CountFilesInDir(Path.Combine(wf, "cache"));
                count += CountFilesInDir(Path.Combine(wf, "cache_1"));
                count += CountFilesInDir(Path.Combine(wf, "caves"));
                if (File.Exists(Path.Combine(wf, ".lock"))) count++;
            }
            if (hasMinimapSave)
            {
                string exactPrefix = "mw$" + worldId + "_";
                foreach (string mmDim in Directory.GetDirectories(sourceMinimap, "dim%*"))
                {
                    foreach (string f in Directory.GetFiles(mmDim))
                    {
                        string fn = Path.GetFileName(f);
                        if (fn.StartsWith("mw$", StringComparison.OrdinalIgnoreCase) &&
                            fn.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) &&
                            !fn.StartsWith(exactPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        count++;
                    }
                    foreach (string sub in Directory.GetDirectories(mmDim))
                    {
                        count += CountFilesInDir(sub);
                    }
                }
            }
            return count;
        }

        private static int CountGuestToGuestCopyFiles(
            string[] dimensions,
            string sourceMinimap,
            bool hasMinimapSave)
        {
            int count = 0;
            foreach (string dimension in dimensions)
            {
                count += CountFilesInDir(dimension);
            }
            if (hasMinimapSave)
            {
                foreach (string mmDim in Directory.GetDirectories(sourceMinimap, "dim%*"))
                {
                    count += CountFilesInDir(mmDim);
                }
            }
            return count;
        }

        private static int CountFilesInDir(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
            try { return Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length; }
            catch (Exception) { return 0; }
        }

        private static void CopyDirectoryIfPresent(
            string sourceDir,
            string destinationDir,
            string dimLabel,
            CancellationToken cancellationToken,
            Action<string, string> onFileCopied)
        {
            if (Directory.Exists(sourceDir))
            {
                CopyDirectoryRecursive(sourceDir, destinationDir, dimLabel, cancellationToken, onFileCopied);
            }
        }

        private static void CopyFileIfPresent(
            string sourceFile,
            string destinationFile,
            string dimLabel,
            CancellationToken cancellationToken,
            Action<string, string> onFileCopied)
        {
            if (!File.Exists(sourceFile)) return;
            cancellationToken.ThrowIfCancellationRequested();
            string parent = Path.GetDirectoryName(destinationFile);
            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
            {
                Directory.CreateDirectory(parent);
            }
            File.Copy(sourceFile, destinationFile, true);
            if (onFileCopied != null)
            {
                onFileCopied(dimLabel, Path.GetFileName(sourceFile));
            }
        }

        private static void CopyDirectoryRecursive(
            string sourceDir,
            string destinationDir,
            string dimLabel,
            CancellationToken cancellationToken,
            Action<string, string> onFileCopied)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(destinationDir);
            foreach (string file in Directory.GetFiles(sourceDir))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string fn = Path.GetFileName(file);
                File.Copy(file, Path.Combine(destinationDir, fn), true);
                if (onFileCopied != null)
                {
                    onFileCopied(dimLabel, fn);
                }
            }
            foreach (string subDir in Directory.GetDirectories(sourceDir))
            {
                CopyDirectoryRecursive(
                    subDir,
                    Path.Combine(destinationDir, Path.GetFileName(subDir)),
                    dimLabel,
                    cancellationToken,
                    onFileCopied);
            }
        }

        private static string CreateBackupDirectoryInRoot(string rootXaeroDir, string label)
        {
            string backupRoot = Path.Combine(rootXaeroDir, ".xaero-converter-backups");
            Directory.CreateDirectory(backupRoot);
            string baseName = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "_" + label;
            string path = Path.Combine(backupRoot, baseName);
            int suffix = 2;
            while (Directory.Exists(path))
            {
                path = Path.Combine(backupRoot, baseName + "_" + suffix);
                suffix++;
            }
            Directory.CreateDirectory(path);
            return path;
        }

        private static string CreateBackupDirectory(ConversionOptions options, string label)
        {
            return CreateBackupDirectoryInRoot(options.XaeroRoot, label);
        }

        private static void BackupFile(string root, string backupPath, string source)
        {
            if (!File.Exists(source))
            {
                return;
            }
            string relative = source.Substring(root.Length)
                .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string destination = Path.Combine(backupPath, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            File.Copy(source, destination, true);
        }

        private static void MoveDirectoryToBackup(
            string root,
            string backupPath,
            FileTransaction transaction,
            string source)
        {
            string relative = source.Substring(root.Length)
                .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string destination = Path.Combine(backupPath, relative);
            transaction.CreateDirectory(Path.GetDirectoryName(destination));
            transaction.MoveDirectory(source, destination);
        }

        private static void WriteLog(string backupPath, List<string> lines)
        {
            if (string.IsNullOrEmpty(backupPath))
            {
                return;
            }
            string path = Path.Combine(backupPath, "conversion.log");
            File.WriteAllLines(path, lines.ToArray(), new UTF8Encoding(false));
        }

        private static void Report(
            Action<string> progress,
            List<string> log,
            string message)
        {
            log.Add(message);
            if (progress != null)
            {
                progress(message);
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch (Exception) { }
        }

        private static bool IsSafeFolderSuffix(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }
            char[] invalid = Path.GetInvalidFileNameChars();
            return value.IndexOfAny(invalid) < 0 &&
                value != "." &&
                value != "..";
        }
    }
}
