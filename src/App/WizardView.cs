using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MCHostSwitcher.Core;

namespace MCHostSwitcher.UI
{
    internal enum WizardScenario
    {
        OldHostHandover = 0,
        NewHostTakeover = 1,
        OldGuestMigrate = 2,
        HostSharePackage = 3
    }

    internal sealed class WizardNavigateEventArgs : EventArgs
    {
        public bool GoToHost { get; private set; }
        public ConversionDirection Direction { get; private set; }
        public ConversionOutputMode OutputMode { get; private set; }
        public bool CustomExport { get; private set; }

        public static WizardNavigateEventArgs ToHost()
        {
            WizardNavigateEventArgs args = new WizardNavigateEventArgs();
            args.GoToHost = true;
            return args;
        }

        public static WizardNavigateEventArgs ToXaero(ConversionDirection dir, ConversionOutputMode mode, bool customExport)
        {
            WizardNavigateEventArgs args = new WizardNavigateEventArgs();
            args.GoToHost = false;
            args.Direction = dir;
            args.OutputMode = mode;
            args.CustomExport = customExport;
            return args;
        }
    }

    internal sealed class WizardView : Panel, IThemeable
    {
        private readonly TableLayoutPanel rootLayout;
        private readonly TableLayoutPanel titlePanel;
        private readonly Label titleLabel;
        private readonly Label subtitleLabel;

        // Environment status pills
        private readonly RoundedCardPanel envCard;
        private readonly FlowLayoutPanel envFlow;
        private readonly StatusPill dirPill;
        private readonly StatusPill gamePill;
        private readonly StatusPill assetPill;

        // 4 scenario cards
        private readonly TableLayoutPanel cardsGrid;
        private readonly RoundedCardPanel[] scenarioCards = new RoundedCardPanel[4];
        private readonly StatusPill[] scenarioBadges = new StatusPill[4];
        private readonly Label[] scenarioTitles = new Label[4];
        private readonly Label[] scenarioDescs = new Label[4];
        private WizardScenario activeScenario = WizardScenario.OldHostHandover;

        // Stepper card
        private readonly RoundedCardPanel stepperCard;
        private readonly Label stepperHeaderLabel;
        private readonly RoundedCardPanel reminderBanner;
        private readonly Label reminderLabel;
        private readonly TableLayoutPanel stepsContainer;
        private readonly TableLayoutPanel serverHintRow;
        private readonly Label serverHintLabel;
        private readonly MaterialButton backupHintBtn;
        private readonly MaterialButton serverHintBtn;
        private string hostStepBadge;
        private string mapStepBadge;

        public event EventHandler<WizardNavigateEventArgs> NavigateRequested;
        public event EventHandler BackupRequested;

        public WizardScenario ActiveScenario
        {
            get { return activeScenario; }
        }

