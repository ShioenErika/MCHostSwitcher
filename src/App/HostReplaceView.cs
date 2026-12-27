using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MCHostSwitcher.Core;

namespace MCHostSwitcher.UI
{
    internal sealed class HostReplaceView : Panel, IThemeable
    {
        private readonly HostReplaceService hostService;
        private readonly Action<string, PillVariant> toastCallback;
        private readonly Action workspaceChangedCallback;

        private WorkspaceContext workspace;
        private WorldHostSnapshot currentSnapshot;
        private int inspectGeneration;
        private bool suppressWorldSelection;
        private readonly ToolTip tip;

        private readonly TableLayoutPanel rootLayout;
        private readonly RoundedCardPanel topCard;
        private readonly Label saveLbl;
        private readonly WideDropDownComboBox worldCombo;
        private readonly Label searchLbl;
        private readonly TextBox searchText;
        private readonly MaterialButton loadCacheBtn;
        private readonly Panel pillWrap;
        private readonly Label hostInfoLabel;
        private readonly StatusPill syncStatusPill;

        private readonly RoundedCardPanel listCard;
        private readonly DoubleBufferedListView playerList;
        private readonly ImageList rowHeightImgList;
        private readonly RoundedCardPanel detailStrip;
        private readonly Label detailUuidLabel;
        private readonly TextBox detailUuidValue;
        private readonly MaterialButton copyUuidBtn;
        private readonly Label detailMetaLabel;

        private readonly Panel actionBar;
        private readonly FlowLayoutPanel actionBtnFlow;
        private readonly MaterialButton replaceBtn;
        private readonly MaterialButton syncOnlyBtn;
        private readonly MaterialButton restoreSelfBtn;
        private bool writing;
        internal Action<bool> SetBusy { get; set; }

        private readonly RoundedCardPanel logCard;
        private readonly Label logTitleLabel;
        private readonly MaterialButton copyLogBtn;
        private readonly MaterialButton clearLogBtn;
        private readonly RichTextBox logBox;

        internal Action<string, bool> ContinueMap { get; set; }
        internal Action WorldChanged { get; set; }
        internal Action<bool> OperationCompleted { get; set; }
        internal bool? ReceivingHost { get; set; }
        internal WideDropDownComboBox WorldCombo { get { return worldCombo; } }
        internal DoubleBufferedListView PlayerListView { get { return playerList; } }

        public HostReplaceView(
            HostReplaceService service,
            Action<string, PillVariant> showToast,
            Action onWorkspaceMutated)
        {
            hostService = service;
            toastCallback = showToast;
            workspaceChangedCallback = onWorkspaceMutated;
            tip = new ToolTip();
            tip.InitialDelay = 250;
            tip.AutoPopDelay = 12000;

            Padding = ThemeManager.SPad(20, 14, 20, 16);
            DoubleBuffered = true;

            rootLayout = new TableLayoutPanel();
            rootLayout.Dock = DockStyle.Fill;
            rootLayout.ColumnCount = 1;
            rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            rootLayout.RowCount = 4;
            rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, ThemeManager.S(108)));
            Controls.Add(rootLayout);

            // Top card: save selector + search + current host summary
            topCard = new RoundedCardPanel();
            topCard.Dock = DockStyle.Top;
            topCard.AutoSize = true;
            topCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            topCard.Padding = ThemeManager.SPad(14, 10, 14, 10);
            topCard.Margin = ThemeManager.SPad(0, 0, 0, 10);

            TableLayoutPanel topGrid = new TableLayoutPanel();
            topGrid.Dock = DockStyle.Top;
            topGrid.AutoSize = true;
            topGrid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            topGrid.ColumnCount = 5;
            topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
            topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
            topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            topGrid.RowCount = 2;
            topGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            topGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            saveLbl = new Label();
            saveLbl.Text = "存档";
            saveLbl.Font = ThemeManager.BodyBoldFont;
            saveLbl.AutoSize = true;
            saveLbl.Anchor = AnchorStyles.Left;
            saveLbl.Margin = ThemeManager.SPad(0, 0, 6, 0);
            topGrid.Controls.Add(saveLbl, 0, 0);

            worldCombo = new WideDropDownComboBox();
            worldCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            worldCombo.Dock = DockStyle.Fill;
            worldCombo.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            worldCombo.Margin = ThemeManager.SPad(0, 2, 14, 2);
            worldCombo.SelectedIndexChanged += delegate
            {
                if (suppressWorldSelection) return;
                if (WorldChanged != null) WorldChanged();
                InspectSelectedWorldAsync(true);
            };
            topGrid.Controls.Add(worldCombo, 1, 0);

            searchLbl = new Label();
            searchLbl.Text = "筛选";
            searchLbl.Font = ThemeManager.BodyBoldFont;
            searchLbl.AutoSize = true;
            searchLbl.Anchor = AnchorStyles.Left;
            searchLbl.Margin = ThemeManager.SPad(0, 0, 6, 0);
            topGrid.Controls.Add(searchLbl, 2, 0);

            searchText = new TextBox();
            searchText.Font = ThemeManager.BodyFont;
            searchText.Dock = DockStyle.Fill;
            searchText.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            searchText.Margin = ThemeManager.SPad(0, 2, 10, 2);
            searchText.TextChanged += delegate { PopulatePlayerList(); };
            topGrid.Controls.Add(searchText, 3, 0);

            loadCacheBtn = new MaterialButton();
            loadCacheBtn.ButtonStyle = MaterialButtonStyle.Outlined;
            loadCacheBtn.Font = ThemeManager.CaptionBoldFont;
            loadCacheBtn.Text = "加载 usercache";
            loadCacheBtn.FitWidth(120, 14, 30);
            loadCacheBtn.Anchor = AnchorStyles.Right;
            loadCacheBtn.Margin = ThemeManager.SPad(0, 1, 0, 1);
            loadCacheBtn.Click += delegate { LoadManualUserCacheFlow(); };
            topGrid.Controls.Add(loadCacheBtn, 4, 0);

