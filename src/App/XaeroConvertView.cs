using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MCHostSwitcher.Core;

namespace MCHostSwitcher.UI
{
    internal sealed class XaeroConvertView : Panel, IThemeable
    {
        private readonly XaeroConversionService xaeroService;
        private readonly BackgroundWorker worker;
        private readonly Action<string, PillVariant> toastCallback;
        private readonly Action workspaceChangedCallback;
        private readonly Action<bool> busyChangedCallback;
        private readonly ToolTip tip;

        private WorkspaceContext workspace;
        private List<string> localWorlds;
        private readonly TableLayoutPanel layoutRow;
        internal readonly WideDropDownComboBox LayoutChoice = new WideDropDownComboBox();
        private readonly TableLayoutPanel mwRows = new TableLayoutPanel();
        internal readonly Dictionary<string, WideDropDownComboBox> MwChoices = new Dictionary<string, WideDropDownComboBox>();
        private XaeroLayoutKind? SelectedLayout
        {
            get
            {
                if (workspace == null || workspace.Layout == null) return null;
                if (workspace.Layout.Kind != XaeroLayoutKind.MixedConflict) return workspace.Layout.Kind;
                if (LayoutChoice.SelectedIndex == 1) return XaeroLayoutKind.UnifiedModern;
                if (LayoutChoice.SelectedIndex == 2) return XaeroLayoutKind.LegacySplit;
                return null;
            }
        }
        private List<MultiplayerTemplate> currentTemplates = new List<MultiplayerTemplate>();
        private string latestBackupPath;
        private bool suppressInvalidation;
        private bool suppressOfflineDimRefresh;
        private string lastAutoDetectedWorldId;
        private HashSet<string> userSelectedOfflineDims;
        private CancellationTokenSource cts;
        private int hoveredDimIdx = -1;

        private readonly SplitContainer splitContainer;
        private readonly Panel leftScrollPanel;
        private readonly TableLayoutPanel leftStack;

        // Card 1: Basic settings
        private readonly RoundedCardPanel basicCard;
        private readonly Label basicCardTitle;
        private readonly Label saveLbl;
        private readonly WideDropDownComboBox saveCombo;
        private readonly Label dirLbl;
        private readonly RadioButton h2gRadio;
        private readonly RadioButton g2hRadio;
        private readonly RadioButton g2gRadio;
        private readonly TableLayoutPanel serverRow;
        private readonly Label serverLbl;
        private readonly ModernTextBox serverText;
        private readonly TableLayoutPanel targetRow;
        private readonly Label targetLbl;
        private readonly WideDropDownComboBox targetCombo;
        private readonly Label outputLbl;
        private readonly CheckBox copyOutputRadio;
        private ValidationResult preview;
        private bool sharing;
        private bool checking;
        private TableLayoutPanel dirRow, outputRow;

        private readonly CheckBox replaceExistingCheck;
        private readonly TableLayoutPanel exportRow;
        private readonly TableLayoutPanel exportLayoutRow;
        internal readonly WideDropDownComboBox ExportLayoutChoice = new WideDropDownComboBox();
        private readonly Label customExportLabel;
        private readonly ModernTextBox customExportText;
        private readonly MaterialButton customExportBrowseBtn;
        private readonly Label directionHintLabel;

        // Card 2: Collapsible advanced settings
        private readonly CollapsibleSectionCard advancedCard;
        private readonly TableLayoutPanel advGrid;
        private readonly TableLayoutPanel tplRow;
        private readonly Label tplLbl;
        private readonly WideDropDownComboBox templateCombo;
        private readonly TableLayoutPanel worldIdRow;
        private readonly Label worldIdLbl;
        private readonly ModernTextBox worldIdText;
        private readonly StatusPill worldIdPill;
        private readonly FlowLayoutPanel wpRow;
        private readonly CheckBox includeMinimapCheck;
        private readonly CheckBox filterDeathCheck;
        private readonly TableLayoutPanel offlineRow;
        private readonly CheckBox offlineMcaCheck;
        private readonly Label worldSaveLbl;
        private readonly WideDropDownComboBox worldSaveCombo;
        private readonly MaterialButton worldSaveBrowseBtn;

        // Left bottom fixed action bar
        private readonly Panel actionBar;
        private readonly FlowLayoutPanel actionFlow;
        private readonly MaterialButton checkBtn;
        private readonly MaterialButton startBtn;
        private readonly MaterialButton cancelBtn;
        private readonly MaterialButton openBackupBtn;

        // Right pane: optional offline dim checklist + preview/log card
        private readonly TableLayoutPanel rightLayout;
        private readonly RoundedCardPanel offlineDimCard;
        private readonly Label offlineDimTitle;
        private readonly MaterialButton offlineSelectAllBtn;
        private readonly MaterialButton offlineInvertBtn;
        private readonly StatusPill offlineCountPill;
        private readonly RoundedCardPanel offlineDimWrap;
        private readonly CheckedListBox offlineDimList;

        private readonly RoundedCardPanel previewCard;
        private readonly Label statusLabel;
        private readonly FlowLayoutPanel summaryFlow;
        private readonly StatusPill nativeCountPill;
        private readonly StatusPill offlineGenPill;
        private readonly StatusPill skipCountPill;
        private readonly MaterialButton chooseOfflineBtn;
        private readonly MaterialButton copyLogBtn;
        private readonly MaterialButton clearLogBtn;
        private readonly RichTextBox previewBox;
        private readonly SmoothProgressBar progressBar;

        internal Action MapChanged { get; set; }
        internal Action<ConversionDirection, bool> OperationCompleted { get; set; }
        internal WideDropDownComboBox SaveCombo { get { return saveCombo; } }
        internal WideDropDownComboBox TemplateCombo { get { return templateCombo; } }
        internal WideDropDownComboBox TargetCombo { get { return targetCombo; } }
        internal WideDropDownComboBox WorldSaveCombo { get { return worldSaveCombo; } }
        internal CheckedListBox OfflineDimList { get { return offlineDimList; } }
        internal SplitContainer MainSplit { get { return splitContainer; } }

