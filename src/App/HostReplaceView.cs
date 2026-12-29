using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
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
        private readonly ModernTextBox searchText;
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
        private readonly MaterialButton unbindBtn, advancedBtn;
        private readonly MaterialButton migratePlayerBtn;
        private bool advanced;
        private bool writing;
        internal Action<bool> SetBusy { get; set; }

        private readonly RoundedCardPanel logCard;
        private readonly Label logTitleLabel;
        private readonly MaterialButton copyLogBtn;
        private readonly MaterialButton clearLogBtn;
        private readonly RichTextBox logBox;

        internal Action<string, bool> ContinueMap { get; set; }
        internal Action<WorldHostSnapshot> WorldInspected { get; set; }
        internal Action WorldChanged { get; set; }
        internal Action<HostAction> OperationCompleted { get; set; }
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
            worldCombo.FormattingEnabled = true;
            worldCombo.Format += delegate(object sender, ListControlConvertEventArgs args)
            {
                string path = args.ListItem as string;
                if (path != null) args.Value = Path.GetFileName(path) + "  ·  " + path;
            };
            worldCombo.Dock = DockStyle.Fill;
            worldCombo.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            worldCombo.Margin = ThemeManager.SPad(0, 2, 14, 2);
            worldCombo.SelectedIndexChanged += delegate
            {
                if (suppressWorldSelection) return;
                if (workspace != null && worldCombo.SelectedItem != null)
                    workspace.InitialSelectedSave = Path.GetFileName((string)worldCombo.SelectedItem);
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

            searchText = new ModernTextBox();
            searchText.Font = ThemeManager.BodyFont;
            searchText.Dock = DockStyle.Fill;
            searchText.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            searchText.Margin = ThemeManager.SPad(0, 1, 10, 1);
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

            playerList.Columns.Add("玩家名", ThemeManager.S(112));
            playerList.Columns.Add("UUID 类型", ThemeManager.S(126));
            playerList.Columns.Add("等级", ThemeManager.S(58));
            playerList.Columns.Add("背包条目", ThemeManager.S(78));
            playerList.Columns.Add("维度", ThemeManager.S(146));
            playerList.Columns.Add("坐标", ThemeManager.S(136));
            playerList.Columns.Add("备注", ThemeManager.S(118));
            playerList.ClientSizeChanged += delegate
            {
                int width = Math.Max(200, playerList.ClientSize.Width - 4);
                int[] weights = width < ThemeManager.S(760)
                    ? new int[] { 15, 17, 13, 12, 14, 13, 16 }
                    : new int[] { 16, 17, 10, 10, 16, 15, 16 };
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
                string detailText =
                    rec.DisplayName + "\n" +
                    "UUID：" + rec.EffectiveUuid + "\n" +
                    "类型：" + (string.IsNullOrEmpty(rec.UuidKindDescription) ? rec.UuidVersionLabel : rec.UuidKindDescription) + "\n" +
                    "摘要：" + (rec.ParseOk ? HostReplaceService.FormatPlayerSummaryLine(rec.Summary) : rec.Problem) + "\n" +
                    "进度(advancements)：" + (rec.HasAdvancements ? ("有 (" + rec.AdvancementsPath + ")") : "无") + "\n" +
                    "统计(stats)：" + (rec.HasStats ? ("有 (" + rec.StatsPath + ")") : "无") +
                    (rec.HasDuplicateNameMultiUuid ? "\n提示：同一存档内存在同名多UUID角色，请按完整 UUID 核对。" : string.Empty) +
                    "\n\n玩家文件：" + rec.FilePath;
                HostReviewDialog.Confirm(this, "玩家详情", detailText, "关闭");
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

            unbindBtn = new MaterialButton { Text = "一键解除房主绑定", ButtonStyle = MaterialButtonStyle.Filled,
                CornerRadius = 18, Visible = false, Margin = ThemeManager.SPad(0,2,10,2) };
            unbindBtn.FitWidth(150,14,36);
            unbindBtn.Click += delegate { RunHostAction(HostAction.Unbind); };
            actionBtnFlow.Controls.Add(unbindBtn);
            advancedBtn = new MaterialButton { Text = "高级选项 · 手动指定", ButtonStyle = MaterialButtonStyle.Outlined,
                Visible = false, Margin = ThemeManager.SPad(0,2,10,2) };
            advancedBtn.FitWidth(162,14,36);
            advancedBtn.Click += delegate
            {
                if (currentSnapshot == null || !currentSnapshot.IsModern) return;
                advanced = !advanced;
                advancedBtn.Text = advanced ? "收起高级选项" : "高级选项 · 手动指定";
                replaceBtn.Visible = advanced;
                UpdateDetailStrip();
                FitActionRow();
            };
            actionBtnFlow.Controls.Add(advancedBtn);

            replaceBtn = new MaterialButton();
            replaceBtn.ButtonStyle = MaterialButtonStyle.Filled;
            replaceBtn.CornerRadius = 18;
            replaceBtn.Text = "换成选中玩家";
            replaceBtn.FitWidth(126, 14, 36);
            replaceBtn.Margin = ThemeManager.SPad(0, 2, 10, 2);
            replaceBtn.Enabled = false;
            replaceBtn.Click += delegate { RunHostAction(advanced ? HostAction.Bind : HostAction.Replace); };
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

            migratePlayerBtn = new MaterialButton();
            migratePlayerBtn.ButtonStyle = MaterialButtonStyle.Outlined;
            migratePlayerBtn.Text = "玩家数据转换";
            migratePlayerBtn.FitWidth(116, 12, 36);
            migratePlayerBtn.Enabled = false;
            migratePlayerBtn.Margin = ThemeManager.SPad(0, 2, 0, 2);
            migratePlayerBtn.Click += delegate { RunPlayerMigrationFlow(); };
            actionBtnFlow.Controls.Add(migratePlayerBtn);

            actionBar.Controls.Add(actionBtnFlow);
            actionBar.Height = replaceBtn.Height + ThemeManager.S(16);
            rootLayout.Resize += delegate { FitActionRow(); };
            VisibleChanged += delegate { if (Visible) FitActionRow(); };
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

        private void FitActionRow()
        {
            int available = Math.Max(200, rootLayout.ClientSize.Width);
            Size pref = actionBtnFlow.GetPreferredSize(new Size(available, 0));
            int height = Math.Max(replaceBtn.Height + ThemeManager.S(16), pref.Height + actionBar.Padding.Vertical + ThemeManager.S(4));
            if (actionBar.Height != height) actionBar.Height = height;
        }

        internal void InvalidatePreview(bool clearLog)
        {
            Interlocked.Increment(ref inspectGeneration);
            advanced = false;
            unbindBtn.Enabled = advancedBtn.Enabled = false;
            unbindBtn.Visible = advancedBtn.Visible = false;
            tip.SetToolTip(hostInfoLabel, "");
            if (WorldInspected != null) WorldInspected(null);
            currentSnapshot = null;
            playerList.Items.Clear();
            replaceBtn.Enabled = syncOnlyBtn.Enabled = restoreSelfBtn.Enabled = migratePlayerBtn.Enabled = false;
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
            bool modern = snap.IsModern && snap.Errors.Count == 0;
            advanced = false;
            unbindBtn.Visible = advancedBtn.Visible = modern;
            unbindBtn.Enabled = modern && snap.HostUuid != null;
            unbindBtn.Text = snap.HostUuid == null ? "已解绑 · 无需操作" : "一键解除房主绑定";
            advancedBtn.Enabled = modern && snap.Players.Any(role=>role.ParseOk && !role.IsCurrentHost);
            advancedBtn.Text = "高级选项 · 手动指定";
            replaceBtn.Visible = syncOnlyBtn.Visible = restoreSelfBtn.Visible = !modern;
            replaceBtn.Text = modern ? "指定所选角色为房主" : "换成选中玩家";
            replaceBtn.ButtonStyle = modern ? MaterialButtonStyle.WarningTonal : MaterialButtonStyle.Filled;
            replaceBtn.FitWidth(126,14,36);
            FitActionRow();
            tip.SetToolTip(worldCombo, snap.WorldDir);
            if (WorldInspected != null) WorldInspected(snap.Errors.Count == 0 ? snap : null);
            if (clearLog) logBox.Clear();

            ThemePalette p = ThemeManager.Current;
            if (snap.Errors.Count > 0)
            {
                hostInfoLabel.Text = "读取失败：" + snap.Errors[0];
                SetSyncPill("读取失败", PillVariant.Danger);
                playerList.Items.Clear();
                replaceBtn.Enabled = false;
                syncOnlyBtn.Enabled = false;
                migratePlayerBtn.Enabled = false;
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
            string version = !string.IsNullOrWhiteSpace(snap.VersionName) ? "Java " + snap.VersionName :
                snap.DataVersion > 0 ? "数据版本 " + snap.DataVersion : "版本未知";
            string layout = (modern ? "新版" : "旧版") + " · " + version;
            hostInfoLabel.Text = layout + "  |  当前房主：" + hostDisplay;
            if (modern)
            {
                hostInfoLabel.Text = layout + "  ·  " + (snap.HostUuid == null ? "下一位按账号读取" :
                    "绑定 " + (snap.HostName ?? snap.HostUuid.Substring(0,8))) +
                    "  |  可用 " + (snap.Players.Count - snap.UnusableCount) + "  ·  昵称 " + snap.MatchedNames +
                    "  ·  异常 " + snap.UnusableCount;
            }
            if (snap.VersionWarning != null) hostInfoLabel.Text = "⚠ " + hostInfoLabel.Text;
            tip.SetToolTip(hostInfoLabel, snap.WorldDir + "\n" + hostDisplay +
                (snap.VersionWarning == null ? "" : "\n" + snap.VersionWarning));

            if (modern) SetSyncPill(snap.OldHostSyncDescription, snap.HostUuid == null ? PillVariant.Success : PillVariant.Info);
            else if (snap.NeedsOldHostSyncPrompt)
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
            migratePlayerBtn.Enabled = !writing && snap.Players.Any(role => role.ParseOk);
            bool canSyncOnly = snap.HasPlayerTag && !string.IsNullOrEmpty(snap.HostUuid);
            syncOnlyBtn.Enabled = canSyncOnly && snap.NeedsOldHostSyncPrompt;
            syncOnlyBtn.ButtonStyle = (canSyncOnly && snap.NeedsOldHostSyncPrompt)
                ? MaterialButtonStyle.WarningTonal
                : MaterialButtonStyle.Tonal;

            AppendLog("已读取存档：" + snap.WorldName + "（共 " + snap.Players.Count + " 个玩家文件，已匹配 " +
                snap.MatchedNames + " 个昵称，缓存共 " + snap.NameCacheCount + " 条）", p.Primary, false);
            if (snap.VersionWarning != null) AppendLog(snap.VersionWarning, p.Warning, true);
            if (snap.CacheWarning != null)
            {
                AppendLog(snap.CacheWarning, p.Warning, true);
                ShowToast(snap.CacheWarning,PillVariant.Warning);
            }
            if (modern && !advancedBtn.Enabled && snap.HostUuid != null)
                AppendLog("没有其他可指定角色，仍可解除绑定。",p.TextSecondary,false);
            if (modern && snap.UnusableCount > 0)
                AppendLog("存在异常角色，选中对应行查看原因。",p.Warning,true);
            if (snap.Players.Count == 0)
                AppendLog(modern ? "没有正式角色文件。若预期有进度，请核对世界是否完整。" : "没有玩家文件。可将有效的本地主机进度单独同步为第一份玩家文件。", p.TextSecondary, false);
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
                (!currentSnapshot.IsModern || advanced) && sel != null && sel.ParseOk && !sel.IsCurrentHost;
            migratePlayerBtn.Enabled = !writing && currentSnapshot != null && currentSnapshot.Errors.Count == 0 &&
                currentSnapshot.Players.Any(role => role.ParseOk);
            detailUuidLabel.Text = sel == null && currentSnapshot != null && currentSnapshot.IsModern
                ? "当前绑定 UUID：" : "选中玩家 UUID：";
            if (sel == null)
            {
                if (currentSnapshot != null && currentSnapshot.IsModern && currentSnapshot.Errors.Count == 0)
                {
                    detailUuidValue.Text = currentSnapshot.HostUuid ?? "未绑定，首次开档按登录账号读取";
                    detailMetaLabel.Text = advanced ? "请先点选角色并核对完整 UUID。指定错误可能覆盖开档账号的进度。" :
                        "无需选人。开档后会重新绑定，发送前请勿再次进入此世界。";
                    tip.SetToolTip(detailMetaLabel,detailMetaLabel.Text);
                    copyUuidBtn.Enabled = currentSnapshot.HostUuid != null;
                    return;
                }
                detailUuidValue.Text = "在上方列表中点选一名玩家查看完整信息";
                detailMetaLabel.Text = "点击任意玩家查看 UUID 细分类型说明、进度/统计文件状态及完整路径。";
                tip.SetToolTip(detailMetaLabel, string.Empty);
                copyUuidBtn.Enabled = false;
                return;
            }

            detailUuidValue.Text = sel.EffectiveUuid;
            string kindDesc = string.IsNullOrEmpty(sel.UuidKindDescription) ? sel.UuidVersionLabel : sel.UuidKindDescription;
            string auxState = "进度：" + (sel.HasAdvancements ? "有" : "无") + "  |  统计：" + (sel.HasStats ? "有" : "无");
            string meta = kindDesc + "   |   " + auxState + "   |   维度：" +
                (string.IsNullOrEmpty(sel.Dimension) ? "-" : sel.Dimension) + "   |   坐标：" + sel.FormatPos();
            if (!sel.ParseOk) meta = sel.Problem + "   |   " + auxState + "   |   " + sel.FilePath;
            else if (sel.HasDuplicateNameMultiUuid) meta = "同名多UUID，请核对完整 UUID。 " + meta;
            else if (sel.IsCurrentHost) meta = "当前房主角色。 " + meta;
            detailMetaLabel.Text = meta;
            tip.SetToolTip(detailMetaLabel, meta + "\n文件：" + sel.FilePath);
            tip.SetToolTip(detailUuidValue, sel.EffectiveUuid + "\n" + kindDesc);
            copyUuidBtn.Enabled = !string.IsNullOrEmpty(sel.EffectiveUuid);
        }

        private void CopySelectedUuid(object sender, EventArgs e)
        {
            PlayerRecord sel = playerList.SelectedItems.Count > 0
                ? playerList.SelectedItems[0].Tag as PlayerRecord
                : null;
            string uuid = sel == null ? (currentSnapshot == null ? null : currentSnapshot.HostUuid) : sel.EffectiveUuid;
            if (string.IsNullOrEmpty(uuid)) return;
            Clipboard.SetText(uuid);
            ShowToast("已复制 UUID：" + uuid, PillVariant.Success);
        }

        private void RunHostAction(HostAction action)
        {
            WorldHostSnapshot s = currentSnapshot;
            if (writing || s == null || s.Errors.Count != 0) return;
            bool replace = action == HostAction.Replace || action == HostAction.Bind;
            if (s.IsModern != (action == HostAction.Bind || action == HostAction.Unbind)) return;
            if (s.IsModern && (replace ? !advanced : s.HostUuid == null)) return;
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
            if (s.IsModern)
            {
                if (ReviewBinding(s, target, o) && s == currentSnapshot) CommitHostAction(s,target,o);
                return;
            }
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
            if (s.VersionWarning != null) plan.AppendLine("注意：" + s.VersionWarning);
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

            CommitHostAction(s,target,o);
        }

        private bool ReviewBinding(WorldHostSnapshot s, PlayerRecord target, HostReplaceOptions options)
        {
            bool unbind = target == null;
            var plan = new StringBuilder();
            if (s.VersionWarning != null) plan.AppendLine("注意：" + s.VersionWarning);
            plan.AppendLine(s.WorldName + "\n" + s.WorldDir);
            plan.AppendLine("\n当前绑定  " + (s.HostUuid == null ? "未绑定" : s.HostName + "  " + s.HostUuid));
            if (unbind)
            {
                plan.AppendLine("解除后，下一位开档者按登录账号读取角色。没有对应 UUID 时可能创建新角色。");
                plan.AppendLine("游戏加载后会重新绑定。发送前不要再打开这份世界。");
                if (s.UnusableCount > 0)
                {
                    string names = string.Join("\n",s.Players.Where(p=>!p.ParseOk).Select(p=>p.FileUuid+"  "+p.Problem));
                    if (!HostReviewDialog.Confirm(this,"有异常玩家文件",names+
                        "\n\n对应账号可能无法续玩，请核对完整存档。","已知晓，继续核对")) return false;
                    options.ConfirmUnusablePlayers = true;
                }
            }
            else
            {
                if (FindSameNameOtherAccounts(s,target).Count > 0) plan.AppendLine("存在同名角色，请核对完整 UUID。");
                plan.AppendLine("指定角色  " + target.DisplayName + "  " + target.FileUuid);
                plan.AppendLine(target.FilePath);
                plan.AppendLine(HostReplaceService.FormatPlayerSummaryLine(target.Summary));
                plan.AppendLine("\n若开档账号与所选 UUID 不同，游戏可能用这份角色覆盖开档账号原来的进度。正常交接建议解除绑定。");
            }
            int different = s.Players.Count(p=>p.ParseOk && (unbind || p.IsCurrentHost || p == target) &&
                s.DataVersion>0 && p.DataVersion>0 && p.DataVersion!=s.DataVersion);
            if (different > 0)
                plan.AppendLine("有 " + different + " 份角色与世界的数据版本不同，操作不会转换玩家文件。");
            plan.AppendLine("\n仅备份并修改 level.dat 中的房主绑定，不改玩家、成就或统计文件。请另留完整世界副本。");
            return HostReviewDialog.Confirm(this, unbind ? "解除房主绑定？" : "手动指定房主？",
                plan.ToString(), unbind ? "备份并解除绑定" : "我已核对，指定此角色");
        }

        private async void CommitHostAction(WorldHostSnapshot s, PlayerRecord target, HostReplaceOptions o)
        {
            HostAction action = o.Action;
            bool replace = action == HostAction.Replace;
            bool self = action == HostAction.RestoreSelf;
            writing = true;
            Enabled = false;
            if (SetBusy != null) SetBusy(true);
            HostReplaceResult result;
            try
            {
                hostInfoLabel.Text = "正在备份、写入并核验…";
                Refresh();
                result = await System.Threading.Tasks.Task.Run(() => hostService.ExecuteReplace(o));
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
                string done = action == HostAction.Unbind ? "已解除绑定" : action == HostAction.Bind ? "已指定房主" : replace ? "已换主" : self ? "已恢复本人进度" : "仅同步完成，尚未换主";
                string hostLabel = (string.IsNullOrEmpty(s.HostName) ? "当前房主" : s.HostName) +
                    (string.IsNullOrEmpty(s.HostUuid) ? string.Empty : (" (" + s.HostUuid + ")"));
                string targetLabel = target == null ? hostLabel : (target.DisplayName + " (" + target.FileUuid + ")");
                AppendLog(done, ThemeManager.Current.Success, true);
                navigate = HostReviewDialog.Complete(this, action, s.WorldDir, result.ManifestBackupDir,
                    hostLabel, targetLabel, ContinueMap != null && workspace.HasXaero && (!s.IsModern || ReceivingHost.HasValue), ReceivingHost);
            }
            else
            {
                MessageBox.Show(this, string.Join("\n", result.Log), "未完成操作", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            InspectSelectedWorldAsync(false);
            if (result.Success && result.Verified && OperationCompleted != null) OperationCompleted(action);
            if (navigate) ContinueMap(s.WorldDir, ReceivingHost ?? (replace || self));
            else if (result.Success && OperationCompleted == null && workspaceChangedCallback != null) workspaceChangedCallback();
        }

        private async void RunPlayerMigrationFlow()
        {
            WorldHostSnapshot s = currentSnapshot;
            if (writing || s == null || s.Errors.Count != 0) return;
            if (!s.Players.Any(p => p.ParseOk))
            {
                ShowToast("当前世界没有可用的玩家角色文件", PillVariant.Warning);
                return;
            }
            if (WorkspaceLocator.IsMinecraftJavaRunning() &&
                MessageBox.Show(this, "检测到 Java 游戏进程。迁移玩家数据前请先退出游戏。确认该世界未使用并继续？",
                    "检查游戏占用", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            PlayerRecord selected = playerList.SelectedItems.Count == 1
                ? playerList.SelectedItems[0].Tag as PlayerRecord
                : null;
            if (selected != null && !selected.ParseOk) selected = null;

            PlayerRecord chosenSource;
            string targetUuid;
            bool removeSource;
            PlayerRecord matchedTarget;
            using (PlayerMigrateDialog dlg = new PlayerMigrateDialog(s, selected))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                chosenSource = dlg.SelectedSource;
                targetUuid = dlg.TargetUuid;
                removeSource = dlg.RemoveSourceFiles;
                matchedTarget = dlg.MatchedExistingTarget;
            }
            if (s != currentSnapshot || chosenSource == null || string.IsNullOrEmpty(targetUuid)) return;

            StringBuilder plan = new StringBuilder();
            plan.AppendLine("存档：" + s.WorldName + "（" + (s.IsModern ? "MC 26.1+ players/" : "传统 playerdata/") + "）");
            plan.AppendLine();
            plan.AppendLine("源玩家：" + chosenSource.DisplayName + "   " + chosenSource.FileUuid);
            plan.AppendLine("源类型：" + (string.IsNullOrEmpty(chosenSource.UuidKindDescription) ? chosenSource.UuidVersionLabel : chosenSource.UuidKindDescription));
            plan.AppendLine("源摘要：" + HostReplaceService.FormatPlayerSummaryLine(chosenSource.Summary));
            plan.AppendLine("源关联：进度(advancements) " + (chosenSource.HasAdvancements ? "有" : "无") + "  |  统计(stats) " + (chosenSource.HasStats ? "有" : "无"));
            plan.AppendLine();
            plan.AppendLine("目标 UUID：" + targetUuid + (matchedTarget != null ? "（覆盖已有角色：" + matchedTarget.DisplayName + "）" : "（新建目标角色）"));
            if (matchedTarget != null && matchedTarget.ParseOk)
            {
                plan.AppendLine("原目标摘要：" + HostReplaceService.FormatPlayerSummaryLine(matchedTarget.Summary));
            }
            plan.AppendLine();
            plan.AppendLine("迁移模式：" + (removeSource ? "迁移并校验通过后移除源角色文件" : "默认复制迁移（完整保留源角色文件）"));
            plan.AppendLine("同步范围：复制并精准改写 .dat 内部 UUID，全量同步 advancements 与 stats（源缺失时自动备份并清理目标旧残留）。");
            plan.AppendLine("安全保障：写入前自动完整备份所有涉及的原件，完成后可在「备份管理与还原」一键无损撤销。");

            if (!HostReviewDialog.Confirm(this, "确认执行玩家数据转换", plan.ToString(), "备份并执行迁移") || s != currentSnapshot)
                return;

            PlayerMigrateOptions opts = new PlayerMigrateOptions
            {
                WorldDir = s.WorldDir,
                SourcePlayerFilePath = chosenSource.FilePath,
                TargetUuid = targetUuid,
                RemoveSourceFiles = removeSource,
                Preview = s,
                Workspace = workspace
            };

            writing = true;
            Enabled = false;
            if (SetBusy != null) SetBusy(true);
            PlayerMigrateResult result;
            try
            {
                hostInfoLabel.Text = "正在备份、转换玩家数据并回读校验…";
                Refresh();
                result = await System.Threading.Tasks.Task.Run(() => hostService.ExecutePlayerMigration(opts));
            }
            finally
            {
                writing = false;
                Enabled = true;
                if (SetBusy != null) SetBusy(false);
            }

            logBox.Clear();
            foreach (string line in result.Log)
            {
                AppendLog(line, result.Success ? ThemeManager.Current.TextPrimary : ThemeManager.Current.Danger, false);
            }
            if (result.Success && result.Verified)
            {
                AppendLog("玩家数据转换完成并已通过校验。", ThemeManager.Current.Success, true);
                HostReviewDialog.CompleteMigration(this, s.WorldDir, result);
                if (workspaceChangedCallback != null) workspaceChangedCallback();
            }
            else
            {
                MessageBox.Show(this, string.Join("\n", result.Log.ToArray()), "玩家数据转换未完成",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            InspectSelectedWorldAsync(false);
        }

        private void LoadManualUserCacheFlow()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "选择 usercache.json 或 usernamecache.json";
                dlg.Filter = "JSON 缓存文件 (*.json)|*.json|所有文件 (*.*)|*.*";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    bool isArray;
                    try { isArray = PlayerNameCache.DetectIsUserCacheArray(dlg.FileName); }
                    catch (Exception e) { ShowToast("读取缓存失败：" + e.Message, PillVariant.Warning); return; }
                    if (isArray) workspace.UserCachePath = dlg.FileName;
                    else workspace.UsernameCachePath = dlg.FileName;
                    InspectSelectedWorldAsync(false);
                    ShowToast("正在核对缓存，匹配结果见操作记录", PillVariant.Info);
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
                PillVariant pv = PillVariant.Neutral;
                if (rec.UuidKind == UuidKind.OnlineOrRandomV4) pv = PillVariant.Success;
                else if (rec.UuidKind == UuidKind.StandardOfflineV3) pv = PillVariant.Info;
                else if (rec.UuidKind == UuidKind.Pcl2OfflineV3) pv = PillVariant.Warning;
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
            else if (e.ColumnIndex == 6 && rec != null && rec.HasDuplicateNameMultiUuid) fg = p.Warning;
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
            searchText.ApplyTheme(palette);
            loadCacheBtn.ApplyTheme(palette);
            syncStatusPill.ApplyTheme(palette);

            listCard.ApplyTheme(palette);
            Color lFill = listCard.GetEffectiveFillColor(palette);
            foreach (Control c in listCard.Controls) c.BackColor = lFill;
            playerList.BackColor = palette.SurfaceBg;
            playerList.ForeColor = palette.TextPrimary;
            ThemeManager.ApplyControlTheme(playerList, palette.IsDark ? "DarkMode_Explorer" : "Explorer");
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
            unbindBtn.ApplyTheme(palette);
            advancedBtn.ApplyTheme(palette);
            replaceBtn.ApplyTheme(palette);
            syncOnlyBtn.ApplyTheme(palette);
            restoreSelfBtn.ApplyTheme(palette);
            migratePlayerBtn.ApplyTheme(palette);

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
            ThemeManager.ApplyControlTheme(logBox, palette.IsDark ? "DarkMode_Explorer" : "Explorer");
        }
    }
}