        public WizardView()
        {
            AutoScroll = true;
            Padding = ThemeManager.SPad(20, 10, 20, 14);
            DoubleBuffered = true;

            rootLayout = new TableLayoutPanel();
            rootLayout.Dock = DockStyle.Top;
            rootLayout.AutoSize = true;
            rootLayout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            rootLayout.ColumnCount = 1;
            rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            rootLayout.RowCount = 4;
            rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(rootLayout);

            // Title block (AutoSize rows so title & subtitle never collide at any DPI)
            titlePanel = new TableLayoutPanel();
            titlePanel.Dock = DockStyle.Top;
            titlePanel.AutoSize = true;
            titlePanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            titlePanel.ColumnCount = 1;
            titlePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            titlePanel.RowCount = 2;
            titlePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            titlePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            titlePanel.Margin = ThemeManager.SPad(0, 0, 0, 6);

            titleLabel = new Label();
            titleLabel.Text = "你想做什么？";
            titleLabel.Font = ThemeManager.PageTitleFont;
            titleLabel.AutoSize = true;
            titleLabel.Margin = ThemeManager.SPad(2, 0, 0, 4);
            titlePanel.Controls.Add(titleLabel, 0, 0);

            subtitleLabel = new Label();
            subtitleLabel.Text = "选一个最符合你当前情况的卡片，下面会一步步带你做完，并自动帮你填好选项。";
            subtitleLabel.Font = ThemeManager.BodyFont;
            subtitleLabel.AutoSize = true;
            subtitleLabel.Margin = ThemeManager.SPad(2, 0, 0, 0);
            titlePanel.Controls.Add(subtitleLabel, 0, 1);

            rootLayout.Controls.Add(titlePanel, 0, 0);

            // Env readiness strip (AutoSize + wrap-friendly FlowLayoutPanel)
            envCard = new RoundedCardPanel();
            envCard.Dock = DockStyle.Top;
            envCard.AutoSize = true;
            envCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            envCard.Margin = ThemeManager.SPad(0, 0, 0, 8);
            envCard.Padding = ThemeManager.SPad(12, 6, 12, 6);

            envFlow = new FlowLayoutPanel();
            envFlow.Dock = DockStyle.Top;
            envFlow.AutoSize = true;
            envFlow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            envFlow.WrapContents = true;
            envFlow.Margin = new Padding(0);

            dirPill = new StatusPill();
            dirPill.Text = "未定位目录";
            dirPill.Variant = PillVariant.Warning;
            dirPill.FitToText(120, 12, 26);
            dirPill.Margin = ThemeManager.SPad(0, 2, 10, 2);
            envFlow.Controls.Add(dirPill);

            gamePill = new StatusPill();
            gamePill.Text = "✓ 游戏已关闭";
            gamePill.Variant = PillVariant.Success;
            gamePill.FitToText(104, 12, 26);
            gamePill.Margin = ThemeManager.SPad(0, 2, 10, 2);
            envFlow.Controls.Add(gamePill);

            assetPill = new StatusPill();
            assetPill.Text = "已发现 0 个存档 · 0 份地图";
            assetPill.Variant = PillVariant.Info;
            assetPill.FitToText(155, 12, 26);
            assetPill.Margin = ThemeManager.SPad(0, 2, 0, 2);
            envFlow.Controls.Add(assetPill);

            envCard.Controls.Add(envFlow);
            rootLayout.Controls.Add(envCard, 0, 1);

            cardsGrid = new TableLayoutPanel();
            cardsGrid.Dock = DockStyle.Top;
            cardsGrid.AutoSize = true;
            cardsGrid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            cardsGrid.Margin = ThemeManager.SPad(0,0,0,8);
            cardsGrid.ColumnCount=3;
            for (int i=0;i<3;i++) cardsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,33.33f));
            cardsGrid.RowCount=2;
            cardsGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            cardsGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            CreateScenarioCard(0, WizardScenario.OldHostHandover, "原房主", PillVariant.Info,
                "我把世界交给朋友", "检查我的进度，定位要发送的世界。", 0,0);
            CreateScenarioCard(1, WizardScenario.NewHostTakeover, "新房主", PillVariant.Warning,
                "我接手朋友的世界", "核对当前房主，找回自己的角色和地图。", 1,0);
            CreateScenarioCard(2, WizardScenario.OldGuestMigrate, "普通队友", PillVariant.Neutral,
                "我还是普通队友", "只看地址是否改变，必要时搬自己的地图。", 2,0);
            CreateScenarioCard(3, WizardScenario.HostSharePackage, "可选", PillVariant.Success,
                "把地图分享给队友", "导出独立副本给队友，不改变房主。", 0,1);
            cardsGrid.SetColumnSpan(scenarioCards[3],3);
            var extra=(TableLayoutPanel)scenarioCards[3].Controls[0];
            extra.ColumnCount=3;
            extra.ColumnStyles.Clear();
            extra.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            extra.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            extra.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            extra.SetCellPosition(scenarioTitles[3],new TableLayoutPanelCellPosition(1,0));
            extra.SetCellPosition(scenarioDescs[3],new TableLayoutPanelCellPosition(2,0));
            foreach(Control c in extra.Controls) c.Margin=ThemeManager.SPad(0,2,12,2);
            scenarioTitles[3].Font=ThemeManager.BodyBoldFont;
            scenarioCards[3].Padding=ThemeManager.SPad(14,7,14,7);
            cardsGrid.SizeChanged+=delegate {
                bool narrow=cardsGrid.Width<ThemeManager.S(640);
                if(cardsGrid.RowCount!=(narrow?4:2)){
                    cardsGrid.SuspendLayout();
                    cardsGrid.RowCount=narrow?4:2;
                    cardsGrid.RowStyles.Clear();
                    for(int r=0;r<cardsGrid.RowCount;r++) cardsGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    for(int k=3;k>=0;k--){
                        cardsGrid.SetColumnSpan(scenarioCards[k],narrow||k==3?3:1);
                        cardsGrid.SetCellPosition(scenarioCards[k],new TableLayoutPanelCellPosition(narrow||k==3?0:k,narrow?k:k/3));
                        if(narrow) scenarioCards[k].Margin=ThemeManager.SPad(0,0,0,k==3?0:6);
                        else if(k==0) scenarioCards[k].Margin=ThemeManager.SPad(0,0,6,6);
                        else if(k==1) scenarioCards[k].Margin=ThemeManager.SPad(3,0,3,6);
                        else if(k==2) scenarioCards[k].Margin=ThemeManager.SPad(6,0,0,6);
                        else scenarioCards[k].Margin=ThemeManager.SPad(0,0,0,0);
                    }
                    cardsGrid.ResumeLayout(true);
                }
                for(int k=0;k<3;k++){
                    int avail=Math.Max(80,scenarioCards[k].ClientSize.Width-scenarioCards[k].Padding.Horizontal-ThemeManager.S(6));
                    if(scenarioDescs[k].MaximumSize.Width!=avail){
                        scenarioDescs[k].MaximumSize=new Size(avail,0);
                        scenarioTitles[k].MaximumSize=new Size(avail,0);
                    }
                }
                cardsGrid.PerformLayout();
            };