        public XaeroConvertView(
            XaeroConversionService service,
            Action<string, PillVariant> showToast,
            Action onWorkspaceMutated,
            Action<bool> onBusyChanged)
        {
            xaeroService = service;
            toastCallback = showToast;
            workspaceChangedCallback = onWorkspaceMutated;
            busyChangedCallback = onBusyChanged;

            tip = new ToolTip();
            tip.InitialDelay = 250;
            tip.AutoPopDelay = 12000;
            tip.ReshowDelay = 100;

            worker = new BackgroundWorker();
            worker.WorkerReportsProgress = true;
            worker.WorkerSupportsCancellation = true;
            worker.DoWork += OnWorkerDoWork;
            worker.ProgressChanged += OnWorkerProgressChanged;
            worker.RunWorkerCompleted += OnWorkerCompleted;

            Padding = ThemeManager.SPad(16, 12, 16, 14);
            DoubleBuffered = true;

            splitContainer = new SplitContainer();
            splitContainer.Size = ThemeManager.SSize(960, 660);
            splitContainer.Orientation = Orientation.Vertical;
            splitContainer.SplitterWidth = ThemeManager.S(8);
            splitContainer.Panel1MinSize = ThemeManager.S(360);
            splitContainer.Panel2MinSize = ThemeManager.S(240);
            splitContainer.SplitterDistance = ThemeManager.S(500);
            splitContainer.Dock = DockStyle.Fill;
            Controls.Add(splitContainer);

            // --- LEFT PANE ---
            actionBar = new Panel();
            actionBar.Dock = DockStyle.Bottom;
            actionBar.AutoSize = false;
            actionBar.Padding = ThemeManager.SPad(2, 10, 2, 2);

            actionFlow = new FlowLayoutPanel();
            actionFlow.Dock = DockStyle.Fill;
            actionFlow.AutoSize = false;
            actionFlow.WrapContents = true;
            actionFlow.Margin = new Padding(0);

            checkBtn = new MaterialButton();
            checkBtn.ButtonStyle = MaterialButtonStyle.Outlined;
            checkBtn.CornerRadius = 18;
            checkBtn.Text = "检查并预览";
            checkBtn.FitWidth(104, 16, 36);
            checkBtn.Margin = ThemeManager.SPad(0, 2, 8, 2);
            checkBtn.Click += delegate { RunPreflight(); };
            actionFlow.Controls.Add(checkBtn);

            startBtn = new MaterialButton();
            startBtn.ButtonStyle = MaterialButtonStyle.Filled;
            startBtn.CornerRadius = 18;
            startBtn.Text = "开始转换";
            startBtn.FitWidth(104, 16, 36);
            startBtn.Margin = ThemeManager.SPad(0, 2, 8, 2);
            startBtn.Enabled = false;
            startBtn.Click += delegate { StartConversion(); };
            actionFlow.Controls.Add(startBtn);

            cancelBtn = new MaterialButton();
            cancelBtn.ButtonStyle = MaterialButtonStyle.DangerOutlined;
            cancelBtn.CornerRadius = 18;
            cancelBtn.Text = "取消";
            cancelBtn.FitWidth(66, 14, 36);
            cancelBtn.Margin = ThemeManager.SPad(0, 2, 8, 2);
            cancelBtn.Enabled = false;
            cancelBtn.Click += delegate { CancelConversion(); };
            actionFlow.Controls.Add(cancelBtn);

            openBackupBtn = new MaterialButton();
            openBackupBtn.ButtonStyle = MaterialButtonStyle.Text;
            openBackupBtn.CornerRadius = 18;
            openBackupBtn.Text = "打开备份";
            openBackupBtn.FitWidth(104, 14, 36);
            openBackupBtn.Margin = ThemeManager.SPad(0, 2, 0, 2);
            openBackupBtn.Enabled = false;
            openBackupBtn.Click += delegate { OpenLatestBackupDir(); };
            actionFlow.Controls.Add(openBackupBtn);

            actionBar.Controls.Add(actionFlow);
            actionBar.Height = checkBtn.Height + ThemeManager.S(18);
            splitContainer.Panel1.Resize += delegate
            {
                int avail = Math.Max(180, splitContainer.Panel1.ClientSize.Width - actionBar.Padding.Horizontal);
                Size pref = actionFlow.GetPreferredSize(new Size(avail, 0));
                int wantH = Math.Max(checkBtn.Height + ThemeManager.S(18), pref.Height + actionBar.Padding.Vertical + ThemeManager.S(4));
                if (actionBar.Height != wantH) actionBar.Height = wantH;
            };

            leftScrollPanel = new Panel();
            leftScrollPanel.Dock = DockStyle.Fill;
            leftScrollPanel.AutoScroll = true;
            leftScrollPanel.Padding = ThemeManager.SPad(0, 0, 6, 0);

            leftStack = new TableLayoutPanel();
            leftStack.Dock = DockStyle.Top;
            leftStack.AutoSize = true;
            leftStack.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            leftStack.ColumnCount = 1;
            leftStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            leftStack.RowCount = 2;
            leftStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            leftStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            leftScrollPanel.Controls.Add(leftStack);

            // Card 1: Basic settings
            basicCard = new RoundedCardPanel();
            basicCard.Dock = DockStyle.Top;
            basicCard.AutoSize = true;
            basicCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            basicCard.Padding = ThemeManager.SPad(14, 12, 14, 14);
            basicCard.Margin = ThemeManager.SPad(0, 0, 0, 10);

            TableLayoutPanel basicGrid = new TableLayoutPanel();
            basicGrid.Dock = DockStyle.Top;
            basicGrid.AutoSize = true;
            basicGrid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            basicGrid.ColumnCount = 1;
            basicGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            basicCardTitle = new Label();
            basicCardTitle.Text = "基本设置";
            basicCardTitle.Font = ThemeManager.CardTitleFont;
            basicCardTitle.AutoSize = true;
            basicCardTitle.Margin = ThemeManager.SPad(0, 0, 0, 8);
            basicGrid.Controls.Add(basicCardTitle);

            int labelColW = ThemeManager.S(96);

            layoutRow = MakeLabeledRow(labelColW);
            layoutRow.Controls.Add(MakeRowLabel("地图布局", true), 0, 0);
            LayoutChoice.Dock = DockStyle.Fill;
            LayoutChoice.DropDownStyle = ComboBoxStyle.DropDownList;
            LayoutChoice.Items.AddRange(new object[] { "混合冲突，请选择读写布局", "统一目录 · xaero", "经典双根 · XaeroWorldMap + XaeroWaypoints" });
            LayoutChoice.SelectedIndex = 0;
            LayoutChoice.SelectedIndexChanged += delegate
            {
                if (suppressInvalidation || workspace == null) return;
                InvalidatePlan();
                previewBox.Clear();
                try
                {
                    LoadWorkspace(workspace, localWorlds, xaeroService.GetSaveNames(workspace.XaeroRoot, SelectedLayout),
                        XaeroTemplateScanner.ScanMultiplayerTemplates(workspace.XaeroRoot, workspace.ServersDatPath, SelectedLayout));
                }
                catch (Exception ex)
                {
                    checkBtn.Enabled = false;
                    ShowToast(ex.Message, PillVariant.Warning);
                }
            };
            layoutRow.Controls.Add(LayoutChoice, 1, 0);
            layoutRow.Visible = false;
            basicGrid.Controls.Add(layoutRow);

            // Row: Source save
            TableLayoutPanel saveRow = MakeLabeledRow(labelColW);
            saveLbl = MakeRowLabel("源存档", true);
            saveRow.Controls.Add(saveLbl, 0, 0);

            saveCombo = new WideDropDownComboBox();
            saveCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            saveCombo.Dock = DockStyle.Fill;
            saveCombo.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            saveCombo.Margin = ThemeManager.SPad(0, 2, 0, 2);
            saveCombo.SelectedIndexChanged += delegate
            {
                if (suppressInvalidation) return;
                ClearLinks();
                if (h2gRadio.Checked)
                {
                    AutoMatchWorldSaveDir();
                    AutoDetectWorldIdFromSave();
                }
                InvalidatePlan();
            };
            saveRow.Controls.Add(saveCombo, 1, 0);
            basicGrid.Controls.Add(saveRow);
            mwRows.Dock = DockStyle.Top;
            mwRows.AutoSize = true;
            mwRows.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            mwRows.ColumnCount = 1;
            mwRows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            mwRows.Visible = false;
            basicGrid.Controls.Add(mwRows);

            // Row: Direction radios (wrap-friendly, tight top alignment)
            dirRow = MakeLabeledRow(labelColW);
            dirLbl = MakeRowLabel("转换方向", true);
            dirLbl.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            dirLbl.Margin = ThemeManager.SPad(0, 4, 6, 0);
            dirRow.Controls.Add(dirLbl, 0, 0);

            FlowLayoutPanel dirFlow = new FlowLayoutPanel();
            dirFlow.Dock = DockStyle.Fill;
            dirFlow.AutoSize = true;
            dirFlow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            dirFlow.WrapContents = true;
            dirFlow.Margin = new Padding(0);

            h2gRadio = new ModernRadioButton();
            h2gRadio.Text = "主机 → 从机";
            h2gRadio.Font = ThemeManager.BodyFont;
            h2gRadio.AutoSize = true;
            h2gRadio.Checked = true;
            h2gRadio.Margin = ThemeManager.SPad(0, 2, 14, 2);
            h2gRadio.CheckedChanged += delegate { if (h2gRadio.Checked) DirectionChanged(); };
            dirFlow.Controls.Add(h2gRadio);

            g2hRadio = new ModernRadioButton();
            g2hRadio.Text = "从机 → 主机";
            g2hRadio.Font = ThemeManager.BodyFont;
            g2hRadio.AutoSize = true;
            g2hRadio.Margin = ThemeManager.SPad(0, 2, 14, 2);
            g2hRadio.CheckedChanged += delegate { if (g2hRadio.Checked) DirectionChanged(); };
            dirFlow.Controls.Add(g2hRadio);

            g2gRadio = new ModernRadioButton();
            g2gRadio.Text = "从机换服迁移";
            g2gRadio.Font = ThemeManager.BodyFont;
            g2gRadio.AutoSize = true;
            g2gRadio.Margin = ThemeManager.SPad(0, 2, 0, 2);
            g2gRadio.CheckedChanged += delegate { if (g2gRadio.Checked) DirectionChanged(); };
            dirFlow.Controls.Add(g2gRadio);

            dirRow.Controls.Add(dirFlow, 1, 0);
            basicGrid.Controls.Add(dirRow);

            // Row: Server address (H2G / G2G)
            serverRow = MakeLabeledRow(labelColW);
            serverLbl = MakeRowLabel("服务器地址", true);
            serverRow.Controls.Add(serverLbl, 0, 0);

            serverText = new ModernTextBox();
            serverText.Font = ThemeManager.MonoFont;
            serverText.Dock = DockStyle.Fill;
            serverText.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            serverText.Margin = ThemeManager.SPad(0, 2, 0, 2);
            tip.SetToolTip(serverText, "支持直接粘贴 IP:端口 或 IPv6 地址，工具会自动去掉端口并清理格式");
            tip.SetToolTip(serverText.InnerTextBox, "支持直接粘贴 IP:端口 或 IPv6 地址，工具会自动去掉端口并清理格式");
            serverText.TextChanged += delegate { InvalidatePlan(); };
            serverRow.Controls.Add(serverText, 1, 0);
            basicGrid.Controls.Add(serverRow);

            // Row: Target world name (G2H)
            targetRow = MakeLabeledRow(labelColW);
            targetRow.Visible = false;
            targetLbl = MakeRowLabel("目标世界名", true);
            targetRow.Controls.Add(targetLbl, 0, 0);

            targetCombo = new WideDropDownComboBox();
            targetCombo.DropDownStyle = ComboBoxStyle.DropDown;
            targetCombo.Dock = DockStyle.Fill;
            targetCombo.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            targetCombo.Margin = ThemeManager.SPad(0, 2, 0, 2);
            targetCombo.TextChanged += delegate { InvalidatePlan(); };
            targetRow.Controls.Add(targetCombo, 1, 0);
            basicGrid.Controls.Add(targetRow);

            // Row: Output mode (AutoSize stack)
            outputRow = MakeLabeledRow(labelColW);
            outputLbl = MakeRowLabel("输出方式", true);
            outputLbl.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            outputLbl.Margin = ThemeManager.SPad(0, 4, 6, 0);
            outputRow.Controls.Add(outputLbl, 0, 0);

            FlowLayoutPanel outputFlow = new FlowLayoutPanel();
            outputFlow.Dock = DockStyle.Top;
            outputFlow.AutoSize = true;
            outputFlow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            outputFlow.FlowDirection = FlowDirection.TopDown;
            outputFlow.WrapContents = false;
            outputFlow.Margin = new Padding(0);

            copyOutputRadio = new ModernCheckBox();
            copyOutputRadio.Text = "保留原地图（推荐）";
            copyOutputRadio.Font = ThemeManager.BodyFont;
            copyOutputRadio.AutoSize = true;
            copyOutputRadio.Checked = true;
            copyOutputRadio.Margin = ThemeManager.SPad(0, 2, 0, 4);
            copyOutputRadio.CheckedChanged += delegate { UpdateOutputModeState(); InvalidatePlan(); };
            outputFlow.Controls.Add(copyOutputRadio);



            replaceExistingCheck = new ModernCheckBox();
            replaceExistingCheck.Text = "备份并替换已有目标（不合并）";
            replaceExistingCheck.Font = ThemeManager.BodyFont;
            replaceExistingCheck.AutoSize = true;
            replaceExistingCheck.Margin = ThemeManager.SPad(0, 2, 0, 2);
            replaceExistingCheck.CheckedChanged += delegate { InvalidatePlan(); };
            outputFlow.Controls.Add(replaceExistingCheck);

            outputRow.Controls.Add(outputFlow, 1, 0);
            basicGrid.Controls.Add(outputRow);

            // Row: Export share package (2-row AutoSize table)
            exportRow = new TableLayoutPanel();
            exportRow.Dock = DockStyle.Top;
            exportRow.AutoSize = true;
            exportRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            exportRow.ColumnCount = 1;
            exportRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            exportRow.RowCount = 2;
            exportRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            exportRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            exportRow.Margin = ThemeManager.SPad(0, 4, 0, 6);

            customExportLabel = new Label();
            customExportLabel.Text = "导出位置（请选择新空文件夹）";
            customExportLabel.Font = ThemeManager.BodyBoldFont;
            customExportLabel.AutoSize = true;
            customExportLabel.Margin = ThemeManager.SPad(0, 0, 0, 4);
            exportRow.Controls.Add(customExportLabel, 0, 0);

            TableLayoutPanel exportPathGrid = new TableLayoutPanel();
            exportPathGrid.Dock = DockStyle.Top;
            exportPathGrid.AutoSize = true;
            exportPathGrid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            exportPathGrid.ColumnCount = 2;
            exportPathGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            exportPathGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            exportPathGrid.RowCount = 1;
            exportPathGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            exportPathGrid.Margin = new Padding(0);

            customExportText = new ModernTextBox();
            customExportText.Font = ThemeManager.MonoFont;
            customExportText.Dock = DockStyle.Fill;
            customExportText.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            customExportText.Margin = ThemeManager.SPad(0, 1, 8, 1);
            customExportText.TextChanged += delegate { InvalidatePlan(); };
            exportPathGrid.Controls.Add(customExportText, 0, 0);

            customExportBrowseBtn = new MaterialButton();
            customExportBrowseBtn.ButtonStyle = MaterialButtonStyle.Outlined;
            customExportBrowseBtn.Font = ThemeManager.CaptionBoldFont;
            customExportBrowseBtn.Text = "选择…";
            customExportBrowseBtn.FitWidth(72, 12, 30);
            customExportBrowseBtn.Anchor = AnchorStyles.Right;
            customExportBrowseBtn.Margin = new Padding(0);
            customExportBrowseBtn.Click += delegate { BrowseCustomExportDir(); };
            exportPathGrid.Controls.Add(customExportBrowseBtn, 1, 0);

            exportRow.Controls.Add(exportPathGrid, 0, 1);
            basicGrid.Controls.Add(exportRow);

            directionHintLabel = new Label();
            directionHintLabel.Font = ThemeManager.CaptionFont;
            directionHintLabel.AutoSize = true;
            directionHintLabel.Dock = DockStyle.Top;
            directionHintLabel.Margin = ThemeManager.SPad(0, 4, 0, 4);
            basicGrid.Controls.Add(directionHintLabel);

            basicCard.Controls.Add(basicGrid);
            leftStack.Controls.Add(basicCard, 0, 0);

            // Card 2: Collapsible advanced options
            advancedCard = new CollapsibleSectionCard("进阶选项");
            advancedCard.Dock = DockStyle.Top;
            advancedCard.Margin = ThemeManager.SPad(0, 0, 0, 8);
            advancedCard.ExpandedChanged += delegate { UpdateAdvancedSummary(); };

            advGrid = new TableLayoutPanel();
            advGrid.Dock = DockStyle.Top;
            advGrid.AutoSize = true;
            advGrid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            advGrid.ColumnCount = 1;
            advGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            int advLabelW = ThemeManager.S(100);

            exportLayoutRow = MakeLabeledRow(ThemeManager.S(120));
            exportLayoutRow.Controls.Add(MakeRowLabel("分享包导出格式", false), 0, 0);
            ExportLayoutChoice.DropDownStyle = ComboBoxStyle.DropDownList;
            ExportLayoutChoice.Dock = DockStyle.Fill;
            ExportLayoutChoice.Items.AddRange(new object[] { "跟随源布局", "统一目录 · xaero", "经典双根 · XaeroWorldMap + XaeroWaypoints" });
            ExportLayoutChoice.SelectedIndex = 0;
            ExportLayoutChoice.SelectedIndexChanged += delegate { UpdateAdvancedSummary(); InvalidatePlan(); };
            exportLayoutRow.Controls.Add(ExportLayoutChoice, 1, 0);
            advGrid.Controls.Add(exportLayoutRow);

            // Template quick fill
            tplRow = MakeLabeledRow(advLabelW);
            tplLbl = MakeRowLabel("快捷填模板", false);
            tplRow.Controls.Add(tplLbl, 0, 0);

            templateCombo = new WideDropDownComboBox();
            templateCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            templateCombo.Dock = DockStyle.Fill;
            templateCombo.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            templateCombo.Margin = ThemeManager.SPad(0, 2, 0, 2);
            templateCombo.SelectedIndexChanged += OnTemplateSelected;
            tplRow.Controls.Add(templateCombo, 1, 0);
            advGrid.Controls.Add(tplRow);

            // World ID row
            worldIdRow = new TableLayoutPanel();
            worldIdRow.Dock = DockStyle.Top;
            worldIdRow.AutoSize = true;
            worldIdRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            worldIdRow.ColumnCount = 3;
            worldIdRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, advLabelW));
            worldIdRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ThemeManager.S(132)));
            worldIdRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            worldIdRow.RowCount = 1;
            worldIdRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            worldIdRow.Margin = ThemeManager.SPad(0, 0, 0, 6);

            worldIdLbl = MakeRowLabel("世界 ID", false);
            worldIdRow.Controls.Add(worldIdLbl, 0, 0);

            worldIdText = new ModernTextBox();
            worldIdText.Font = ThemeManager.MonoFont;
            worldIdText.Dock = DockStyle.Fill;
            worldIdText.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            worldIdText.Margin = ThemeManager.SPad(0, 1, 8, 1);
            worldIdText.TextChanged += delegate { UpdateAdvancedSummary(); InvalidatePlan(); };
            worldIdRow.Controls.Add(worldIdText, 1, 0);

            worldIdPill = new StatusPill();
            worldIdPill.Text = "未找到 xaeromap.txt";
            worldIdPill.Variant = PillVariant.Neutral;
            worldIdPill.FitToText(100, 10, 24);
            worldIdPill.Anchor = AnchorStyles.Left;
            worldIdPill.Margin = ThemeManager.SPad(0, 2, 0, 2);
            worldIdRow.Controls.Add(worldIdPill, 2, 0);
            advGrid.Controls.Add(worldIdRow);

            // Waypoints row
            wpRow = new FlowLayoutPanel();
            wpRow.Dock = DockStyle.Top;
            wpRow.AutoSize = true;
            wpRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            wpRow.FlowDirection = FlowDirection.TopDown;
            wpRow.WrapContents = false;
            wpRow.Margin = ThemeManager.SPad(0, 2, 0, 6);

            includeMinimapCheck = new ModernCheckBox();
            includeMinimapCheck.Text = "包含 minimap 路径点（不勾则只处理大地图）";
            includeMinimapCheck.Font = ThemeManager.BodyFont;
            includeMinimapCheck.AutoSize = true;
            includeMinimapCheck.Checked = true;
            includeMinimapCheck.Margin = ThemeManager.SPad(0, 0, 0, 4);
            includeMinimapCheck.CheckedChanged += delegate
            {
                filterDeathCheck.Enabled = includeMinimapCheck.Checked;
                UpdateAdvancedSummary();
                InvalidatePlan();
            };
            wpRow.Controls.Add(includeMinimapCheck);

            filterDeathCheck = new ModernCheckBox();
            filterDeathCheck.Text = "过滤自动死亡点（保留自己标的航点）";
            filterDeathCheck.Font = ThemeManager.BodyFont;
            filterDeathCheck.AutoSize = true;
            filterDeathCheck.Margin = ThemeManager.SPad(20, 0, 0, 0);
            filterDeathCheck.CheckedChanged += delegate { UpdateAdvancedSummary(); InvalidatePlan(); };
            wpRow.Controls.Add(filterDeathCheck);
            advGrid.Controls.Add(wpRow);

            // Offline MCA row (H2G only, 2-row AutoSize table)
            offlineRow = new TableLayoutPanel();
            offlineRow.Dock = DockStyle.Top;
            offlineRow.AutoSize = true;
            offlineRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            offlineRow.ColumnCount = 1;
            offlineRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            offlineRow.RowCount = 2;
            offlineRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            offlineRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            offlineRow.Margin = ThemeManager.SPad(0, 2, 0, 2);

            offlineMcaCheck = new ModernCheckBox();
            offlineMcaCheck.Text = "从存档离线补图（.mca）";
            offlineMcaCheck.Font = ThemeManager.BodyFont;
            offlineMcaCheck.AutoSize = true;
            offlineMcaCheck.Margin = ThemeManager.SPad(0, 0, 0, 4);
            offlineMcaCheck.CheckedChanged += delegate
            {
                if (offlineMcaCheck.Checked && string.IsNullOrWhiteSpace(worldSaveCombo.Text))
                {
                    AutoMatchWorldSaveDir();
                    AutoDetectWorldIdFromSave();
                }
                userSelectedOfflineDims = null;
                UpdateOfflineState();
                InvalidatePlan();
            };
            offlineRow.Controls.Add(offlineMcaCheck, 0, 0);

            TableLayoutPanel savePathGrid = new TableLayoutPanel();
            savePathGrid.Dock = DockStyle.Top;
            savePathGrid.AutoSize = true;
            savePathGrid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            savePathGrid.ColumnCount = 3;
            savePathGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            savePathGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            savePathGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            savePathGrid.RowCount = 1;
            savePathGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            savePathGrid.Margin = new Padding(0);

            worldSaveLbl = new Label();
            worldSaveLbl.Text = "本地存档";
            worldSaveLbl.Font = ThemeManager.CaptionFont;
            worldSaveLbl.AutoSize = true;
            worldSaveLbl.Anchor = AnchorStyles.Left;
            worldSaveLbl.Margin = ThemeManager.SPad(0, 0, 8, 0);
            savePathGrid.Controls.Add(worldSaveLbl, 0, 0);

            worldSaveCombo = new WideDropDownComboBox();
            worldSaveCombo.DropDownStyle = ComboBoxStyle.DropDown;
            worldSaveCombo.Dock = DockStyle.Fill;
            worldSaveCombo.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            worldSaveCombo.Margin = ThemeManager.SPad(0, 2, 8, 2);
            worldSaveCombo.SelectedIndexChanged += delegate
            {
                if (!suppressInvalidation)
                {
                    userSelectedOfflineDims = null;
                    if (h2gRadio.Checked) AutoDetectWorldIdFromSave();
                    InvalidatePlan();
                }
            };
            worldSaveCombo.TextChanged += delegate
            {
                if (!suppressInvalidation)
                {
                    userSelectedOfflineDims = null;
                    if (h2gRadio.Checked) AutoDetectWorldIdFromSave();
                    InvalidatePlan();
                }
            };
            savePathGrid.Controls.Add(worldSaveCombo, 1, 0);

            worldSaveBrowseBtn = new MaterialButton();
            worldSaveBrowseBtn.ButtonStyle = MaterialButtonStyle.Outlined;
            worldSaveBrowseBtn.Font = ThemeManager.CaptionBoldFont;
            worldSaveBrowseBtn.Text = "选择…";
            worldSaveBrowseBtn.FitWidth(72, 12, 30);
            worldSaveBrowseBtn.Anchor = AnchorStyles.Right;
            worldSaveBrowseBtn.Margin = new Padding(0);
            worldSaveBrowseBtn.Click += delegate { BrowseWorldSaveDir(); };
            savePathGrid.Controls.Add(worldSaveBrowseBtn, 2, 0);

            offlineRow.Controls.Add(savePathGrid, 0, 1);
            advGrid.Controls.Add(offlineRow);

            advancedCard.BodyPanel.Controls.Add(advGrid);
            leftStack.Controls.Add(advancedCard, 0, 1);

            splitContainer.Panel1.Controls.Add(leftScrollPanel);
            splitContainer.Panel1.Controls.Add(actionBar);

            // --- RIGHT PANE ---
            rightLayout = new TableLayoutPanel();
            rightLayout.Dock = DockStyle.Fill;
            rightLayout.Padding = ThemeManager.SPad(4, 0, 0, 0);
            rightLayout.ColumnCount = 1;
            rightLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            rightLayout.RowCount = 2;
            rightLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0F));
            rightLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // Offline dim checklist card
            offlineDimCard = new RoundedCardPanel();
            offlineDimCard.Dock = DockStyle.Fill;
            offlineDimCard.Padding = ThemeManager.SPad(12, 10, 12, 10);
            offlineDimCard.Margin = ThemeManager.SPad(0, 0, 0, 10);
            offlineDimCard.Visible = false;

            TableLayoutPanel offGrid = new TableLayoutPanel();
            offGrid.Dock = DockStyle.Fill;
            offGrid.ColumnCount = 1;
            offGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            offGrid.RowCount = 2;
            offGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            offGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            Panel offHead = new Panel();
            offHead.Dock = DockStyle.Top;
            offHead.Height = Math.Max(ThemeManager.S(32), ThemeManager.CardTitleFont.Height + ThemeManager.S(12));

            offlineDimTitle = new Label();
            offlineDimTitle.Text = "离线维度";
            offlineDimTitle.Font = ThemeManager.CardTitleFont;
            offlineDimTitle.Dock = DockStyle.Fill;
            offlineDimTitle.TextAlign = ContentAlignment.MiddleLeft;
            offlineDimTitle.AutoEllipsis = true;
            offHead.Controls.Add(offlineDimTitle);

            FlowLayoutPanel offRight = new FlowLayoutPanel();
            offRight.Dock = DockStyle.Right;
            offRight.AutoSize = true;
            offRight.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            offRight.WrapContents = false;

            offlineCountPill = new StatusPill();
            offlineCountPill.Text = "预检后显示";
            offlineCountPill.Variant = PillVariant.Neutral;
            offlineCountPill.FitToText(66, 8, 22);
            offlineCountPill.Margin = new Padding(0, Math.Max(0, (offHead.Height - offlineCountPill.Height) / 2), ThemeManager.S(4), 0);
            offRight.Controls.Add(offlineCountPill);

            offlineSelectAllBtn = new MaterialButton();
            offlineSelectAllBtn.ButtonStyle = MaterialButtonStyle.Text;
            offlineSelectAllBtn.Font = ThemeManager.CaptionBoldFont;
            offlineSelectAllBtn.Text = "全选";
            offlineSelectAllBtn.FitWidth(44, 8, 24);
            offlineSelectAllBtn.Margin = new Padding(0, Math.Max(0, (offHead.Height - offlineSelectAllBtn.Height) / 2), ThemeManager.S(2), 0);
            offlineSelectAllBtn.Click += delegate { SetAllOfflineDimsChecked(true); };
            offRight.Controls.Add(offlineSelectAllBtn);

            offlineInvertBtn = new MaterialButton();
            offlineInvertBtn.ButtonStyle = MaterialButtonStyle.Text;
            offlineInvertBtn.Font = ThemeManager.CaptionBoldFont;
            offlineInvertBtn.Text = "反选";
            offlineInvertBtn.FitWidth(44, 8, 24);
            offlineInvertBtn.Margin = new Padding(0, Math.Max(0, (offHead.Height - offlineInvertBtn.Height) / 2), 0, 0);
            offlineInvertBtn.Click += delegate { InvertOfflineDimsChecked(); };
            offRight.Controls.Add(offlineInvertBtn);

            offHead.Controls.Add(offRight);
            offlineDimTitle.BringToFront();
            offGrid.Controls.Add(offHead, 0, 0);

            offlineDimWrap = new RoundedCardPanel();
            offlineDimWrap.Dock = DockStyle.Fill;
            offlineDimWrap.Radius = 8;
            offlineDimWrap.Padding = ThemeManager.SPad(6, 4, 6, 4);
            offlineDimWrap.Margin = ThemeManager.SPad(0, 6, 0, 0);

            offlineDimList = new CheckedListBox();
            offlineDimList.Dock = DockStyle.Fill;
            offlineDimList.CheckOnClick = true;
            offlineDimList.IntegralHeight = false;
            offlineDimList.HorizontalScrollbar = true;
            offlineDimList.BorderStyle = BorderStyle.None;
            offlineDimList.Font = ThemeManager.MonoFont;
            offlineDimList.ItemCheck += OnOfflineDimItemCheck;
            offlineDimList.MouseMove += OnOfflineDimListMouseMove;
            offlineDimWrap.Controls.Add(offlineDimList);
            offGrid.Controls.Add(offlineDimWrap, 0, 1);

            offlineDimCard.Controls.Add(offGrid);
            rightLayout.Controls.Add(offlineDimCard, 0, 0);

            // Preview / log card
            previewCard = new RoundedCardPanel();
            previewCard.Dock = DockStyle.Fill;
            previewCard.Padding = ThemeManager.SPad(12, 10, 12, 10);
            previewCard.Margin = new Padding(0);

            TableLayoutPanel prevGrid = new TableLayoutPanel();
            prevGrid.Dock = DockStyle.Fill;
            prevGrid.ColumnCount = 1;
            prevGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            prevGrid.RowCount = 4;
            prevGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            prevGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            prevGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            prevGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, ThemeManager.S(16)));

            Panel prevHead = new Panel();
            prevHead.Dock = DockStyle.Top;
            prevHead.Height = Math.Max(ThemeManager.S(30), ThemeManager.BodyBoldFont.Height + ThemeManager.S(12));

            clearLogBtn = new MaterialButton();
            clearLogBtn.ButtonStyle = MaterialButtonStyle.Text;
            clearLogBtn.Font = ThemeManager.CaptionBoldFont;
            clearLogBtn.Text = "清空";
            clearLogBtn.FitWidth(48, 10, 24);
            clearLogBtn.Dock = DockStyle.Right;
            clearLogBtn.Click += delegate { previewBox.Clear(); };
            prevHead.Controls.Add(clearLogBtn);

            copyLogBtn = new MaterialButton();
            copyLogBtn.ButtonStyle = MaterialButtonStyle.Text;
            copyLogBtn.Font = ThemeManager.CaptionBoldFont;
            copyLogBtn.Text = "复制";
            copyLogBtn.FitWidth(48, 10, 24);
            copyLogBtn.Dock = DockStyle.Right;
            copyLogBtn.Click += delegate
            {
                if (!string.IsNullOrEmpty(previewBox.Text))
                {
                    Clipboard.SetText(previewBox.Text);
                    ShowToast("已复制检查结果", PillVariant.Success);
                }
            };
            prevHead.Controls.Add(copyLogBtn);

            statusLabel = new Label();
            statusLabel.Text = "预览";
            statusLabel.Font = ThemeManager.BodyBoldFont;
            statusLabel.Dock = DockStyle.Fill;
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            statusLabel.AutoEllipsis = true;
            prevHead.Controls.Add(statusLabel);
            statusLabel.BringToFront();
            prevGrid.Controls.Add(prevHead, 0, 0);

            summaryFlow = new FlowLayoutPanel();
            summaryFlow.Dock = DockStyle.Top;
            summaryFlow.AutoSize = true;
            summaryFlow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            summaryFlow.WrapContents = true;
            summaryFlow.Margin = ThemeManager.SPad(0, 6, 0, 2);
            summaryFlow.Visible = false;

            nativeCountPill = new StatusPill();
            nativeCountPill.Text = "原生 0";
            nativeCountPill.Variant = PillVariant.Success;
            nativeCountPill.FitToText(58, 10, 22);
            nativeCountPill.Margin = ThemeManager.SPad(0, 2, 6, 2);
            summaryFlow.Controls.Add(nativeCountPill);

            offlineGenPill = new StatusPill();
            offlineGenPill.Text = "补图 0";
            offlineGenPill.Variant = PillVariant.Info;
            offlineGenPill.FitToText(58, 10, 22);
            offlineGenPill.Margin = ThemeManager.SPad(0, 2, 6, 2);
            summaryFlow.Controls.Add(offlineGenPill);

            skipCountPill = new StatusPill();
            skipCountPill.Text = "跳过 0";
            skipCountPill.Variant = PillVariant.Warning;
            skipCountPill.FitToText(58, 10, 22);
            skipCountPill.Margin = ThemeManager.SPad(0, 2, 8, 2);
            summaryFlow.Controls.Add(skipCountPill);

            chooseOfflineBtn = new MaterialButton();
            chooseOfflineBtn.ButtonStyle = MaterialButtonStyle.Tonal;
            chooseOfflineBtn.Font = ThemeManager.CaptionBoldFont;
            chooseOfflineBtn.CornerRadius = 12;
            chooseOfflineBtn.Text = "选择补图维度";
            chooseOfflineBtn.FitWidth(96, 12, 24);
            chooseOfflineBtn.Margin = ThemeManager.SPad(0, 1, 0, 1);
            chooseOfflineBtn.Visible = false;
            chooseOfflineBtn.Click += delegate
            {
                if (!h2gRadio.Checked) return;
                advancedCard.Expanded = true;
                if (string.IsNullOrWhiteSpace(worldSaveCombo.Text))
                {
                    AutoMatchWorldSaveDir();
                    AutoDetectWorldIdFromSave();
                }
                offlineMcaCheck.Checked = true;
                RunPreflight();
            };
            summaryFlow.Controls.Add(chooseOfflineBtn);
            prevGrid.Controls.Add(summaryFlow, 0, 1);

            previewBox = new RichTextBox();
            previewBox.Dock = DockStyle.Fill;
            previewBox.ReadOnly = true;
            previewBox.BorderStyle = BorderStyle.None;
            previewBox.Font = ThemeManager.MonoFont;
            previewBox.Margin = ThemeManager.SPad(0, 6, 0, 6);
            prevGrid.Controls.Add(previewBox, 0, 2);

            progressBar = new SmoothProgressBar();
            progressBar.Dock = DockStyle.Fill;
            progressBar.Margin = ThemeManager.SPad(0, 4, 0, 2);
            progressBar.Visible = false;
            prevGrid.Controls.Add(progressBar, 0, 3);

            previewCard.Controls.Add(prevGrid);
            rightLayout.Controls.Add(previewCard, 0, 1);

            splitContainer.Panel2.Controls.Add(rightLayout);

            Resize += delegate { EnsureSplitDistanceBounds(); };

            UpdateDirectionFields();
            ApplyTheme(ThemeManager.Current);
        }

        private static TableLayoutPanel MakeLabeledRow(int labelColWidth)
        {
            TableLayoutPanel row = new TableLayoutPanel();
            row.Dock = DockStyle.Top;
            row.AutoSize = true;
            row.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            row.ColumnCount = 2;
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, labelColWidth));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            row.RowCount = 1;
            row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            row.Margin = ThemeManager.SPad(0, 0, 0, 6);
            return row;
        }

        private static Label MakeRowLabel(string text, bool bold)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Font = bold ? ThemeManager.BodyBoldFont : ThemeManager.BodyFont;
            lbl.AutoSize = true;
            lbl.Anchor = AnchorStyles.Left;
            lbl.Margin = ThemeManager.SPad(0, 2, 6, 2);
            return lbl;
        }

        private void EnsureSplitDistanceBounds()
        {
            int minLeft = ThemeManager.S(360);
            int minRight = ThemeManager.S(240);
            if (splitContainer.Width < minLeft + minRight + splitContainer.SplitterWidth) return;
            int maxLeft = Math.Max(minLeft, splitContainer.Width - splitContainer.SplitterWidth - minRight);
            int target = splitContainer.SplitterDistance;
            if (target < minLeft) target = minLeft;
            if (target > maxLeft) target = maxLeft;
            if (target != splitContainer.SplitterDistance)
            {
                try { splitContainer.SplitterDistance = target; } catch (InvalidOperationException) { }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (cts != null) { cts.Dispose(); cts = null; }
                if (worker != null) worker.Dispose();
                if (tip != null) tip.Dispose();
            }
            base.Dispose(disposing);
        }

        public void LoadWorkspace(WorkspaceContext ctx, List<string> worldPaths, string[] xaeroSaves, List<MultiplayerTemplate> templates)
        {
            bool changed=workspace!=ctx;
            workspace = ctx ?? new WorkspaceContext();
            localWorlds = worldPaths;
            basicCardTitle.Text = "基本设置 · " + workspace.LayoutLabel;
            bool mixed = workspace.Layout != null && workspace.Layout.Kind == XaeroLayoutKind.MixedConflict;
            layoutRow.Visible = mixed;
            currentTemplates = templates ?? new List<MultiplayerTemplate>();

            suppressInvalidation = true;
            if (changed || (mixed && (xaeroSaves == null || xaeroSaves.Length == 0))) LayoutChoice.SelectedIndex = 0;
            if(changed)
            {
                customExportText.Clear();
                ExportLayoutChoice.SelectedIndex = 0;
                serverText.Clear();
                copyOutputRadio.Checked=true;
                targetCombo.Text="";
                latestBackupPath=null;
                openBackupBtn.Enabled=false;
                offlineMcaCheck.Checked=false;
                includeMinimapCheck.Checked=true;
                filterDeathCheck.Checked=sharing;
                previewBox.Clear();
            }
            ClearLinks();
            string prevXaeroSave = changed ? "" : saveCombo.Text;
            saveCombo.Items.Clear();
            if (xaeroSaves != null && xaeroSaves.Length > 0)
            {
                saveCombo.Items.AddRange(xaeroSaves);
                if (!string.IsNullOrEmpty(prevXaeroSave) && saveCombo.Items.Contains(prevXaeroSave))
                {
                    saveCombo.SelectedItem = prevXaeroSave;
                }
                else
                {
                    saveCombo.SelectedIndex = 0;
                }
            }
            saveCombo.UpdateDropDownWidth();

            templateCombo.Items.Clear();
            templateCombo.Items.Add("（可选：从 servers.dat 或已有联机目录一键填入）");
            foreach (MultiplayerTemplate tpl in currentTemplates)
            {
                templateCombo.Items.Add(tpl);
            }
            templateCombo.SelectedIndex = 0;
            templateCombo.UpdateDropDownWidth();

            string prevTarget = targetCombo.Text;
            string prevWorldSave = "";
            targetCombo.Items.Clear();
            worldSaveCombo.Items.Clear();
            if (worldPaths != null)
            {
                foreach (string wp in worldPaths)
                {
                    targetCombo.Items.Add(Path.GetFileName(wp));
                    worldSaveCombo.Items.Add(wp);
                }
            }
            if (!string.IsNullOrEmpty(prevTarget)) targetCombo.Text = prevTarget;
            else targetCombo.Text="";
            targetCombo.UpdateDropDownWidth();

            if (!string.IsNullOrEmpty(prevWorldSave) && Directory.Exists(prevWorldSave))
            {
                worldSaveCombo.Text = prevWorldSave;
            }
            worldSaveCombo.UpdateDropDownWidth();

            if(h2gRadio.Checked) AutoMatchWorldSaveDir();
            if (h2gRadio.Checked)
            {
                bool foundId = AutoDetectWorldIdFromSave();
                if (!foundId && workspace.HasXaero)
                {
                    advancedCard.Expanded = true;
                }
            }
            suppressInvalidation = false;

            startBtn.Enabled = false;
            checkBtn.Enabled = workspace.HasXaero && (!mixed || SelectedLayout.HasValue);
            if (mixed && !SelectedLayout.HasValue)
            {
                previewBox.Clear();
                statusLabel.Text = "请先选择布局";
                AppendLog("两套地图均有数据，请先选择读写布局。", ThemeManager.Current.Warning, true);
            }
            if (!string.IsNullOrEmpty(workspace.XaeroNotice))
                AppendLog(workspace.XaeroNotice, ThemeManager.Current.Warning, true);
            UpdateAdvancedSummary();
            if (!workspace.HasXaero)
            {
                statusLabel.Text = "未找到可用地图";
                statusLabel.ForeColor = ThemeManager.Current.Warning;
            }
        }

        public void ApplyPreset(ConversionDirection dir, ConversionOutputMode mode, bool customExport)
        {
            suppressInvalidation = true;
            sharing=customExport;
            ClearLinks();
            if (dir == ConversionDirection.HostToGuest) h2gRadio.Checked = true;
            else if (dir == ConversionDirection.GuestToHost) g2hRadio.Checked = true;
            else g2gRadio.Checked = true;

            copyOutputRadio.Checked = (mode == ConversionOutputMode.CopyPreserveSource);
            suppressInvalidation = false;

            dirRow.Visible=!sharing;
            outputRow.Visible=!sharing;
            filterDeathCheck.Checked=sharing;
            startBtn.Text=sharing?"导出地图":"开始迁移";
            openBackupBtn.Text=sharing?"打开导出目录":"打开备份";
            openBackupBtn.FitWidth(104,14,36);
            if(sharing) advancedCard.Expanded=true;
            if(h2gRadio.Checked) AutoMatchWorldSaveDir();
            UpdateDirectionFields();
            InvalidatePlan();
            if (customExport)
            {
                directionHintLabel.Text="会保留原图。航点含坐标，可在进阶选项关闭。";
            }
            else if (dir == ConversionDirection.GuestToGuest)
            {
                ShowToast("已预设为「从机换服迁移」，只需填新服务器地址", PillVariant.Info);
            }
            else if (dir == ConversionDirection.GuestToHost)
            {
                ShowToast("已预设为「从机 → 主机」，选好旧联机存档和目标世界名即可", PillVariant.Info);
            }
        }

        private void ClearLinks()
        {
            bool prev=suppressInvalidation;
            suppressInvalidation=true;
            preview=null;
            ShowMultiworldChoices(null, null);
            worldSaveCombo.SelectedIndex=-1;
            worldSaveCombo.Text="";
            worldIdText.Clear();
            replaceExistingCheck.Checked=false;
            lastAutoDetectedWorldId=null;
            userSelectedOfflineDims=null;
            offlineDimList.Items.Clear();
            offlineCountPill.Text="预检后显示";
            if(templateCombo.Items.Count>0) templateCombo.SelectedIndex=0;
            suppressInvalidation=prev;
        }

        private void DirectionChanged()
        {
            if(suppressInvalidation) return;
            ClearLinks();
            if(h2gRadio.Checked) AutoMatchWorldSaveDir();
            UpdateDirectionFields();
            InvalidatePlan();
        }

        internal void MatchWorld(string path,bool receive)
        {
            if(receive) targetCombo.Text=Path.GetFileName(path);
            else
            {
                int i=saveCombo.Items.IndexOf(Path.GetFileName(path));
                if (i < 0) i = saveCombo.Items.IndexOf(XaeroNameCodec.EncodeWorldFolderName(Path.GetFileName(path)));
                saveCombo.SelectedIndex=i;
                if(i<0) ShowToast("找不到同名地图，请核对源地图",PillVariant.Warning);
            }
        }

        internal void SetDirectionForTest(ConversionDirection dir)
        {
            if (dir == ConversionDirection.HostToGuest) h2gRadio.Checked = true;
            else if (dir == ConversionDirection.GuestToHost) g2hRadio.Checked = true;
            else g2gRadio.Checked = true;
        }

        internal void SetAdvancedExpanded(bool expanded)
        {
            advancedCard.Expanded = expanded;
        }

        internal void SetOfflineMcaForTest(bool enabled)
        {
            offlineMcaCheck.Checked = enabled;
        }

        internal void RunPreflightSyncForTest()
        {
            RunPreflight(true);
        }

        private void UpdateDirectionFields()
        {
            bool h2g = h2gRadio.Checked;
            bool g2g = g2gRadio.Checked;
            bool g2h = g2hRadio.Checked;

            serverRow.Visible = h2g || g2g;
            targetRow.Visible = g2h;
            tplRow.Visible = h2g || g2g;
            worldIdRow.Visible = h2g || g2g;
            offlineRow.Visible = h2g;

            if (h2g)
            {
                serverLbl.Text = "服务器地址";
                worldIdLbl.Text = "世界 ID";
                directionHintLabel.Text = "说明：支持 IP:端口 或 IPv6，自动清格式；默认保留原单人存档。";
                if (string.IsNullOrWhiteSpace(worldIdText.Text))
                {
                    AutoDetectWorldIdFromSave();
                }
            }
            else if (g2g)
            {
                serverLbl.Text = "新服地址";
                worldIdLbl.Text = "目标世界 ID";
                SetWorldIdPill("留空沿用原 ID", PillVariant.Success);
                directionHintLabel.Text = "说明：换房主或换穿透节点时，进阶里的世界 ID 留空就行，地图和航点都会留着。";
                if (!string.IsNullOrEmpty(lastAutoDetectedWorldId) &&
                    string.Equals(worldIdText.Text.Trim(), lastAutoDetectedWorldId, StringComparison.Ordinal))
                {
                    bool prev = suppressInvalidation;
                    suppressInvalidation = true;
                    worldIdText.Text = string.Empty;
                    suppressInvalidation = prev;
                }
            }
            else
            {
                directionHintLabel.Text = "说明：会自动清理多余的联机配置和无关航点；复制模式下源联机地图不会动。";
            }

            UpdateOfflineState();
            UpdateOutputModeState();
            UpdateAdvancedSummary();
        }

        private void UpdateOfflineState()
        {
            bool enabled = h2gRadio.Checked && offlineMcaCheck.Checked;
            worldSaveLbl.ForeColor = enabled ? ThemeManager.Current.TextSecondary : ThemeManager.Current.DisabledText;
            worldSaveCombo.Enabled = enabled;
            worldSaveBrowseBtn.Enabled = enabled;
            if (!enabled)
            {
                try { worldSaveCombo.SelectionLength = 0; worldSaveCombo.SelectionStart = 0; } catch { }
            }

            offlineDimCard.Visible = enabled;
            rightLayout.RowStyles[0].Height = enabled ? ThemeManager.S(220) : 0F;
        }

        private void UpdateOutputModeState()
        {
            bool isCopy = copyOutputRadio.Checked;
            exportRow.Visible=sharing;
            exportLayoutRow.Visible = sharing && h2gRadio.Checked && isCopy;
            if(sharing) directionHintLabel.Text="将保留原图。分享航点会包含坐标，可在进阶选项关闭。";
            else if(!isCopy) directionHintLabel.Text="原地移动会移走源地图，备份只覆盖本次改动。";
            else directionHintLabel.Text=g2gRadio.Checked?"同一世界换地址时，目标世界 ID 留空。":"保留源图，另建目标目录，需要额外磁盘空间。";
            customExportText.Enabled = sharing;
            customExportBrowseBtn.Enabled = sharing;
        }

        private void UpdateAdvancedSummary()
        {
            List<string> parts = new List<string>();
            if (h2gRadio.Checked || g2gRadio.Checked)
            {
                string wid = worldIdText.Text.Trim();
                if (!string.IsNullOrEmpty(wid)) parts.Add("ID: " + wid);
                else if (g2gRadio.Checked) parts.Add("沿用原 ID");
                else parts.Add("缺世界 ID");
            }
            if (sharing) parts.Add(ExportLayoutChoice.Text.Split('·')[0].Trim());
            if (!includeMinimapCheck.Checked) parts.Add("不含航点");
            else if (filterDeathCheck.Checked) parts.Add("过滤死亡点");
            else parts.Add("含航点");
            if (h2gRadio.Checked && offlineMcaCheck.Checked) parts.Add("离线 .mca");

            PillVariant pv = (h2gRadio.Checked && string.IsNullOrWhiteSpace(worldIdText.Text))
                ? PillVariant.Warning
                : PillVariant.Neutral;
            advancedCard.SetSummary(string.Join(" · ", parts.ToArray()), pv);
        }

        private void SetWorldIdPill(string text, PillVariant variant)
        {
            worldIdPill.Text = text;
            worldIdPill.Variant = variant;
            worldIdPill.FitToText(84, 10, 24);
        }

        private bool AutoDetectWorldIdFromSave()
        {
            if (g2gRadio.Checked) return true;
            string saveDir = worldSaveCombo.Text.Trim();
            if (string.IsNullOrEmpty(saveDir) && workspace != null && !string.IsNullOrEmpty(workspace.SavesRoot))
            {
                string saveName = saveCombo.Text.Trim();
                if (!string.IsNullOrEmpty(saveName))
                {
                    saveDir = XaeroNameCodec.FindSave(workspace.SavesRoot, saveName);
                }
            }

            string detectedId;
            bool found = XaeroTemplateScanner.TryReadWorldIdFromSave(saveDir, out detectedId);
            bool prev = suppressInvalidation;
            suppressInvalidation = true;
            if (found)
            {
                lastAutoDetectedWorldId = detectedId;
                worldIdText.Text = detectedId;
                SetWorldIdPill("✓ 已读到 xaeromap.txt", PillVariant.Success);
            }
            else
            {
                if (!string.IsNullOrEmpty(lastAutoDetectedWorldId) &&
                    string.Equals(worldIdText.Text.Trim(), lastAutoDetectedWorldId, StringComparison.Ordinal))
                {
                    worldIdText.Text = string.Empty;
                }
                lastAutoDetectedWorldId = null;
                SetWorldIdPill("未找到，请手填或选模板", PillVariant.Warning);
            }
            suppressInvalidation = prev;
            UpdateAdvancedSummary();
            return found;
        }

        private void AutoMatchWorldSaveDir()
        {
            if (workspace == null) return;
            string saveName = saveCombo.Text.Trim();
            if (string.IsNullOrEmpty(saveName)) return;

            string candidate = null;
            if (!string.IsNullOrEmpty(workspace.SavesRoot))
            {
                string p = XaeroNameCodec.FindSave(workspace.SavesRoot, saveName);
                if (Directory.Exists(p)) candidate = p;
            }
            else if (!string.IsNullOrEmpty(workspace.StandaloneSavePath) &&
                     string.Equals(Path.GetFileName(workspace.StandaloneSavePath), saveName, StringComparison.OrdinalIgnoreCase))
            {
                candidate = workspace.StandaloneSavePath;
            }
            if (candidate != null)
            {
                bool prev = suppressInvalidation;
                suppressInvalidation = true;
                worldSaveCombo.Text = candidate;
                suppressInvalidation = prev;
            }
        }

        private void BrowseWorldSaveDir()
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择对应的本地世界存档目录（含 level.dat / xaeromap.txt / region）";
                if (!string.IsNullOrEmpty(worldSaveCombo.Text) && Directory.Exists(worldSaveCombo.Text))
                    dlg.SelectedPath = worldSaveCombo.Text;
                else if (workspace != null && !string.IsNullOrEmpty(workspace.SavesRoot) && Directory.Exists(workspace.SavesRoot))
                    dlg.SelectedPath = workspace.SavesRoot;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    worldSaveCombo.Text = dlg.SelectedPath;
                }
            }
        }

        private void BrowseCustomExportDir()
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "请选择空文件夹，工具将按所选导出格式生成地图和使用说明";
                if (!string.IsNullOrEmpty(customExportText.Text) && Directory.Exists(customExportText.Text))
                    dlg.SelectedPath = customExportText.Text;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    customExportText.Text = dlg.SelectedPath;
                }
            }
        }

        private void OnTemplateSelected(object sender, EventArgs e)
        {
            if (suppressInvalidation) return;
            MultiplayerTemplate tpl = templateCombo.SelectedItem as MultiplayerTemplate;
            if (tpl == null) return;

            suppressInvalidation = true;
            replaceExistingCheck.Checked=false;
            userSelectedOfflineDims=null;
            worldIdText.Clear();
            if(h2gRadio.Checked) AutoDetectWorldIdFromSave();
            serverText.Text = tpl.ServerSuffix ?? string.Empty;
            if (!string.IsNullOrEmpty(tpl.DetectedWorldId))
            {
                worldIdText.Text = tpl.DetectedWorldId;
                SetWorldIdPill("来自所选模板", PillVariant.Info);
            }

            suppressInvalidation = false;
            UpdateAdvancedSummary();
            InvalidatePlan();
        }

        private void InvalidatePlan()
        {
            if (suppressInvalidation) return;
            if (MapChanged != null) MapChanged();
            startBtn.Enabled = false;
            preview=null;
            summaryFlow.Visible = false;
            chooseOfflineBtn.Visible = false;
            if (checkBtn.Enabled)
            {
                statusLabel.Text = "请重新预览";
                statusLabel.ForeColor = ThemeManager.Current.Warning;
            }
        }

        private ConversionDirection CurrentDirection()
        {
            if (g2gRadio.Checked) return ConversionDirection.GuestToGuest;
            if (g2hRadio.Checked) return ConversionDirection.GuestToHost;
            return ConversionDirection.HostToGuest;
        }

        private static string FormatDirectionLabel(ConversionDirection dir)
        {
            if (dir == ConversionDirection.GuestToGuest) return "从机换服迁移";
            if (dir == ConversionDirection.GuestToHost) return "从机 → 主机";
            return "主机 → 从机";
        }

        private sealed class OfflineDimCheckItem
        {
            public string DimensionName;
            public int McaCount;

            public override string ToString()
            {
                return DimensionName + " (" + McaCount + " 个 .mca)";
            }
        }

        private void SyncOfflineDimChecklist(ValidationResult v)
        {
            if (!h2gRadio.Checked || !offlineMcaCheck.Checked) return;
            suppressOfflineDimRefresh = true;
            offlineDimList.BeginUpdate();
            offlineDimList.Items.Clear();
            HashSet<string> active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (OfflineDimensionPlan p in v.OfflineGeneratableDimensions) active.Add(p.DimensionName);
            foreach (OfflineDimensionPlan p in v.AllDiscoverableOfflineDimensions)
            {
                OfflineDimCheckItem item = new OfflineDimCheckItem();
                item.DimensionName = p.DimensionName;
                item.McaCount = p.RegionFiles.Count;
                offlineDimList.Items.Add(item, active.Contains(p.DimensionName));
            }
            offlineDimList.EndUpdate();
            offlineCountPill.Text = v.AllDiscoverableOfflineDimensions.Count > 0
                ? (v.OfflineGeneratableDimensions.Count + "/" + v.AllDiscoverableOfflineDimensions.Count + " 维度")
                : "无缺失";
            offlineCountPill.Variant = v.OfflineGeneratableDimensions.Count > 0 ? PillVariant.Info : PillVariant.Neutral;
            offlineCountPill.FitToText(62, 8, 22);
            suppressOfflineDimRefresh = false;
        }

        private void OnOfflineDimItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (suppressOfflineDimRefresh) return;
            BeginInvoke(new MethodInvoker(delegate
            {
                HashSet<string> selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < offlineDimList.Items.Count; i++)
                {
                    if (offlineDimList.GetItemChecked(i))
                    {
                        OfflineDimCheckItem item = offlineDimList.Items[i] as OfflineDimCheckItem;
                        if (item != null) selected.Add(item.DimensionName);
                    }
                }
                userSelectedOfflineDims = selected;
                RunPreflight();
            }));
        }

        private void OnOfflineDimListMouseMove(object sender, MouseEventArgs e)
        {
            int idx = offlineDimList.IndexFromPoint(e.Location);
            if (idx != hoveredDimIdx)
            {
                hoveredDimIdx = idx;
                if (idx >= 0 && idx < offlineDimList.Items.Count)
                {
                    tip.SetToolTip(offlineDimList, offlineDimList.Items[idx].ToString());
                }
                else
                {
                    tip.SetToolTip(offlineDimList, string.Empty);
                }
            }
        }

        private void SetAllOfflineDimsChecked(bool isChecked)
        {
            if (offlineDimList.Items.Count == 0) return;
            suppressOfflineDimRefresh = true;
            HashSet<string> selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < offlineDimList.Items.Count; i++)
            {
                offlineDimList.SetItemChecked(i, isChecked);
                if (isChecked)
                {
                    OfflineDimCheckItem item = offlineDimList.Items[i] as OfflineDimCheckItem;
                    if (item != null) selected.Add(item.DimensionName);
                }
            }
            suppressOfflineDimRefresh = false;
            userSelectedOfflineDims = selected;
            RunPreflight();
        }

        private void InvertOfflineDimsChecked()
        {
            if (offlineDimList.Items.Count == 0) return;
            suppressOfflineDimRefresh = true;
            HashSet<string> selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < offlineDimList.Items.Count; i++)
            {
                bool next = !offlineDimList.GetItemChecked(i);
                offlineDimList.SetItemChecked(i, next);
                if (next)
                {
                    OfflineDimCheckItem item = offlineDimList.Items[i] as OfflineDimCheckItem;
                    if (item != null) selected.Add(item.DimensionName);
                }
            }
            suppressOfflineDimRefresh = false;
            userSelectedOfflineDims = selected;
            RunPreflight();
        }

        private void ShowMultiworldChoices(ValidationResult v, ConversionOptions options)
        {
            MwChoices.Clear();
            while (mwRows.Controls.Count > 0) mwRows.Controls[0].Dispose();
            mwRows.Visible = v != null && v.Choices.Count > 0;
            if (v == null) return;
            foreach (var pair in v.Choices)
            {
                var row = MakeLabeledRow(ThemeManager.S(96));
                var label = MakeRowLabel(pair.Key, true);
                label.MaximumSize = new Size(ThemeManager.S(90), 0);
                row.Controls.Add(label, 0, 0);
                var combo = new WideDropDownComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
                combo.Items.Add("请选择此维度的源地图");
                foreach (string id in pair.Value) combo.Items.Add("mw$" + id);
                string selected;
                combo.SelectedIndex = options.SelectedMultiworlds.TryGetValue(pair.Key, out selected)
                    ? Math.Max(0, combo.Items.IndexOf("mw$" + selected)) : 0;
                combo.SelectedIndexChanged += delegate { InvalidatePlan(); };
                MwChoices.Add(pair.Key, combo);
                row.Controls.Add(combo, 1, 0);
                mwRows.Controls.Add(row);
                combo.UpdateDropDownWidth();
                combo.ApplyTheme(ThemeManager.Current);
            }
            ApplySurfaceRecursive(mwRows, basicCard.BackColor, ThemeManager.Current);
        }

        private ConversionOptions BuildOptions()
        {
            ConversionOptions options = new ConversionOptions();
            options.XaeroRoot = workspace != null ? workspace.XaeroRoot : string.Empty;
            options.TargetLayout = SelectedLayout;
            foreach (var pair in MwChoices)
                if (pair.Value.SelectedIndex > 0) options.SelectedMultiworlds[pair.Key] = pair.Value.Text.Substring(3);
            options.SaveName = saveCombo.Text.Trim();
            options.Direction = CurrentDirection();
            options.WorldId = worldIdText.Text.Trim();
            options.ServerAddress = serverText.Text.Trim();
            options.TargetWorldName = targetCombo.Text.Trim();
            options.ReplaceExistingTarget = replaceExistingCheck.Checked;
            options.EnableOfflineMcaGeneration = h2gRadio.Checked && offlineMcaCheck.Checked;
            options.WorldSaveDir = worldSaveCombo.Text.Trim();
            options.OutputMode = copyOutputRadio.Checked
                ? ConversionOutputMode.CopyPreserveSource
                : ConversionOutputMode.InPlaceMove;
            options.CustomExportXaeroRoot = sharing
                ? customExportText.Text.Trim()
                : null;
            if (sharing && h2gRadio.Checked && copyOutputRadio.Checked)
            {
                if (ExportLayoutChoice.SelectedIndex == 1) options.ExportLayoutOverride = XaeroLayoutKind.UnifiedModern;
                if (ExportLayoutChoice.SelectedIndex == 2) options.ExportLayoutOverride = XaeroLayoutKind.LegacySplit;
            }
            options.IncludeMinimapWaypoints = includeMinimapCheck.Checked;
            options.FilterDeathWaypoints = includeMinimapCheck.Checked && filterDeathCheck.Checked;
            options.SelectedOfflineDimensions = userSelectedOfflineDims != null
                ? new HashSet<string>(userSelectedOfflineDims, StringComparer.OrdinalIgnoreCase)
                : null;
            return options;
        }

        private async void RunPreflight(bool sync=false)
        {
            if(checking || worker.IsBusy) return;
            ConversionOptions options = BuildOptions();
            checking=true;
            cts=new CancellationTokenSource();
            options.ScanToken=cts.Token;
            SetBusy(true);
            statusLabel.Text="正在检查地图…";
            progressBar.Indeterminate=true;
            ValidationResult v;
            try
            {
                v=sync ? xaeroService.Validate(options) : await System.Threading.Tasks.Task.Run(()=>xaeroService.Validate(options));
                if(IsDisposed) return;
                if(cts!=null && cts.IsCancellationRequested) { statusLabel.Text="已取消预览"; return; }
            }
            finally
            {
                checking=false;
                if(cts!=null) { cts.Dispose(); cts=null; }
                if(!IsDisposed) SetBusy(false);
            }
            if(IsDisposed) return;
            ShowMultiworldChoices(v, options);
            preview=v;
            SyncOfflineDimChecklist(v);

            ThemePalette p = ThemeManager.Current;
            previewBox.Clear();
            AppendLog("预检查结果", p.Primary, true);
            AppendLog("源存档：" + options.SaveName, p.TextPrimary, false);
            AppendLog("方向：" + FormatDirectionLabel(options.Direction), p.TextPrimary, false);
            if (!string.IsNullOrEmpty(v.DetectedWorldId))
                AppendLog("检测到世界 ID：" + v.DetectedWorldId, p.TextPrimary, false);
            if (!string.IsNullOrEmpty(v.ExportPackageRoot))
                AppendLog("导出分享包：" + v.ExportPackageRoot + "（" + v.OutputLayout.Label + "，含使用说明）", p.Primary, false);
            if (!string.IsNullOrEmpty(v.ResolvedWorldSaveDir))
                AppendLog("匹配存档：" + v.ResolvedWorldSaveDir, p.TextSecondary, false);
            foreach (string detail in v.Details)
                AppendLog("• " + detail, p.TextSecondary, false);

            if (options.Direction == ConversionDirection.HostToGuest)
            {
                nativeCountPill.Text = "原生 " + v.ConvertedDimensions.Count;
                nativeCountPill.FitToText(58, 10, 22);
                offlineGenPill.Text = "补图 " + v.OfflineGeneratableDimensions.Count;
                offlineGenPill.FitToText(58, 10, 22);
                skipCountPill.Text = "跳过 " + v.IncompleteDimensions.Count;
                skipCountPill.Variant = v.IncompleteDimensions.Count > 0 ? PillVariant.Warning : PillVariant.Neutral;
                skipCountPill.FitToText(58, 10, 22);
                chooseOfflineBtn.Visible = !offlineMcaCheck.Checked && v.IncompleteDimensions.Count > 0;
                summaryFlow.Visible = true;
                AppendLog(string.Format("原生 {0}   ·   补图 {1}   ·   跳过 {2}",v.ConvertedDimensions.Count,v.OfflineGeneratableDimensions.Count,v.IncompleteDimensions.Count),p.Primary,true);
                AppendLog(string.Empty, p.TextPrimary, false);
                AppendLog("维度明细：", p.Primary, true);
                AppendLog("  原生已转换 (" + v.ConvertedDimensions.Count + ")：" +
                    (v.ConvertedDimensions.Count > 0 ? string.Join(", ", v.ConvertedDimensions.ToArray()) : "(无)"),
                    p.Success, false);
                if (v.OfflineGeneratableDimensions.Count > 0)
                {
                    AppendLog("  离线 .mca 生成 (" + v.OfflineGeneratableDimensions.Count + " 个，共 " +
                        v.TotalOfflineMcaFiles + " 个区域)：", p.Primary, false);
                    foreach (OfflineDimensionPlan plan in v.OfflineGeneratableDimensions)
                    {
                        string ceilInfo = plan.HasCeiling ? ("，切顶:" + plan.CeilingReason) : string.Empty;
                        AppendLog("    - " + plan.DimensionName + "（" + plan.RegionFiles.Count + " 个 .mca" + ceilInfo + "）",
                            p.Primary, false);
                    }
                }
                if (v.IncompleteDimensions.Count > 0)
                {
                    AppendLog("  跳过缺失的大地图 (" + v.IncompleteDimensions.Count + ")：" +
                        string.Join(", ", v.IncompleteDimensions.ToArray()),
                        p.Warning, false);
                }
            }
            else
            {
                summaryFlow.Visible = false;
                chooseOfflineBtn.Visible = false;
            }
            AppendLog(string.Empty, p.TextPrimary, false);

            if (!v.HasErrors)
                AppendLog("✓ 检查通过，可以开始转换", p.Success, true);
            foreach (string err in v.Errors)
                AppendLog("✗ " + err, p.Danger, false);
            foreach (string warn in v.Warnings)
            {
                bool isLarge = warn.Contains("大体积离线生成预警");
                AppendLog((isLarge ? string.Empty : "! ") + warn, isLarge ? p.Danger : p.Warning, isLarge);
            }

            previewBox.SelectionStart=0;
            previewBox.ScrollToCaret();
            startBtn.Enabled = !v.HasErrors;
            if (v.HasErrors)
            {
                statusLabel.Text = "请检查";
                statusLabel.ForeColor = p.Danger;
            }
            else if (v.IncompleteDimensions.Count > 0)
            {
                statusLabel.Text = "预览通过";
                statusLabel.ForeColor = p.Warning;
            }
            else if (v.OfflineGeneratableDimensions.Count > 0)
            {
                statusLabel.Text = "预览通过";
                statusLabel.ForeColor = p.Success;
            }
            else
            {
                statusLabel.Text = "✓ 可执行";
                statusLabel.ForeColor = p.Success;
            }
        }

        private void StartConversion()
        {
            if (WorkspaceLocator.IsMinecraftJavaRunning())
            {
                DialogResult javaWarn = MessageBox.Show(
                    "检测到 Minecraft (javaw.exe) 正在运行。\n建议关掉游戏再转地图。\n\n确定仍要继续吗？",
                    "请先关掉 MC",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (javaWarn != DialogResult.Yes) return;
            }

            ConversionOptions options = BuildOptions();
            ValidationResult v=preview;
            if(v!=null) options.PreviewFingerprint=v.Fingerprint;
            if (v==null || v.HasErrors)
            {
                RunPreflight();
                return;
            }

            bool partial = v.IncompleteDimensions.Count > 0;
            StringBuilder msg = new StringBuilder();
            msg.AppendLine("源地图："+options.SaveName);
            msg.AppendLine("目标："+Path.Combine(v.OutputLayout.WorldMapRoot,v.TargetSaveName));
            msg.AppendLine("布局：" + v.OutputLayout.Label);
            msg.AppendLine("世界 ID："+v.EffectiveWorldId);
            foreach (var pair in v.Multiworlds)
                if (v.Choices.ContainsKey(pair.Key) || v.DetectedWorldId != pair.Value)
                    msg.AppendLine(pair.Key + " 选用 mw$" + pair.Value);
            if(!string.IsNullOrEmpty(options.WorldSaveDir)) msg.AppendLine("读取存档："+options.WorldSaveDir);
            if(sharing) msg.AppendLine(options.IncludeMinimapWaypoints?"分享包含自定义航点及坐标。":"不含航点。");
            if(!copyOutputRadio.Checked) msg.AppendLine("原地操作会移走源地图。");
            if(v.OfflineGeneratableDimensions.Count>0 && sharing) msg.AppendLine("离线补图可能包含队友未探索的区域。");
            if (v.OfflineGeneratableDimensions.Count > 0)
            {
                msg.AppendLine("会从 .mca 离线生成以下维度（共 " + v.TotalOfflineMcaFiles + " 个区域）：");
                msg.AppendLine(copyOutputRadio.Checked ? "无法生成有效区域的维度将跳过，源图保留。" : "无法生成有效区域的维度将移入备份，跳过该大地图。");
                foreach (OfflineDimensionPlan pl in v.OfflineGeneratableDimensions)
                    msg.AppendLine("• " + pl.DimensionName + "（" + pl.RegionFiles.Count + " 个 .mca）");
                msg.AppendLine();
            }
            if (partial)
            {
                msg.AppendLine("以下维度没有大地图数据，将跳过大地图，航点按所选设置处理：");
                foreach (string d in v.IncompleteDimensions) msg.AppendLine("• " + d);
                msg.AppendLine();
            }
            else if (v.OfflineGeneratableDimensions.Count == 0)
            {
                msg.AppendLine("请核对以上路径及输出内容。");
            }
            if (v.TargetAlreadyExists && options.ReplaceExistingTarget)
            {
                msg.AppendLine("注意：原来的目标目录会先移进备份再替换。");
            }
            msg.Append("确定开始吗？");

            if (!HostReviewDialog.Confirm(
                this,
                partial ? "确认跳过缺失大地图维度" : (sharing ? "确认导出分享包" : "确认开始迁移"),
                msg.ToString(),
                sharing ? "确认导出" : "确认开始")) return;

            options.AllowIncompleteDimensions = partial;
            if (cts != null) cts.Dispose();
            cts = new CancellationTokenSource();

            progressBar.ResetImmediate();
            progressBar.Indeterminate = (v.TotalOfflineMcaFiles <= 0);
            progressBar.Minimum = 0;
            progressBar.Maximum = v.TotalOfflineMcaFiles > 0 ? v.TotalOfflineMcaFiles : 100;
            progressBar.Value = 0;

            SetBusy(true);
            previewBox.Clear();
            AppendLog("开始执行转换…", ThemeManager.Current.Primary, true);
            worker.RunWorkerAsync(options);
        }

        private void CancelConversion()
        {
            if (cts != null && !cts.IsCancellationRequested)
            {
                cancelBtn.Enabled = false;
                statusLabel.Text = "正在取消并恢复现场…";
                statusLabel.ForeColor = ThemeManager.Current.Warning;
                cts.Cancel();
            }
        }

        private void OnWorkerDoWork(object sender, DoWorkEventArgs e)
        {
            ConversionOptions options = (ConversionOptions)e.Argument;
            CancellationToken token = cts != null ? cts.Token : CancellationToken.None;
            options.ScanToken=token;
            e.Result = xaeroService.Execute(
                options,
                delegate(string msg) { worker.ReportProgress(-1, msg); },
                delegate(ConversionProgress cp)
                {
                    int pct = cp.TotalUnits > 0 ? Math.Min(100, (int)(cp.CompletedUnits * 100L / cp.TotalUnits)) : 0;
                    worker.ReportProgress(pct, cp);
                },
                token);
        }

        private void OnWorkerProgressChanged(object sender, ProgressChangedEventArgs e)
        {
            ConversionProgress cp = e.UserState as ConversionProgress;
            if (cp != null)
            {
                progressBar.Indeterminate = false;
                if (cp.TotalUnits > 0 && progressBar.Maximum != cp.TotalUnits)
                    progressBar.Maximum = cp.TotalUnits;
                progressBar.Value = Math.Max(0, Math.Min(progressBar.Maximum, cp.CompletedUnits));
                statusLabel.Text = cp.CompletedUnits+" / "+cp.TotalUnits;
                tip.SetToolTip(statusLabel,cp.Message);
                return;
            }
            string msg = Convert.ToString(e.UserState);
            statusLabel.Text = "处理中…";
            AppendLog(msg, ThemeManager.Current.TextPrimary, false);
        }

        private void OnWorkerCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            SetBusy(false);
            if (cts != null) { cts.Dispose(); cts = null; }

            ThemePalette p = ThemeManager.Current;
            if (e.Error != null)
            {
                AppendLog("出错了：" + e.Error.Message, p.Danger, true);
                statusLabel.Text = "转换失败";
                statusLabel.ForeColor = p.Danger;
                return;
            }

            ConversionResult result = (ConversionResult)e.Result;
            latestBackupPath = result.IsCustomExport ? (result.Success ? result.ExportPackageRoot : null) : result.BackupPath;
            openBackupBtn.Enabled = !string.IsNullOrEmpty(latestBackupPath) && Directory.Exists(latestBackupPath);

            if (result.Cancelled)
            {
                foreach (string line in result.Log) AppendLog(line, p.Warning, false);
                statusLabel.Text = "已取消，请核对日志";
                statusLabel.ForeColor = p.Warning;
                ShowToast("已取消，详见操作记录", PillVariant.Warning);
                return;
            }

            if (!result.Success)
            {
                foreach (string line in result.Log) AppendLog(line, p.Danger, false);
                statusLabel.Text = "转换失败，已尝试恢复";
                statusLabel.ForeColor = p.Danger;
                ShowToast("转换失败，请看右侧日志", PillVariant.Danger);
                return;
            }

            AppendLog(string.Empty, p.TextPrimary, false);
            AppendLog(result.Partial ? "部分完成，请核对跳过项" : "✓ 转换完成", result.Partial ? p.Warning : p.Success, true);
            if (result.OfflineGeneratedDimensions.Count > 0)
            {
                AppendLog("离线生成维度：" + string.Join(", ", result.OfflineGeneratedDimensions.ToArray()) +
                    "（" + result.OfflineGeneratedZipCount + " 个区块包已校验）", p.Primary, false);
            }
            if (result.IsCustomExport)
            {
                string pkg = !string.IsNullOrEmpty(result.ExportPackageRoot) ? result.ExportPackageRoot : result.OutputXaeroRoot;
                AppendLog("分享包位置：" + pkg + "（原存档没动）", p.Success, false);
            }
            if (result.FilteredDeathWaypointCount > 0)
            {
                AppendLog("已过滤死亡点：" + result.FilteredDeathWaypointCount + " 个", p.Primary, false);
            }
            if(!sharing) AppendLog("备份与日志：" + result.BackupPath, p.TextSecondary, false);

            if(sharing) AppendLog("请自行压缩导出内容并发送给队友。",p.TextPrimary,true);
            bool skipped = result.Partial;
            statusLabel.Text = skipped ? "有跳过项" : result.IsCustomExport ? "✓ 已导出" : "✓ 已完成";
            statusLabel.ForeColor = skipped?p.Warning:p.Success;
            if (result.SkippedDimensions.Count > 0)
                AppendLog("跳过大地图：" + string.Join("、", result.SkippedDimensions), p.Warning, true);
            if (result.OfflineCorruptedChunkCount > 0)
                AppendLog("已跳过损坏区块：" + result.OfflineCorruptedChunkCount, p.Warning, true);
            ShowToast(skipped ? "部分完成，请查看跳过项" : result.IsCustomExport ? "分享包导出完成！" : "地图转换完成，备份已保存",
                skipped ? PillVariant.Warning : PillVariant.Success);

            if (OperationCompleted != null) OperationCompleted(CurrentDirection(), skipped);
            else if (workspaceChangedCallback != null) workspaceChangedCallback();
        }

        private void SetBusy(bool busy)
        {
            LayoutChoice.Enabled = !busy;
            ExportLayoutChoice.Enabled = !busy;
            mwRows.Enabled = !busy;
            saveCombo.Enabled = !busy;
            h2gRadio.Enabled = !busy;
            g2hRadio.Enabled = !busy;
            g2gRadio.Enabled = !busy;
            templateCombo.Enabled = !busy;
            worldIdText.Enabled = !busy;
            serverText.Enabled = !busy;
            targetCombo.Enabled = !busy;
            copyOutputRadio.Enabled = !busy;
            replaceExistingCheck.Enabled = !busy;
            includeMinimapCheck.Enabled = !busy;
            filterDeathCheck.Enabled = !busy && includeMinimapCheck.Checked;
            offlineMcaCheck.Enabled = !busy;
            offlineDimList.Enabled = !busy;
            offlineSelectAllBtn.Enabled = !busy;
            offlineInvertBtn.Enabled = !busy;
            if (busy)
            {
                worldSaveLbl.ForeColor = ThemeManager.Current.DisabledText;
                worldSaveCombo.Enabled = false;
                worldSaveBrowseBtn.Enabled = false;
                customExportText.Enabled = false;
                customExportBrowseBtn.Enabled = false;
            }
            else
            {
                UpdateOfflineState();
                UpdateOutputModeState();
            }
            checkBtn.Enabled = !busy && workspace != null && workspace.HasXaero;
            startBtn.Enabled = false;
            cancelBtn.Enabled = busy;
            progressBar.Visible = busy;
            if (!busy) progressBar.ResetImmediate();
            if (busyChangedCallback != null) busyChangedCallback(busy);
        }

        private void OpenLatestBackupDir()
        {
            if (string.IsNullOrEmpty(latestBackupPath) || !Directory.Exists(latestBackupPath)) return;
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + latestBackupPath + "\""));
        }

        private void AppendLog(string text, Color color, bool bold)
        {
            previewBox.SelectionStart = previewBox.TextLength;
            previewBox.SelectionLength = 0;
            previewBox.SelectionColor = color;
            previewBox.SelectionFont = bold ? ThemeManager.MonoBoldFont : ThemeManager.MonoFont;
            previewBox.AppendText(text + Environment.NewLine);
            previewBox.SelectionStart = previewBox.TextLength;
            previewBox.ScrollToCaret();
        }

        private void ShowToast(string msg, PillVariant kind)
        {
            if (toastCallback != null) toastCallback(msg, kind);
        }

        public void ApplyTheme(ThemePalette palette)
        {
            BackColor = palette.CanvasBg;
            ForeColor = palette.TextPrimary;
            splitContainer.BackColor = palette.CanvasBg;
            splitContainer.Panel1.BackColor = palette.CanvasBg;
            splitContainer.Panel2.BackColor = palette.CanvasBg;
            leftScrollPanel.BackColor = palette.CanvasBg;
            leftStack.BackColor = palette.CanvasBg;
            actionBar.BackColor = palette.CanvasBg;
            actionFlow.BackColor = palette.CanvasBg;
            rightLayout.BackColor = palette.CanvasBg;

            basicCard.ApplyTheme(palette);
            Color bFill = basicCard.GetEffectiveFillColor(palette);
            ApplySurfaceRecursive(basicCard, bFill, palette);
            basicCardTitle.ForeColor = palette.TextPrimary;
            directionHintLabel.ForeColor = palette.TextMuted;

            advancedCard.ApplyTheme(palette);
            Color aFill = advancedCard.GetEffectiveFillColor(palette);
            ApplySurfaceRecursive(advancedCard.BodyPanel, aFill, palette);
            worldSaveLbl.ForeColor = worldSaveCombo.Enabled ? palette.TextSecondary : palette.DisabledText;

            offlineDimCard.ApplyTheme(palette);
            Color oFill = offlineDimCard.GetEffectiveFillColor(palette);
            ApplySurfaceRecursive(offlineDimCard, oFill, palette);
            offlineDimWrap.CustomFillOverride = palette.InputBg;
            offlineDimWrap.CustomBorderOverride = palette.InputBorder;
            offlineDimWrap.ApplyTheme(palette);
            offlineDimList.BackColor = palette.InputBg;
            offlineDimList.ForeColor = palette.TextPrimary;
            ThemeManager.ApplyControlTheme(offlineDimList, palette.IsDark ? "DarkMode_Explorer" : "Explorer");

            previewCard.ApplyTheme(palette);
            Color pFill = previewCard.GetEffectiveFillColor(palette);
            ApplySurfaceRecursive(previewCard, pFill, palette);
            previewBox.BackColor = palette.SurfaceBg;
            previewBox.ForeColor = palette.TextPrimary;
            ThemeManager.ApplyControlTheme(previewBox, palette.IsDark ? "DarkMode_Explorer" : "Explorer");
            statusLabel.ForeColor = palette.TextSecondary;

            LayoutChoice.ApplyTheme(palette);
            ExportLayoutChoice.ApplyTheme(palette);
            foreach (var combo in MwChoices.Values) combo.ApplyTheme(palette);
            saveCombo.ApplyTheme(palette);
            targetCombo.ApplyTheme(palette);
            templateCombo.ApplyTheme(palette);
            worldSaveCombo.ApplyTheme(palette);
            worldIdPill.ApplyTheme(palette);
            offlineCountPill.ApplyTheme(palette);
            nativeCountPill.ApplyTheme(palette);
            offlineGenPill.ApplyTheme(palette);
            skipCountPill.ApplyTheme(palette);
            chooseOfflineBtn.ApplyTheme(palette);
            progressBar.ApplyTheme(palette);

            checkBtn.ApplyTheme(palette);
            startBtn.ApplyTheme(palette);
            cancelBtn.ApplyTheme(palette);
            openBackupBtn.ApplyTheme(palette);
            customExportBrowseBtn.ApplyTheme(palette);
            worldSaveBrowseBtn.ApplyTheme(palette);
            offlineSelectAllBtn.ApplyTheme(palette);
            offlineInvertBtn.ApplyTheme(palette);
            copyLogBtn.ApplyTheme(palette);
            clearLogBtn.ApplyTheme(palette);
        }

        private static void ApplySurfaceRecursive(Control root, Color surface, ThemePalette p)
        {
            foreach (Control c in root.Controls)
            {
                if (c is StatusPill || c is MaterialButton || c is SmoothProgressBar || c is WideDropDownComboBox)
                    continue;
                if (c is ModernTextBox)
                {
                    ((ModernTextBox)c).ApplyTheme(p);
                    continue;
                }
                if (c is TextBox)
                {
                    c.BackColor = p.InputBg;
                    c.ForeColor = p.TextPrimary;
                    continue;
                }
                if (c is RichTextBox || c is CheckedListBox || c is RoundedCardPanel)
                {
                    continue;
                }
                c.BackColor = surface;
                if (c is Label || c is CheckBox || c is RadioButton)
                {
                    c.ForeColor = c.Enabled ? p.TextPrimary : p.DisabledText;
                    if (c is IThemeable) ((IThemeable)c).ApplyTheme(p);
                }
                if (c.HasChildren)
                {
                    ApplySurfaceRecursive(c, surface, p);
                }
            }
        }
    }
}
