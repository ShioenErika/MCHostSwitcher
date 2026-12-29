using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using MCHostSwitcher.Core;
using MCHostSwitcher.UI;

namespace MCHostSwitcher
{
    internal sealed class MainForm : Form
    {
        private readonly HostReplaceService hostService;
        private readonly XaeroConversionService xaeroService;
        private readonly BackupRestoreService restoreService;
        private readonly System.Windows.Forms.Timer javaCheckTimer;
        private readonly ToolTip tip;

        private WorkspaceContext workspace;
        private Icon loadedAppIcon;
        private int reloadGeneration;
        private int javaCheckInFlight;
        private bool currentJavaRunning;
        private int lastSaveCount;
        private int lastXaeroCount;

        // Top workspace header card (2 tiers)
        private Panel headerWrap;
        private RoundedCardPanel headerCard;
        private Label appTitleLabel;
        private StatusPill versionPill;
        private StatusPill modePill;
        private MaterialButton refreshBtn;
        private MaterialButton themeToggleBtn;
        private RoundedCardPanel pathSlot;
        private TextBox pathTextBox;
        private MaterialButton openFolderBtn;
        private MaterialButton browseBtn;
        private MaterialButton scanBtn;
        private MaterialButton backupBtn;

        // javaw warning banner
        private RoundedCardPanel javaBannerWrap;
        private Label javaBannerLabel;
        private Panel javaBannerContainer;

        // Main shell
        private Panel bodyPanel;
        private SidebarNav sidebar;
        private Panel contentHost;
        private WizardView wizardView;
        private bool operationBusy;
        private XaeroConvertView shareView;
        private HostReplaceView hostView;
        private XaeroConvertView xaeroView;

        // Overlays
        private ToastBanner toastBanner;
        private DragOverlayPanel dragOverlay;

        internal WizardView WizardPage { get { return wizardView; } }
        internal HostReplaceView HostPage { get { return hostView; } }
        internal XaeroConvertView XaeroPage { get { return xaeroView; } }
        internal SidebarNav Navigation { get { return sidebar; } }
        internal ToastBanner Toast { get { return toastBanner; } }
        internal DragOverlayPanel DragOverlay { get { return dragOverlay; } }

        public MainForm(WorkspaceContext initialWorkspace)
        {
            workspace = initialWorkspace ?? new WorkspaceContext();
            hostService = new HostReplaceService();
            xaeroService = new XaeroConversionService();
            restoreService = new BackupRestoreService();
            tip = new ToolTip();
            tip.InitialDelay = 250;
            tip.AutoPopDelay = 12000;

            javaCheckTimer = new System.Windows.Forms.Timer();
            javaCheckTimer.Interval = 5000;
            javaCheckTimer.Tick += delegate { PollJavaRunningAsync(); };

            InitializeComponent();
            ThemeManager.ThemeChanged += OnThemeChanged;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ThemeManager.ThemeChanged -= OnThemeChanged;
                javaCheckTimer.Stop();
                javaCheckTimer.Dispose();
                tip.Dispose();
                if (loadedAppIcon != null)
                {
                    loadedAppIcon.Dispose();
                    loadedAppIcon = null;
                }
            }
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            SuspendLayout();

            Text = "MC 联机换房主工具箱 v1.2.0";
            try
            {
                loadedAppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (loadedAppIcon != null)
                {
                    Icon = loadedAppIcon;
                }
            }
            catch (Exception)
            {
            }
            Font = ThemeManager.BodyFont;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            AllowDrop = true;
            DoubleBuffered = true;

            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int minW = Math.Min(ThemeManager.S(880), wa.Width - 16);
            int minH = Math.Min(ThemeManager.S(620), wa.Height - 16);
            MinimumSize = new Size(minW, minH);
            int initW = Math.Min(ThemeManager.S(1180), (int)(wa.Width * 0.92));
            int initH = Math.Min(ThemeManager.S(820), (int)(wa.Height * 0.92));
            Size = new Size(Math.Max(minW, initW), Math.Max(minH, initH));

            DragEnter += MainFormDragEnter;
            DragLeave += MainFormDragLeave;
            DragDrop += MainFormDragDrop;
            Resize += delegate { if (toastBanner != null) toastBanner.Reposition(this); };

            // Top workspace card wrapper (auto-sizes to font height at any DPI)
            headerWrap = new Panel();
            headerWrap.Dock = DockStyle.Top;
            headerWrap.AutoSize = true;
            headerWrap.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            headerWrap.Padding = ThemeManager.SPad(14, 10, 14, 6);
            Controls.Add(headerWrap);

            headerCard = new RoundedCardPanel();
            headerCard.Dock = DockStyle.Top;
            headerCard.AutoSize = true;
            headerCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            headerCard.Radius = 12;
            headerCard.Padding = ThemeManager.SPad(16, 10, 16, 12);
            headerWrap.Controls.Add(headerCard);