            Panel infoRow = new Panel();
            infoRow.Dock = DockStyle.Top;
            infoRow.Height = Math.Max(ThemeManager.S(32), ThemeManager.BodyFont.Height + ThemeManager.S(12));
            infoRow.Margin = ThemeManager.SPad(0, 6, 0, 0);
            topGrid.Controls.Add(infoRow, 0, 1);
            topGrid.SetColumnSpan(infoRow, 5);

            pillWrap = new Panel();
            pillWrap.Dock = DockStyle.Right;
            pillWrap.Width = ThemeManager.S(160);

            syncStatusPill = new StatusPill();
            syncStatusPill.Text = "未选择存档";
            syncStatusPill.Variant = PillVariant.Neutral;
            syncStatusPill.FitToText(80, 10, 24);
            syncStatusPill.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            pillWrap.Controls.Add(syncStatusPill);
            infoRow.Controls.Add(pillWrap);

            hostInfoLabel = new Label();
            hostInfoLabel.Text = "当前未选择存档";
            hostInfoLabel.Font = ThemeManager.BodyFont;
            hostInfoLabel.Dock = DockStyle.Fill;
            hostInfoLabel.TextAlign = ContentAlignment.MiddleLeft;
            hostInfoLabel.AutoEllipsis = true;
            infoRow.Controls.Add(hostInfoLabel);
            hostInfoLabel.BringToFront();

            SetSyncPill("未选择存档", PillVariant.Neutral);

            topCard.Controls.Add(topGrid);
            rootLayout.Controls.Add(topCard, 0, 0);

            // Middle card: player ListView + detail strip
            listCard = new RoundedCardPanel();
            listCard.Dock = DockStyle.Fill;
            listCard.Padding = ThemeManager.SPad(12, 10, 12, 10);
            listCard.Margin = ThemeManager.SPad(0, 0, 0, 8);

            TableLayoutPanel listLayout = new TableLayoutPanel();
            listLayout.Dock = DockStyle.Fill;
            listLayout.ColumnCount = 1;
            listLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            listLayout.RowCount = 2;
            listLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            listLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            rowHeightImgList = new ImageList();
            rowHeightImgList.ImageSize = new Size(1, Math.Max(ThemeManager.S(34), ThemeManager.BodyFont.Height + ThemeManager.S(14)));

            playerList = new DoubleBufferedListView();
            playerList.Dock = DockStyle.Fill;
            playerList.Margin = ThemeManager.SPad(0, 0, 0, 8);
            playerList.View = View.Details;
            playerList.FullRowSelect = true;
            playerList.MultiSelect = false;
            playerList.HideSelection = false;
            playerList.BorderStyle = BorderStyle.None;
            playerList.Font = ThemeManager.BodyFont;
            playerList.SmallImageList = rowHeightImgList;
            playerList.OwnerDraw = true;
            playerList.DrawColumnHeader += OnDrawColumnHeader;
            playerList.DrawItem += OnDrawItem;
            playerList.DrawSubItem += OnDrawSubItem;
            playerList.SelectedIndexChanged += delegate { UpdateDetailStrip(); };

            playerList.Columns.Add("玩家名", ThemeManager.S(118));
            playerList.Columns.Add("账号类型", ThemeManager.S(92));
            playerList.Columns.Add("等级", ThemeManager.S(58));
            playerList.Columns.Add("背包条目", ThemeManager.S(84));
            playerList.Columns.Add("维度", ThemeManager.S(154));
            playerList.Columns.Add("坐标", ThemeManager.S(144));
            playerList.Columns.Add("备注", ThemeManager.S(92));
            playerList.ClientSizeChanged += delegate
            {
                int width = Math.Max(200, playerList.ClientSize.Width - 4);
                int[] weights = width < ThemeManager.S(760)
                    ? new int[] { 16, 15, 14, 13, 15, 13, 14 }
                    : new int[] { 18, 13, 11, 11, 17, 16, 14 };
                int used = 0;
                for (int i = 0; i < weights.Length; i++)
                {
                    int w = (i == weights.Length - 1) ? Math.Max(40, width - used) : (width * weights[i] / 100);
                    used += w;
                    if (playerList.Columns[i].Width != w) playerList.Columns[i].Width = w;
                }
            };
            listLayout.Controls.Add(playerList, 0, 0);

            detailStrip = new RoundedCardPanel();
            detailStrip.Dock = DockStyle.Top;
            detailStrip.AutoSize = false;
            detailStrip.UseSubtleFill = true;
            detailStrip.Radius = 8;
            detailStrip.Padding = ThemeManager.SPad(12, 8, 12, 10);
            detailStrip.Margin = new Padding(0);