            rootLayout.Controls.Add(cardsGrid, 0, 2);

            // Stepper card
            stepperCard = new RoundedCardPanel();
            stepperCard.Dock = DockStyle.Top;
            stepperCard.AutoSize = true;
            stepperCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            stepperCard.Padding = ThemeManager.SPad(18, 10, 18, 10);
            stepperCard.Margin = ThemeManager.SPad(0, 0, 0, 6);

            TableLayoutPanel stepperLayout = new TableLayoutPanel();
            stepperLayout.Dock = DockStyle.Top;
            stepperLayout.AutoSize = true;
            stepperLayout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            stepperLayout.ColumnCount = 1;
            stepperLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            stepperLayout.RowCount = 4;
            stepperLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stepperLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stepperLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stepperLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            stepperHeaderLabel = new Label();
            stepperHeaderLabel.Font = ThemeManager.CardTitleFont;
            stepperHeaderLabel.AutoSize = true;
            stepperHeaderLabel.Margin = ThemeManager.SPad(0, 0, 0, 10);
            stepperLayout.Controls.Add(stepperHeaderLabel, 0, 0);

            reminderBanner = new RoundedCardPanel();
            reminderBanner.Dock = DockStyle.Top;
            reminderBanner.AutoSize = true;
            reminderBanner.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            reminderBanner.Radius = 8;
            reminderBanner.Padding = ThemeManager.SPad(12, 8, 12, 8);
            reminderBanner.Margin = ThemeManager.SPad(0, 0, 0, 10);
            reminderBanner.Visible = false;

            reminderLabel = new Label();
            reminderLabel.Text = "先别进游戏。若朋友已经替你换好，只需核对账号。";
            reminderLabel.Font = ThemeManager.BodyBoldFont;
            reminderLabel.AutoSize = true;
            reminderLabel.Dock = DockStyle.Top;
            reminderBanner.Controls.Add(reminderLabel);
            stepperLayout.Controls.Add(reminderBanner, 0, 1);

            stepsContainer = new TableLayoutPanel();
            stepsContainer.Dock = DockStyle.Top;
            stepsContainer.AutoSize = true;
            stepsContainer.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            stepsContainer.ColumnCount = 1;
            stepsContainer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            stepsContainer.Margin = new Padding(0);
            stepperLayout.Controls.Add(stepsContainer, 0, 2);

            // Bottom standalone server hint row (2-column AutoSize table so button text never clips)
            serverHintRow = new TableLayoutPanel();
            serverHintRow.Dock = DockStyle.Top;
            serverHintRow.AutoSize = true;
            serverHintRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            serverHintRow.ColumnCount = 3;
            serverHintRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            serverHintRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            serverHintRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            serverHintRow.RowCount = 1;
            serverHintRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            serverHintRow.Margin = ThemeManager.SPad(0, 10, 0, 0);

            serverHintLabel = new Label();
            serverHintLabel.Text = "交接前请退出游戏并保留原始副本。没有 Xaero 可跳过地图步骤。";
            serverHintLabel.Font = ThemeManager.CaptionFont;
            serverHintLabel.AutoSize = true;
            serverHintLabel.Dock = DockStyle.Fill;
            serverHintLabel.TextAlign = ContentAlignment.MiddleLeft;
            serverHintLabel.Margin = ThemeManager.SPad(0, 0, 10, 0);
            serverHintRow.Controls.Add(serverHintLabel, 0, 0);