            TableLayoutPanel headerGrid = new TableLayoutPanel();
            headerGrid.Dock = DockStyle.Top;
            headerGrid.AutoSize = true;
            headerGrid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            headerGrid.ColumnCount = 1;
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            headerGrid.RowCount = 2;
            headerGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            headerGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            headerGrid.Margin = new Padding(0);
            headerCard.Controls.Add(headerGrid);

            // Tier 1: Title + version + mode + refresh + theme toggle
            Panel tier1 = new Panel();
            tier1.Dock = DockStyle.Top;
            tier1.AutoSize = false;
            tier1.Margin = ThemeManager.SPad(0, 0, 0, 6);
            headerGrid.Controls.Add(tier1, 0, 0);

            FlowLayoutPanel titleFlow = new FlowLayoutPanel();
            titleFlow.Dock = DockStyle.Left;
            titleFlow.AutoSize = true;
            titleFlow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            titleFlow.WrapContents = false;
            titleFlow.Margin = new Padding(0);

            appTitleLabel = new Label();
            appTitleLabel.Text = "MC 联机换房主工具箱";
            appTitleLabel.Font = ThemeManager.AppTitleFont;
            appTitleLabel.AutoSize = true;
            appTitleLabel.Margin = ThemeManager.SPad(0, 0, 10, 0);
            titleFlow.Controls.Add(appTitleLabel);

            versionPill = new StatusPill();
            versionPill.Text = "v1.2.0";
            versionPill.Variant = PillVariant.Neutral;
            versionPill.FitToText(42, 8, 22);
            versionPill.Margin = ThemeManager.SPad(0, 0, 8, 0);
            titleFlow.Controls.Add(versionPill);

            modePill = new StatusPill();
            modePill.Text = "未定位";
            modePill.Variant = PillVariant.Warning;
            modePill.FitToText(68, 10, 22);
            modePill.Margin = new Padding(0);
            titleFlow.Controls.Add(modePill);

            tier1.Controls.Add(titleFlow);

            FlowLayoutPanel tier1Right = new FlowLayoutPanel();
            tier1Right.Dock = DockStyle.Right;
            tier1Right.AutoSize = true;
            tier1Right.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            tier1Right.WrapContents = false;
            tier1Right.Margin = new Padding(0);

            refreshBtn = new MaterialButton();
            refreshBtn.ButtonStyle = MaterialButtonStyle.Text;
            refreshBtn.Font = ThemeManager.CaptionBoldFont;
            refreshBtn.CornerRadius = 15;
            refreshBtn.Text = "刷新";
            refreshBtn.FitWidth(56, 12, 30);
            refreshBtn.Margin = ThemeManager.SPad(0, 0, 6, 0);
            refreshBtn.Click += delegate
            {
                wizardView.ResetStepStatuses();
                ReloadWorkspaceAsync();
                ShowToast("正在重新读取目录…", PillVariant.Info);
            };
            tier1Right.Controls.Add(refreshBtn);

            themeToggleBtn = new MaterialButton();
            themeToggleBtn.ButtonStyle = MaterialButtonStyle.Outlined;
            themeToggleBtn.Font = ThemeManager.CaptionBoldFont;
            themeToggleBtn.CornerRadius = 15;
            themeToggleBtn.Text = "深色";
            themeToggleBtn.FitWidth(62, 12, 30);
            themeToggleBtn.Margin = new Padding(0);
            themeToggleBtn.Click += delegate
            {
                ThemeManager.Toggle();
                ShowToast(ThemeManager.IsDark ? "已切换深色主题" : "已切换浅色主题", PillVariant.Info);
            };
            tier1Right.Controls.Add(themeToggleBtn);

            tier1.Controls.Add(tier1Right);

            int tier1H = Math.Max(ThemeManager.S(40), appTitleLabel.PreferredHeight + ThemeManager.S(8));
            tier1.Height = tier1H;
            int pillTop = Math.Max(0, (tier1H - versionPill.Height) / 2);
            versionPill.Margin = new Padding(0, pillTop, ThemeManager.S(8), 0);
            modePill.Margin = new Padding(0, pillTop, 0, 0);
            int btnTop = Math.Max(0, (tier1H - themeToggleBtn.Height) / 2);
            refreshBtn.Margin = new Padding(0, btnTop, ThemeManager.S(6), 0);
            themeToggleBtn.Margin = new Padding(0, btnTop, 0, 0);
            appTitleLabel.Margin = new Padding(0, Math.Max(0, (tier1H - appTitleLabel.PreferredHeight) / 2), ThemeManager.S(10), 0);

