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
        private readonly TextBox serverText;
        private readonly TableLayoutPanel targetRow;
        private readonly Label targetLbl;
        private readonly WideDropDownComboBox targetCombo;
        private readonly Label outputLbl;
        private readonly RadioButton copyOutputRadio;
        private readonly RadioButton inPlaceOutputRadio;
        private readonly CheckBox replaceExistingCheck;
        private readonly TableLayoutPanel exportRow;
        private readonly CheckBox customExportCheck;
        private readonly TextBox customExportText;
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
        private readonly TextBox worldIdText;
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
        private readonly CheckedListBox offlineDimList;

        private readonly RoundedCardPanel previewCard;
        private readonly Label statusLabel;
        private readonly MaterialButton copyLogBtn;
        private readonly MaterialButton clearLogBtn;
        private readonly RichTextBox previewBox;
        private readonly SmoothProgressBar progressBar;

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
            splitContainer.Panel1MinSize = ThemeManager.S(420);
            splitContainer.Panel2MinSize = ThemeManager.S(260);
            splitContainer.SplitterDistance = ThemeManager.S(540);
            splitContainer.Dock = DockStyle.Fill;
            Controls.Add(splitContainer);

            // --- LEFT PANE ---
            actionBar = new Panel();
            actionBar.Dock = DockStyle.Bottom;
            actionBar.AutoSize = true;
            actionBar.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            actionBar.Padding = ThemeManager.SPad(2, 10, 2, 2);

            actionFlow = new FlowLayoutPanel();
            actionFlow.Dock = DockStyle.Top;
            actionFlow.AutoSize = true;
            actionFlow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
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
            openBackupBtn.FitWidth(80, 12, 36);
            openBackupBtn.Margin = ThemeManager.SPad(0, 2, 0, 2);
            openBackupBtn.Enabled = false;
            openBackupBtn.Click += delegate { OpenLatestBackupDir(); };
            actionFlow.Controls.Add(openBackupBtn);

            actionBar.Controls.Add(actionFlow);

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
                userSelectedOfflineDims = null;
                if (h2gRadio.Checked)
                {
                    AutoMatchWorldSaveDir();
                    AutoDetectWorldIdFromSave();
                }
                InvalidatePlan();
            };
            saveRow.Controls.Add(saveCombo, 1, 0);
            basicGrid.Controls.Add(saveRow);

            // Row: Direction radios (wrap-friendly, tight top alignment)
            TableLayoutPanel dirRow = MakeLabeledRow(labelColW);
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

            h2gRadio = new RadioButton();
            h2gRadio.Text = "主机 → 从机";
            h2gRadio.Font = ThemeManager.BodyFont;
            h2gRadio.AutoSize = true;
            h2gRadio.Checked = true;
            h2gRadio.Margin = ThemeManager.SPad(0, 2, 14, 2);
            h2gRadio.CheckedChanged += delegate { if (h2gRadio.Checked) { UpdateDirectionFields(); InvalidatePlan(); } };
            dirFlow.Controls.Add(h2gRadio);

            g2hRadio = new RadioButton();
            g2hRadio.Text = "从机 → 主机";
            g2hRadio.Font = ThemeManager.BodyFont;
            g2hRadio.AutoSize = true;
            g2hRadio.Margin = ThemeManager.SPad(0, 2, 14, 2);
            g2hRadio.CheckedChanged += delegate { if (g2hRadio.Checked) { UpdateDirectionFields(); InvalidatePlan(); } };
            dirFlow.Controls.Add(g2hRadio);

            g2gRadio = new RadioButton();
            g2gRadio.Text = "从机换服迁移";
            g2gRadio.Font = ThemeManager.BodyFont;
            g2gRadio.AutoSize = true;
            g2gRadio.Margin = ThemeManager.SPad(0, 2, 0, 2);
            g2gRadio.CheckedChanged += delegate { if (g2gRadio.Checked) { UpdateDirectionFields(); InvalidatePlan(); } };
            dirFlow.Controls.Add(g2gRadio);

            dirRow.Controls.Add(dirFlow, 1, 0);
            basicGrid.Controls.Add(dirRow);

            // Row: Server address (H2G / G2G)
            serverRow = MakeLabeledRow(labelColW);
            serverLbl = MakeRowLabel("服务器地址", true);
            serverRow.Controls.Add(serverLbl, 0, 0);

            serverText = new TextBox();
            serverText.Font = ThemeManager.MonoFont;
            serverText.Dock = DockStyle.Fill;
            serverText.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            serverText.Margin = ThemeManager.SPad(0, 4, 0, 4);
            tip.SetToolTip(serverText, "支持直接粘贴 IP:端口 或 IPv6 地址，工具会自动去掉端口并清理格式");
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
            TableLayoutPanel outputRow = MakeLabeledRow(labelColW);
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

            copyOutputRadio = new RadioButton();
            copyOutputRadio.Text = "复制输出（保留原存档，适合分享）";
            copyOutputRadio.Font = ThemeManager.BodyFont;
            copyOutputRadio.AutoSize = true;
            copyOutputRadio.Checked = true;
            copyOutputRadio.Margin = ThemeManager.SPad(0, 2, 0, 4);
            copyOutputRadio.CheckedChanged += delegate { UpdateOutputModeState(); InvalidatePlan(); };
            outputFlow.Controls.Add(copyOutputRadio);

            inPlaceOutputRadio = new RadioButton();
            inPlaceOutputRadio.Text = "原地移动（直接改名，省空间）";
            inPlaceOutputRadio.Font = ThemeManager.BodyFont;
            inPlaceOutputRadio.AutoSize = true;
            inPlaceOutputRadio.Margin = ThemeManager.SPad(0, 0, 0, 4);
            inPlaceOutputRadio.CheckedChanged += delegate { UpdateOutputModeState(); InvalidatePlan(); };
            outputFlow.Controls.Add(inPlaceOutputRadio);

            replaceExistingCheck = new CheckBox();
            replaceExistingCheck.Text = "目标文件夹已存在时，先备份再替换";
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

            customExportCheck = new CheckBox();
            customExportCheck.Text = "导出到指定目录（自动生成标准 xaero\\ 分享包与使用说明）";
            customExportCheck.Font = ThemeManager.BodyFont;
            customExportCheck.AutoSize = true;
            customExportCheck.Margin = ThemeManager.SPad(0, 0, 0, 4);
            customExportCheck.CheckedChanged += delegate { UpdateOutputModeState(); InvalidatePlan(); };
            exportRow.Controls.Add(customExportCheck, 0, 0);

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

            customExportText = new TextBox();
            customExportText.Font = ThemeManager.MonoFont;
            customExportText.Dock = DockStyle.Fill;
            customExportText.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            customExportText.Margin = ThemeManager.SPad(0, 2, 8, 2);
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

            worldIdText = new TextBox();
            worldIdText.Font = ThemeManager.MonoFont;
            worldIdText.Dock = DockStyle.Fill;
            worldIdText.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            worldIdText.Margin = ThemeManager.SPad(0, 2, 8, 2);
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

            includeMinimapCheck = new CheckBox();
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

            filterDeathCheck = new CheckBox();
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

            offlineMcaCheck = new CheckBox();
            offlineMcaCheck.Text = "离线从 .mca 生成缺失维度（实验性）";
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

            offlineDimList = new CheckedListBox();
            offlineDimList.Dock = DockStyle.Fill;
            offlineDimList.CheckOnClick = true;
            offlineDimList.IntegralHeight = false;
            offlineDimList.HorizontalScrollbar = true;
            offlineDimList.BorderStyle = BorderStyle.FixedSingle;
            offlineDimList.Font = ThemeManager.MonoFont;
            offlineDimList.Margin = ThemeManager.SPad(0, 6, 0, 0);
            offlineDimList.ItemCheck += OnOfflineDimItemCheck;
            offlineDimList.MouseMove += OnOfflineDimListMouseMove;
            offGrid.Controls.Add(offlineDimList, 0, 1);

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
            prevGrid.RowCount = 3;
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
            statusLabel.Text = "选好存档后点「检查并预览」";
            statusLabel.Font = ThemeManager.BodyBoldFont;
            statusLabel.Dock = DockStyle.Fill;
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            statusLabel.AutoEllipsis = true;
            prevHead.Controls.Add(statusLabel);
            statusLabel.BringToFront();
            prevGrid.Controls.Add(prevHead, 0, 0);

            previewBox = new RichTextBox();
            previewBox.Dock = DockStyle.Fill;
            previewBox.ReadOnly = true;
            previewBox.BorderStyle = BorderStyle.None;
            previewBox.Font = ThemeManager.MonoFont;
            previewBox.Margin = ThemeManager.SPad(0, 6, 0, 6);
            prevGrid.Controls.Add(previewBox, 0, 1);

            progressBar = new SmoothProgressBar();
            progressBar.Dock = DockStyle.Fill;
            progressBar.Margin = ThemeManager.SPad(0, 4, 0, 2);
            progressBar.Visible = false;
            prevGrid.Controls.Add(progressBar, 0, 2);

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
            int minLeft = ThemeManager.S(420);
            int minRight = ThemeManager.S(260);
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
            workspace = ctx ?? new WorkspaceContext();
            currentTemplates = templates ?? new List<MultiplayerTemplate>();

            suppressInvalidation = true;
            string prevXaeroSave = saveCombo.Text;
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
            string prevWorldSave = worldSaveCombo.Text;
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
            else if (targetCombo.Items.Count > 0) targetCombo.SelectedIndex = 0;
            targetCombo.UpdateDropDownWidth();

            if (!string.IsNullOrEmpty(prevWorldSave) && Directory.Exists(prevWorldSave))
            {
                worldSaveCombo.Text = prevWorldSave;
            }
            worldSaveCombo.UpdateDropDownWidth();

            AutoMatchWorldSaveDir();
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
            checkBtn.Enabled = workspace.HasXaero;
            UpdateAdvancedSummary();
            if (!workspace.HasXaero)
            {
                statusLabel.Text = "当前目录没有 xaero\\ 文件夹";
                statusLabel.ForeColor = ThemeManager.Current.Warning;
            }
        }

        public void ApplyPreset(ConversionDirection dir, ConversionOutputMode mode, bool customExport)
        {
            suppressInvalidation = true;
            if (dir == ConversionDirection.HostToGuest) h2gRadio.Checked = true;
            else if (dir == ConversionDirection.GuestToHost) g2hRadio.Checked = true;
            else g2gRadio.Checked = true;

            copyOutputRadio.Checked = (mode == ConversionOutputMode.CopyPreserveSource);
            inPlaceOutputRadio.Checked = (mode == ConversionOutputMode.InPlaceMove);
            customExportCheck.Checked = (mode == ConversionOutputMode.CopyPreserveSource) && customExport;
            suppressInvalidation = false;

            UpdateDirectionFields();
            InvalidatePlan();
            if (customExport)
            {
                ShowToast("已预设为「复制并导出分享包」，选一个空文件夹就能打包", PillVariant.Info);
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
            RunPreflight();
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
            worldSaveLbl.Enabled = enabled;
            worldSaveCombo.Enabled = enabled;
            worldSaveBrowseBtn.Enabled = enabled;

            offlineDimCard.Visible = enabled;
            rightLayout.RowStyles[0].Height = enabled ? ThemeManager.S(220) : 0F;
        }

        private void UpdateOutputModeState()
        {
            bool isCopy = copyOutputRadio.Checked;
            customExportCheck.Enabled = isCopy;
            bool expOn = isCopy && customExportCheck.Checked;
            customExportText.Enabled = expOn;
            customExportBrowseBtn.Enabled = expOn;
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
                    saveDir = Path.Combine(workspace.SavesRoot, saveName);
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
                string p = Path.Combine(workspace.SavesRoot, saveName);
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
                dlg.Description = "选一个空目录来放分享包（里面会生成 xaero\\ 和使用说明）";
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
            serverText.Text = tpl.ServerSuffix ?? string.Empty;
            if (!string.IsNullOrEmpty(tpl.DetectedWorldId))
            {
                worldIdText.Text = tpl.DetectedWorldId;
                SetWorldIdPill("来自所选模板", PillVariant.Info);
            }
            if (tpl.ExistsOnDisk && !customExportCheck.Checked)
            {
                replaceExistingCheck.Checked = true;
            }
            suppressInvalidation = false;
            UpdateAdvancedSummary();
            InvalidatePlan();
        }

        private void InvalidatePlan()
        {
            if (suppressInvalidation) return;
            startBtn.Enabled = false;
            if (checkBtn.Enabled)
            {
                statusLabel.Text = "参数改过了，再点一次「检查并预览」";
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

        private ConversionOptions BuildOptions()
        {
            ConversionOptions options = new ConversionOptions();
            options.XaeroRoot = workspace != null ? workspace.XaeroRoot : string.Empty;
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
            options.CustomExportXaeroRoot = (copyOutputRadio.Checked && customExportCheck.Checked)
                ? customExportText.Text.Trim()
                : null;
            options.IncludeMinimapWaypoints = includeMinimapCheck.Checked;
            options.FilterDeathWaypoints = includeMinimapCheck.Checked && filterDeathCheck.Checked;
            options.SelectedOfflineDimensions = userSelectedOfflineDims != null
                ? new HashSet<string>(userSelectedOfflineDims, StringComparer.OrdinalIgnoreCase)
                : null;
            return options;
        }

        private void RunPreflight()
        {
            ConversionOptions options = BuildOptions();
            ValidationResult v = xaeroService.Validate(options);
            SyncOfflineDimChecklist(v);

            ThemePalette p = ThemeManager.Current;
            previewBox.Clear();
            AppendLog("预检查结果", p.Primary, true);
            AppendLog("源存档：" + options.SaveName, p.TextPrimary, false);
            AppendLog("方向：" + FormatDirectionLabel(options.Direction), p.TextPrimary, false);
            if (!string.IsNullOrEmpty(v.DetectedWorldId))
                AppendLog("检测到世界 ID：" + v.DetectedWorldId, p.TextPrimary, false);
            if (!string.IsNullOrEmpty(v.ExportPackageRoot))
                AppendLog("导出分享包：" + v.ExportPackageRoot + "（含标准 xaero\\ 和使用说明）", p.Primary, false);
            if (!string.IsNullOrEmpty(v.ResolvedWorldSaveDir))
                AppendLog("离线存档源：" + v.ResolvedWorldSaveDir, p.TextSecondary, false);
            foreach (string detail in v.Details)
                AppendLog("• " + detail, p.TextSecondary, false);

            if (options.Direction == ConversionDirection.HostToGuest)
            {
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
                    AppendLog("  跳过大地图但保留航点 (" + v.IncompleteDimensions.Count + ")：" +
                        string.Join(", ", v.IncompleteDimensions.ToArray()),
                        p.Warning, false);
                }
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

            startBtn.Enabled = !v.HasErrors;
            if (v.HasErrors)
            {
                statusLabel.Text = "还有问题没处理，请看下面红字";
                statusLabel.ForeColor = p.Danger;
            }
            else if (v.IncompleteDimensions.Count > 0)
            {
                statusLabel.Text = "可转换：离线补齐 " + v.OfflineGeneratableDimensions.Count + " 个，跳过 " + v.IncompleteDimensions.Count + " 个大地图";
                statusLabel.ForeColor = p.Warning;
            }
            else if (v.OfflineGeneratableDimensions.Count > 0)
            {
                statusLabel.Text = "可转换：保留 " + v.ConvertedDimensions.Count + " 个原生，离线补 " + v.OfflineGeneratableDimensions.Count + " 个";
                statusLabel.ForeColor = p.Success;
            }
            else
            {
                statusLabel.Text = "✓ 检查通过，点「开始转换」就行";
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
            ValidationResult v = xaeroService.Validate(options);
            if (v.HasErrors)
            {
                RunPreflight();
                return;
            }

            bool partial = v.IncompleteDimensions.Count > 0;
            StringBuilder msg = new StringBuilder();
            if (v.OfflineGeneratableDimensions.Count > 0)
            {
                msg.AppendLine("会从 .mca 离线生成以下维度（共 " + v.TotalOfflineMcaFiles + " 个区域）：");
                foreach (OfflineDimensionPlan pl in v.OfflineGeneratableDimensions)
                    msg.AppendLine("• " + pl.DimensionName + "（" + pl.RegionFiles.Count + " 个 .mca）");
                msg.AppendLine();
            }
            if (partial)
            {
                msg.AppendLine("以下维度没有大地图数据，会先备份并跳过大地图（航点照常保留）：");
                foreach (string d in v.IncompleteDimensions) msg.AppendLine("• " + d);
                msg.AppendLine();
            }
            else if (v.OfflineGeneratableDimensions.Count == 0)
            {
                msg.AppendLine("马上开始转换，操作前会自动备份，随时能还原。");
            }
            if (v.TargetAlreadyExists && options.ReplaceExistingTarget)
            {
                msg.AppendLine("注意：原来的目标目录会先移进备份再替换。");
            }
            msg.Append("确定开始吗？");

            DialogResult confirm = MessageBox.Show(
                msg.ToString(),
                partial ? "确认跳过缺失大地图维度" : "确认开始转换",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);
            if (confirm != DialogResult.Yes) return;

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
                statusLabel.Text = cp.Message;
                return;
            }
            string msg = Convert.ToString(e.UserState);
            statusLabel.Text = msg;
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
            latestBackupPath = result.BackupPath;
            openBackupBtn.Enabled = !string.IsNullOrEmpty(latestBackupPath) && Directory.Exists(latestBackupPath);

            if (result.Cancelled)
            {
                foreach (string line in result.Log) AppendLog(line, p.Warning, false);
                statusLabel.Text = "已取消并恢复原样";
                statusLabel.ForeColor = p.Warning;
                ShowToast("已取消转换，临时文件已清理", PillVariant.Warning);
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
            AppendLog("✓ 转换完成", p.Success, true);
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
            AppendLog("备份与日志：" + result.BackupPath, p.TextSecondary, false);

            statusLabel.Text = result.IsCustomExport ? "✓ 分享包已导出，直接发给队友就行" : "✓ 转换完成，备份已留好";
            statusLabel.ForeColor = p.Success;
            ShowToast(result.IsCustomExport ? "分享包导出完成！" : "地图转换完成，备份已保存", PillVariant.Success);

            if (workspaceChangedCallback != null) workspaceChangedCallback();
        }

        private void SetBusy(bool busy)
        {
            saveCombo.Enabled = !busy;
            h2gRadio.Enabled = !busy;
            g2hRadio.Enabled = !busy;
            g2gRadio.Enabled = !busy;
            templateCombo.Enabled = !busy;
            worldIdText.Enabled = !busy;
            serverText.Enabled = !busy;
            targetCombo.Enabled = !busy;
            copyOutputRadio.Enabled = !busy;
            inPlaceOutputRadio.Enabled = !busy;
            replaceExistingCheck.Enabled = !busy;
            includeMinimapCheck.Enabled = !busy;
            filterDeathCheck.Enabled = !busy && includeMinimapCheck.Checked;
            offlineMcaCheck.Enabled = !busy;
            offlineDimList.Enabled = !busy;
            offlineSelectAllBtn.Enabled = !busy;
            offlineInvertBtn.Enabled = !busy;
            if (busy)
            {
                worldSaveLbl.Enabled = false;
                worldSaveCombo.Enabled = false;
                worldSaveBrowseBtn.Enabled = false;
                customExportCheck.Enabled = false;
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

            offlineDimCard.ApplyTheme(palette);
            Color oFill = offlineDimCard.GetEffectiveFillColor(palette);
            ApplySurfaceRecursive(offlineDimCard, oFill, palette);
            offlineDimList.BackColor = palette.InputBg;
            offlineDimList.ForeColor = palette.TextPrimary;

            previewCard.ApplyTheme(palette);
            Color pFill = previewCard.GetEffectiveFillColor(palette);
            ApplySurfaceRecursive(previewCard, pFill, palette);
            previewBox.BackColor = palette.SurfaceBg;
            previewBox.ForeColor = palette.TextPrimary;
            statusLabel.ForeColor = palette.TextSecondary;

            saveCombo.ApplyTheme(palette);
            targetCombo.ApplyTheme(palette);
            templateCombo.ApplyTheme(palette);
            worldSaveCombo.ApplyTheme(palette);
            worldIdPill.ApplyTheme(palette);
            offlineCountPill.ApplyTheme(palette);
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
                if (c is TextBox)
                {
                    c.BackColor = p.InputBg;
                    c.ForeColor = p.TextPrimary;
                    continue;
                }
                if (c is RichTextBox || c is CheckedListBox)
                {
                    continue;
                }
                c.BackColor = surface;
                if (c is Label || c is CheckBox || c is RadioButton)
                {
                    c.ForeColor = p.TextPrimary;
                }
                if (c.HasChildren)
                {
                    ApplySurfaceRecursive(c, surface, p);
                }
            }
        }
    }
}