            backupHintBtn = new MaterialButton();
            backupHintBtn.ButtonStyle = MaterialButtonStyle.Outlined;
            backupHintBtn.Font = ThemeManager.CaptionBoldFont;
            backupHintBtn.CornerRadius = 15;
            backupHintBtn.Text = "查看或还原备份";
            backupHintBtn.FitWidth(118, 12, 30);
            backupHintBtn.Anchor = AnchorStyles.Right;
            backupHintBtn.Margin = ThemeManager.SPad(0, 0, 8, 0);
            backupHintBtn.Click += delegate
            {
                EventHandler handler = BackupRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            serverHintRow.Controls.Add(backupHintBtn, 1, 0);

            serverHintBtn = new MaterialButton();
            serverHintBtn.ButtonStyle = MaterialButtonStyle.Text;
            serverHintBtn.Font = ThemeManager.CaptionBoldFont;
            serverHintBtn.Text = "核对角色 →";
            serverHintBtn.FitWidth(110, 12, 30);
            serverHintBtn.Anchor = AnchorStyles.Right;
            serverHintBtn.Margin = new Padding(0);
            serverHintBtn.Click += delegate { RaiseNavigate(WizardNavigateEventArgs.ToHost()); };
            serverHintRow.Controls.Add(serverHintBtn, 2, 0);

            stepperLayout.Controls.Add(serverHintRow, 0, 3);
            stepperCard.Controls.Add(stepperLayout);
            rootLayout.Controls.Add(stepperCard, 0, 3);

            SelectScenario(WizardScenario.OldHostHandover);
            ApplyTheme(ThemeManager.Current);
        }

        private void CreateScenarioCard(int idx, WizardScenario scenario, string badgeText, PillVariant badgeVariant,
            string title, string desc, int col, int row)
        {
            RoundedCardPanel card = new RoundedCardPanel();
            card.Dock = DockStyle.Fill;
            card.AutoSize = true;
            card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            card.Interactive = true;
            card.Radius = 12;
            card.Padding = ThemeManager.SPad(14, 12, 14, 12);
            if (row == 0 && col == 0) card.Margin = ThemeManager.SPad(0, 0, 6, 8);
            else if (row == 0 && col == 1) card.Margin = ThemeManager.SPad(3, 0, 3, 8);
            else if (row == 0 && col == 2) card.Margin = ThemeManager.SPad(6, 0, 0, 8);
            else card.Margin = ThemeManager.SPad(0, 0, 0, 0);

            TableLayoutPanel inner = new TableLayoutPanel();
            inner.Dock = DockStyle.Top;
            inner.AutoSize = true;
            inner.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            inner.ColumnCount = 1;
            inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            inner.RowCount = 3;
            inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            inner.Margin = new Padding(0);

            StatusPill badge = new StatusPill();
            badge.Text = badgeText;
            badge.Variant = badgeVariant;
            badge.FitToText(68, 10, 22);
            badge.Anchor = AnchorStyles.Left;
            badge.Margin = ThemeManager.SPad(0, 0, 0, 6);
            inner.Controls.Add(badge, 0, 0);

            Label tLabel = new Label();
            tLabel.Text = title;
            tLabel.Font = ThemeManager.CardTitleFont;
            tLabel.AutoSize = true;
            tLabel.Dock = DockStyle.Fill;
            tLabel.TextAlign = ContentAlignment.MiddleLeft;
            tLabel.Margin = ThemeManager.SPad(0, 0, 0, 4);
            inner.Controls.Add(tLabel, 0, 1);

            Label dLabel = new Label();
            dLabel.Text = desc;
            dLabel.Font = ThemeManager.CaptionFont;
            dLabel.AutoSize = true;
            dLabel.Dock = DockStyle.Fill;
            dLabel.TextAlign = ContentAlignment.TopLeft;
            dLabel.Margin = new Padding(0);
            inner.Controls.Add(dLabel, 0, 2);

            card.Controls.Add(inner);

            EventHandler clickHandler = delegate { SelectScenario(scenario); };
            card.Click += clickHandler;
            inner.Click += clickHandler;
            badge.Click += clickHandler;
            tLabel.Click += clickHandler;
            dLabel.Click += clickHandler;

            card.Cursor = Cursors.Hand;
            inner.Cursor = Cursors.Hand;
            badge.Cursor = Cursors.Hand;
            tLabel.Cursor = Cursors.Hand;
            dLabel.Cursor = Cursors.Hand;

            scenarioCards[idx] = card;
            scenarioBadges[idx] = badge;
            scenarioTitles[idx] = tLabel;
            scenarioDescs[idx] = dLabel;
            cardsGrid.Controls.Add(card, col, row);
        }