            // Tier 2: Full-width path slot + 4 auto-fitted buttons
            Panel tier2 = new Panel();
            tier2.Dock = DockStyle.Top;
            tier2.AutoSize = false;
            tier2.Margin = new Padding(0);
            headerGrid.Controls.Add(tier2, 0, 1);

            FlowLayoutPanel tier2Right = new FlowLayoutPanel();
            tier2Right.Dock = DockStyle.Right;
            tier2Right.AutoSize = true;
            tier2Right.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            tier2Right.WrapContents = false;
            tier2Right.Padding = ThemeManager.SPad(10, 0, 0, 0);
            tier2Right.Margin = new Padding(0);

            openFolderBtn = MakeTopActionButton("打开文件夹", MaterialButtonStyle.Text, 84);
            openFolderBtn.Margin = ThemeManager.SPad(0, 0, 6, 0);
            openFolderBtn.Click += delegate { OpenCurrentWorkspaceFolder(); };
            tier2Right.Controls.Add(openFolderBtn);

            browseBtn = MakeTopActionButton("切换目录", MaterialButtonStyle.Outlined, 78);
            browseBtn.Margin = ThemeManager.SPad(0, 0, 6, 0);
            browseBtn.Click += delegate { BrowseWorkspace(); };
            tier2Right.Controls.Add(browseBtn);

            scanBtn = MakeTopActionButton("扫描整合包", MaterialButtonStyle.Outlined, 90);
            scanBtn.Margin = ThemeManager.SPad(0, 0, 6, 0);
            scanBtn.Click += delegate { ScanLauncherRootsAsync(); };
            tier2Right.Controls.Add(scanBtn);

            backupBtn = MakeTopActionButton("备份管理", MaterialButtonStyle.Tonal, 80);
            backupBtn.Margin = new Padding(0);
            backupBtn.Click += delegate { ShowBackupManagerDialog(); };
            tier2Right.Controls.Add(backupBtn);

            tier2.Controls.Add(tier2Right);

            pathSlot = new RoundedCardPanel();
            pathSlot.Dock = DockStyle.Fill;
            pathSlot.UseSubtleFill = true;
            pathSlot.Radius = 8;
            pathSlot.Padding = ThemeManager.SPad(12, 0, 12, 0);

            pathTextBox = new TextBox();
            pathTextBox.ReadOnly = true;
            pathTextBox.BorderStyle = BorderStyle.None;
            pathTextBox.Font = ThemeManager.MonoFont;
            pathTextBox.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            pathTextBox.Text = "把游戏目录（如 .minecraft\\versions\\<整合包名>\\）、saves\\<世界>\\ 或 xaero\\ 拖进来，或点右侧「切换目录」。";
            pathSlot.Controls.Add(pathTextBox);

            int tier2H = Math.Max(ThemeManager.S(38), Math.Max(backupBtn.Height, pathTextBox.PreferredHeight + ThemeManager.S(14)));
            tier2.Height = tier2H;
            int t2BtnTop = Math.Max(0, (tier2H - backupBtn.Height) / 2);
            openFolderBtn.Margin = new Padding(0, t2BtnTop, ThemeManager.S(6), 0);
            browseBtn.Margin = new Padding(0, t2BtnTop, ThemeManager.S(6), 0);
            scanBtn.Margin = new Padding(0, t2BtnTop, ThemeManager.S(6), 0);
            backupBtn.Margin = new Padding(0, t2BtnTop, 0, 0);

            pathTextBox.Location = new Point(ThemeManager.S(12), Math.Max(0, (tier2H - pathTextBox.PreferredHeight) / 2));
            pathTextBox.Width = Math.Max(100, pathSlot.Width - ThemeManager.S(24));
            pathSlot.Resize += delegate
            {
                pathTextBox.Location = new Point(ThemeManager.S(12), Math.Max(0, (pathSlot.Height - pathTextBox.PreferredHeight) / 2));
                pathTextBox.Width = Math.Max(60, pathSlot.Width - ThemeManager.S(24));
            };

            tier2.Controls.Add(pathSlot);
            pathSlot.BringToFront();

            // javaw warning banner
            javaBannerContainer = new Panel();
            javaBannerContainer.Dock = DockStyle.Top;
            javaBannerContainer.Padding = ThemeManager.SPad(14, 0, 14, 6);
            javaBannerContainer.Visible = false;
            Controls.Add(javaBannerContainer);
            javaBannerContainer.BringToFront();

            javaBannerWrap = new RoundedCardPanel();
            javaBannerWrap.Dock = DockStyle.Fill;
            javaBannerWrap.Radius = 8;
            javaBannerWrap.Padding = ThemeManager.SPad(14, 6, 14, 6);
            javaBannerContainer.Controls.Add(javaBannerWrap);