            TableLayoutPanel detailGrid = new TableLayoutPanel();
            detailGrid.Dock = DockStyle.Fill;
            detailGrid.AutoSize = false;
            detailStrip.Height = Math.Max(ThemeManager.S(78), ThemeManager.MonoFont.Height + ThemeManager.CaptionFont.Height * 2 + ThemeManager.S(34));
            detailGrid.ColumnCount = 3;
            detailGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            detailGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            detailGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            detailGrid.RowCount = 2;
            detailGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, Math.Max(ThemeManager.S(32), ThemeManager.CaptionBoldFont.Height + ThemeManager.S(16))));
            detailGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            detailUuidLabel = new Label();
            detailUuidLabel.Text = "选中玩家 UUID：";
            detailUuidLabel.Font = ThemeManager.CaptionBoldFont;
            detailUuidLabel.AutoSize = true;
            detailUuidLabel.Anchor = AnchorStyles.Left;
            detailUuidLabel.Margin = ThemeManager.SPad(0, 0, 6, 4);
            detailGrid.Controls.Add(detailUuidLabel, 0, 0);

            detailUuidValue = new TextBox();
            detailUuidValue.ReadOnly = true;
            detailUuidValue.BorderStyle = BorderStyle.None;
            detailUuidValue.Font = ThemeManager.MonoFont;
            detailUuidValue.Dock = DockStyle.Fill;
            detailUuidValue.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            detailUuidValue.Margin = ThemeManager.SPad(0, 2, 10, 4);
            detailUuidValue.Text = "在上方列表中点选一名玩家查看完整信息";
            detailGrid.Controls.Add(detailUuidValue, 1, 0);

            copyUuidBtn = new MaterialButton();
            copyUuidBtn.ButtonStyle = MaterialButtonStyle.Outlined;
            copyUuidBtn.Font = ThemeManager.CaptionBoldFont;
            copyUuidBtn.CornerRadius = 14;
            copyUuidBtn.Text = "复制 UUID";
            copyUuidBtn.FitWidth(86, 12, 28);
            copyUuidBtn.Anchor = AnchorStyles.Right;
            copyUuidBtn.Margin = ThemeManager.SPad(0, 0, 0, 4);
            copyUuidBtn.Enabled = false;
            copyUuidBtn.Click += CopySelectedUuid;
            detailGrid.Controls.Add(copyUuidBtn, 2, 0);

            detailMetaLabel = new Label();
            detailMetaLabel.Text = "维度：-   |   坐标：-   |   文件：-";
            detailMetaLabel.Font = ThemeManager.CaptionFont;
            detailMetaLabel.AutoSize = false;
            detailMetaLabel.Dock = DockStyle.Fill;
            detailMetaLabel.TextAlign = ContentAlignment.MiddleLeft;
            detailMetaLabel.AutoEllipsis = true;
            detailMetaLabel.Margin = ThemeManager.SPad(0, 2, 0, 0);
            detailGrid.Controls.Add(detailMetaLabel, 0, 1);
            detailGrid.SetColumnSpan(detailMetaLabel, 3);

            detailMetaLabel.Cursor = Cursors.Hand;
            detailMetaLabel.Click += delegate
            {
                if (playerList.SelectedItems.Count == 0) return;
                PlayerRecord rec = (PlayerRecord)playerList.SelectedItems[0].Tag;
                HostReviewDialog.Confirm(this, "玩家详情", rec.DisplayName + "\n" + rec.EffectiveUuid +
                    "\n" + detailMetaLabel.Text + "\n\n" + rec.FilePath, "关闭");
            };
            detailStrip.Controls.Add(detailGrid);
            listLayout.Controls.Add(detailStrip, 0, 1);
            listCard.Controls.Add(listLayout);
            rootLayout.Controls.Add(listCard, 0, 1);

            // Action bar (single Filled primary button, exact non-recursive height)
            actionBar = new Panel();
            actionBar.Dock = DockStyle.Top;
            actionBar.AutoSize = false;
            actionBar.Padding = ThemeManager.SPad(0, 2, 0, 8);
            actionBar.Margin = new Padding(0);

            actionBtnFlow = new FlowLayoutPanel();
            actionBtnFlow.Dock = DockStyle.Fill;
            actionBtnFlow.AutoSize = false;
            actionBtnFlow.WrapContents = true;
            actionBtnFlow.Margin = new Padding(0);

            replaceBtn = new MaterialButton();
            replaceBtn.ButtonStyle = MaterialButtonStyle.Filled;
            replaceBtn.CornerRadius = 18;
            replaceBtn.Text = "换成选中玩家";
            replaceBtn.FitWidth(126, 14, 36);
            replaceBtn.Margin = ThemeManager.SPad(0, 2, 10, 2);
            replaceBtn.Enabled = false;
            replaceBtn.Click += delegate { RunHostAction(HostAction.Replace); };
            actionBtnFlow.Controls.Add(replaceBtn);

            syncOnlyBtn = new MaterialButton();
            syncOnlyBtn.ButtonStyle = MaterialButtonStyle.Tonal;
            syncOnlyBtn.CornerRadius = 18;
            syncOnlyBtn.Text = "仅同步当前房主";
            syncOnlyBtn.FitWidth(126, 14, 36);
            syncOnlyBtn.Margin = ThemeManager.SPad(0, 2, 12, 2);
            syncOnlyBtn.Enabled = false;
            syncOnlyBtn.Click += delegate { RunHostAction(HostAction.Sync); };
            actionBtnFlow.Controls.Add(syncOnlyBtn);

            restoreSelfBtn = new MaterialButton();
            restoreSelfBtn.ButtonStyle = MaterialButtonStyle.Outlined;
            restoreSelfBtn.Text = "从玩家文件恢复当前房主";
            restoreSelfBtn.FitWidth(184, 14, 36);
            restoreSelfBtn.Enabled = false;
            restoreSelfBtn.Margin = ThemeManager.SPad(0, 2, 10, 2);
            restoreSelfBtn.Click += delegate { RunHostAction(HostAction.RestoreSelf); };
            actionBtnFlow.Controls.Add(restoreSelfBtn);

            actionBar.Controls.Add(actionBtnFlow);
            actionBar.Height = replaceBtn.Height + ThemeManager.S(16);
            rootLayout.Resize += delegate
            {
                int avail = Math.Max(200, rootLayout.ClientSize.Width);
                Size pref = actionBtnFlow.GetPreferredSize(new Size(avail, 0));
                int wantH = Math.Max(replaceBtn.Height + ThemeManager.S(16), pref.Height + actionBar.Padding.Vertical + ThemeManager.S(4));
                if (actionBar.Height != wantH) actionBar.Height = wantH;
            };
            rootLayout.Controls.Add(actionBar, 0, 2);

            // Log card
            logCard = new RoundedCardPanel();
            logCard.Dock = DockStyle.Fill;
            logCard.Padding = ThemeManager.SPad(12, 8, 12, 8);
            logCard.Margin = new Padding(0);

            TableLayoutPanel logLayout = new TableLayoutPanel();
            logLayout.Dock = DockStyle.Fill;
            logLayout.ColumnCount = 1;
            logLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            logLayout.RowCount = 2;
            logLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            logLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            Panel logHead = new Panel();
            logHead.Dock = DockStyle.Top;
            logHead.Height = Math.Max(ThemeManager.S(28), ThemeManager.CaptionBoldFont.Height + ThemeManager.S(12));

            clearLogBtn = new MaterialButton();
            clearLogBtn.ButtonStyle = MaterialButtonStyle.Text;
            clearLogBtn.Font = ThemeManager.CaptionBoldFont;
            clearLogBtn.Text = "清空";
            clearLogBtn.FitWidth(48, 10, 24);
            clearLogBtn.Dock = DockStyle.Right;
            clearLogBtn.Click += delegate { logBox.Clear(); };
            logHead.Controls.Add(clearLogBtn);

            copyLogBtn = new MaterialButton();
            copyLogBtn.ButtonStyle = MaterialButtonStyle.Text;
            copyLogBtn.Font = ThemeManager.CaptionBoldFont;
            copyLogBtn.Text = "复制日志";
            copyLogBtn.FitWidth(72, 10, 24);
            copyLogBtn.Dock = DockStyle.Right;
            copyLogBtn.Click += delegate
            {
                if (!string.IsNullOrEmpty(logBox.Text))
                {
                    Clipboard.SetText(logBox.Text);
                    ShowToast("已复制操作记录", PillVariant.Success);
                }
            };
            logHead.Controls.Add(copyLogBtn);

            logTitleLabel = new Label();
            logTitleLabel.Text = "操作记录";
            logTitleLabel.Font = ThemeManager.CaptionBoldFont;
            logTitleLabel.Dock = DockStyle.Fill;
            logTitleLabel.TextAlign = ContentAlignment.MiddleLeft;
            logHead.Controls.Add(logTitleLabel);
            logTitleLabel.BringToFront();
            logLayout.Controls.Add(logHead, 0, 0);

            logBox = new RichTextBox();
            logBox.Dock = DockStyle.Fill;
            logBox.ReadOnly = true;
            logBox.BorderStyle = BorderStyle.None;
            logBox.Font = ThemeManager.MonoFont;
            logBox.Margin = ThemeManager.SPad(0, 4, 0, 0);
            logLayout.Controls.Add(logBox, 0, 1);

            logCard.Controls.Add(logLayout);
            rootLayout.Controls.Add(logCard, 0, 3);
            // Reclaim vertical space for both players before shrinking the log body.
            rootLayout.SizeChanged += delegate
            {
                int compact = ThemeManager.S(60);
                int available = rootLayout.ClientSize.Height - ThemeManager.S(378);
                int height = Math.Min(ThemeManager.S(108), Math.Max(compact, available));
                if (rootLayout.RowStyles[3].Height == height) return;
                rootLayout.RowStyles[3].Height = height;
                logCard.Padding = ThemeManager.SPad(12, height <= compact ? 3 : 8, 12, height <= compact ? 3 : 8);
            };

            ApplyTheme(ThemeManager.Current);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (rowHeightImgList != null) rowHeightImgList.Dispose();
                if (tip != null) tip.Dispose();
            }
            base.Dispose(disposing);
        }

        public void LoadWorkspace(WorkspaceContext ctx, List<string> worldPaths, bool syncForTest)
        {
            InvalidatePreview(true);
            workspace = ctx ?? new WorkspaceContext();
            searchText.Clear();
            string prevWorld = worldCombo.SelectedItem as string;

            suppressWorldSelection = true;
            worldCombo.Items.Clear();
            int selectIdx = -1;
            if (worldPaths != null)
            {
                for (int i = 0; i < worldPaths.Count; i++)
                {
                    string wp = worldPaths[i];
                    worldCombo.Items.Add(wp);
                    if (!string.IsNullOrEmpty(workspace.InitialSelectedSave) &&
                        string.Equals(Path.GetFileName(wp), workspace.InitialSelectedSave, StringComparison.OrdinalIgnoreCase))
                    {
                        selectIdx = i;
                    }
                    else if (selectIdx < 0 && string.Equals(wp, prevWorld, StringComparison.OrdinalIgnoreCase))
                    {
                        selectIdx = i;
                    }
                }
            }
            if (selectIdx >= 0) worldCombo.SelectedIndex = selectIdx;
            else if (worldCombo.Items.Count > 0) worldCombo.SelectedIndex = 0;
            worldCombo.UpdateDropDownWidth();
            suppressWorldSelection = false;

            if (worldCombo.Items.Count == 0)
            {
                currentSnapshot = null;
                playerList.Items.Clear();
                hostInfoLabel.Text = "没找到包含 level.dat 的存档，请先切换游戏目录。";
                SetSyncPill("无存档", PillVariant.Neutral);
                replaceBtn.Enabled = false;
                syncOnlyBtn.Enabled = false;
                UpdateDetailStrip();
                return;
            }

            if (syncForTest)
            {
                InspectSelectedWorldSync(true);
            }
            else
            {
                InspectSelectedWorldAsync(true);
            }
        }

        private void InvalidatePreview(bool clearLog)
        {
            Interlocked.Increment(ref inspectGeneration);
            currentSnapshot = null;
            playerList.Items.Clear();
            replaceBtn.Enabled = syncOnlyBtn.Enabled = restoreSelfBtn.Enabled = false;
            if (clearLog) logBox.Clear();
            UpdateDetailStrip();
        }

        internal void InspectSelectedWorldSync(bool clearLog)
        {
            InvalidatePreview(clearLog);
            string worldDir = worldCombo.SelectedItem as string;
            if (string.IsNullOrEmpty(worldDir)) return;
            WorldHostSnapshot snap = hostService.InspectWorld(worldDir, workspace);
            ApplyWorldSnapshot(snap, clearLog);
        }

        private void InspectSelectedWorldAsync(bool clearLog)
        {
            InvalidatePreview(clearLog);
            string worldDir = worldCombo.SelectedItem as string;
            if (string.IsNullOrEmpty(worldDir)) return;
            int gen = inspectGeneration;
            if (!IsHandleCreated) { IntPtr handle = Handle; }
            WorkspaceContext ctxCopy = workspace;
            hostInfoLabel.Text = "正在读取存档玩家数据…";
            SetSyncPill("读取中", PillVariant.Info);

            ThreadPool.QueueUserWorkItem(delegate
            {
                WorldHostSnapshot snap = hostService.InspectWorld(worldDir, ctxCopy);
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        if (IsDisposed || gen != inspectGeneration || ctxCopy != workspace ||
                            !string.Equals(worldDir, worldCombo.SelectedItem as string, StringComparison.OrdinalIgnoreCase)) return;
                        ApplyWorldSnapshot(snap, clearLog);
                    }));
                }
                catch (InvalidOperationException)
                {
                }
            });
        }

        private void ApplyWorldSnapshot(WorldHostSnapshot snap, bool clearLog)
        {
            currentSnapshot = snap;
            if (clearLog) logBox.Clear();

            ThemePalette p = ThemeManager.Current;
            if (snap.Errors.Count > 0)
            {
                hostInfoLabel.Text = "读取失败：" + snap.Errors[0];
                SetSyncPill("读取失败", PillVariant.Danger);
                playerList.Items.Clear();
                replaceBtn.Enabled = false;
                syncOnlyBtn.Enabled = false;
                foreach (string err in snap.Errors)
                {
                    AppendLog("✗ " + err, p.Danger, false);
                }
                UpdateDetailStrip();
                return;
            }

            string hostDisplay = string.IsNullOrEmpty(snap.HostUuid)
                ? "(无 / 未知)"
                : ((string.IsNullOrEmpty(snap.HostName) ? "(未知玩家)" : snap.HostName) + " · " + snap.HostUuid);
            hostInfoLabel.Text = "DataVersion " + snap.DataVersion + "  |  当前房主：" + hostDisplay;
            tip.SetToolTip(hostInfoLabel, hostDisplay);

            if (snap.NeedsOldHostSyncPrompt)
            {
                SetSyncPill(snap.OldHostPlayerDataExists ? (snap.OldHostPlayerDataSummary == null ? "玩家文件损坏" : "两份进度不同") : "可新建玩家文件", PillVariant.Warning);
            }
            else if (snap.OldHostSyncStatus == OldHostSyncStatus.Matches)
            {
                SetSyncPill("✓ 进度已同步", PillVariant.Success);
            }
            else
            {
                SetSyncPill(snap.OldHostSyncDescription, PillVariant.Neutral);
            }

            PopulatePlayerList();
            restoreSelfBtn.Enabled = snap.NeedsOldHostSyncPrompt && snap.OldHostPlayerDataSummary != null;
            bool canSyncOnly = snap.HasPlayerTag && !string.IsNullOrEmpty(snap.HostUuid);
            syncOnlyBtn.Enabled = canSyncOnly && snap.NeedsOldHostSyncPrompt;
            syncOnlyBtn.ButtonStyle = (canSyncOnly && snap.NeedsOldHostSyncPrompt)
                ? MaterialButtonStyle.WarningTonal
                : MaterialButtonStyle.Tonal;

            AppendLog("已读取存档：" + snap.WorldName + "（共 " + snap.Players.Count + " 个玩家文件，已匹配 " +
                snap.NameCacheCount + " 条玩家名缓存）", p.Primary, false);
            if (snap.Players.Count == 0)
                AppendLog("没有玩家文件。可将有效的本地主机进度单独同步为第一份玩家文件。", p.TextSecondary, false);
            if (snap.NeedsOldHostSyncPrompt)
            {
                AppendLog("提示：" + snap.OldHostSyncDescription + "。", p.Warning, false);
            }
        }

        private void SetSyncPill(string text, PillVariant variant)
        {
            syncStatusPill.Text = text;
            syncStatusPill.Variant = variant;
            syncStatusPill.FitToText(80, 10, 24);
            pillWrap.Width = syncStatusPill.Width + ThemeManager.S(8);
            syncStatusPill.Location = new Point(ThemeManager.S(4), Math.Max(0, (pillWrap.Height - syncStatusPill.Height) / 2));
        }

        private void PopulatePlayerList()
        {
            string prevUuid = null;
            if (playerList.SelectedItems.Count > 0)
            {
                PlayerRecord old = playerList.SelectedItems[0].Tag as PlayerRecord;
                if (old != null) prevUuid = old.FileUuid;
            }

            playerList.BeginUpdate();
            playerList.Items.Clear();
            int selectIdx = -1;
            if (currentSnapshot != null && currentSnapshot.Players.Count > 0)
            {
                List<PlayerRecord> filtered = hostService.SearchPlayers(currentSnapshot.Players, searchText.Text);
                for (int i = 0; i < filtered.Count; i++)
                {
                    PlayerRecord rec = filtered[i];
                    ListViewItem item = new ListViewItem(rec.DisplayName);
                    item.SubItems.Add(rec.UuidVersionLabel);
                    item.SubItems.Add(rec.HasXpLevel ? ("Lv." + rec.XpLevel) : "-");
                    item.SubItems.Add(rec.HasInventory ? rec.InventoryCount.ToString() : "-");
                    item.SubItems.Add(rec.Dimension);
                    item.SubItems.Add(rec.FormatPos());
                    item.SubItems.Add(rec.FormatNote());
                    item.Tag = rec;
                    playerList.Items.Add(item);

                    if (prevUuid != null && string.Equals(rec.FileUuid, prevUuid, StringComparison.OrdinalIgnoreCase))
                    {
                        selectIdx = i;
                    }
                }
            }
            if (selectIdx >= 0) playerList.Items[selectIdx].Selected = true;

            playerList.EndUpdate();
            UpdateDetailStrip();
        }

        private void UpdateDetailStrip()
        {
            PlayerRecord sel = playerList.SelectedItems.Count > 0
                ? playerList.SelectedItems[0].Tag as PlayerRecord
                : null;
            replaceBtn.Enabled = !writing && currentSnapshot != null && currentSnapshot.Errors.Count == 0 &&
                sel != null && sel.ParseOk && !sel.IsCurrentHost;
            if (sel == null)
            {
                detailUuidValue.Text = "在上方列表中点选一名玩家查看完整信息";
                detailMetaLabel.Text = "名称与账号类型仅供参考。请核对 UUID，背包条目数不等于物品总数。";
                tip.SetToolTip(detailMetaLabel, string.Empty);
                copyUuidBtn.Enabled = false;
                return;
            }

            detailUuidValue.Text = sel.EffectiveUuid;
            string meta = string.Format("维度：{0}   |   坐标：{1}   |   文件：{2}",
                string.IsNullOrEmpty(sel.Dimension) ? "-" : sel.Dimension,
                sel.FormatPos(),
                sel.FilePath);
            if (sel.HasXpLevel) meta = "等级 " + sel.XpLevel + "   |   " + meta;
            if (!sel.ParseOk) meta = sel.Problem + " " + sel.FilePath;
            else if (sel.IsCurrentHost) meta = "你已是当前房主，无需替换。 " + meta;
            else if (FindSameNameOtherAccounts(currentSnapshot, sel).Count > 0) meta = "存在同名玩家，请核对 UUID。 " + meta;
            detailMetaLabel.Text = meta;
            tip.SetToolTip(detailMetaLabel, meta);
            tip.SetToolTip(detailUuidValue, sel.EffectiveUuid);
            copyUuidBtn.Enabled = !string.IsNullOrEmpty(sel.EffectiveUuid);
        }

        private void CopySelectedUuid(object sender, EventArgs e)
        {
            PlayerRecord sel = playerList.SelectedItems.Count > 0
                ? playerList.SelectedItems[0].Tag as PlayerRecord
                : null;
            if (sel == null || string.IsNullOrEmpty(sel.EffectiveUuid)) return;
            Clipboard.SetText(sel.EffectiveUuid);
            ShowToast("已复制 UUID：" + sel.EffectiveUuid, PillVariant.Success);
        }

        private void RunHostAction(HostAction action)
        {
            WorldHostSnapshot s = currentSnapshot;
            if (writing || s == null || s.Errors.Count != 0) return;
            bool replace = action == HostAction.Replace;
            bool self = action == HostAction.RestoreSelf;
            PlayerRecord target = replace && playerList.SelectedItems.Count == 1 ?
                (PlayerRecord)playerList.SelectedItems[0].Tag : null;
            if (replace && (target == null || !target.ParseOk || target.IsCurrentHost)) return;
            if (WorkspaceLocator.IsMinecraftJavaRunning() &&
                MessageBox.Show(this, "检测到 Java 游戏进程。请先退出游戏。确认该世界未使用并继续核对？",
                    "检查游戏占用", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            HostReplaceOptions o = new HostReplaceOptions { Action = action, WorldDir = s.WorldDir,
                Workspace = workspace, Preview = s, TargetPlayerFilePath = replace ? target.FilePath : null };
            if (self)
            {
                if (s.OldHostPlayerDataSummary == null || !s.NeedsOldHostSyncPrompt) return;
                o.ConfirmRestoreSelf = HostReviewDialog.Confirm(this, "从玩家文件恢复当前房主",
                    "仍由当前房主使用本地世界。将用玩家文件覆盖本地主机进度。\n" + s.HostUuid +
                    "\n\n当前本地\n" + HostReplaceService.FormatPlayerSummaryLine(s.HostPlayerSummary) +
                    "\n\n将恢复为\n" + HostReplaceService.FormatPlayerSummaryLine(s.OldHostPlayerDataSummary), "继续核对");
                if (!o.ConfirmRestoreSelf) return;
            }
            else if (s.NeedsOldHostSyncPrompt)
            {
                if (s.OldHostPlayerDataSummary != null)
                {
                    using (var dialog = HostReviewDialog.Comparison(s, target))
                    {
                        if (dialog.ShowDialog(this) != DialogResult.OK) return;
                        o.SyncOldHostToPlayerData = dialog.KeepLocal;
                    }
                    if (!replace && !o.SyncOldHostToPlayerData)
                    {
                        string keepMsg = "保留现有玩家文件，尚未换主。双方文件仍可能不同，请告知朋友你保留了玩家文件，对方换主时请按相同来源确认。没有写入或创建备份。";
                        AppendLog(keepMsg, ThemeManager.Current.TextPrimary, true);
                        ShowToast("保留现有玩家文件，尚未换主", PillVariant.Info);
                        return;
                    }
                }
                else
                {
                    if (s.OldHostPlayerDataExists)
                    {
                        o.ConfirmRepair = HostReviewDialog.Confirm(this, "玩家文件损坏",
                            "不能使用损坏的进度。是否保留损坏原件并用本地主机进度修复？\n\n" +
                            s.OldHostPlayerDataPath + "\n\n" + HostReplaceService.FormatPlayerSummaryLine(s.HostPlayerSummary),
                            "允许修复并继续");
                        if (!o.ConfirmRepair) return;
                    }
                    o.SyncOldHostToPlayerData = true;
                }
            }

            int dv = s.DataVersion;
            int local = s.HostPlayerSummary == null ? -1 : s.HostPlayerSummary.DataVersion;
            int old = s.OldHostPlayerDataSummary == null ? -1 : s.OldHostPlayerDataSummary.DataVersion;
            int next = target == null ? -1 : target.DataVersion;
            if (dv > 0 && ((local > 0 && local != dv) || (old > 0 && old != dv) || (next > 0 && next != dv)))
            {
                o.AllowDataVersionMismatch = HostReviewDialog.Confirm(this, "数据版本不同",
                    "世界 " + dv + (local > 0 ? "\n本地主机 " + local : "") + (old > 0 ? "\n当前房主文件 " + old : "") +
                    (next > 0 ? "\n新房主文件 " + next : "") + "\n\n工具不会升级或降级角色数据。确认整合包兼容后再继续。", "我已核对");
                if (!o.AllowDataVersionMismatch) return;
            }

            string title = replace ? "确认换主" : self ? "确认恢复本人进度" : "确认仅同步当前房主";
            var plan = new StringBuilder();
            if (replace)
            {
                if (FindSameNameOtherAccounts(s, target).Count > 0 ||
                    (!string.IsNullOrEmpty(target.PlayerName) && string.Equals(target.PlayerName, s.HostName, StringComparison.OrdinalIgnoreCase)))
                    plan.AppendLine("存在同名玩家。请按完整 UUID 核对账号。");
                plan.AppendLine("新房主 " + target.DisplayName + "   " + target.FileUuid);
                plan.AppendLine("只读取新房主文件，不修改它\n" + target.FilePath);
                plan.AppendLine(HostReplaceService.FormatPlayerSummaryLine(target.Summary));
            }
            if (s.HasPlayerTag)
            {
                plan.AppendLine("\n当前房主 " + s.HostName + "   " + s.HostUuid);
                plan.AppendLine((o.SyncOldHostToPlayerData ?
                    s.OldHostPlayerDataExists ? "用本地主机进度覆盖 " : "新建玩家文件 " :
                    self ? "读取并保留 " : "保留玩家文件 ") + s.OldHostPlayerDataPath);
            }
            plan.AppendLine("\n" + (self ? "将玩家文件写回当前房主 " : !replace ? "只读，尚未换主 " :
                s.HasPlayerTag ? "将新房主角色写入 " : "新建 Data.Player ") + s.LevelPath);
            plan.AppendLine("\n写入前备份世界元数据与已有的当前房主玩家文件。成就、统计、FTB 任务和队长身份不变。");
            if (!HostReviewDialog.Confirm(this, title, plan.ToString(), title) || s != currentSnapshot) return;

            writing = true;
            Enabled = false;
            if (SetBusy != null) SetBusy(true);
            HostReplaceResult result;
            try
            {
                hostInfoLabel.Text = "正在备份、写入并核验…";
                Refresh();
                result = hostService.ExecuteReplace(o);
            }
            finally
            {
                writing = false;
                Enabled = true;
                if (SetBusy != null) SetBusy(false);
            }
            logBox.Clear();
            foreach (string line in result.Log)
                AppendLog(line, result.Success ? ThemeManager.Current.TextPrimary : ThemeManager.Current.Danger, false);
            bool navigate = false;
            if (result.Success && result.Verified)
            {
                string done = replace ? "已换主" : self ? "已恢复本人进度" : "仅同步完成，尚未换主";
                string hostLabel = (string.IsNullOrEmpty(s.HostName) ? "当前房主" : s.HostName) +
                    (string.IsNullOrEmpty(s.HostUuid) ? string.Empty : (" (" + s.HostUuid + ")"));
                string targetLabel = target == null ? hostLabel : (target.DisplayName + " (" + target.FileUuid + ")");
                AppendLog(done, ThemeManager.Current.Success, true);
                navigate = HostReviewDialog.Complete(this, action, s.WorldDir, result.ManifestBackupDir,
                    hostLabel, targetLabel, ContinueMap != null && workspace.HasXaero);
            }
            else
            {
                MessageBox.Show(this, string.Join("\n", result.Log), "未完成操作", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            InspectSelectedWorldAsync(false);
            if (result.Success && OperationCompleted != null) OperationCompleted(replace);
            if (navigate) ContinueMap(s.WorldDir, ReceivingHost ?? (replace || self));
            else if (result.Success && OperationCompleted == null && workspaceChangedCallback != null) workspaceChangedCallback();
        }

        private void LoadManualUserCacheFlow()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "选择 usercache.json 或 usernamecache.json";
                dlg.Filter = "JSON 缓存文件 (*.json)|*.json|所有文件 (*.*)|*.*";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    bool isArray = PlayerNameCache.DetectIsUserCacheArray(dlg.FileName);
                    if (isArray) workspace.UserCachePath = dlg.FileName;
                    else workspace.UsernameCachePath = dlg.FileName;
                    InspectSelectedWorldAsync(false);
                    ShowToast("已加载 " + Path.GetFileName(dlg.FileName), PillVariant.Info);
                }
            }
        }

        private static List<PlayerRecord> FindSameNameOtherAccounts(WorldHostSnapshot snap, PlayerRecord selected)
        {
            List<PlayerRecord> others = new List<PlayerRecord>();
            if (snap == null || selected == null || string.IsNullOrEmpty(selected.PlayerName)) return others;
            foreach (PlayerRecord rec in snap.Players)
            {
                if (string.IsNullOrEmpty(rec.PlayerName)) continue;
                if (string.Equals(rec.PlayerName, selected.PlayerName, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(rec.EffectiveUuid, selected.EffectiveUuid, StringComparison.OrdinalIgnoreCase))
                {
                    others.Add(rec);
                }
            }
            return others;
        }

        private void OnDrawColumnHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            ThemePalette p = ThemeManager.Current;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (SolidBrush br = new SolidBrush(p.SurfaceSubtleBg))
            {
                e.Graphics.FillRectangle(br, e.Bounds);
            }
            using (Pen line = new Pen(p.Border, 1f))
            {
                e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            }
            int pad = ThemeManager.S(8);
            Rectangle txtRect = new Rectangle(e.Bounds.X + pad, e.Bounds.Y, Math.Max(0, e.Bounds.Width - pad - ThemeManager.S(4)), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, ThemeManager.CaptionBoldFont, txtRect, p.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        private void OnDrawItem(object sender, DrawListViewItemEventArgs e)
        {
        }

        private void OnDrawSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            ThemePalette p = ThemeManager.Current;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            PlayerRecord rec = e.Item.Tag as PlayerRecord;
            Color rowBg = p.SurfaceBg;
            if (e.Item.Selected)
            {
                rowBg = p.ListSelectedBg;
            }
            else if (rec != null && !rec.ParseOk)
            {
                rowBg = p.DangerBg;
            }
            else if (rec != null && rec.IsCurrentHost)
            {
                rowBg = ThemeManager.LerpColor(p.SurfaceBg, p.PrimaryTint, 0.55f);
            }

            using (SolidBrush br = new SolidBrush(rowBg))
            {
                g.FillRectangle(br, e.Bounds);
            }
            using (Pen line = new Pen(p.GridLine, 1f))
            {
                g.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            }

            if (e.ColumnIndex == 1 && rec != null)
            {
                bool isOnline = (rec.UuidVersionLabel ?? string.Empty).IndexOf("v4", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                (rec.UuidVersionLabel ?? string.Empty).IndexOf("正版", StringComparison.OrdinalIgnoreCase) >= 0;
                PillVariant pv = isOnline ? PillVariant.Info : PillVariant.Neutral;
                Color pillBg, pillFg;
                StatusPill.ResolveColors(p, pv, out pillBg, out pillFg);

                Size txtSz = TextRenderer.MeasureText(e.SubItem.Text, ThemeManager.CaptionBoldFont,
                    new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                int pw = Math.Min(Math.Max(ThemeManager.S(24), e.Bounds.Width - ThemeManager.S(8)), txtSz.Width + ThemeManager.S(16));
                int ph = Math.Max(ThemeManager.S(22), txtSz.Height + ThemeManager.S(6));
                RectangleF pr = new RectangleF(e.Bounds.X + ThemeManager.S(6), e.Bounds.Y + (e.Bounds.Height - ph) / 2f, pw, ph);
                using (GraphicsPath path = ThemeManager.CreateRoundedRect(pr, ph / 2f))
                using (SolidBrush pbr = new SolidBrush(pillBg))
                {
                    g.FillPath(pbr, path);
                }
                TextRenderer.DrawText(g, e.SubItem.Text, ThemeManager.CaptionBoldFont, Rectangle.Round(pr), pillFg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                return;
            }

            Font font = (e.ColumnIndex == 0 && rec != null && rec.IsCurrentHost) ? ThemeManager.BodyBoldFont : ThemeManager.BodyFont;
            Color fg = p.TextPrimary;
            if (e.ColumnIndex == 6 && rec != null && !rec.ParseOk) fg = p.Danger;
            else if (e.ColumnIndex == 6 && rec != null && rec.IsCurrentHost) fg = p.Primary;
            else if (e.ColumnIndex >= 2 && e.ColumnIndex <= 5) fg = p.TextSecondary;

            int pad = ThemeManager.S(8);
            Rectangle txtRect = new Rectangle(e.Bounds.X + pad, e.Bounds.Y, Math.Max(0, e.Bounds.Width - pad - ThemeManager.S(4)), e.Bounds.Height);
            TextRenderer.DrawText(g, e.SubItem.Text, font, txtRect, fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private void AppendLog(string text, Color color, bool bold)
        {
            logBox.SelectionStart = logBox.TextLength;
            logBox.SelectionLength = 0;
            logBox.SelectionColor = color;
            logBox.SelectionFont = bold ? ThemeManager.MonoBoldFont : ThemeManager.MonoFont;
            logBox.AppendText(text + Environment.NewLine);
            logBox.SelectionStart = logBox.TextLength;
            logBox.ScrollToCaret();
        }

        private void ShowToast(string msg, PillVariant kind)
        {
            if (toastCallback != null) toastCallback(msg, kind);
        }

        public void ApplyTheme(ThemePalette palette)
        {
            BackColor = palette.CanvasBg;
            ForeColor = palette.TextPrimary;
            rootLayout.BackColor = palette.CanvasBg;

            topCard.ApplyTheme(palette);
            Color tFill = topCard.GetEffectiveFillColor(palette);
            foreach (Control c in topCard.Controls) c.BackColor = tFill;
            saveLbl.BackColor = tFill;
            saveLbl.ForeColor = palette.TextPrimary;
            searchLbl.BackColor = tFill;
            searchLbl.ForeColor = palette.TextPrimary;
            hostInfoLabel.BackColor = tFill;
            hostInfoLabel.ForeColor = palette.TextSecondary;
            pillWrap.BackColor = tFill;
            if (pillWrap.Parent != null) pillWrap.Parent.BackColor = tFill;
            worldCombo.ApplyTheme(palette);
            searchText.BackColor = palette.InputBg;
            searchText.ForeColor = palette.TextPrimary;
            loadCacheBtn.ApplyTheme(palette);
            syncStatusPill.ApplyTheme(palette);

            listCard.ApplyTheme(palette);
            Color lFill = listCard.GetEffectiveFillColor(palette);
            foreach (Control c in listCard.Controls) c.BackColor = lFill;
            playerList.BackColor = palette.SurfaceBg;
            playerList.ForeColor = palette.TextPrimary;
            playerList.Invalidate();

            detailStrip.ApplyTheme(palette);
            Color dFill = detailStrip.GetEffectiveFillColor(palette);
            foreach (Control c in detailStrip.Controls) c.BackColor = dFill;
            detailUuidLabel.BackColor = dFill;
            detailUuidLabel.ForeColor = palette.TextSecondary;
            detailUuidValue.BackColor = dFill;
            detailUuidValue.ForeColor = palette.TextPrimary;
            detailMetaLabel.BackColor = dFill;
            detailMetaLabel.ForeColor = palette.TextMuted;
            copyUuidBtn.ApplyTheme(palette);

            actionBar.BackColor = palette.CanvasBg;
            actionBtnFlow.BackColor = palette.CanvasBg;
            replaceBtn.ApplyTheme(palette);
            syncOnlyBtn.ApplyTheme(palette);
            restoreSelfBtn.ApplyTheme(palette);

            logCard.ApplyTheme(palette);
            Color lgFill = logCard.GetEffectiveFillColor(palette);
            foreach (Control c in logCard.Controls) c.BackColor = lgFill;
            foreach (Control c in logCard.Controls[0].Controls) c.BackColor = lgFill;
            logTitleLabel.BackColor = lgFill;
            logTitleLabel.ForeColor = palette.TextSecondary;
            copyLogBtn.ApplyTheme(palette);
            clearLogBtn.ApplyTheme(palette);
            logBox.BackColor = palette.SurfaceBg;
            logBox.ForeColor = palette.TextPrimary;
        }
    }
}