        public void SelectScenario(WizardScenario scenario)
        {
            if (activeScenario != scenario)
            {
                hostStepBadge = null;
                mapStepBadge = null;
            }
            activeScenario = scenario;
            for (int i = 0; i < scenarioCards.Length; i++)
            {
                bool isSel = (i == (int)scenario);
                scenarioBadges[i].Text=(isSel?"✓ ":"")+new[]{"原房主","新房主","普通队友","可选"}[i];
                scenarioBadges[i].FitToText(68,10,22);
                scenarioCards[i].Selected = isSel;
                Color bg = scenarioCards[i].GetEffectiveFillColor(ThemeManager.Current);
                Control inner = scenarioCards[i].Controls[0];
                inner.BackColor = bg;
                foreach (Control c in inner.Controls)
                {
                    if (!(c is StatusPill)) c.BackColor = bg;
                }
            }
            RebuildSteps();
            ApplyTheme(ThemeManager.Current);
        }

        public void UpdateEnvironment(WorkspaceContext ctx, int saveCount, int xaeroCount, bool javaRunning)
        {
            if (ctx != null && ctx.Mode != WorkspaceMode.NotFound)
            {
                dirPill.Text = "✓ 已定位游戏目录（" + ctx.ModeLabel + "）";
                dirPill.Variant = PillVariant.Success;
            }
            else
            {
                dirPill.Text = "未定位目录（把文件夹拖进来即可）";
                dirPill.Variant = PillVariant.Warning;
            }
            dirPill.FitToText(120, 12, 26);

            if (javaRunning)
            {
                gamePill.Text = "⚠ 请先关掉 MC";
                gamePill.Variant = PillVariant.Danger;
            }
            else
            {
                gamePill.Text = "✓ 游戏已关闭";
                gamePill.Variant = PillVariant.Success;
            }
            gamePill.FitToText(104, 12, 26);

            assetPill.Text = string.Format("已发现 {0} 个存档 · {1} 份地图", saveCount, xaeroCount);
            assetPill.Variant = (saveCount > 0 || xaeroCount > 0) ? PillVariant.Info : PillVariant.Neutral;
            bool mixed = ctx != null && ctx.Layout != null && ctx.Layout.Kind == XaeroLayoutKind.MixedConflict;
            if (mixed)
            {
                assetPill.Text = saveCount + " 个存档 · 混合冲突";
                assetPill.Variant = PillVariant.Warning;
            }
            else if (ctx != null && ctx.HasXaero) assetPill.Text += " · " + ctx.LayoutLabel;
            serverHintLabel.Text = mixed ? "请在地图页明确选择统一目录或经典双根，再预览转换。" :
                ctx != null && !string.IsNullOrEmpty(ctx.XaeroNotice) ? ctx.XaeroNotice :
                "交接前请退出游戏并保留原始副本。没有 Xaero 可跳过地图步骤。";
            assetPill.FitToText(155, 12, 26);
        }

        private bool? modern, bound;

        internal void UpdateHostState(WorldHostSnapshot snapshot)
        {
            bool? next = snapshot == null ? (bool?)null : snapshot.IsModern;
            bool? hasRole = snapshot == null ? (bool?)null : snapshot.HostUuid != null;
            if (modern == next && bound == hasRole) return;
            modern = next;
            bound = hasRole;
            RebuildSteps();
            ApplyTheme(ThemeManager.Current);
        }

        public void MarkHostCompleted(string badge)
        {
            hostStepBadge = badge;
            RebuildSteps();
            ApplyTheme(ThemeManager.Current);
        }

        public void MarkMapCompleted(ConversionDirection direction, string badge)
        {
            bool matches = (activeScenario == WizardScenario.OldHostHandover && direction == ConversionDirection.HostToGuest)
                || (activeScenario == WizardScenario.NewHostTakeover && direction == ConversionDirection.GuestToHost)
                || (activeScenario == WizardScenario.OldGuestMigrate && direction == ConversionDirection.GuestToGuest);
            mapStepBadge = matches ? badge : null;
            RebuildSteps();
            ApplyTheme(ThemeManager.Current);
        }

