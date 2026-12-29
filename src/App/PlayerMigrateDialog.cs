using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using MCHostSwitcher.Core;

namespace MCHostSwitcher.UI
{
    internal sealed class PlayerMigrateDialog : Form
    {
        private readonly ThemePalette theme = ThemeManager.Current;
        private readonly WorldHostSnapshot snapshot;
        private readonly List<PlayerRecord> validPlayers;

        private readonly WideDropDownComboBox sourceCombo;
        private readonly Label sourceSummaryLabel;

        private readonly RadioButton radioExisting;
        private readonly WideDropDownComboBox targetCombo;
        private readonly RadioButton radioOfflineName;
        private readonly ModernTextBox offlineNameBox;
        private readonly Label offlineComputedLabel;
        private readonly RadioButton radioManualUuid;
        private readonly ModernTextBox manualUuidBox;
        private readonly Label manualParsedLabel;

        private readonly RoundedCardPanel targetPreviewCard;
        private readonly Label targetPreviewTitle;
        private readonly Label targetPreviewBody;

        private readonly CheckBox removeSourceCheck;
        private readonly Label removeSourceHintLabel;

        private readonly MaterialButton confirmBtn;
        private readonly MaterialButton cancelBtn;

        private bool suppressEvents;

        internal PlayerRecord SelectedSource { get; private set; }
        internal string TargetUuid { get; private set; }
        internal bool RemoveSourceFiles { get; private set; }
        internal PlayerRecord MatchedExistingTarget { get; private set; }

        internal PlayerMigrateDialog(WorldHostSnapshot snap, PlayerRecord initialSource)
        {
            snapshot = snap;
            validPlayers = snap.Players.Where(p => p.ParseOk).ToList();

            Text = "玩家数据转换（角色 UUID 迁移）";
            Font = ThemeManager.BodyFont;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = theme.CanvasBg;
            ForeColor = theme.TextPrimary;
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize = new Size(Math.Min(area.Width - 16, ThemeManager.S(600)), Math.Min(area.Height - 24, ThemeManager.S(520)));
            Size = new Size(Math.Min(area.Width - 24, ThemeManager.S(760)), Math.Min(area.Height - 32, ThemeManager.S(680)));
            Padding = ThemeManager.SPad(18, 14, 18, 12);
            ThemeManager.ApplyTitleBarTheme(this);

            FlowLayoutPanel footer = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Padding = ThemeManager.SPad(0, 10, 0, 0),
                BackColor = theme.CanvasBg
            };

            cancelBtn = new MaterialButton();
            cancelBtn.ButtonStyle = MaterialButtonStyle.Outlined;
            cancelBtn.CornerRadius = 17;
            cancelBtn.Text = "取消";
            cancelBtn.FitWidth(86, 16, 34);
            cancelBtn.Margin = ThemeManager.SPad(8, 2, 0, 2);
            cancelBtn.ApplyTheme(theme);
            cancelBtn.Click += delegate
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };
            footer.Controls.Add(cancelBtn);

            confirmBtn = new MaterialButton();
            confirmBtn.ButtonStyle = MaterialButtonStyle.Filled;
            confirmBtn.CornerRadius = 17;
            confirmBtn.Text = "下一步 · 核对计划";
            confirmBtn.FitWidth(148, 16, 34);
            confirmBtn.Margin = ThemeManager.SPad(8, 2, 0, 2);
            confirmBtn.Enabled = false;
            confirmBtn.ApplyTheme(theme);
            confirmBtn.Click += delegate
            {
                if (!confirmBtn.Enabled) return;
                DialogResult = DialogResult.OK;
                Close();
            };
            footer.Controls.Add(confirmBtn);

