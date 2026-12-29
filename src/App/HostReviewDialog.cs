using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using MCHostSwitcher.Core;

namespace MCHostSwitcher.UI
{
    internal sealed class HostReviewDialog : Form
    {
        private readonly ThemePalette theme = ThemeManager.Current;
        private readonly Panel body;
        private readonly FlowLayoutPanel footer;
        private readonly MaterialButton cancel;
        internal bool KeepLocal { get; private set; }

        private HostReviewDialog(string title, int height, string cancelText)
        {
            Text = title;
            Font = ThemeManager.BodyFont;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = theme.CanvasBg;
            ForeColor = theme.TextPrimary;
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize = new Size(Math.Min(area.Width - 16, ThemeManager.S(460)), Math.Min(area.Height - 24, ThemeManager.S(340)));
            Size = new Size(Math.Min(area.Width - 24, ThemeManager.S(840)), Math.Min(area.Height - 32, ThemeManager.S(height)));
            Padding = ThemeManager.SPad(18, 14, 18, 12);
            ThemeManager.ApplyTitleBarTheme(this);

            footer = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Padding = ThemeManager.SPad(0, 10, 0, 0),
                BackColor = theme.CanvasBg
            };

            body = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = theme.CanvasBg
            };

            Controls.Add(body);
            Controls.Add(footer);