        public void ResetMapStatus()
        {
            if (mapStepBadge == null) return;
            mapStepBadge = null;
            RebuildSteps();
            ApplyTheme(ThemeManager.Current);
        }

        public void ResetStepStatuses()
        {
            if (hostStepBadge == null && mapStepBadge == null) return;
            hostStepBadge = null;
            mapStepBadge = null;
            RebuildSteps();
            ApplyTheme(ThemeManager.Current);
        }

        private void RebuildSteps()
        {
            stepsContainer.SuspendLayout();
            while (stepsContainer.Controls.Count > 0)
            {
                Control c = stepsContainer.Controls[0];
                stepsContainer.Controls.RemoveAt(0);
                c.Dispose();
            }
            stepsContainer.RowStyles.Clear();

            List<StepDef> steps = new List<StepDef>();
            reminderBanner.Visible = false;

            if (activeScenario == WizardScenario.OldHostHandover)
            {
                stepperHeaderLabel.Text = "按这 3 步做完交接：";
                steps.Add(new StepDef("1",
                    modern == null ? "先选择要交接的世界，工具会识别存档结构。" :
                    modern.Value ? (bound == true ? "新版世界选一键解除房主绑定，无需指定接手人。" : "已经解除绑定，无需再修改。请勿重新开档。") :
                    "核对自己的进度。认得朋友的 UUID 就直接换给他，否则只准备自己的进度，让朋友接手时再换。",
                    "去房主交接 →", MaterialButtonStyle.Tonal,
                    delegate { RaiseNavigate(WizardNavigateEventArgs.ToHost()); }, hostStepBadge));
                steps.Add(new StepDef("2",
                    modern == true ? "不要重新开档。自行发送整个世界文件夹，请朋友用原账号打开。" :
                    "把整个世界文件夹压缩发给朋友，告诉他是否已换好。保留本地副本，拿到新地址再迁移。",
                    null, MaterialButtonStyle.Text, null, null));
                steps.Add(new StepDef("3",
                    "把自己的单人地图转成联机地图。默认保留原图，无需发给队友。",
                    "去迁移地图 →", MaterialButtonStyle.Filled,
                    delegate { RaiseNavigate(WizardNavigateEventArgs.ToXaero(ConversionDirection.HostToGuest, ConversionOutputMode.CopyPreserveSource, false)); }, mapStepBadge));
            }
            else if (activeScenario == WizardScenario.NewHostTakeover)
            {
                stepperHeaderLabel.Text = "按这 3 步接手开服：";
                reminderBanner.Visible = true;
                steps.Add(new StepDef("1",
                    modern == null ? "解压到 saves，开档前选择世界并检查绑定状态。" :
                    modern.Value ? (bound == true ? "已指定自己可跳过。仍绑定朋友时，先解除绑定再开档。" : "已按账号自动匹配，使用原账号开档即可。") :
                    "解压到 saves，核对当前房主的 UUID。已经是自己就跳过，否则选自己的角色接手。",
                    "核对房主 →", MaterialButtonStyle.Filled,
                    delegate { RaiseNavigate(WizardNavigateEventArgs.ToHost()); }, hostStepBadge));
                steps.Add(new StepDef("2",
                    "如果你以前连过朋友的服，把原来的 Multiplayer_* 联机地图转回单人地图，工具会自动清理残留的联机配置和多余航点。",
                    "去迁移地图 →", MaterialButtonStyle.Tonal,
                    delegate { RaiseNavigate(WizardNavigateEventArgs.ToXaero(ConversionDirection.GuestToHost, ConversionOutputMode.CopyPreserveSource, false)); }, mapStepBadge));
                steps.Add(new StepDef("3",
                    "全部改完后再打开 Minecraft 进档，开启局域网联机，让队友连进来就行。",
                    null, MaterialButtonStyle.Text, null, null));
            }
            else if (activeScenario == WizardScenario.OldGuestMigrate)
            {
                stepperHeaderLabel.Text = "按这 2 步迁移你的联机地图：";
                steps.Add(new StepDef("1",
                    "地址对应的目录和世界 ID 没变，无需操作。只是换了地址，再执行下一步。",
                    null, MaterialButtonStyle.Text, null, null));
                steps.Add(new StepDef("2",
                    "选择原来的 Multiplayer_<旧地址> 并填入新地址。目标世界 ID 默认留空沿用原 ID，请核对实际目标目录。",
                    "去迁移地图 →", MaterialButtonStyle.Filled,
                    delegate { RaiseNavigate(WizardNavigateEventArgs.ToXaero(ConversionDirection.GuestToGuest, ConversionOutputMode.CopyPreserveSource, false)); }, mapStepBadge));
            }
            else
            {
                stepperHeaderLabel.Text = "按这 2 步导出地图分享包：";
                steps.Add(new StepDef("1",
                    "选择空文件夹存放分享包和使用说明。原地图会保留。默认跟随源布局，可在进阶选项中切换导出格式。",
                    null, MaterialButtonStyle.Text, null, null));
                steps.Add(new StepDef("2",
                    "填入你开服用的地址，勾选需要共享的内容（可选保留自己标的航点或过滤自动死亡点）。想补缺失维度可以打开进阶里的离线生成。",
                    "去导出地图 →", MaterialButtonStyle.Filled,
                    delegate { RaiseNavigate(WizardNavigateEventArgs.ToXaero(ConversionDirection.HostToGuest, ConversionOutputMode.CopyPreserveSource, true)); }, null));
            }

            stepsContainer.RowCount = steps.Count;
            for (int i = 0; i < steps.Count; i++)
            {
                stepsContainer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                Control row = BuildStepRow(steps[i], i == steps.Count - 1);
                stepsContainer.Controls.Add(row, 0, i);
            }
            stepsContainer.ResumeLayout(true);
        }