            Panel scrollBody = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = theme.CanvasBg
            };

            TableLayoutPanel stack = new TableLayoutPanel();
            stack.Dock = DockStyle.Top;
            stack.AutoSize = true;
            stack.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            stack.ColumnCount = 1;
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            stack.BackColor = theme.CanvasBg;
            stack.RowCount = 3;
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Card 1: Source player
            RoundedCardPanel sourceCard = CreateCard(false);
            Color srcFill = sourceCard.GetEffectiveFillColor(theme);
            TableLayoutPanel srcGrid = CreateVerticalGrid(srcFill, 3);

            Label srcTitle = new Label
            {
                Text = "1. 选择源玩家（数据来源）",
                Font = ThemeManager.BodyBoldFont,
                ForeColor = theme.TextPrimary,
                BackColor = srcFill,
                AutoSize = true,
                Margin = ThemeManager.SPad(0, 0, 0, 6)
            };
            srcGrid.Controls.Add(srcTitle, 0, 0);

            sourceCombo = new WideDropDownComboBox();
            sourceCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            sourceCombo.FormattingEnabled = true;
            sourceCombo.Dock = DockStyle.Top;
            sourceCombo.Margin = ThemeManager.SPad(0, 0, 0, 8);
            sourceCombo.Format += delegate(object sender, ListControlConvertEventArgs args)
            {
                PlayerRecord p = args.ListItem as PlayerRecord;
                if (p != null)
                {
                    args.Value = p.DisplayName + "  ·  " + p.UuidVersionLabel + "  ·  " + p.FileUuid;
                }
            };
            sourceCombo.ApplyTheme(theme);
            foreach (PlayerRecord p in validPlayers)
            {
                sourceCombo.Items.Add(p);
            }
            sourceCombo.UpdateDropDownWidth();
            srcGrid.Controls.Add(sourceCombo, 0, 1);

            sourceSummaryLabel = new Label
            {
                Text = "",
                Font = ThemeManager.CaptionFont,
                ForeColor = theme.TextSecondary,
                BackColor = srcFill,
                AutoSize = true,
                MaximumSize = new Size(ThemeManager.S(660), 0),
                Margin = new Padding(0)
            };
            srcGrid.Controls.Add(sourceSummaryLabel, 0, 2);

            sourceCard.Controls.Add(srcGrid);
            stack.Controls.Add(sourceCard, 0, 0);

            // Card 2: Target UUID selection (3 modes)
            RoundedCardPanel targetCard = CreateCard(false);
            Color tgtFill = targetCard.GetEffectiveFillColor(theme);
            TableLayoutPanel tgtGrid = CreateVerticalGrid(tgtFill, 8);

            Label tgtTitle = new Label
            {
                Text = "2. 选择目标 UUID（三种来源任选其一）",
                Font = ThemeManager.BodyBoldFont,
                ForeColor = theme.TextPrimary,
                BackColor = tgtFill,
                AutoSize = true,
                Margin = ThemeManager.SPad(0, 0, 0, 6)
            };
            tgtGrid.Controls.Add(tgtTitle, 0, 0);

            radioExisting = new ModernRadioButton
            {
                Text = "从当前存档已有玩家中选择目标角色（覆盖到目标 UUID）",
                Font = ThemeManager.BodyBoldFont,
                ForeColor = theme.TextPrimary,
                BackColor = tgtFill,
                AutoSize = true,
                Margin = ThemeManager.SPad(0, 2, 0, 4)
            };
            tgtGrid.Controls.Add(radioExisting, 0, 1);

            targetCombo = new WideDropDownComboBox();
            targetCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            targetCombo.FormattingEnabled = true;
            targetCombo.Dock = DockStyle.Top;
            targetCombo.Margin = ThemeManager.SPad(20, 0, 0, 8);
            targetCombo.Format += delegate(object sender, ListControlConvertEventArgs args)
            {
                PlayerRecord p = args.ListItem as PlayerRecord;
                if (p != null)
                {
                    args.Value = p.DisplayName + "  ·  " + p.UuidVersionLabel + "  ·  " + p.FileUuid;
                }
            };
            targetCombo.ApplyTheme(theme);
            tgtGrid.Controls.Add(targetCombo, 0, 2);

            radioOfflineName = new ModernRadioButton
            {
                Text = "按昵称一键计算标准离线 UUID（OfflinePlayer:<昵称>）",
                Font = ThemeManager.BodyBoldFont,
                ForeColor = theme.TextPrimary,
                BackColor = tgtFill,
                AutoSize = true,
                Margin = ThemeManager.SPad(0, 2, 0, 4)
            };
            tgtGrid.Controls.Add(radioOfflineName, 0, 3);

            TableLayoutPanel offlineRow = new TableLayoutPanel();
            offlineRow.Dock = DockStyle.Top;
            offlineRow.AutoSize = true;
            offlineRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            offlineRow.BackColor = tgtFill;
            offlineRow.ColumnCount = 2;
            offlineRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
            offlineRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
            offlineRow.Margin = ThemeManager.SPad(20, 0, 0, 8);

            offlineNameBox = new ModernTextBox
            {
                Font = ThemeManager.BodyFont,
                Dock = DockStyle.Fill,
                Margin = ThemeManager.SPad(0, 0, 8, 0)
            };
            offlineNameBox.ApplyTheme(theme);
            offlineRow.Controls.Add(offlineNameBox, 0, 0);

            offlineComputedLabel = new Label
            {
                Text = "输入昵称自动计算标准离线 UUID",
                Font = ThemeManager.MonoFont,
                ForeColor = theme.TextSecondary,
                BackColor = tgtFill,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = ThemeManager.SPad(0, 3, 0, 0)
            };
            offlineRow.Controls.Add(offlineComputedLabel, 1, 0);
            tgtGrid.Controls.Add(offlineRow, 0, 4);

            radioManualUuid = new ModernRadioButton
            {
                Text = "手动输入任意合法目标 UUID（支持带或不带连字符，自动规范化）",
                Font = ThemeManager.BodyBoldFont,
                ForeColor = theme.TextPrimary,
                BackColor = tgtFill,
                AutoSize = true,
                Margin = ThemeManager.SPad(0, 2, 0, 4)
            };
            tgtGrid.Controls.Add(radioManualUuid, 0, 5);

            TableLayoutPanel manualRow = new TableLayoutPanel();
            manualRow.Dock = DockStyle.Top;
            manualRow.AutoSize = true;
            manualRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            manualRow.BackColor = tgtFill;
            manualRow.ColumnCount = 2;
            manualRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
            manualRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
            manualRow.Margin = ThemeManager.SPad(20, 0, 0, 8);

            manualUuidBox = new ModernTextBox
            {
                Font = ThemeManager.MonoFont,
                Dock = DockStyle.Fill,
                Margin = ThemeManager.SPad(0, 0, 8, 0)
            };
            manualUuidBox.ApplyTheme(theme);
            manualRow.Controls.Add(manualUuidBox, 0, 0);

            manualParsedLabel = new Label
            {
                Text = "请输入 32 位或 36 位 UUID",
                Font = ThemeManager.CaptionFont,
                ForeColor = theme.TextSecondary,
                BackColor = tgtFill,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = ThemeManager.SPad(0, 4, 0, 0)
            };
            manualRow.Controls.Add(manualParsedLabel, 1, 0);
            tgtGrid.Controls.Add(manualRow, 0, 6);

            targetPreviewCard = CreateCard(true);
            targetPreviewCard.Margin = ThemeManager.SPad(0, 4, 0, 0);
            Color prevFill = targetPreviewCard.GetEffectiveFillColor(theme);
            TableLayoutPanel prevGrid = CreateVerticalGrid(prevFill, 2);

            targetPreviewTitle = new Label
            {
                Text = "目标对比与迁移预览",
                Font = ThemeManager.CaptionBoldFont,
                ForeColor = theme.TextPrimary,
                BackColor = prevFill,
                AutoSize = true,
                Margin = ThemeManager.SPad(0, 0, 0, 4)
            };
            prevGrid.Controls.Add(targetPreviewTitle, 0, 0);

            targetPreviewBody = new Label
            {
                Text = "",
                Font = ThemeManager.CaptionFont,
                ForeColor = theme.TextSecondary,
                BackColor = prevFill,
                AutoSize = true,
                MaximumSize = new Size(ThemeManager.S(640), 0),
                Margin = new Padding(0)
            };
            prevGrid.Controls.Add(targetPreviewBody, 0, 1);
            targetPreviewCard.Controls.Add(prevGrid);
            tgtGrid.Controls.Add(targetPreviewCard, 0, 7);

            targetCard.Controls.Add(tgtGrid);
            stack.Controls.Add(targetCard, 0, 1);

            // Card 3: Sync policy & advanced remove-source option
            RoundedCardPanel optCard = CreateCard(false);
            Color optFill = optCard.GetEffectiveFillColor(theme);
            TableLayoutPanel optGrid = CreateVerticalGrid(optFill, 3);

            Label syncInfo = new Label
            {
                Text = "3. 迁移策略与高级选项\n" +
                    "默认复制迁移，完整保留源角色文件；进度（advancements）与统计（stats）将一并同步。\n" +
                    "若源角色无进度/统计而目标存在旧残留文件，覆盖时会先备份再清理目标旧残留，避免脏混合。",
                Font = ThemeManager.CaptionFont,
                ForeColor = theme.TextSecondary,
                BackColor = optFill,
                AutoSize = true,
                MaximumSize = new Size(ThemeManager.S(660), 0),
                Margin = ThemeManager.SPad(0, 0, 0, 8)
            };
            optGrid.Controls.Add(syncInfo, 0, 0);

            removeSourceCheck = new ModernCheckBox
            {
                Text = "高级选项：覆盖并校验通过后移除源角色文件（默认不勾选）",
                Font = ThemeManager.BodyBoldFont,
                ForeColor = theme.TextPrimary,
                BackColor = optFill,
                AutoSize = true,
                Checked = false,
                Margin = ThemeManager.SPad(0, 0, 0, 4)
            };
            optGrid.Controls.Add(removeSourceCheck, 0, 1);

            removeSourceHintLabel = new Label
            {
                Text = "",
                Font = ThemeManager.CaptionFont,
                ForeColor = theme.TextMuted,
                BackColor = optFill,
                AutoSize = true,
                MaximumSize = new Size(ThemeManager.S(660), 0),
                Margin = ThemeManager.SPad(20, 0, 0, 0)
            };
            optGrid.Controls.Add(removeSourceHintLabel, 0, 2);

            optCard.Controls.Add(optGrid);
            stack.Controls.Add(optCard, 0, 2);

            scrollBody.Controls.Add(stack);
            Controls.Add(scrollBody);
            Controls.Add(footer);

            // Wire events
            sourceCombo.SelectedIndexChanged += delegate
            {
                if (suppressEvents) return;
                OnSourceChanged();
            };
            radioExisting.CheckedChanged += delegate { if (!suppressEvents) UpdateState(); };
            radioOfflineName.CheckedChanged += delegate { if (!suppressEvents) UpdateState(); };
            radioManualUuid.CheckedChanged += delegate { if (!suppressEvents) UpdateState(); };
            targetCombo.SelectedIndexChanged += delegate
            {
                if (suppressEvents) return;
                if (!radioExisting.Checked) radioExisting.Checked = true;
                UpdateState();
            };
            offlineNameBox.TextChanged += delegate
            {
                if (suppressEvents) return;
                if (!radioOfflineName.Checked) radioOfflineName.Checked = true;
                UpdateState();
            };
            manualUuidBox.TextChanged += delegate
            {
                if (suppressEvents) return;
                if (!radioManualUuid.Checked) radioManualUuid.Checked = true;
                UpdateState();
            };
            removeSourceCheck.CheckedChanged += delegate
            {
                if (!suppressEvents) UpdateState();
            };

            // Initial selection
            suppressEvents = true;
            int initIdx = 0;
            if (initialSource != null)
            {
                for (int i = 0; i < validPlayers.Count; i++)
                {
                    if (string.Equals(validPlayers[i].FileUuid, initialSource.FileUuid, StringComparison.OrdinalIgnoreCase))
                    {
                        initIdx = i;
                        break;
                    }
                }
            }
            if (sourceCombo.Items.Count > 0) sourceCombo.SelectedIndex = initIdx;
            suppressEvents = false;

            OnSourceChanged();

            AcceptButton = null;
            KeyPreview = true;
            Shown += delegate { cancelBtn.Focus(); };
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

        private RoundedCardPanel CreateCard(bool subtle)
        {
            RoundedCardPanel card = new RoundedCardPanel();
            card.Dock = DockStyle.Top;
            card.AutoSize = true;
            card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            card.UseSubtleFill = subtle;
            card.Radius = 10;
            card.Padding = ThemeManager.SPad(14, 10, 14, 10);
            card.Margin = ThemeManager.SPad(0, 0, 0, 10);
            card.ApplyTheme(theme);
            return card;
        }

        private static TableLayoutPanel CreateVerticalGrid(Color bg, int rows)
        {
            TableLayoutPanel g = new TableLayoutPanel();
            g.Dock = DockStyle.Top;
            g.AutoSize = true;
            g.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            g.BackColor = bg;
            g.ColumnCount = 1;
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            g.RowCount = rows;
            for (int i = 0; i < rows; i++) g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            return g;
        }

        private void OnSourceChanged()
        {
            suppressEvents = true;
            PlayerRecord src = sourceCombo.SelectedItem as PlayerRecord;
            targetCombo.Items.Clear();
            List<PlayerRecord> others = snapshot.Players.Where(p =>
                (snapshot.IsModern || !p.IsCurrentHost) &&
                (src == null || !string.Equals(p.FileUuid, src.FileUuid, StringComparison.OrdinalIgnoreCase))).ToList();
            foreach (PlayerRecord p in others)
            {
                targetCombo.Items.Add(p);
            }
            targetCombo.UpdateDropDownWidth();

            bool hasOthers = targetCombo.Items.Count > 0;
            radioExisting.Enabled = hasOthers;
            targetCombo.Enabled = hasOthers;
            if (hasOthers)
            {
                // Prefer selecting a same-name other UUID if present
                int preferred = 0;
                if (src != null && !string.IsNullOrEmpty(src.PlayerName))
                {
                    for (int i = 0; i < others.Count; i++)
                    {
                        if (string.Equals(others[i].PlayerName, src.PlayerName, StringComparison.OrdinalIgnoreCase))
                        {
                            preferred = i;
                            break;
                        }
                    }
                }
                targetCombo.SelectedIndex = preferred;
                if (!radioOfflineName.Checked && !radioManualUuid.Checked)
                {
                    radioExisting.Checked = true;
                }
            }
            else
            {
                if (radioExisting.Checked || (!radioOfflineName.Checked && !radioManualUuid.Checked))
                {
                    radioOfflineName.Checked = true;
                }
            }

            if (src != null && !string.IsNullOrEmpty(src.PlayerName) && string.IsNullOrWhiteSpace(offlineNameBox.Text))
            {
                offlineNameBox.Text = src.PlayerName;
            }
            suppressEvents = false;
            UpdateState();
        }

        private void UpdateState()
        {
            PlayerRecord src = sourceCombo.SelectedItem as PlayerRecord;
            SelectedSource = src;
            TargetUuid = null;
            MatchedExistingTarget = null;

            if (src == null)
            {
                sourceSummaryLabel.Text = "当前世界没有可用的玩家角色文件。";
                confirmBtn.Enabled = false;
                return;
            }

            string srcHostNote = src.IsCurrentHost ? "  ·  【当前绑定房主】" : string.Empty;
            string srcDupNote = src.HasDuplicateNameMultiUuid ? "  ·  【同名多UUID】" : string.Empty;
            sourceSummaryLabel.Text =
                "UUID：" + src.FileUuid + srcHostNote + srcDupNote + "\n" +
                "类型：" + (string.IsNullOrEmpty(src.UuidKindDescription) ? src.UuidVersionLabel : src.UuidKindDescription) + "\n" +
                "摘要：" + HostReplaceService.FormatPlayerSummaryLine(src.Summary) + "\n" +
                "关联文件：进度(advancements) " + (src.HasAdvancements ? "有" : "无") +
                "  |  统计(stats) " + (src.HasStats ? "有" : "无");

            // Update offline preview
            string trimmedName = (offlineNameBox.Text ?? string.Empty).Trim();
            string computedOffline = null;
            if (trimmedName.Length > 0)
            {
                computedOffline = NbtReader.ComputeStandardOfflineUuid(trimmedName);
                offlineComputedLabel.Text = computedOffline;
                offlineComputedLabel.ForeColor = theme.Primary;
            }
            else
            {
                offlineComputedLabel.Text = "输入昵称自动计算标准离线 UUID";
                offlineComputedLabel.ForeColor = theme.TextMuted;
            }

            // Update manual preview
            string manualNormalized = null;
            string manualRaw = (manualUuidBox.Text ?? string.Empty).Trim();
            if (manualRaw.Length == 0)
            {
                manualParsedLabel.Text = "支持 32 位无连字符或 36 位标准格式";
                manualParsedLabel.ForeColor = theme.TextMuted;
            }
            else if (NbtReader.TryNormalizeUuid(manualRaw, out manualNormalized) && manualNormalized != Guid.Empty.ToString())
            {
                manualParsedLabel.Text = "有效 · " + NbtReader.GetUuidVersionLabel(manualNormalized, null);
                manualParsedLabel.ForeColor = theme.Success;
            }
            else
            {
                manualNormalized = null;
                manualParsedLabel.Text = "UUID 格式无效或为全零 UUID";
                manualParsedLabel.ForeColor = theme.Danger;
            }

            // Resolve active target UUID
            string resolved = null;
            string targetHintName = null;
            if (radioExisting.Checked)
            {
                PlayerRecord picked = targetCombo.SelectedItem as PlayerRecord;
                if (picked != null)
                {
                    resolved = picked.FileUuid;
                    targetHintName = picked.PlayerName;
                }
            }
            else if (radioOfflineName.Checked)
            {
                resolved = computedOffline;
                targetHintName = trimmedName;
            }
            else if (radioManualUuid.Checked)
            {
                resolved = manualNormalized;
            }

            // Active host remove-source guard
            bool isBoundHost = (!snapshot.IsModern && snapshot.HasPlayerTag &&
                string.Equals(snapshot.HostUuid, src.FileUuid, StringComparison.OrdinalIgnoreCase)) ||
                (snapshot.IsModern && !string.IsNullOrEmpty(snapshot.HostUuid) &&
                string.Equals(snapshot.HostUuid, src.FileUuid, StringComparison.OrdinalIgnoreCase));

            if (isBoundHost)
            {
                suppressEvents = true;
                removeSourceCheck.Checked = false;
                removeSourceCheck.Enabled = false;
                suppressEvents = false;
                removeSourceHintLabel.Text = "源角色是当前绑定房主，为防破坏房主引用已禁止直接移除源；请使用默认复制迁移，或先更换/解绑房主。";
                removeSourceHintLabel.ForeColor = theme.Warning;
            }
            else
            {
                removeSourceCheck.Enabled = true;
                if (removeSourceCheck.Checked)
                {
                    removeSourceHintLabel.Text = "将在目标写入并回读校验通过后移除源 .dat、advancements 与 stats（备份区保留原件，可一键撤销）。";
                    removeSourceHintLabel.ForeColor = theme.Warning;
                }
                else
                {
                    removeSourceHintLabel.Text = "默认复制模式：源角色 .dat、advancements 与 stats 保持原样不动。";
                    removeSourceHintLabel.ForeColor = theme.TextMuted;
                }
            }
            RemoveSourceFiles = removeSourceCheck.Enabled && removeSourceCheck.Checked;

            // Update target preview card & confirm button
            string blocked = snapshot.MigrationBlockReason(src, resolved);
            if (blocked != null)
            {
                targetPreviewTitle.Text = "请先核对当前房主";
                targetPreviewTitle.ForeColor = theme.Danger;
                targetPreviewBody.Text = blocked;
                targetPreviewBody.ForeColor = theme.Danger;
                confirmBtn.Enabled = false;
                return;
            }
            if (string.IsNullOrEmpty(resolved))
            {
                targetPreviewTitle.Text = "请选择或输入有效的目标 UUID";
                targetPreviewTitle.ForeColor = theme.TextSecondary;
                targetPreviewBody.Text = "在上方三种方式中选择一种，以预览迁移目标与对比信息。";
                targetPreviewBody.ForeColor = theme.TextMuted;
                confirmBtn.Enabled = false;
                return;
            }

            if (string.Equals(resolved, src.FileUuid, StringComparison.OrdinalIgnoreCase))
            {
                targetPreviewTitle.Text = "目标 UUID 与源玩家相同，无需转换";
                targetPreviewTitle.ForeColor = theme.Danger;
                targetPreviewBody.Text = "源与目标均为 " + resolved + "，请选择其他目标 UUID。";
                targetPreviewBody.ForeColor = theme.Danger;
                confirmBtn.Enabled = false;
                return;
            }

            TargetUuid = resolved;
            PlayerRecord existing = snapshot.Players.SingleOrDefault(p =>
                string.Equals(p.FileUuid, resolved, StringComparison.OrdinalIgnoreCase));
            MatchedExistingTarget = existing;

            string dirPrefix = snapshot.IsModern ? "players/data/" : "playerdata/";
            string targetTypeDesc = NbtReader.GetUuidKindDescription(resolved,
                existing != null && !string.IsNullOrEmpty(existing.PlayerName) ? existing.PlayerName : targetHintName);

            if (existing != null)
            {
                targetPreviewTitle.Text = "⚠ 目标角色已存在（将先完整备份再覆盖）";
                targetPreviewTitle.ForeColor = theme.Warning;
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("目标玩家：" + existing.DisplayName + "   (" + existing.FileUuid + ")");
                sb.AppendLine("目标类型：" + targetTypeDesc);
                sb.AppendLine("原目标摘要：" + (existing.ParseOk ? HostReplaceService.FormatPlayerSummaryLine(existing.Summary) : ("不可用：" + existing.Problem)));
                sb.AppendLine("原目标文件：进度 " + (existing.HasAdvancements ? "有" : "无") + "  |  统计 " + (existing.HasStats ? "有" : "无"));
                if ((!src.HasAdvancements && existing.HasAdvancements) || (!src.HasStats && existing.HasStats))
                {
                    sb.Append("注意：源角色缺少部分进度或统计，覆盖时将备份并清理目标对应的旧残留文件，避免数据脏混合。");
                }
                else
                {
                    sb.Append("执行后将用源角色的背包/位置/NBT（内部 UUID 改为目标）及进度、统计覆盖目标。");
                }
                targetPreviewBody.Text = sb.ToString();
                targetPreviewBody.ForeColor = theme.TextPrimary;
            }
            else
            {
                string advHash = snapshot.OrphanAdvancementsHash(resolved);
                string statHash = snapshot.OrphanStatsHash(resolved);
                if (advHash == null || statHash == null)
                {
                    targetPreviewTitle.Text = "无法核验目标进度或统计文件";
                    targetPreviewTitle.ForeColor = theme.Danger;
                    targetPreviewBody.Text = "请检查文件权限并刷新预览。";
                    targetPreviewBody.ForeColor = theme.Danger;
                    TargetUuid = null;
                    confirmBtn.Enabled = false;
                    return;
                }
                targetPreviewTitle.Text = "目标为新 UUID（将在存档中新建档案）";
                targetPreviewTitle.ForeColor = theme.Primary;
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("目标 UUID：" + resolved);
                sb.AppendLine("目标类型：" + targetTypeDesc);
                sb.Append("写入位置：" + dirPrefix + resolved + ".dat，同步迁移进度与统计。");
                if (advHash != "-" || statHash != "-")
                {
                    sb.Append("\n检测到该目标 UUID 存在历史残留的进度/统计文件，执行前将先备份并按源状态同步。");
                }
                targetPreviewBody.Text = sb.ToString();
                targetPreviewBody.ForeColor = theme.TextSecondary;
            }

            confirmBtn.Enabled = true;
        }
    }
}
