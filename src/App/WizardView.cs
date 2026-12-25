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
        private readonly MaterialButton serverHintBtn;

        public event EventHandler<WizardNavigateEventArgs> NavigateRequested;

        public WizardScenario ActiveScenario
        {
            get { return activeScenario; }
        }

        public WizardView()
        {
            AutoScroll = true;
            Padding = ThemeManager.SPad(20, 14, 20, 20);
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
            titlePanel.Margin = ThemeManager.SPad(0, 0, 0, 10);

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
            envCard.Margin = ThemeManager.SPad(0, 0, 0, 12);
            envCard.Padding = ThemeManager.SPad(12, 8, 12, 8);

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

            // 2x2 scenario cards (AutoSize rows so Chinese titles & descriptions never truncate)
            cardsGrid = new TableLayoutPanel();
            cardsGrid.Dock = DockStyle.Top;
            cardsGrid.AutoSize = true;
            cardsGrid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            cardsGrid.Margin = ThemeManager.SPad(0, 0, 0, 14);
            cardsGrid.ColumnCount = 2;
            cardsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            cardsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            cardsGrid.RowCount = 2;
            cardsGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            cardsGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            CreateScenarioCard(0, WizardScenario.OldHostHandover, "旧房主交接", PillVariant.Info,
                "我把存档交给朋友，以后连他的服",
                "先把最新进度同步回角色文件，再把单人地图转成联机地图。", 0, 0);
            CreateScenarioCard(1, WizardScenario.NewHostTakeover, "新房主接手", PillVariant.Warning,
                "我收到朋友的存档，接下来由我开服",
                "解压后先换你当房主，再把旧的联机地图转回单人地图。", 1, 0);
            CreateScenarioCard(2, WizardScenario.OldGuestMigrate, "老从机迁移", PillVariant.Neutral,
                "房主换人 / 换了穿透地址，迁移我的联机地图",
                "保留原来探索的地图和航点，一键挪到新服务器地址下。", 0, 1);
            CreateScenarioCard(3, WizardScenario.HostSharePackage, "主机分享地图", PillVariant.Success,
                "我继续当房主，把地图打包发给队友",
                "不改你自己的存档，直接导出一份标准 xaero\\ 分享包。", 1, 1);

            rootLayout.Controls.Add(cardsGrid, 0, 2);

            // Stepper card
            stepperCard = new RoundedCardPanel();
            stepperCard.Dock = DockStyle.Top;
            stepperCard.AutoSize = true;
            stepperCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            stepperCard.Padding = ThemeManager.SPad(18, 14, 18, 14);
            stepperCard.Margin = ThemeManager.SPad(0, 0, 0, 10);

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
            reminderLabel.Text = "提醒：解压存档后先用这里换房主，先别进游戏。";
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
            serverHintRow.ColumnCount = 2;
            serverHintRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            serverHintRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            serverHintRow.RowCount = 1;
            serverHintRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            serverHintRow.Margin = ThemeManager.SPad(0, 10, 0, 0);

            serverHintLabel = new Label();
            serverHintLabel.Text = "补充：要把本地存档传到独立服开荒？记得先点右边把房主最新进度同步到 playerdata。";
            serverHintLabel.Font = ThemeManager.CaptionFont;
            serverHintLabel.AutoSize = true;
            serverHintLabel.Dock = DockStyle.Fill;
            serverHintLabel.TextAlign = ContentAlignment.MiddleLeft;
            serverHintLabel.Margin = ThemeManager.SPad(0, 0, 10, 0);
            serverHintRow.Controls.Add(serverHintLabel, 0, 0);

            serverHintBtn = new MaterialButton();
            serverHintBtn.ButtonStyle = MaterialButtonStyle.Text;
            serverHintBtn.Font = ThemeManager.CaptionBoldFont;
            serverHintBtn.Text = "去同步当前房主进度 →";
            serverHintBtn.FitWidth(140, 12, 30);
            serverHintBtn.Anchor = AnchorStyles.Right;
            serverHintBtn.Margin = new Padding(0);
            serverHintBtn.Click += delegate { RaiseNavigate(WizardNavigateEventArgs.ToHost()); };
            serverHintRow.Controls.Add(serverHintBtn, 1, 0);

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
            int rightMargin = col == 0 ? 6 : 0;
            int leftMargin = col == 1 ? 6 : 0;
            int bottomMargin = row == 0 ? 6 : 0;
            int topMargin = row == 1 ? 6 : 0;
            card.Margin = ThemeManager.SPad(leftMargin, topMargin, rightMargin, bottomMargin);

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
            activeScenario = scenario;
            for (int i = 0; i < scenarioCards.Length; i++)
            {
                bool isSel = (i == (int)scenario);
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
            assetPill.FitToText(155, 12, 26);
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
                    "先把你的最新房主进度同步到 playerdata，再把 saves\\<世界名>\\ 打包发给朋友。这样你下次以队友身份连他的服时不会回档。",
                    "去同步进度 →", MaterialButtonStyle.Tonal,
                    delegate { RaiseNavigate(WizardNavigateEventArgs.ToHost()); }));
                steps.Add(new StepDef("2",
                    "问朋友要新服务器地址（IP 或域名，带端口也没关系）。世界 ID 不用先连服去查，工具会自动读存档里的 xaeromap.txt。",
                    null, MaterialButtonStyle.Text, null));
                steps.Add(new StepDef("3",
                    "把你的单人地图转成联机格式。默认「复制输出」，你原来的单人地图不会动，随时能还原。",
                    "去转换地图 →", MaterialButtonStyle.Filled,
                    delegate { RaiseNavigate(WizardNavigateEventArgs.ToXaero(ConversionDirection.HostToGuest, ConversionOutputMode.CopyPreserveSource, false)); }));
            }
            else if (activeScenario == WizardScenario.NewHostTakeover)
            {
                stepperHeaderLabel.Text = "按这 3 步接手开服：";
                reminderBanner.Visible = true;
                steps.Add(new StepDef("1",
                    "把旧房主发来的存档解压进本整合包的 saves\\ 文件夹，然后选中你自己当新房主（同名正版/离线双号请核对标签）。",
                    "去替换房主 →", MaterialButtonStyle.Filled,
                    delegate { RaiseNavigate(WizardNavigateEventArgs.ToHost()); }));
                steps.Add(new StepDef("2",
                    "如果你以前连过朋友的服，把原来的 Multiplayer_* 联机地图转回单人地图，工具会自动清理残留的联机配置和多余航点。",
                    "去转换地图 →", MaterialButtonStyle.Tonal,
                    delegate { RaiseNavigate(WizardNavigateEventArgs.ToXaero(ConversionDirection.GuestToHost, ConversionOutputMode.CopyPreserveSource, false)); }));
                steps.Add(new StepDef("3",
                    "全部改完后再打开 Minecraft 进档，开启局域网联机，让队友连进来就行。",
                    null, MaterialButtonStyle.Text, null));
            }
            else if (activeScenario == WizardScenario.OldGuestMigrate)
            {
                stepperHeaderLabel.Text = "按这 2 步迁移你的联机地图：";
                steps.Add(new StepDef("1",
                    "关掉游戏，记下新房主给的服务器地址（或新的穿透域名）。",
                    null, MaterialButtonStyle.Text, null));
                steps.Add(new StepDef("2",
                    "选择原来的 Multiplayer_<旧地址> 并填入新地址。目标世界 ID 默认留空沿用原 ID，你以前探过的地图、洞穴和航点都会留着。",
                    "去迁移地图 →", MaterialButtonStyle.Filled,
                    delegate { RaiseNavigate(WizardNavigateEventArgs.ToXaero(ConversionDirection.GuestToGuest, ConversionOutputMode.CopyPreserveSource, false)); }));
            }
            else
            {
                stepperHeaderLabel.Text = "按这 2 步导出地图分享包：";
                steps.Add(new StepDef("1",
                    "准备一个空文件夹用来放分享包。工具会保留你的原存档不动，并在目标里生成标准 xaero\\ 文件夹和使用说明。",
                    null, MaterialButtonStyle.Text, null));
                steps.Add(new StepDef("2",
                    "填入你开服用的地址，勾选需要共享的内容（可选保留自己标的航点或过滤自动死亡点）。想补缺失维度可以打开进阶里的离线生成。",
                    "去打包分享 →", MaterialButtonStyle.Filled,
                    delegate { RaiseNavigate(WizardNavigateEventArgs.ToXaero(ConversionDirection.HostToGuest, ConversionOutputMode.CopyPreserveSource, true)); }));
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
            TableLayoutPanel row = new TableLayoutPanel();
            row.Dock = DockStyle.Top;
            row.AutoSize = true;
            row.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            row.ColumnCount = hasBtn ? 3 : 2;
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ThemeManager.S(38)));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            if (hasBtn)
            {
                row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            }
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
                row.Controls.Add(btn, 2, 0);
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

            public StepDef(string num, string desc, string actionText, MaterialButtonStyle style, Action onAction)
            {
                Number = num;
                Description = desc;
                ActionText = actionText;
                ActionStyle = style;
                OnAction = onAction;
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