        private Control BuildStepRow(StepDef step, bool isLast)
        {
            bool hasBtn = !string.IsNullOrEmpty(step.ActionText) && step.OnAction != null;
            bool hasBadge = !string.IsNullOrEmpty(step.StatusBadge);
            TableLayoutPanel row = new TableLayoutPanel();
            row.Dock = DockStyle.Top;
            row.AutoSize = true;
            row.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            int cols = 2 + (hasBadge ? 1 : 0) + (hasBtn ? 1 : 0);
            row.ColumnCount = cols;
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ThemeManager.S(38)));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            if (hasBadge) row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            if (hasBtn) row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.RowCount = 1;
            row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            row.Padding = ThemeManager.SPad(0, 4, 0, 4);
            row.Margin = ThemeManager.SPad(0, 0, 0, isLast ? 0 : 8);

            StepCircleBadge badgeBox = new StepCircleBadge(step.Number);
            badgeBox.Size = ThemeManager.SSize(30, 30);
            badgeBox.Anchor = AnchorStyles.Left;
            badgeBox.Margin = ThemeManager.SPad(0, 0, 6, 0);
            row.Controls.Add(badgeBox, 0, 0);

            Label desc = new Label();
            desc.Text = step.Description;
            desc.Font = ThemeManager.BodyFont;
            desc.AutoSize = true;
            desc.Dock = DockStyle.Fill;
            desc.TextAlign = ContentAlignment.MiddleLeft;
            desc.Margin = ThemeManager.SPad(4, 2, 12, 2);
            row.Controls.Add(desc, 1, 0);

            int nextCol = 2;
            if (hasBadge)
            {
                StatusPill st = new StatusPill();
                st.Text = step.StatusBadge;
                st.Variant = step.StatusBadge.IndexOf("需要", StringComparison.OrdinalIgnoreCase) >= 0
                    ? PillVariant.Warning
                    : PillVariant.Success;
                st.FitToText(62, 10, 22);
                st.Anchor = AnchorStyles.Right;
                st.Margin = ThemeManager.SPad(0, 0, hasBtn ? 8 : 0, 0);
                row.Controls.Add(st, nextCol++, 0);
            }

            if (hasBtn)
            {
                MaterialButton btn = new MaterialButton();
                btn.ButtonStyle = step.ActionStyle;
                btn.CornerRadius = 17;
                btn.Text = step.ActionText;
                btn.FitWidth(116, 16, 34);
                btn.Anchor = AnchorStyles.Right;
                btn.Margin = new Padding(0);
                btn.Click += delegate { step.OnAction(); };
                row.Controls.Add(btn, nextCol, 0);
            }

            return row;
        }

        private void RaiseNavigate(WizardNavigateEventArgs args)
        {
            EventHandler<WizardNavigateEventArgs> handler = NavigateRequested;
            if (handler != null)
            {
                handler(this, args);
            }
        }

        public void ApplyTheme(ThemePalette palette)
        {
            BackColor = palette.CanvasBg;
            ForeColor = palette.TextPrimary;
            rootLayout.BackColor = palette.CanvasBg;
            titlePanel.BackColor = palette.CanvasBg;
            titleLabel.BackColor = palette.CanvasBg;
            titleLabel.ForeColor = palette.TextPrimary;
            subtitleLabel.BackColor = palette.CanvasBg;
            subtitleLabel.ForeColor = palette.TextSecondary;
            cardsGrid.BackColor = palette.CanvasBg;

            envCard.ApplyTheme(palette);
            envFlow.BackColor = envCard.GetEffectiveFillColor(palette);

            for (int i = 0; i < scenarioCards.Length; i++)
            {
                scenarioCards[i].ApplyTheme(palette);
                Color fill = scenarioCards[i].GetEffectiveFillColor(palette);
                Control inner = scenarioCards[i].Controls[0];
                inner.BackColor = fill;
                foreach (Control c in inner.Controls)
                {
                    if (!(c is StatusPill)) c.BackColor = fill;
                }
                scenarioTitles[i].ForeColor = scenarioCards[i].Selected ? palette.Primary : palette.TextPrimary;
                scenarioDescs[i].ForeColor = palette.TextSecondary;
                scenarioBadges[i].ApplyTheme(palette);
            }

            stepperCard.ApplyTheme(palette);
            Color sFill = stepperCard.GetEffectiveFillColor(palette);
            foreach (Control c in stepperCard.Controls) c.BackColor = sFill;
            stepperHeaderLabel.ForeColor = palette.TextPrimary;
            stepperHeaderLabel.BackColor = sFill;
            stepsContainer.BackColor = sFill;
            foreach (Control row in stepsContainer.Controls)
            {
                row.BackColor = sFill;
                foreach (Control rc in row.Controls)
                {
                    if (rc is MaterialButton)
                    {
                        ((MaterialButton)rc).ApplyTheme(palette);
                    }
                    else if (rc is StatusPill)
                    {
                        ((StatusPill)rc).ApplyTheme(palette);
                    }
                    else
                    {
                        rc.BackColor = sFill;
                        if (rc is Label) rc.ForeColor = palette.TextPrimary;
                    }
                }
            }

            reminderBanner.CustomFillOverride = palette.WarningBg;
            reminderBanner.CustomBorderOverride = ThemeManager.LerpColor(palette.WarningBg, palette.Warning, 0.4f);
            reminderBanner.ApplyTheme(palette);
            reminderLabel.BackColor = palette.WarningBg;
            reminderLabel.ForeColor = palette.Warning;

            serverHintRow.BackColor = sFill;
            serverHintLabel.BackColor = sFill;
            serverHintLabel.ForeColor = palette.TextMuted;
            backupHintBtn.ApplyTheme(palette);
            serverHintBtn.ApplyTheme(palette);

            dirPill.ApplyTheme(palette);
            gamePill.ApplyTheme(palette);
            assetPill.ApplyTheme(palette);
        }

        private sealed class StepDef
        {
            public readonly string Number;
            public readonly string Description;
            public readonly string ActionText;
            public readonly MaterialButtonStyle ActionStyle;
            public readonly Action OnAction;
            public readonly string StatusBadge;

            public StepDef(string num, string desc, string actionText, MaterialButtonStyle style, Action onAction, string statusBadge)
            {
                Number = num;
                Description = desc;
                ActionText = actionText;
                ActionStyle = style;
                OnAction = onAction;
                StatusBadge = statusBadge;
            }
        }

        private sealed class StepCircleBadge : Panel
        {
            private readonly string num;

            public StepCircleBadge(string number)
            {
                num = number;
                DoubleBuffered = true;
                SetStyle(ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint |
                         ControlStyles.ResizeRedraw, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                ThemePalette p = ThemeManager.Current;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Parent != null ? Parent.BackColor : p.SurfaceBg);

                float d = Math.Min(Math.Min(Width, Height) - 2f, ThemeManager.SF(28f));
                RectangleF circle = new RectangleF((Width - d) / 2f, (Height - d) / 2f, d, d);
                using (SolidBrush br = new SolidBrush(p.PrimaryTint))
                {
                    g.FillEllipse(br, circle);
                }
                TextRenderer.DrawText(g, num, ThemeManager.BodyBoldFont, Rectangle.Round(circle), p.Primary,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
    }
}