            javaBannerLabel = new Label();
            javaBannerLabel.Text = "⚠ 检测到 Minecraft (javaw.exe) 还在运行，换房主或转地图前请先关掉游戏。";
            javaBannerLabel.Font = ThemeManager.BodyBoldFont;
            javaBannerLabel.Dock = DockStyle.Fill;
            javaBannerLabel.TextAlign = ContentAlignment.MiddleLeft;
            javaBannerWrap.Controls.Add(javaBannerLabel);
            javaBannerContainer.Height = Math.Max(ThemeManager.S(42), javaBannerLabel.PreferredHeight + ThemeManager.S(20));

            // Body panel: Left SidebarNav + Right content host
            bodyPanel = new Panel();
            bodyPanel.Dock = DockStyle.Fill;
            Controls.Add(bodyPanel);
            bodyPanel.BringToFront();

            sidebar = new SidebarNav();
            sidebar.Dock = DockStyle.Left;
            sidebar.Items.Add(new SidebarNavItem("⌂", "首页向导", "选场景一步步走"));
            sidebar.Items.Add(new SidebarNavItem("⇄", "房主交接", "角色与进度"));
            sidebar.Items.Add(new SidebarNavItem("⊞", "地图迁移", "搬自己的地图"));
            sidebar.Items.Add(new SidebarNavItem("↗", "分享地图", "导出给队友"));
            sidebar.FitWidthToItems(166);
            sidebar.SelectedIndexChanged += delegate { SwitchPage(sidebar.SelectedIndex); };
            bodyPanel.Controls.Add(sidebar);

            contentHost = new Panel();
            contentHost.Dock = DockStyle.Fill;
            bodyPanel.Controls.Add(contentHost);
            contentHost.BringToFront();

            wizardView = new WizardView();
            wizardView.Dock = DockStyle.Fill;
            wizardView.NavigateRequested += OnWizardNavigateRequested;
            wizardView.BackupRequested += delegate { ShowBackupManagerDialog(); };
            contentHost.Controls.Add(wizardView);

            hostView = new HostReplaceView(
                hostService,
                ShowToast,
                delegate { ReloadWorkspaceAsync(); });
            hostView.Dock = DockStyle.Fill;
            hostView.Visible = false;
            contentHost.Controls.Add(hostView);

            xaeroView = new XaeroConvertView(
                xaeroService,
                ShowToast,
                delegate { ReloadWorkspaceAsync(); },
                SetHeaderBusy);
            xaeroView.Dock = DockStyle.Fill;
            xaeroView.Visible = false;
            contentHost.Controls.Add(xaeroView);
            shareView = new XaeroConvertView(xaeroService, ShowToast, null, SetHeaderBusy);
            shareView.Dock = DockStyle.Fill;
            shareView.Visible = false;
            contentHost.Controls.Add(shareView);
            shareView.ApplyPreset(ConversionDirection.HostToGuest, ConversionOutputMode.CopyPreserveSource,true);
            hostView.SetBusy = SetHeaderBusy;
            hostView.WorldChanged = wizardView.ResetStepStatuses;
            xaeroView.MapChanged = wizardView.ResetMapStatus;
            hostView.WorldInspected = wizardView.UpdateHostState;
            hostView.OperationCompleted = delegate(HostAction action)
            {
                wizardView.MarkHostCompleted(action == HostAction.Bind ? "已指定" :
                    action == HostAction.Unbind ? "已解除" : action == HostAction.RestoreSelf ? "已恢复本人" :
                    action == HostAction.Sync ? "已同步" : "已换主");
                RefreshWorkspaceAfterMutation(hostView);
            };
            xaeroView.OperationCompleted = delegate(ConversionDirection dir, bool skipped)
            {
                wizardView.MarkMapCompleted(dir, skipped ? "部分跳过" : "已完成");
                RefreshWorkspaceAfterMutation(xaeroView);
            };
            shareView.OperationCompleted = delegate(ConversionDirection dir, bool skipped)
            {
                RefreshWorkspaceAfterMutation(shareView);
            };
            hostView.ContinueMap = delegate(string path, bool receive)
            {
                xaeroView.ApplyPreset(receive ? ConversionDirection.GuestToHost : ConversionDirection.HostToGuest,
                    ConversionOutputMode.CopyPreserveSource,false);
                xaeroView.MatchWorld(path, receive);
                SelectPage(2);
            };

            // Toast banner overlay
            toastBanner = new ToastBanner();
            Controls.Add(toastBanner);
            toastBanner.BringToFront();

            // Drag & drop overlay
            dragOverlay = new DragOverlayPanel();
            dragOverlay.Dock = DockStyle.Fill;
            dragOverlay.Visible = false;
            Controls.Add(dragOverlay);

            ResumeLayout(false);
            ApplyTheme(ThemeManager.Current);

