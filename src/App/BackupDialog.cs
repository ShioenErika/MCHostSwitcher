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
        private readonly MaterialButton restoreBtn;
        private readonly MaterialButton deleteBtn;
        private readonly MaterialButton openBtn;
        private readonly MaterialButton closeBtn;

        private readonly List<BackupCardItem> cardItems = new List<BackupCardItem>();
        private BackupRecord selectedRecord;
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
            int minW = Math.Min(ThemeManager.S(720), wa.Width);
            int minH = Math.Min(ThemeManager.S(420), wa.Height);
            MinimumSize = new Size(minW, minH);
            Size = new Size(
                Math.Max(minW, Math.Min(ThemeManager.S(840), (int)(wa.Width * 0.92))),
                Math.Max(minH, Math.Min(ThemeManager.S(520), (int)(wa.Height * 0.92))));
            Font = ThemeManager.BodyFont;
            Padding = ThemeManager.SPad(18, 14, 18, 14);

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowCount = 3;
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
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
            restoreBtn.FitWidth(120, 16, 36);
            restoreBtn.Margin = ThemeManager.SPad(0, 0, 8, 0);
            restoreBtn.Enabled = false;
            leftBtns.Controls.Add(restoreBtn);

            deleteBtn = new MaterialButton();
            deleteBtn.ButtonStyle = MaterialButtonStyle.DangerOutlined;
            deleteBtn.CornerRadius = 18;
            deleteBtn.Text = "删除释放空间";
            deleteBtn.FitWidth(116, 16, 36);
            deleteBtn.Margin = ThemeManager.SPad(0, 0, 8, 0);
            deleteBtn.Enabled = false;
            leftBtns.Controls.Add(deleteBtn);

            openBtn = new MaterialButton();
            openBtn.ButtonStyle = MaterialButtonStyle.Text;
            openBtn.CornerRadius = 18;
            openBtn.Text = "打开备份目录";
            openBtn.FitWidth(104, 14, 36);
            openBtn.Margin = new Padding(0);
            openBtn.Enabled = false;
            leftBtns.Controls.Add(openBtn);

            bottomBar.Controls.Add(leftBtns);

            closeBtn = new MaterialButton();
            closeBtn.ButtonStyle = MaterialButtonStyle.Outlined;
            closeBtn.CornerRadius = 18;
            closeBtn.Text = "关闭";
            closeBtn.FitWidth(82, 16, 36);
            closeBtn.Dock = DockStyle.Right;
            closeBtn.Click += delegate { Close(); };
            bottomBar.Controls.Add(closeBtn);
            bottomBar.Height = restoreBtn.Height + ThemeManager.S(10);

            root.Controls.Add(bottomBar, 0, 2);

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
                else summaryLabel.Text = string.Format("共 {0} 条备份（布局自检模式跳过目录大小扫描）", records.Count);
                return;
            }

            summaryLabel.Text = string.Format("共 {0} 条备份，正在计算占用空间…", records.Count);
            int gen = Interlocked.Increment(ref loadGeneration);
            List<BackupRecord> snapshot = new List<BackupRecord>(records);

            ThreadPool.QueueUserWorkItem(delegate
            {
                long total = 0;
                long[] sizes = new long[snapshot.Count];
                for (int i = 0; i < snapshot.Count; i++)
                {
                    long sz = BackupRestoreService.ComputeDirectorySizeBytes(snapshot[i].BackupDir);
                    sizes[i] = sz;
                    total += sz;
                }
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        if (IsDisposed || gen != loadGeneration) return;
                        for (int i = 0; i < cardItems.Count && i < sizes.Length; i++)
                        {
                            cardItems[i].SetSizeText(BackupRestoreService.FormatByteSize(sizes[i]));
                        }
                        summaryLabel.Text = string.Format("共 {0} 条备份 · 总共占 {1}。选一条即可还原或清理。",
                            snapshot.Count, BackupRestoreService.FormatByteSize(total));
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
            selectedRecord = null;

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
                UpdateActionButtons();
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
            typePill.Variant = rec.Type == BackupRecordType.HostReplace || rec.Type == BackupRecordType.HostSyncOnly
                ? PillVariant.Info
                : PillVariant.Neutral;
            typePill.FitToText(68, 10, 22);
            typePill.Margin = new Padding(0, Math.Max(0, (topRow.Height - typePill.Height) / 2), ThemeManager.S(8), 0);
            leftPills.Controls.Add(typePill);

            StatusPill statePill = new StatusPill();
            statePill.Text = rec.IsRestored ? "已还原" : "可还原";
            statePill.Variant = rec.IsRestored ? PillVariant.Neutral : PillVariant.Success;
            statePill.FitToText(56, 9, 22);
            statePill.Margin = new Padding(0, Math.Max(0, (topRow.Height - statePill.Height) / 2), 0, 0);
            leftPills.Controls.Add(statePill);

            topRow.Controls.Add(leftPills);

            Label metaLbl = new Label();
            metaLbl.Text = rec.Timestamp.ToString("yyyy-MM-dd HH:mm:ss") + "  ·  计算中…";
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
            selectedRecord = target != null ? target.Record : null;
            ThemePalette p = ThemeManager.Current;
            foreach (BackupCardItem it in cardItems)
            {
                it.Card.Selected = (it == target);
                Color bg = it.Card.GetEffectiveFillColor(p);
                ApplyCardFill(it, bg, p);
            }
            UpdateActionButtons();
        }

        private void UpdateActionButtons()
        {
            restoreBtn.Enabled = selectedRecord != null && !selectedRecord.IsRestored;
            deleteBtn.Enabled = selectedRecord != null;
            openBtn.Enabled = selectedRecord != null && Directory.Exists(selectedRecord.BackupDir);
        }

        private void OnRestoreClick(object sender, EventArgs e)
        {
            if (selectedRecord == null) return;
            DialogResult confirm = MessageBox.Show(
                "确认还原这条备份？\n\n" +
                "类型：" + selectedRecord.TypeLabel + "\n" +
                "时间：" + selectedRecord.Timestamp.ToString("yyyy-MM-dd HH:mm:ss") + "\n" +
                "内容：" + selectedRecord.Summary + "\n\n" +
                "请先确认 Minecraft 已经关掉了。",
                "确认还原",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (confirm != DialogResult.Yes) return;

            RestoreResult r = restoreService.RestoreBackup(selectedRecord);
            MessageBox.Show(r.Message, r.Success ? "还原完成" : "还原失败",
                MessageBoxButtons.OK, r.Success ? MessageBoxIcon.Information : MessageBoxIcon.Error);
            if (r.Success) mutated = true;
            RefreshBackups();
        }

        private void OnDeleteClick(object sender, EventArgs e)
        {
            if (selectedRecord == null) return;
            string sizeText = BackupRestoreService.FormatByteSize(
                BackupRestoreService.ComputeDirectorySizeBytes(selectedRecord.BackupDir));
            DialogResult confirm = MessageBox.Show(
                "删除后不能恢复，确定删掉这份备份吗？\n\n" +
                "内容：" + selectedRecord.Summary + "\n" +
                "大小：" + sizeText + "\n" +
                "路径：" + selectedRecord.BackupDir,
                "确认删除备份",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (confirm != DialogResult.Yes) return;

            try
            {
                restoreService.DeleteBackupDirectory(workspace, selectedRecord.BackupDir);
                mutated = true;
                RefreshBackups();
            }
            catch (Exception ex)
            {
                MessageBox.Show("删除失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnOpenClick(object sender, EventArgs e)
        {
            if (selectedRecord != null && Directory.Exists(selectedRecord.BackupDir))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + selectedRecord.BackupDir + "\""));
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
            BackColor = palette.CanvasBg;
            ForeColor = palette.TextPrimary;
            headerTitle.ForeColor = palette.TextPrimary;
            summaryLabel.ForeColor = palette.TextSecondary;
            listScrollPanel.BackColor = palette.CanvasBg;
            listStack.BackColor = palette.CanvasBg;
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
        }
    }
}