            cancel = AddButton(cancelText, MaterialButtonStyle.Outlined, 86);
            cancel.Click += delegate
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };

            AcceptButton = null;
            KeyPreview = true;
            Shown += delegate { cancel.Focus(); };
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        private MaterialButton AddButton(string caption, MaterialButtonStyle style, int minWidth)
        {
            MaterialButton button = new MaterialButton();
            button.ButtonStyle = style;
            button.CornerRadius = 17;
            button.Text = caption;
            button.FitWidth(minWidth, 16, 34);
            button.Margin = ThemeManager.SPad(8, 2, 0, 2);
            button.ApplyTheme(theme);
            footer.Controls.Add(button);
            return button;
        }

        private TextBox ReadOnlyText(string text, Color bg, ScrollBars scrollBars)
        {
            return new TextBox
            {
                Text = (text ?? string.Empty).Replace("\r\n", "\n").Replace("\n", "\r\n"),
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = bg,
                ForeColor = theme.TextPrimary,
                Font = ThemeManager.BodyFont,
                Dock = DockStyle.Fill,
                ScrollBars = scrollBars,
                WordWrap = true,
                TabStop = false
            };
        }

        private RoundedCardPanel WrapTextCard(string text, bool subtle, bool fillDock)
        {
            RoundedCardPanel card = new RoundedCardPanel();
            card.Dock = fillDock ? DockStyle.Fill : DockStyle.None;
            card.UseSubtleFill = subtle;
            card.Radius = 10;
            card.Padding = ThemeManager.SPad(14, 10, 14, 10);
            card.ApplyTheme(theme);
            TextBox box = ReadOnlyText(text, card.GetEffectiveFillColor(theme), fillDock ? ScrollBars.Vertical : ScrollBars.None);
            card.Controls.Add(box);
            return card;
        }

        internal static bool Confirm(IWin32Window owner, string title, string text, string button)
        {
            using (var dialog = new HostReviewDialog(title, 480, "取消"))
            {
                dialog.body.Controls.Add(dialog.WrapTextCard(text, false, true));
                MaterialButton ok = dialog.AddButton(button, MaterialButtonStyle.Filled, 108);
                ok.Click += delegate
                {
                    dialog.DialogResult = DialogResult.OK;
                    dialog.Close();
                };
                return dialog.ShowDialog(owner) == DialogResult.OK;
            }
        }

        private static string Details(PlayerNbtSummary player, DateTime time, DateTime other, string path)
        {
            string pos = player.HasPos ? string.Format("{0:F1}, {1:F1}, {2:F1}", player.PosX, player.PosY, player.PosZ) : "未知";
            return "等级　　　 " + (player.HasXpLevel ? player.XpLevel.ToString() : "未知") +
                "\n背包条目　 " + (player.HasInventory ? player.InventoryCount.ToString() : "未知") +
                "\n位置　　　 " + pos +
                "\n维度　　　 " + (string.IsNullOrEmpty(player.Dimension) ? "未知" : player.Dimension) +
                "\n修改时间　 " + time.ToString("yyyy-MM-dd HH:mm:ss") + (time > other ? "（文件较新）" : "") +
                "\n\n文件路径\n" + path;
        }

        private RoundedCardPanel BuildComparisonCard(string badgeText, PillVariant variant, string subtitle, string bodyText)
        {
            RoundedCardPanel card = new RoundedCardPanel();
            card.Radius = 10;
            card.Padding = ThemeManager.SPad(12, 10, 12, 10);
            card.ApplyTheme(theme);
            Color fill = card.GetEffectiveFillColor(theme);

            TableLayoutPanel grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Fill;
            grid.BackColor = fill;
            grid.ColumnCount = 1;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            grid.RowCount = 2;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            FlowLayoutPanel head = new FlowLayoutPanel();
            head.Dock = DockStyle.Top;
            head.AutoSize = true;
            head.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            head.WrapContents = true;
            head.BackColor = fill;
            head.Margin = ThemeManager.SPad(0, 0, 0, 8);

            StatusPill pill = new StatusPill();
            pill.Text = badgeText;
            pill.Variant = variant;
            pill.FitToText(68, 10, 24);
            pill.Margin = ThemeManager.SPad(0, 0, 8, 2);
            pill.ApplyTheme(theme);
            head.Controls.Add(pill);

            Label sub = new Label();
            sub.Text = subtitle;
            sub.Font = ThemeManager.BodyBoldFont;
            sub.ForeColor = theme.TextPrimary;
            sub.BackColor = fill;
            sub.AutoSize = true;
            sub.Margin = ThemeManager.SPad(0, 4, 0, 2);
            head.Controls.Add(sub);

            grid.Controls.Add(head, 0, 0);
            TextBox box = ReadOnlyText(bodyText, fill, ScrollBars.None);
            grid.Controls.Add(box, 0, 1);
            card.Controls.Add(grid);
            return card;
        }

        internal static HostReviewDialog Comparison(WorldHostSnapshot snap, PlayerRecord next)
        {
            var dialog = new HostReviewDialog("选择当前房主下次加入时使用的进度", 650, "取消");
            MaterialButton confirm = dialog.AddButton("确认选择并继续", MaterialButtonStyle.Filled, 148);
            confirm.Enabled = false;
            confirm.Click += delegate
            {
                if (!confirm.Enabled) return;
                dialog.DialogResult = DialogResult.OK;
                dialog.Close();
            };

            string headerText = (string.IsNullOrEmpty(snap.HostName) ? "当前房主" : snap.HostName) + "    " + snap.HostUuid +
                "\n两份进度不同。即使上方摘要相同，模组或其他字段也可能存在差异。" +
                "\n文件修改时间只供参考。从独立服转回本地时，玩家文件可能更合适。两份原始数据都会备份。" +
                (next == null
                    ? "\n本次仅准备交接，当前房主不变。"
                    : "\n下一步将把 " + next.DisplayName + "（" + next.FileUuid + "）的角色写入世界，作为新房主。");

            RoundedCardPanel headerCard = dialog.WrapTextCard(headerText, true, false);
            RoundedCardPanel localCard = dialog.BuildComparisonCard(
                "level.dat", PillVariant.Info, "本地主机进度",
                Details(snap.HostPlayerSummary, snap.LevelDatModified, snap.OldHostPlayerDataModified, snap.LevelPath));
            RoundedCardPanel onlineCard = dialog.BuildComparisonCard(
                "playerdata", PillVariant.Warning, "玩家文件进度",
                Details(snap.OldHostPlayerDataSummary, snap.OldHostPlayerDataModified, snap.LevelDatModified, snap.OldHostPlayerDataPath));

            RoundedCardPanel choiceCard = new RoundedCardPanel();
            choiceCard.Radius = 10;
            choiceCard.Padding = ThemeManager.SPad(14, 8, 14, 8);
            choiceCard.ApplyTheme(dialog.theme);
            Color choiceBg = choiceCard.GetEffectiveFillColor(dialog.theme);

            RadioButton useLocal = new ModernRadioButton
            {
                Text = "保留本地主机进度，把它写入当前房主的玩家文件",
                AutoSize = false,
                Font = ThemeManager.BodyBoldFont,
                ForeColor = dialog.theme.TextPrimary,
                BackColor = choiceBg
            };
            RadioButton keepPlayer = new ModernRadioButton
            {
                Text = "保留玩家文件进度，不改动当前房主的玩家文件",
                AutoSize = false,
                Font = ThemeManager.BodyBoldFont,
                ForeColor = dialog.theme.TextPrimary,
                BackColor = choiceBg
            };

            EventHandler selection = delegate
            {
                dialog.KeepLocal = useLocal.Checked;
                confirm.Enabled = useLocal.Checked || keepPlayer.Checked;
            };
            useLocal.CheckedChanged += selection;
            keepPlayer.CheckedChanged += selection;

            choiceCard.Controls.Add(useLocal);
            choiceCard.Controls.Add(keepPlayer);
            dialog.body.Controls.AddRange(new Control[] { headerCard, localCard, onlineCard, choiceCard });

            Action layout = delegate
            {
                Panel panel = dialog.body;
                int pad = ThemeManager.S(12);
                int rawW = panel.ClientSize.Width;
                bool stacked = rawW < ThemeManager.S(680);
                int width = Math.Max(160, rawW - (stacked ? SystemInformation.VerticalScrollBarWidth + 8 : 2));
                int column = stacked ? width : (width - pad) / 2;
                int y = panel.AutoScrollPosition.Y;
                int measuredHeader = TextRenderer.MeasureText(
                    headerText,
                    dialog.Font,
                    new Size(Math.Max(120, width - ThemeManager.S(36)), int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                int headerHeight = Math.Max(ThemeManager.S(100), measuredHeader + ThemeManager.S(28));
                int radioH = Math.Max(ThemeManager.S(34), dialog.Font.Height * 2);
                int choiceCardH = radioH * 2 + ThemeManager.S(20);
                int minCardH = Math.Max(ThemeManager.S(220), dialog.Font.Height * 13 + ThemeManager.S(24));
                int cardH = stacked
                    ? minCardH
                    : Math.Max(minCardH, panel.ClientSize.Height - headerHeight - choiceCardH - pad * 2 - 4);

                headerCard.SetBounds(0, y, width, headerHeight);
                y += headerHeight + pad;
                localCard.SetBounds(0, y, column, cardH);
                if (stacked)
                {
                    y += cardH + pad;
                    onlineCard.SetBounds(0, y, column, cardH);
                }
                else
                {
                    onlineCard.SetBounds(column + pad, y, width - column - pad, cardH);
                }
                y += cardH + pad;
                choiceCard.SetBounds(0, y, width, choiceCardH);
                int innerW = Math.Max(100, choiceCard.ClientSize.Width - ThemeManager.S(28));
                useLocal.SetBounds(ThemeManager.S(14), ThemeManager.S(8), innerW, radioH);
                keepPlayer.SetBounds(ThemeManager.S(14), ThemeManager.S(10) + radioH, innerW, radioH);
            };

            dialog.body.Resize += delegate { layout(); };
            dialog.Shown += delegate { layout(); };
            layout();
            return dialog;
        }

        private void OpenFolderButton(string caption, string explorerArgs)
        {
            AddButton(caption, MaterialButtonStyle.Outlined, 112).Click += delegate
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", explorerArgs)); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "打开目录失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
        }

        internal static bool Complete(
            IWin32Window owner,
            HostAction action,
            string world,
            string backup,
            string hostLabel,
            string targetLabel,
            bool canContinue, bool? receiving)
        {
            string title = action == HostAction.Unbind ? "已解除房主绑定" :
                action == HostAction.Bind ? "已指定房主" : action == HostAction.Replace
                ? "已换主"
                : action == HostAction.RestoreSelf
                    ? "已恢复本人进度"
                    : "仅同步完成，尚未换主";

            using (var dialog = new HostReviewDialog(title, 430, "关闭"))
            {
                bool ftb = Directory.Exists(Path.Combine(world, "ftbquests")) || Directory.Exists(Path.Combine(world, "ftbteams"));
                string summary;
                if (action == HostAction.Replace || action == HostAction.Bind || action == HostAction.Unbind)
                {
                    bool unbound = action == HostAction.Unbind;
                    summary = unbound ? "已解除绑定，下一次开档按登录账号读取角色。游戏会重新绑定开档账号。" :
                        "已指定 " + targetLabel + "。请由对应账号首先开档。";
                    if (receiving != true)
                        summary += "\n准备发送：请直接发送整个世界文件夹，发送前请勿再次开档。";
                    if (receiving != false)
                        summary += "\n我来开档：请用原联机账号进入。UUID 变化时可能出现新角色。";
                    if (action != HostAction.Replace)
                        summary += "\n备份仅用于撤销世界设置变更，未备份背包等玩家数据。";
                }
                else if (action == HostAction.RestoreSelf)
                {
                    summary = "已从玩家文件恢复当前房主（" + hostLabel + "）的本地进度。本次写入已通过校验。";
                }
                else
                {
                    summary = "当前房主仍是 " + hostLabel + "（尚未换主）。\n" +
                        "请把整个世界文件夹发给朋友，并告知对方先换房主再进游戏。";
                }

                string text = summary +
                    "\n\n世界存档路径\n" + world +
                    (ftb
                        ? "\n\nFTB 任务提示\n检测到 ftbquests / ftbteams 目录：请保留整个世界文件夹中的任务和队伍数据。\n" +
                          "双方请使用相同整合包、原账号 UUID 和原队伍。换房主不会自动转让 FTB 队长、合并奖励或转移身份，工具备份也不包含这些独立数据。"
                        : "\n\n地图需在各自电脑上单独迁移，不需要互发地图。") +
                    "\n\n本次备份\n" + backup;

                dialog.body.Controls.Add(dialog.WrapTextCard(text, false, true));
                dialog.OpenFolderButton("查看本次备份", "\"" + backup + "\"");
                dialog.OpenFolderButton("定位世界存档", "/select,\"" + world + "\"");
                if (canContinue)
                {
                    MaterialButton nextBtn = dialog.AddButton("继续迁移我的地图", MaterialButtonStyle.Filled, 148);
                    nextBtn.Click += delegate
                    {
                        dialog.DialogResult = DialogResult.OK;
                        dialog.Close();
                    };
                }
                return dialog.ShowDialog(owner) == DialogResult.OK;
            }
        }

        internal static void CompleteMigration(
            IWin32Window owner,
            string world,
            PlayerMigrateResult result)
        {
            using (var dialog = new HostReviewDialog("玩家数据转换完成", 430, "关闭"))
            {
                string text =
                    string.Join("\n", result.Log.ToArray()) +
                    "\n\n世界存档路径\n" + world +
                    "\n\n如需撤销本次转换，可在主界面点击「备份管理与还原」一键无损恢复。";
                dialog.body.Controls.Add(dialog.WrapTextCard(text, false, true));
                dialog.OpenFolderButton("查看本次备份", "\"" + result.ManifestBackupDir + "\"");
                dialog.OpenFolderButton("定位世界存档", "/select,\"" + world + "\"");
                dialog.ShowDialog(owner);
            }
        }
    }
}
