using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using MCHostSwitcher.Core;

namespace MCHostSwitcher.UI
{
    internal sealed class BackupManagerDialog : Form, IThemeable
    {
        private readonly BackupRestoreService restoreService;
        private readonly WorkspaceContext workspace;
        private readonly bool forLayoutTest;
        private readonly ToolTip tip;

        private readonly Label headerTitle;
        private readonly Label summaryLabel;
        private readonly Panel listScrollPanel;
        private readonly TableLayoutPanel listStack;
        private readonly RoundedCardPanel detailCard;
        private readonly Label detailTitle;
        private readonly MaterialButton copyDetailBtn;
        private readonly RichTextBox detailBox;
        private readonly MaterialButton restoreBtn;
        private readonly MaterialButton openBtn;
        private readonly MaterialButton deleteBtn;
        private readonly MaterialButton closeBtn;

        private readonly List<BackupCardItem> cardItems = new List<BackupCardItem>();
        private BackupCardItem selectedItem;
        private bool mutated;
        private int loadGeneration;

        public bool WasMutated
        {
            get { return mutated; }
        }

        public BackupManagerDialog(BackupRestoreService service, WorkspaceContext ctx, bool layoutTestMode)
        {
            restoreService = service;
            workspace = ctx ?? new WorkspaceContext();
            forLayoutTest = layoutTestMode;
            tip = new ToolTip();
            tip.InitialDelay = 250;
            tip.AutoPopDelay = 12000;

            Text = "备份管理与还原";
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterParent;
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int minW = Math.Min(ThemeManager.S(760), wa.Width - 16);
            int minH = Math.Min(ThemeManager.S(500), wa.Height - 24);
            MinimumSize = new Size(minW, minH);
            Size = new Size(
                Math.Max(minW, Math.Min(ThemeManager.S(900), (int)(wa.Width * 0.92))),
                Math.Max(minH, Math.Min(ThemeManager.S(640), (int)(wa.Height * 0.92))));
            Font = ThemeManager.BodyFont;
            Padding = ThemeManager.SPad(18, 14, 18, 14);

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowCount = 4;
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, ThemeManager.S(138)));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);

            TableLayoutPanel headPanel = new TableLayoutPanel();
            headPanel.Dock = DockStyle.Top;
            headPanel.AutoSize = true;
            headPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            headPanel.ColumnCount = 1;
            headPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            headPanel.RowCount = 2;
            headPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            headPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            headPanel.Margin = ThemeManager.SPad(0, 0, 0, 10);

            headerTitle = new Label();
            headerTitle.Text = "历史备份";
            headerTitle.Font = ThemeManager.PageTitleFont;
            headerTitle.AutoSize = true;
            headerTitle.Margin = ThemeManager.SPad(0, 0, 0, 4);
            headPanel.Controls.Add(headerTitle, 0, 0);

            summaryLabel = new Label();
            summaryLabel.Text = "正在统计备份…";
            summaryLabel.Font = ThemeManager.CaptionFont;
            summaryLabel.AutoSize = true;
            summaryLabel.Margin = new Padding(0);
            headPanel.Controls.Add(summaryLabel, 0, 1);
            root.Controls.Add(headPanel, 0, 0);

            listScrollPanel = new Panel();
            listScrollPanel.Dock = DockStyle.Fill;
            listScrollPanel.AutoScroll = true;
            listScrollPanel.Padding = ThemeManager.SPad(2, 4, 6, 4);

            listStack = new TableLayoutPanel();
            listStack.Dock = DockStyle.Top;
            listStack.AutoSize = true;
            listStack.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            listStack.ColumnCount = 1;
            listStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            listScrollPanel.Controls.Add(listStack);
            root.Controls.Add(listScrollPanel, 0, 1);

            // Copyable detail card
            detailCard = new RoundedCardPanel();
            detailCard.Dock = DockStyle.Fill;
            detailCard.UseSubtleFill = true;
            detailCard.Radius = 10;
            detailCard.Padding = ThemeManager.SPad(12, 8, 12, 8);
            detailCard.Margin = ThemeManager.SPad(0, 8, 0, 0);

            TableLayoutPanel detailGrid = new TableLayoutPanel();
            detailGrid.Dock = DockStyle.Fill;
            detailGrid.ColumnCount = 1;
            detailGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            detailGrid.RowCount = 2;
            detailGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            detailGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            Panel detailHead = new Panel();
            detailHead.Dock = DockStyle.Top;
            detailHead.Height = Math.Max(ThemeManager.S(26), ThemeManager.CaptionBoldFont.Height + ThemeManager.S(10));

            copyDetailBtn = new MaterialButton();
            copyDetailBtn.ButtonStyle = MaterialButtonStyle.Text;
            copyDetailBtn.Font = ThemeManager.CaptionBoldFont;
            copyDetailBtn.Text = "复制详情";
            copyDetailBtn.FitWidth(72, 10, 24);
            copyDetailBtn.Dock = DockStyle.Right;
            copyDetailBtn.Click += delegate
            {
                if (!string.IsNullOrEmpty(detailBox.Text))
                {
                    Clipboard.SetText(detailBox.Text);
                }
            };
            detailHead.Controls.Add(copyDetailBtn);

            detailTitle = new Label();
            detailTitle.Text = "所选记录详情与实际还原目标";
            detailTitle.Font = ThemeManager.CaptionBoldFont;
            detailTitle.Dock = DockStyle.Fill;
            detailTitle.TextAlign = ContentAlignment.MiddleLeft;
            detailHead.Controls.Add(detailTitle);
            detailTitle.BringToFront();
            detailGrid.Controls.Add(detailHead, 0, 0);

            detailBox = new RichTextBox();
            detailBox.Dock = DockStyle.Fill;
            detailBox.ReadOnly = true;
            detailBox.DetectUrls = false;
            detailBox.BorderStyle = BorderStyle.None;
            detailBox.Font = ThemeManager.MonoFont;
            detailBox.ScrollBars = RichTextBoxScrollBars.Vertical;
            detailBox.WordWrap = true;
            detailBox.Margin = ThemeManager.SPad(0, 4, 0, 0);
            detailGrid.Controls.Add(detailBox, 0, 1);

            detailCard.Controls.Add(detailGrid);
            root.Controls.Add(detailCard, 0, 2);

            // Bottom bar: left = restore & open; right = delete (separated!) & close
            Panel bottomBar = new Panel();
            bottomBar.Dock = DockStyle.Top;
            bottomBar.AutoSize = false;
            bottomBar.Padding = ThemeManager.SPad(0, 10, 0, 0);

            FlowLayoutPanel leftBtns = new FlowLayoutPanel();
            leftBtns.Dock = DockStyle.Left;
            leftBtns.AutoSize = true;
            leftBtns.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            leftBtns.WrapContents = false;

            restoreBtn = new MaterialButton();
            restoreBtn.ButtonStyle = MaterialButtonStyle.Filled;
            restoreBtn.CornerRadius = 18;
            restoreBtn.Text = "还原选中备份";
            restoreBtn.FitWidth(124, 16, 36);
            restoreBtn.Margin = ThemeManager.SPad(0, 0, 8, 0);
            restoreBtn.Enabled = false;
            leftBtns.Controls.Add(restoreBtn);

            openBtn = new MaterialButton();
            openBtn.ButtonStyle = MaterialButtonStyle.Outlined;
            openBtn.CornerRadius = 18;
            openBtn.Text = "打开备份目录";
            openBtn.FitWidth(116, 14, 36);
            openBtn.Margin = new Padding(0);
            openBtn.Enabled = false;
            leftBtns.Controls.Add(openBtn);

            bottomBar.Controls.Add(leftBtns);

            FlowLayoutPanel rightBtns = new FlowLayoutPanel();
            rightBtns.Dock = DockStyle.Right;
            rightBtns.AutoSize = true;
            rightBtns.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            rightBtns.WrapContents = false;

            deleteBtn = new MaterialButton();
            deleteBtn.ButtonStyle = MaterialButtonStyle.DangerOutlined;
            deleteBtn.CornerRadius = 18;
            deleteBtn.Text = "删除释放空间";
            deleteBtn.FitWidth(116, 16, 36);
            deleteBtn.Margin = ThemeManager.SPad(0, 0, 12, 0);
            deleteBtn.Enabled = false;
            rightBtns.Controls.Add(deleteBtn);

            closeBtn = new MaterialButton();
            closeBtn.ButtonStyle = MaterialButtonStyle.Outlined;
            closeBtn.CornerRadius = 18;
            closeBtn.Text = "关闭";
            closeBtn.FitWidth(82, 16, 36);
            closeBtn.Margin = new Padding(0);
            closeBtn.Click += delegate { Close(); };
            rightBtns.Controls.Add(closeBtn);

            bottomBar.Controls.Add(rightBtns);
            bottomBar.Height = restoreBtn.Height + ThemeManager.S(10);

            root.Controls.Add(bottomBar, 0, 3);

            if (!forLayoutTest)
            {
                restoreBtn.Click += OnRestoreClick;
                deleteBtn.Click += OnDeleteClick;
                openBtn.Click += OnOpenClick;
            }

            ApplyTheme(ThemeManager.Current);
            RefreshBackups();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && tip != null) tip.Dispose();
            base.Dispose(disposing);
        }

        private void RefreshBackups()
        {
            List<BackupRecord> records = restoreService.ListRecentBackups(workspace, true);
            BuildCards(records);

            if (forLayoutTest || records.Count == 0)
            {
                if (records.Count == 0) summaryLabel.Text = "目前还没有备份记录，执行换房主或转换地图后会自动出现在这里。";
                else summaryLabel.Text = string.Format("共 {0} 条备份（布局自检模式跳过完整性与大小扫描）", records.Count);
                return;
            }

            summaryLabel.Text = string.Format("共 {0} 条备份，正在核对完整性并计算占用空间…", records.Count);
            int gen = Interlocked.Increment(ref loadGeneration);
            List<BackupRecord> snapshot = new List<BackupRecord>(records);

            ThreadPool.QueueUserWorkItem(delegate
            {
                long total = 0;
                long[] sizes = new long[snapshot.Count];
                BackupInspection[] inspections = new BackupInspection[snapshot.Count];
                for (int i = 0; i < snapshot.Count; i++)
                {
                    long sz = BackupRestoreService.ComputeDirectorySizeBytes(snapshot[i].BackupDir);
                    sizes[i] = sz;
                    total += sz;
                    inspections[i] = restoreService.InspectRecord(snapshot[i]);
                }
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        if (IsDisposed || gen != loadGeneration) return;
                        int restorableCount = 0;
                        int attentionCount = 0;
                        for (int i = 0; i < cardItems.Count && i < sizes.Length; i++)
                        {
                            cardItems[i].SetSizeText(BackupRestoreService.FormatByteSize(sizes[i]));
                            cardItems[i].ApplyInspection(inspections[i], ThemeManager.Current);
                            if (inspections[i].HealthState == BackupHealthState.Restorable) restorableCount++;
                            else if (inspections[i].HealthState == BackupHealthState.NeedsRecovery ||
                                     inspections[i].HealthState == BackupHealthState.MissingOrCorrupt) attentionCount++;
                        }
                        summaryLabel.Text = string.Format(
                            "共 {0} 条备份 · 总共占 {1} · 可还原 {2} 条{3}。",
                            snapshot.Count,
                            BackupRestoreService.FormatByteSize(total),
                            restorableCount,
                            attentionCount > 0 ? (" · " + attentionCount + " 条需注意") : string.Empty);
                        UpdateDetailAndButtons();
                    }));
                }
                catch (ObjectDisposedException)
                {
                }
            });
        }

        private void BuildCards(List<BackupRecord> records)
        {
            listStack.SuspendLayout();
            while (listStack.Controls.Count > 0)
            {
                Control c = listStack.Controls[0];
                listStack.Controls.RemoveAt(0);
                c.Dispose();
            }
            listStack.RowStyles.Clear();
            cardItems.Clear();
            selectedItem = null;

            ThemePalette p = ThemeManager.Current;
            if (records.Count == 0)
            {
                RoundedCardPanel emptyCard = new RoundedCardPanel();
                emptyCard.Dock = DockStyle.Top;
                emptyCard.AutoSize = true;
                emptyCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                emptyCard.Padding = ThemeManager.SPad(20, 28, 20, 28);
                Label emptyLbl = new Label();
                emptyLbl.Text = "这里还是空的。\n以后每次换房主、同步进度或转换地图，工具都会自动在这里留一份备份。";
                emptyLbl.Font = ThemeManager.BodyFont;
                emptyLbl.AutoSize = true;
                emptyLbl.Dock = DockStyle.Fill;
                emptyLbl.TextAlign = ContentAlignment.MiddleCenter;
                emptyLbl.ForeColor = p.TextSecondary;
                emptyCard.Controls.Add(emptyLbl);
                listStack.RowCount = 1;
                listStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                listStack.Controls.Add(emptyCard, 0, 0);
                listStack.ResumeLayout(true);
                UpdateDetailAndButtons();
                return;
            }

            listStack.RowCount = records.Count;
            for (int i = 0; i < records.Count; i++)
            {
                BackupRecord rec = records[i];
                listStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                BackupCardItem item = CreateCard(rec);
                cardItems.Add(item);
                listStack.Controls.Add(item.Card, 0, i);
            }
            listStack.ResumeLayout(true);

            if (cardItems.Count > 0)
            {
                SelectCard(cardItems[0]);
            }
            ApplyTheme(p);
        }

        private static string InitialStateText(BackupRecord rec)
        {
            if (rec.IsRestored) return "已还原";
            if (rec.Unsupported) return "格式不支持";
            if (rec.Legacy) return "旧版待核对";
            if (rec.Pending) return "需要恢复";
            if (string.Equals(rec.GetFirst("Status"), "RolledBack", StringComparison.OrdinalIgnoreCase)) return "已回滚";
            return "待检查";
        }

        private static PillVariant InitialStateVariant(BackupRecord rec)
        {
            if (rec.IsRestored) return PillVariant.Neutral;
            if (rec.Legacy) return PillVariant.Warning;
            if (rec.Pending) return PillVariant.Danger;
            if (string.Equals(rec.GetFirst("Status"), "RolledBack", StringComparison.OrdinalIgnoreCase)) return PillVariant.Neutral;
            return PillVariant.Info;
        }

        private BackupCardItem CreateCard(BackupRecord rec)
        {
            RoundedCardPanel card = new RoundedCardPanel();
            card.Dock = DockStyle.Top;
            card.AutoSize = true;
            card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            card.Interactive = true;
            card.Radius = 10;
            card.Padding = ThemeManager.SPad(14, 10, 14, 10);
            card.Margin = ThemeManager.SPad(0, 0, 0, 8);

            TableLayoutPanel grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Top;
            grid.AutoSize = true;
            grid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            grid.ColumnCount = 1;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            grid.RowCount = 2;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Panel topRow = new Panel();
            topRow.Dock = DockStyle.Top;
            topRow.Height = Math.Max(ThemeManager.S(26), ThemeManager.CaptionBoldFont.Height + ThemeManager.S(10));
            topRow.Margin = ThemeManager.SPad(0, 0, 0, 4);

            FlowLayoutPanel leftPills = new FlowLayoutPanel();
            leftPills.Dock = DockStyle.Left;
            leftPills.AutoSize = true;
            leftPills.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            leftPills.WrapContents = false;

            StatusPill typePill = new StatusPill();
            typePill.Text = rec.TypeLabel;
            typePill.Variant = rec.IsHost
                ? PillVariant.Info
                : PillVariant.Neutral;
            typePill.FitToText(68, 10, 22);
            typePill.Margin = new Padding(0, Math.Max(0, (topRow.Height - typePill.Height) / 2), ThemeManager.S(8), 0);
            leftPills.Controls.Add(typePill);

            StatusPill statePill = new StatusPill();
            statePill.Text = InitialStateText(rec);
            statePill.Variant = InitialStateVariant(rec);
            statePill.FitToText(62, 10, 22);
            statePill.Margin = new Padding(0, Math.Max(0, (topRow.Height - statePill.Height) / 2), 0, 0);
            leftPills.Controls.Add(statePill);

            topRow.Controls.Add(leftPills);

            Label metaLbl = new Label();
            metaLbl.Text = rec.Timestamp.ToString("yyyy-MM-dd HH:mm:ss") + "  ·  检查中…";
            metaLbl.Font = ThemeManager.MonoFont;
            metaLbl.AutoSize = true;
            metaLbl.Dock = DockStyle.Right;
            metaLbl.TextAlign = ContentAlignment.MiddleRight;
            topRow.Controls.Add(metaLbl);

            Label sumLbl = new Label();
            sumLbl.Text = rec.Summary;
            sumLbl.Font = ThemeManager.BodyFont;
            sumLbl.AutoSize = true;
            sumLbl.Dock = DockStyle.Top;
            sumLbl.TextAlign = ContentAlignment.MiddleLeft;
            tip.SetToolTip(sumLbl, rec.BackupDir);
            tip.SetToolTip(card, rec.BackupDir);

            grid.Controls.Add(topRow, 0, 0);
            grid.Controls.Add(sumLbl, 0, 1);
            card.Controls.Add(grid);

            BackupCardItem item = new BackupCardItem(rec, card, typePill, statePill, leftPills, metaLbl, sumLbl);
            EventHandler click = delegate { SelectCard(item); };
            card.Click += click;
            grid.Click += click;
            topRow.Click += click;
            leftPills.Click += click;
            typePill.Click += click;
            statePill.Click += click;
            metaLbl.Click += click;
            sumLbl.Click += click;
            return item;
        }

        private void SelectCard(BackupCardItem target)
        {
            selectedItem = target;
            ThemePalette p = ThemeManager.Current;
            foreach (BackupCardItem it in cardItems)
            {
                it.Card.Selected = (it == target);
                Color bg = it.Card.GetEffectiveFillColor(p);
                ApplyCardFill(it, bg, p);
            }
            UpdateDetailAndButtons();
        }

        private void UpdateDetailAndButtons()
        {
            if (selectedItem == null)
            {
                restoreBtn.Enabled = false;
                deleteBtn.Enabled = false;
                openBtn.Enabled = false;
                detailBox.Text = "请选择一条备份记录查看目录与完整性检查结果。";
                return;
            }

            BackupRecord rec = selectedItem.Record;
            BackupInspection info = selectedItem.Inspection;
            restoreBtn.Enabled = info != null && info.CanRestore;
            deleteBtn.Enabled = info != null ? info.CanDelete : !rec.Pending && !rec.Unsupported;
            openBtn.Enabled = Directory.Exists(rec.BackupDir);

            string stateLine = info != null ? info.StateLabel : InitialStateText(rec);
            string detailLine = info != null ? info.DetailText : "正在核对创建时哈希与目标状态…";
            detailBox.Text =
                "状态：" + stateLine + "\r\n" +
                "目录：" + rec.BackupDir + "\r\n\r\n" +
                detailLine.Replace("\n", "\r\n");
        }

        private void OnRestoreClick(object sender, EventArgs e)
        {
            if (selectedItem == null) return;
            BackupRecord rec = selectedItem.Record;
            if (WorkspaceLocator.IsMinecraftJavaRunning())
            {
                DialogResult warn = MessageBox.Show(
                    this,
                    "检测到 Minecraft (javaw.exe) 正在运行。\n还原前请先退出游戏。\n\n确认游戏未打开该存档并继续核对？",
                    "请先关掉 MC",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (warn != DialogResult.Yes) return;
            }

            string plan;
            try
            {
                plan = BackupRestoreService.CheckRestore(rec);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "当前无法安全还原：\n\n" + ex.Message, "还原已阻止", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                RefreshBackups();
                return;
            }

            string confirmText =
                "类型：" + rec.TypeLabel + "\n" +
                "时间：" + rec.Timestamp.ToString("yyyy-MM-dd HH:mm:ss") + "\n" +
                "内容：" + rec.Summary + "\n" +
                "备份目录：" + rec.BackupDir + "\n\n" +
                "本次实际还原计划：\n" + plan + "\n\n" +
                "请再次确认 Minecraft 已退出。";
            if (!HostReviewDialog.Confirm(this, "确认还原备份", confirmText, "确认还原")) return;

            RestoreResult r = restoreService.RestoreBackup(rec);
            MessageBox.Show(this, r.Message, r.Success ? "还原完成" : "还原失败",
                MessageBoxButtons.OK, r.Success ? MessageBoxIcon.Information : MessageBoxIcon.Error);
            if (r.Success) mutated = true;
            RefreshBackups();
        }

        private void OnDeleteClick(object sender, EventArgs e)
        {
            if (selectedItem == null) return;
            BackupRecord rec = selectedItem.Record;
            BackupInspection info = selectedItem.Inspection;
            if (info != null && !info.CanDelete)
            {
                MessageBox.Show(this, "未完成恢复的记录禁止普通清理，请先查看日志并核对存档。", "不能删除",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string sizeText = BackupRestoreService.FormatByteSize(
                BackupRestoreService.ComputeDirectorySizeBytes(rec.BackupDir));
            string extraLegacyWarning = string.Empty;
            if (info != null && info.ExternalLegacyPaths.Count > 0)
            {
                extraLegacyWarning = "\n\n注意：以下旧版外部备份文件不会随本次删除被移除，请按需自行检查：\n" +
                    string.Join("\n", info.ExternalLegacyPaths.ToArray());
            }

            string msg =
                "删除后不能恢复，确定删掉以下备份记录目录吗？\n\n" +
                "内容：" + rec.Summary + "\n" +
                "预计释放空间：" + sizeText + "\n" +
                "将删除目录：" + rec.BackupDir +
                extraLegacyWarning +
                "\n\n不会删除当前存档、原地图或外部导出的分享包。";
            if (!HostReviewDialog.Confirm(this, "确认删除备份", msg, "删除释放空间")) return;

            try
            {
                restoreService.DeleteBackupDirectory(workspace, rec.BackupDir);
                mutated = true;
                RefreshBackups();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "删除失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnOpenClick(object sender, EventArgs e)
        {
            if (selectedItem != null && Directory.Exists(selectedItem.Record.BackupDir))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + selectedItem.Record.BackupDir + "\""));
            }
        }

        private static void ApplyCardFill(BackupCardItem it, Color bg, ThemePalette p)
        {
            Control grid = it.Card.Controls[0];
            grid.BackColor = bg;
            grid.Controls[0].BackColor = bg;
            it.LeftPills.BackColor = bg;
            it.MetaLabel.BackColor = bg;
            it.MetaLabel.ForeColor = p.TextSecondary;
            it.SummaryLabel.BackColor = bg;
            it.SummaryLabel.ForeColor = it.Record.IsRestored ? p.TextMuted : p.TextPrimary;
            it.TypePill.ApplyTheme(p);
            it.StatePill.ApplyTheme(p);
        }

        public void ApplyTheme(ThemePalette palette)
        {
            ThemeManager.ApplyTitleBarTheme(this);
            BackColor = palette.CanvasBg;
            ForeColor = palette.TextPrimary;
            headerTitle.ForeColor = palette.TextPrimary;
            summaryLabel.ForeColor = palette.TextSecondary;
            listScrollPanel.BackColor = palette.CanvasBg;
            listStack.BackColor = palette.CanvasBg;
            ThemeManager.ApplyControlTheme(listScrollPanel, palette.IsDark ? "DarkMode_Explorer" : "Explorer");

            detailCard.ApplyTheme(palette);
            Color dFill = detailCard.GetEffectiveFillColor(palette);
            detailCard.Controls[0].BackColor = dFill;
            detailCard.Controls[0].Controls[0].BackColor = dFill;
            detailTitle.BackColor = dFill;
            detailTitle.ForeColor = palette.TextSecondary;
            copyDetailBtn.ApplyTheme(palette);
            detailBox.BackColor = dFill;
            detailBox.ForeColor = palette.TextPrimary;
            ThemeManager.ApplyControlTheme(detailBox, palette.IsDark ? "DarkMode_Explorer" : "Explorer");

            restoreBtn.ApplyTheme(palette);
            deleteBtn.ApplyTheme(palette);
            openBtn.ApplyTheme(palette);
            closeBtn.ApplyTheme(palette);
            foreach (BackupCardItem it in cardItems)
            {
                it.Card.ApplyTheme(palette);
                ApplyCardFill(it, it.Card.GetEffectiveFillColor(palette), palette);
            }
        }

        private sealed class BackupCardItem
        {
            public readonly BackupRecord Record;
            public readonly RoundedCardPanel Card;
            public readonly StatusPill TypePill;
            public readonly StatusPill StatePill;
            public readonly FlowLayoutPanel LeftPills;
            public readonly Label MetaLabel;
            public readonly Label SummaryLabel;
            public BackupInspection Inspection;

            public BackupCardItem(BackupRecord rec, RoundedCardPanel card, StatusPill tp, StatusPill sp, FlowLayoutPanel leftPills, Label meta, Label sum)
            {
                Record = rec;
                Card = card;
                TypePill = tp;
                StatePill = sp;
                LeftPills = leftPills;
                MetaLabel = meta;
                SummaryLabel = sum;
            }

            public void SetSizeText(string sizeText)
            {
                MetaLabel.Text = Record.Timestamp.ToString("yyyy-MM-dd HH:mm:ss") + "  ·  " + sizeText;
            }

            public void ApplyInspection(BackupInspection inspection, ThemePalette p)
            {
                Inspection = inspection;
                StatePill.Text = inspection.StateLabel;
                switch (inspection.HealthState)
                {
                    case BackupHealthState.Restorable:
                        StatePill.Variant = PillVariant.Success;
                        break;
                    case BackupHealthState.LegacyReadOnly:
                    case BackupHealthState.TargetConflict:
                        StatePill.Variant = PillVariant.Warning;
                        break;
                    case BackupHealthState.MissingOrCorrupt:
                    case BackupHealthState.NeedsRecovery:
                        StatePill.Variant = PillVariant.Danger;
                        break;
                    default:
                        StatePill.Variant = PillVariant.Neutral;
                        break;
                }
                StatePill.FitToText(62, 10, 22);
                StatePill.ApplyTheme(p);
            }
        }
    }
}