            Shown += delegate
            {
                ReloadWorkspaceAsync();
                PollJavaRunningAsync();
                javaCheckTimer.Start();
            };
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if(operationBusy) { e.Cancel=true; ShowToast("请等当前操作结束，或先取消转换",PillVariant.Warning); return; }
                javaCheckTimer.Stop();
            };
        }

        private static MaterialButton MakeTopActionButton(string text, MaterialButtonStyle style, int minLogicalWidth)
        {
            MaterialButton btn = new MaterialButton();
            btn.ButtonStyle = style;
            btn.Font = ThemeManager.CaptionBoldFont;
            btn.CornerRadius = 15;
            btn.Text = text;
            btn.FitWidth(minLogicalWidth, 12, 30);
            return btn;
        }

        internal void SelectPage(int index)
        {
            sidebar.SelectedIndex = index;
            SwitchPage(index);
        }

        internal void SetDarkTheme(bool dark)
        {
            ThemeManager.SetDark(dark);
        }

        private void SwitchPage(int index)
        {
            wizardView.Visible = (index == 0);
            hostView.Visible = (index == 1);
            xaeroView.Visible = (index == 2);
            shareView.Visible = (index == 3);
            if(index!=1) hostView.ReceivingHost=null;
        }

        private void OnWizardNavigateRequested(object sender, WizardNavigateEventArgs e)
        {
            if (e.GoToHost)
            {
                hostView.ReceivingHost=wizardView.ActiveScenario==WizardScenario.NewHostTakeover;
                SelectPage(1);
                return;
            }
            if(e.CustomExport) { SelectPage(3); return; }
            xaeroView.ApplyPreset(e.Direction, e.OutputMode, e.CustomExport);
            SelectPage(2);
        }

        private void OnThemeChanged(object sender, EventArgs e)
        {
            ApplyTheme(ThemeManager.Current);
        }

        private void ApplyTheme(ThemePalette palette)
        {
            ThemeManager.ApplyTitleBarTheme(this);
            BackColor = palette.CanvasBg;
            ForeColor = palette.TextPrimary;

            headerWrap.BackColor = palette.CanvasBg;
            headerCard.ApplyTheme(palette);
            Color hFill = headerCard.GetEffectiveFillColor(palette);
            foreach (Control c in headerCard.Controls) c.BackColor = hFill;
            foreach (Control c in headerCard.Controls[0].Controls) c.BackColor = hFill;
            foreach (Control c in headerCard.Controls[0].Controls[0].Controls) c.BackColor = hFill;
            foreach (Control c in headerCard.Controls[0].Controls[1].Controls)
            {
                if (!(c is RoundedCardPanel)) c.BackColor = hFill;
            }
            appTitleLabel.BackColor = hFill;
            appTitleLabel.ForeColor = palette.TextPrimary;
            versionPill.ApplyTheme(palette);
            modePill.ApplyTheme(palette);
            refreshBtn.ApplyTheme(palette);
            themeToggleBtn.Text = palette.IsDark ? "浅色" : "深色";
            themeToggleBtn.ApplyTheme(palette);

            pathSlot.CustomFillOverride = palette.InputBg;
            pathSlot.CustomBorderOverride = palette.InputBorder;
            pathSlot.ApplyTheme(palette);
            pathTextBox.BackColor = palette.InputBg;
            pathTextBox.ForeColor = palette.TextSecondary;
            openFolderBtn.ApplyTheme(palette);
            browseBtn.ApplyTheme(palette);
            scanBtn.ApplyTheme(palette);
            backupBtn.ApplyTheme(palette);

            javaBannerContainer.BackColor = palette.CanvasBg;
            javaBannerWrap.CustomFillOverride = palette.DangerBg;
            javaBannerWrap.CustomBorderOverride = ThemeManager.LerpColor(palette.DangerBg, palette.Danger, 0.45f);
            javaBannerWrap.ApplyTheme(palette);
            javaBannerLabel.BackColor = palette.DangerBg;
            javaBannerLabel.ForeColor = palette.Danger;

            bodyPanel.BackColor = palette.CanvasBg;
            contentHost.BackColor = palette.CanvasBg;
            sidebar.ApplyTheme(palette);
            wizardView.ApplyTheme(palette);
            hostView.ApplyTheme(palette);
            xaeroView.ApplyTheme(palette);
            shareView.ApplyTheme(palette);
            toastBanner.ApplyTheme(palette);
            dragOverlay.Invalidate();
        }

        private void SetHeaderBusy(bool busy)
        {
            operationBusy=busy;
            AllowDrop=!busy;
            sidebar.Enabled=!busy;
            refreshBtn.Enabled = !busy;
            browseBtn.Enabled = !busy;
            scanBtn.Enabled = !busy;
            backupBtn.Enabled = !busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void UpdateHeaderWorkspaceDisplay()
        {
            modePill.Text = workspace.ModeLabel + (workspace.HasXaero ? " · " + workspace.LayoutLabel : "");
            if (workspace.Mode == WorkspaceMode.NotFound)
            {
                modePill.Variant = PillVariant.Warning;
                pathTextBox.Text = "未定位到有效目录。把游戏目录（如 .minecraft\\versions\\<整合包名>\\）、saves\\<世界>\\ 或 xaero\\ 拖进来，或点右侧「切换目录」。";
                tip.SetToolTip(pathTextBox, string.Empty);
                openFolderBtn.Enabled = false;
            }
            else
            {
                modePill.Variant = workspace.Layout != null && workspace.Layout.Kind == XaeroLayoutKind.MixedConflict
                    ? PillVariant.Warning : PillVariant.Success;
                pathTextBox.Text = workspace.DisplayRoot;
                tip.SetToolTip(pathTextBox, workspace.DisplayRoot);
                openFolderBtn.Enabled = Directory.Exists(workspace.DisplayRoot);
            }
            modePill.FitToText(68, 10, 22);
        }

        internal void ReloadWorkspaceSyncForTest(WorkspaceContext ctx)
        {
            workspace = ctx ?? new WorkspaceContext();
            UpdateHeaderWorkspaceDisplay();
            List<string> worldPaths = hostService.GetWorldSaves(workspace);
            string[] xaeroSaves = workspace.HasXaero ? xaeroService.GetSaveNames(workspace.XaeroRoot) : new string[0];
            List<MultiplayerTemplate> templates = XaeroTemplateScanner.ScanMultiplayerTemplates(
                workspace.XaeroRoot, workspace.ServersDatPath);
            lastSaveCount = worldPaths.Count;
            lastXaeroCount = xaeroSaves.Length;
            wizardView.UpdateEnvironment(workspace, lastSaveCount, lastXaeroCount, currentJavaRunning);
            hostView.LoadWorkspace(workspace, worldPaths, true);
            xaeroView.LoadWorkspace(workspace, worldPaths, xaeroSaves, templates);
            shareView.LoadWorkspace(workspace, worldPaths, xaeroSaves, templates);
        }

        private void ReloadWorkspaceAsync()
        {
            ReloadWorkspaceAsync(null);
        }

        private void RefreshWorkspaceAfterMutation(Control mutatedView)
        {
            ReloadWorkspaceAsync(mutatedView);
        }

        private void ReloadWorkspaceAsync(Control skipView)
        {
            UpdateHeaderWorkspaceDisplay();
            if (skipView != hostView) hostView.InvalidatePreview(true);
            int gen = Interlocked.Increment(ref reloadGeneration);
            WorkspaceContext ctxCopy = workspace;

            ThreadPool.QueueUserWorkItem(delegate
            {
                List<string> worldPaths = hostService.GetWorldSaves(ctxCopy);
                string[] xaeroSaves = ctxCopy.HasXaero
                    ? xaeroService.GetSaveNames(ctxCopy.XaeroRoot)
                    : new string[0];
                List<MultiplayerTemplate> templates = XaeroTemplateScanner.ScanMultiplayerTemplates(
                    ctxCopy.XaeroRoot, ctxCopy.ServersDatPath);
                bool javaRunning = WorkspaceLocator.IsMinecraftJavaRunning();

                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        if (IsDisposed || gen != reloadGeneration) return;
                        currentJavaRunning = javaRunning;
                        javaBannerContainer.Visible = javaRunning;
                        lastSaveCount = worldPaths.Count;
                        lastXaeroCount = xaeroSaves.Length;
                        wizardView.UpdateEnvironment(ctxCopy, lastSaveCount, lastXaeroCount, currentJavaRunning);
                        if (skipView != hostView) hostView.LoadWorkspace(ctxCopy, worldPaths, false);
                        if (skipView != xaeroView) xaeroView.LoadWorkspace(ctxCopy, worldPaths, xaeroSaves, templates);
                        if (skipView != shareView) shareView.LoadWorkspace(ctxCopy, worldPaths, xaeroSaves, templates);
                    }));
                }
                catch (ObjectDisposedException)
                {
                }
            });
        }

        private void PollJavaRunningAsync()
        {
            if (Interlocked.CompareExchange(ref javaCheckInFlight, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool running = false;
                try
                {
                    running = WorkspaceLocator.IsMinecraftJavaRunning();
                }
                finally
                {
                    Interlocked.Exchange(ref javaCheckInFlight, 0);
                }
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        if (IsDisposed) return;
                        if (currentJavaRunning != running)
                        {
                            currentJavaRunning = running;
                            javaBannerContainer.Visible = running;
                            wizardView.UpdateEnvironment(workspace, lastSaveCount, lastXaeroCount, currentJavaRunning);
                        }
                    }));
                }
                catch (ObjectDisposedException)
                {
                }
            });
        }

        private void OpenCurrentWorkspaceFolder()
        {
            if (workspace != null && !string.IsNullOrEmpty(workspace.DisplayRoot) && Directory.Exists(workspace.DisplayRoot))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + workspace.DisplayRoot + "\""));
            }
        }

        private void BrowseWorkspace()
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择 MC 版本根目录（如 .minecraft\\versions\\<整合包名>\\）、saves\\<世界>\\ 或 Xaero 地图目录（含经典双根）";
                if (!string.IsNullOrEmpty(workspace.DisplayRoot) && Directory.Exists(workspace.DisplayRoot))
                {
                    dlg.SelectedPath = workspace.DisplayRoot;
                }
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    workspace = WorkspaceLocator.Resolve(dlg.SelectedPath);
                    wizardView.ResetStepStatuses();
                    ReloadWorkspaceAsync();
                    ShowToast("已切换到：" + Path.GetFileName(workspace.DisplayRoot), PillVariant.Success);
                }
            }
        }

        private void ScanLauncherRootsAsync()
        {
            scanBtn.Enabled = false;
            ShowToast("正在附近目录和 .minecraft\\versions 中查找整合包…", PillVariant.Info);
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;

            ThreadPool.QueueUserWorkItem(delegate
            {
                List<string> found = WorkspaceLocator.DiscoverLauncherVersionRoots(baseDir);
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        if (IsDisposed) return;
                        scanBtn.Enabled = true;
                        ShowLauncherPicker(found);
                    }));
                }
                catch (ObjectDisposedException)
                {
                }
            });
        }

        private void ShowLauncherPicker(List<string> found)
        {
            if (found == null || found.Count == 0)
            {
                ShowToast("附近没找到整合包目录，可以点「切换目录」手动选", PillVariant.Warning);
                return;
            }

            ThemePalette p = ThemeManager.Current;
            using (Form picker = new Form())
            {
                picker.Text = "选择扫描到的游戏目录";
                picker.AutoScaleMode = AutoScaleMode.None;
                picker.StartPosition = FormStartPosition.CenterParent;
                picker.Size = ThemeManager.SSize(680, 400);
                picker.MinimumSize = ThemeManager.SSize(520, 300);
                picker.BackColor = p.CanvasBg;
                picker.ForeColor = p.TextPrimary;
                picker.Font = ThemeManager.BodyFont;
                picker.Padding = ThemeManager.SPad(16);
                ThemeManager.ApplyTitleBarTheme(picker);

                TableLayoutPanel grid = new TableLayoutPanel();
                grid.Dock = DockStyle.Fill;
                grid.ColumnCount = 1;
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                grid.RowCount = 3;
                grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
                grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                Label hint = new Label();
                hint.Text = string.Format("找到 {0} 个游戏目录，选一个点「打开」：", found.Count);
                hint.AutoSize = true;
                hint.Margin = ThemeManager.SPad(0, 0, 0, 8);
                hint.ForeColor = p.TextSecondary;
                grid.Controls.Add(hint, 0, 0);

                RoundedCardPanel listWrap = new RoundedCardPanel();
                listWrap.Dock = DockStyle.Fill;
                listWrap.Radius = 8;
                listWrap.Padding = ThemeManager.SPad(6, 4, 6, 4);
                listWrap.CustomFillOverride = p.InputBg;
                listWrap.CustomBorderOverride = p.InputBorder;
                listWrap.ApplyTheme(p);

                ListBox list = new ListBox();
                list.Dock = DockStyle.Fill;
                list.Font = ThemeManager.MonoFont;
                list.BackColor = p.InputBg;
                list.ForeColor = p.TextPrimary;
                list.ItemHeight = Math.Max(ThemeManager.S(24), ThemeManager.MonoFont.Height + ThemeManager.S(6));
                list.HorizontalScrollbar = true;
                list.BorderStyle = BorderStyle.None;
                foreach (string path in found) list.Items.Add(path);
                if (list.Items.Count > 0) list.SelectedIndex = 0;
                listWrap.Controls.Add(list);
                grid.Controls.Add(listWrap, 0, 1);

                Panel btnRow = new Panel();
                btnRow.Dock = DockStyle.Top;
                btnRow.Padding = ThemeManager.SPad(0, 10, 0, 0);

                MaterialButton cancelBtn = new MaterialButton();
                cancelBtn.ButtonStyle = MaterialButtonStyle.Outlined;
                cancelBtn.CornerRadius = 17;
                cancelBtn.Text = "取消";
                cancelBtn.FitWidth(82, 16, 34);
                cancelBtn.Dock = DockStyle.Right;
                cancelBtn.Click += delegate { picker.DialogResult = DialogResult.Cancel; picker.Close(); };
                btnRow.Controls.Add(cancelBtn);

                Panel sp = new Panel();
                sp.Dock = DockStyle.Right;
                sp.Width = ThemeManager.S(8);
                btnRow.Controls.Add(sp);

                MaterialButton okBtn = new MaterialButton();
                okBtn.ButtonStyle = MaterialButtonStyle.Filled;
                okBtn.CornerRadius = 17;
                okBtn.Text = "使用所选目录";
                okBtn.FitWidth(116, 16, 34);
                okBtn.Dock = DockStyle.Right;
                okBtn.Click += delegate { picker.DialogResult = DialogResult.OK; picker.Close(); };
                btnRow.Controls.Add(okBtn);
                btnRow.Height = okBtn.Height + ThemeManager.S(10);

                list.DoubleClick += delegate { picker.DialogResult = DialogResult.OK; picker.Close(); };
                grid.Controls.Add(btnRow, 0, 2);
                picker.Controls.Add(grid);

                if (picker.ShowDialog(this) == DialogResult.OK && list.SelectedItem != null)
                {
                    workspace = WorkspaceLocator.Resolve(list.SelectedItem.ToString());
                    wizardView.ResetStepStatuses();
                    ReloadWorkspaceAsync();
                    ShowToast("已切换到：" + Path.GetFileName(workspace.DisplayRoot), PillVariant.Success);
                }
            }
        }

        internal Form CreateBackupManagerDialog(bool forLayoutTest)
        {
            return new BackupManagerDialog(restoreService, workspace, forLayoutTest);
        }

        private void ShowBackupManagerDialog()
        {
            using (BackupManagerDialog dlg = new BackupManagerDialog(restoreService, workspace, false))
            {
                dlg.ShowDialog(this);
                if (dlg.WasMutated)
                {
                    ReloadWorkspaceAsync();
                    wizardView.ResetStepStatuses();
                    ShowToast("已刷新工作区状态", PillVariant.Info);
                }
            }
        }

        public void ShowToast(string message, PillVariant variant)
        {
            if (IsDisposed) return;
            toastBanner.ShowToast(this, message, variant);
        }

        private static bool CanDropWorkspace(string[] paths)
        {
            return paths != null && paths.Length == 1 && (Directory.Exists(paths[0]) ||
                (File.Exists(paths[0]) && string.Equals(Path.GetFileName(paths[0]), "xaerowaypoints.txt", StringComparison.OrdinalIgnoreCase)));
        }

        private void MainFormDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] paths = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (CanDropWorkspace(paths))
                {
                    e.Effect = DragDropEffects.Link;
                    dragOverlay.Visible = true;
                    dragOverlay.BringToFront();
                    return;
                }
            }
            e.Effect = DragDropEffects.None;
        }

        private void MainFormDragLeave(object sender, EventArgs e)
        {
            dragOverlay.Visible = false;
        }

        private void MainFormDragDrop(object sender, DragEventArgs e)
        {
            dragOverlay.Visible = false;
            string[] paths = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (CanDropWorkspace(paths))
            {
                var resolved = WorkspaceLocator.Resolve(paths[0]);
                if (resolved.Mode == WorkspaceMode.NotFound)
                {
                    ShowToast("未识别此目录，请拖入含 level.dat 的完整世界文件夹。",PillVariant.Warning);
                    return;
                }
                workspace = resolved;
                wizardView.ResetStepStatuses();
                ReloadWorkspaceAsync();
                if (workspace.XaeroNotice != null) ShowToast(workspace.XaeroNotice, PillVariant.Warning);
                else ShowToast("已拖入目录：" + Path.GetFileName(workspace.DisplayRoot), PillVariant.Success);
            }
        }

        internal sealed class DragOverlayPanel : Control
        {
            public DragOverlayPanel()
            {
                DoubleBuffered = true;
                SetStyle(ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint |
                         ControlStyles.ResizeRedraw, true);
                UpdateStyles();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                ThemePalette p = ThemeManager.Current;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

                using (SolidBrush bg = new SolidBrush(p.DragOverlayTint))
                {
                    g.FillRectangle(bg, ClientRectangle);
                }

                float inset = ThemeManager.SF(24f);
                RectangleF frame = new RectangleF(inset, inset, Width - inset * 2f, Height - inset * 2f);
                using (GraphicsPath path = ThemeManager.CreateRoundedRect(frame, ThemeManager.SF(16f)))
                using (Pen pen = new Pen(p.Primary, ThemeManager.SF(2.5f)))
                {
                    pen.DashStyle = DashStyle.Dash;
                    g.DrawPath(pen, path);
                }

                TextRenderer.DrawText(
                    g,
                    "松开鼠标，切换到这个游戏目录",
                    ThemeManager.AppTitleFont,
                    ClientRectangle,
                    p.Primary,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
    }
}
