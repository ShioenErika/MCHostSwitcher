using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MCHostSwitcher.UI
{
    internal enum MaterialButtonStyle
    {
        Filled,
        Tonal,
        Outlined,
        Text,
        DangerOutlined,
        WarningTonal,
        WarningFilled
    }

    internal enum PillVariant
    {
        Neutral,
        Info,
        Success,
        Warning,
        Danger
    }

    internal sealed class DoubleBufferedPanel : Panel, IThemeable
    {
        public bool UseCanvasBg { get; set; }
        public bool UseSurfaceBg { get; set; }

        public DoubleBufferedPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw, true);
            UpdateStyles();
        }

        public void ApplyTheme(ThemePalette palette)
        {
            if (UseSurfaceBg) BackColor = palette.SurfaceBg;
            else if (UseCanvasBg) BackColor = palette.CanvasBg;
            ForeColor = palette.TextPrimary;
            Invalidate();
        }
    }

    internal sealed class DoubleBufferedListView : ListView
    {
        public DoubleBufferedListView()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            UpdateStyles();
        }
    }

    internal class RoundedCardPanel : Panel, IThemeable
    {
        private bool interactive;
        private bool selected;
        private bool useSubtleFill;
        private bool hovered;
        private float hoverProgress;
        private int radius = 12;
        private readonly Timer animTimer;
        private float animTarget;
        private Color customBorderOverride = Color.Empty;
        private Color customFillOverride = Color.Empty;

        public bool Interactive
        {
            get { return interactive; }
            set
            {
                interactive = value;
                Cursor = value ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        public bool Selected
        {
            get { return selected; }
            set
            {
                if (selected == value) return;
                selected = value;
                UpdateChildBackColors();
                Invalidate();
            }
        }

        public bool UseSubtleFill
        {
            get { return useSubtleFill; }
            set
            {
                if (useSubtleFill == value) return;
                useSubtleFill = value;
                UpdateChildBackColors();
                Invalidate();
            }
        }

        public int Radius
        {
            get { return radius; }
            set
            {
                radius = value;
                Invalidate();
            }
        }

        public Color CustomBorderOverride
        {
            get { return customBorderOverride; }
            set
            {
                customBorderOverride = value;
                Invalidate();
            }
        }

        public Color CustomFillOverride
        {
            get { return customFillOverride; }
            set
            {
                customFillOverride = value;
                UpdateChildBackColors();
                Invalidate();
            }
        }

        public RoundedCardPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw, true);
            UpdateStyles();
            BackColor = ThemeManager.Current.CanvasBg;

            animTimer = new Timer();
            animTimer.Interval = 16;
            animTimer.Tick += OnAnimTick;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                animTimer.Stop();
                animTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            float step = 16f / 120f;
            if (hoverProgress < animTarget)
            {
                hoverProgress = Math.Min(animTarget, hoverProgress + step);
            }
            else if (hoverProgress > animTarget)
            {
                hoverProgress = Math.Max(animTarget, hoverProgress - step);
            }

            if (Math.Abs(hoverProgress - animTarget) < 0.005f)
            {
                hoverProgress = animTarget;
                animTimer.Stop();
            }
            Invalidate();
        }

        public Color GetEffectiveFillColor(ThemePalette p)
        {
            if (!customFillOverride.IsEmpty) return customFillOverride;
            if (selected) return p.PrimaryTint;
            if (useSubtleFill) return p.SurfaceSubtleBg;
            return p.SurfaceBg;
        }

        public void UpdateChildBackColors()
        {
            Color fill = GetEffectiveFillColor(ThemeManager.Current);
            foreach (Control c in Controls)
            {
                if (c is Label || c is CheckBox || c is RadioButton || c is FlowLayoutPanel || c is TableLayoutPanel)
                {
                    if (!(c is StatusPill) && !(c is MaterialButton))
                    {
                        c.BackColor = fill;
                    }
                }
            }
        }

        public virtual void ApplyTheme(ThemePalette palette)
        {
            if (Parent != null)
            {
                if (Parent is DoubleBufferedPanel && ((DoubleBufferedPanel)Parent).UseSurfaceBg)
                    BackColor = palette.SurfaceBg;
                else
                    BackColor = palette.CanvasBg;
            }
            else
            {
                BackColor = palette.CanvasBg;
            }
            ForeColor = palette.TextPrimary;
            UpdateChildBackColors();
            Invalidate();
        }

        public void SetHoveredState(bool isHovered)
        {
            if (!interactive) return;
            if (hovered == isHovered) return;
            hovered = isHovered;
            animTarget = isHovered ? 1f : 0f;
            if (!animTimer.Enabled) animTimer.Start();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            SetHoveredState(true);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!ClientRectangle.Contains(PointToClient(Cursor.Position)))
            {
                SetHoveredState(false);
            }
        }

        protected override void OnControlAdded(ControlEventArgs e)
        {
            base.OnControlAdded(e);
            if (interactive && e.Control != null && !(e.Control is MaterialButton))
            {
                e.Control.MouseEnter += delegate { SetHoveredState(true); };
                e.Control.MouseLeave += delegate
                {
                    if (!ClientRectangle.Contains(PointToClient(Cursor.Position)))
                    {
                        SetHoveredState(false);
                    }
                };
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ThemePalette p = ThemeManager.Current;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color clearColor = p.CanvasBg;
            Control anc = Parent;
            while (anc != null)
            {
                if (anc.BackColor.A == 255 && anc.BackColor != Color.Transparent)
                {
                    clearColor = anc.BackColor;
                    break;
                }
                anc = anc.Parent;
            }
            g.Clear(clearColor);

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float t = ThemeManager.EaseOutCubic(hoverProgress);

            Color fill = GetEffectiveFillColor(p);
            Color baseBorder = !customBorderOverride.IsEmpty
                ? customBorderOverride
                : (selected ? p.Primary : p.Border);
            Color targetBorder = !customBorderOverride.IsEmpty
                ? customBorderOverride
                : (selected ? p.Primary : p.HoverBorder);
            Color borderColor = interactive ? ThemeManager.LerpColor(baseBorder, targetBorder, t) : baseBorder;
            float borderWidth = selected ? 1.6f * ThemeManager.DpiScale : Math.Max(1f, ThemeManager.DpiScale * 0.8f);

            using (GraphicsPath path = ThemeManager.CreateRoundedRect(rect, ThemeManager.SF(radius)))
            using (SolidBrush brush = new SolidBrush(fill))
            using (Pen pen = new Pen(borderColor, borderWidth))
            {
                g.FillPath(brush, path);
                g.DrawPath(pen, path);
            }
        }
    }

    internal sealed class MaterialButton : Control, IThemeable
    {
        private MaterialButtonStyle buttonStyle = MaterialButtonStyle.Outlined;
        private int cornerRadius = 8;
        private bool pressed;
        private float hoverProgress;
        private float animTarget;
        private readonly Timer animTimer;
        private bool autoFit;
        private int fitMinLogicalW = 60;
        private int fitHPadLogical = 12;
        private int fitMinLogicalH = 30;

        public MaterialButtonStyle ButtonStyle
        {
            get { return buttonStyle; }
            set
            {
                buttonStyle = value;
                Invalidate();
            }
        }

        public int CornerRadius
        {
            get { return cornerRadius; }
            set
            {
                cornerRadius = value;
                Invalidate();
            }
        }

        public bool AutoFit
        {
            get { return autoFit; }
            set
            {
                autoFit = value;
                if (autoFit) ApplyAutoFit();
            }
        }

        public MaterialButton()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable |
                     ControlStyles.StandardClick |
                     ControlStyles.StandardDoubleClick, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            UpdateStyles();

            BackColor = Color.Transparent;
            Font = ThemeManager.BodyBoldFont;
            Size = ThemeManager.SSize(100, 34);
            Cursor = Cursors.Hand;
            TabStop = true;

            animTimer = new Timer();
            animTimer.Interval = 16;
            animTimer.Tick += OnAnimTick;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                animTimer.Stop();
                animTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        public void ApplyTheme(ThemePalette palette)
        {
            Invalidate();
        }

        public void FitWidth(int minLogicalWidth, int hPadLogical, int minLogicalHeight)
        {
            autoFit = true;
            fitMinLogicalW = minLogicalWidth;
            fitHPadLogical = hPadLogical;
            fitMinLogicalH = minLogicalHeight;
            ApplyAutoFit();
        }

        public Size MeasureRequiredSize(int minLogicalWidth, int hPadLogical, int minLogicalHeight)
        {
            Size sz = TextRenderer.MeasureText(
                Text ?? string.Empty,
                Font,
                new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int w = Math.Max(ThemeManager.S(minLogicalWidth), sz.Width + ThemeManager.S(hPadLogical) * 2 + ThemeManager.S(6));
            int h = Math.Max(ThemeManager.S(minLogicalHeight), sz.Height + ThemeManager.S(12));
            return new Size(w, h);
        }

        private void ApplyAutoFit()
        {
            if (Dock == DockStyle.Fill) return;
            Size target = MeasureRequiredSize(fitMinLogicalW, fitHPadLogical, fitMinLogicalH);
            if (Size != target)
            {
                Size = target;
            }
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            return MeasureRequiredSize(fitMinLogicalW, fitHPadLogical, fitMinLogicalH);
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            float step = 16f / 120f;
            if (hoverProgress < animTarget)
            {
                hoverProgress = Math.Min(animTarget, hoverProgress + step);
            }
            else if (hoverProgress > animTarget)
            {
                hoverProgress = Math.Max(animTarget, hoverProgress - step);
            }

            if (Math.Abs(hoverProgress - animTarget) < 0.005f)
            {
                hoverProgress = animTarget;
                animTimer.Stop();
            }
            Invalidate();
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            AccessibleName = Text;
            if (autoFit) ApplyAutoFit();
            Invalidate();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (autoFit) ApplyAutoFit();
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            if (!Enabled)
            {
                pressed = false;
                hoverProgress = 0f;
                animTarget = 0f;
                animTimer.Stop();
            }
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (!Enabled) return;
            animTarget = 1f;
            if (!animTimer.Enabled) animTimer.Start();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            pressed = false;
            animTarget = 0f;
            if (Enabled && !animTimer.Enabled) animTimer.Start();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled || e.Button != MouseButtons.Left) return;
            Focus();
            pressed = true;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (pressed)
            {
                pressed = false;
                Invalidate();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
            {
                pressed = true;
                Invalidate();
                OnClick(EventArgs.Empty);
                pressed = false;
                Invalidate();
                e.Handled = true;
            }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ThemePalette p = ThemeManager.Current;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            float t = ThemeManager.EaseOutCubic(hoverProgress);
            Color fill = Color.Transparent;
            Color hoverFill = Color.Transparent;
            Color pressFill = Color.Transparent;
            Color border = Color.Transparent;
            Color hoverBorder = Color.Transparent;
            Color fg = p.TextPrimary;

            if (!Enabled)
            {
                fill = (buttonStyle == MaterialButtonStyle.Text || buttonStyle == MaterialButtonStyle.Outlined || buttonStyle == MaterialButtonStyle.DangerOutlined)
                    ? Color.Transparent
                    : p.DisabledBg;
                border = (buttonStyle == MaterialButtonStyle.Outlined || buttonStyle == MaterialButtonStyle.DangerOutlined)
                    ? p.Border
                    : Color.Transparent;
                fg = p.DisabledText;
            }
            else
            {
                switch (buttonStyle)
                {
                    case MaterialButtonStyle.Filled:
                        fill = p.Primary;
                        hoverFill = p.PrimaryHover;
                        pressFill = p.PrimaryPressed;
                        fg = p.OnPrimary;
                        break;
                    case MaterialButtonStyle.Tonal:
                        fill = p.PrimaryTint;
                        hoverFill = p.PrimaryTintHover;
                        pressFill = ThemeManager.LerpColor(p.PrimaryTintHover, p.Primary, 0.16f);
                        fg = p.Primary;
                        break;
                    case MaterialButtonStyle.Outlined:
                        fill = p.SurfaceBg;
                        hoverFill = p.ListHoverBg;
                        pressFill = p.PrimaryTint;
                        border = p.Border;
                        hoverBorder = p.HoverBorder;
                        fg = p.Primary;
                        break;
                    case MaterialButtonStyle.DangerOutlined:
                        fill = p.SurfaceBg;
                        hoverFill = p.DangerBg;
                        pressFill = ThemeManager.LerpColor(p.DangerBg, p.Danger, 0.14f);
                        border = ThemeManager.LerpColor(p.Border, p.Danger, 0.55f);
                        hoverBorder = p.Danger;
                        fg = p.Danger;
                        break;
                    case MaterialButtonStyle.WarningTonal:
                        fill = p.WarningBg;
                        hoverFill = ThemeManager.LerpColor(p.WarningBg, p.Warning, 0.12f);
                        pressFill = ThemeManager.LerpColor(p.WarningBg, p.Warning, 0.22f);
                        border = Color.Transparent;
                        fg = p.Warning;
                        break;
                    case MaterialButtonStyle.WarningFilled:
                        fill = p.Warning;
                        hoverFill = p.IsDark
                            ? ThemeManager.LerpColor(p.Warning, Color.White, 0.15f)
                            : ThemeManager.LerpColor(p.Warning, Color.Black, 0.12f);
                        pressFill = ThemeManager.LerpColor(hoverFill, Color.Black, 0.12f);
                        fg = p.IsDark ? Color.FromArgb(0x20, 0x21, 0x24) : Color.White;
                        break;
                    default: // Text
                        fill = Color.Transparent;
                        hoverFill = p.PrimaryTint;
                        pressFill = p.PrimaryTintHover;
                        fg = p.Primary;
                        break;
                }
            }

            Color actualFill = fill;
            Color actualBorder = border;
            if (Enabled)
            {
                if (pressed)
                {
                    actualFill = pressFill;
                    actualBorder = hoverBorder;
                }
                else
                {
                    actualFill = ThemeManager.LerpColor(fill, hoverFill, t);
                    actualBorder = ThemeManager.LerpColor(border, hoverBorder, t);
                }
            }

            RectangleF rect = new RectangleF(1f, 1f, Width - 2.5f, Height - 2.5f);
            float r = Math.Min(ThemeManager.SF(cornerRadius), rect.Height / 2f);
            using (GraphicsPath path = ThemeManager.CreateRoundedRect(rect, r))
            {
                if (actualFill.A > 0)
                {
                    using (SolidBrush br = new SolidBrush(actualFill))
                    {
                        g.FillPath(br, path);
                    }
                }
                if (actualBorder.A > 0)
                {
                    using (Pen pen = new Pen(actualBorder, Math.Max(1f, ThemeManager.DpiScale * 0.8f)))
                    {
                        g.DrawPath(pen, path);
                    }
                }
                if (Focused && Enabled && ShowFocusCues)
                {
                    using (Pen focusPen = new Pen(Color.FromArgb(140, p.Primary), 1.5f))
                    {
                        focusPen.DashStyle = DashStyle.Dot;
                        g.DrawPath(focusPen, path);
                    }
                }
            }

            TextRenderer.DrawText(
                g,
                Text ?? string.Empty,
                Font,
                ClientRectangle,
                fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class StatusPill : Control, IThemeable
    {
        private PillVariant variant = PillVariant.Neutral;

        public PillVariant Variant
        {
            get { return variant; }
            set
            {
                variant = value;
                Invalidate();
            }
        }

        public StatusPill()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            UpdateStyles();
            BackColor = Color.Transparent;
            Font = ThemeManager.CaptionBoldFont;
            Size = ThemeManager.SSize(88, 24);
        }

        public void ApplyTheme(ThemePalette palette)
        {
            Invalidate();
        }

        public void FitToText(int minLogicalWidth, int hPadLogical, int minLogicalHeight)
        {
            Size sz = TextRenderer.MeasureText(
                Text ?? string.Empty,
                Font,
                new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int w = Math.Max(ThemeManager.S(minLogicalWidth), sz.Width + ThemeManager.S(hPadLogical) * 2 + ThemeManager.S(4));
            int h = Math.Max(ThemeManager.S(minLogicalHeight), sz.Height + ThemeManager.S(8));
            Size = new Size(w, h);
            Invalidate();
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            AccessibleName = Text;
            Invalidate();
        }

        public static void ResolveColors(ThemePalette p, PillVariant v, out Color bg, out Color fg)
        {
            switch (v)
            {
                case PillVariant.Info:
                    bg = p.PrimaryTint;
                    fg = p.Primary;
                    break;
                case PillVariant.Success:
                    bg = p.SuccessBg;
                    fg = p.Success;
                    break;
                case PillVariant.Warning:
                    bg = p.WarningBg;
                    fg = p.Warning;
                    break;
                case PillVariant.Danger:
                    bg = p.DangerBg;
                    fg = p.Danger;
                    break;
                default:
                    bg = p.SurfaceSubtleBg;
                    fg = p.TextSecondary;
                    break;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ThemePalette p = ThemeManager.Current;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bg, fg;
            ResolveColors(p, variant, out bg, out fg);
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float r = rect.Height / 2f;
            using (GraphicsPath path = ThemeManager.CreateRoundedRect(rect, r))
            using (SolidBrush br = new SolidBrush(bg))
            {
                g.FillPath(br, path);
            }
            TextRenderer.DrawText(
                g,
                Text ?? string.Empty,
                Font,
                ClientRectangle,
                fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class ModernTextBox : Control, IThemeable
    {
        private readonly TextBox inner;
        private bool hovered;
        private int cornerRadius = 8;

        public TextBox InnerTextBox
        {
            get { return inner; }
        }

        public int CornerRadius
        {
            get { return cornerRadius; }
            set { cornerRadius = value; Invalidate(); }
        }

        public bool ReadOnly
        {
            get { return inner.ReadOnly; }
            set
            {
                inner.ReadOnly = value;
                SyncInnerColors(ThemeManager.Current);
                Invalidate();
            }
        }

        public override string Text
        {
            get { return inner.Text; }
            set
            {
                if (inner.Text != (value ?? string.Empty))
                {
                    inner.Text = value ?? string.Empty;
                }
            }
        }

        public override Font Font
        {
            get { return base.Font; }
            set
            {
                base.Font = value;
                if (inner != null)
                {
                    inner.Font = value;
                    LayoutInner();
                }
            }
        }

        public ModernTextBox()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.ContainerControl, true);
            UpdateStyles();

            Cursor = Cursors.IBeam;
            TabStop = false;

            inner = new TextBox();
            inner.BorderStyle = BorderStyle.None;
            inner.Font = ThemeManager.BodyFont;
            inner.TextChanged += delegate
            {
                base.Text = inner.Text;
                OnTextChanged(EventArgs.Empty);
            };
            inner.GotFocus += delegate { Invalidate(); };
            inner.LostFocus += delegate { Invalidate(); };
            inner.MouseEnter += delegate { SetHovered(true); };
            inner.MouseLeave += delegate
            {
                if (!ClientRectangle.Contains(PointToClient(Cursor.Position))) SetHovered(false);
            };
            Controls.Add(inner);

            base.Font = ThemeManager.BodyFont;
            Height = ComputeIdealHeight();
            LayoutInner();
            ApplyTheme(ThemeManager.Current);
        }

        private int ComputeIdealHeight()
        {
            int textH = inner != null ? inner.PreferredHeight : Font.Height;
            return Math.Max(ThemeManager.S(28), textH + ThemeManager.S(8));
        }

        private void LayoutInner()
        {
            if (inner == null) return;
            int idealH = ComputeIdealHeight();
            if (Dock != DockStyle.Fill && Height < idealH) Height = idealH;
            int padX = ThemeManager.S(9);
            int ih = inner.PreferredHeight;
            int y = Math.Max(ThemeManager.S(3), (Height - ih) / 2);
            inner.SetBounds(padX, y, Math.Max(20, Width - padX * 2), ih);
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            int w = proposedSize.Width > 0 ? proposedSize.Width : ThemeManager.S(180);
            return new Size(w, ComputeIdealHeight());
        }

        public void Clear()
        {
            inner.Clear();
        }

        public void SelectAll()
        {
            inner.SelectAll();
        }

        public new bool Focus()
        {
            return inner.Focus();
        }

        private void SetHovered(bool value)
        {
            if (hovered == value) return;
            hovered = value;
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutInner();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            SetHovered(true);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!ClientRectangle.Contains(PointToClient(Cursor.Position))) SetHovered(false);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (Enabled) inner.Focus();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            inner.Enabled = Enabled;
            Cursor = Enabled ? Cursors.IBeam : Cursors.Default;
            SyncInnerColors(ThemeManager.Current);
            Invalidate();
        }

        private void SyncInnerColors(ThemePalette p)
        {
            if (inner == null) return;
            Color bg = Enabled ? p.InputBg : p.InputDisabledBg;
            Color fg = Enabled ? p.TextPrimary : p.DisabledText;
            inner.BackColor = bg;
            inner.ForeColor = fg;
        }

        public void ApplyTheme(ThemePalette palette)
        {
            BackColor = ThemeManager.ResolveParentBg(this, palette);
            ForeColor = palette.TextPrimary;
            SyncInnerColors(palette);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ThemePalette p = ThemeManager.Current;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color outerBg = ThemeManager.ResolveParentBg(this, p);
            g.Clear(outerBg);

            Color fill = Enabled ? p.InputBg : p.InputDisabledBg;
            bool isFocused = inner != null && inner.Focused;
            Color border = !Enabled
                ? p.Border
                : (isFocused ? p.Primary : (hovered ? p.InputHoverBorder : p.InputBorder));
            float borderW = isFocused ? Math.Max(1.5f, 1.4f * ThemeManager.DpiScale) : Math.Max(1f, 0.9f * ThemeManager.DpiScale);

            RectangleF rect = new RectangleF(0.6f, 0.6f, Width - 1.6f, Height - 1.6f);
            using (GraphicsPath path = ThemeManager.CreateRoundedRect(rect, ThemeManager.SF(cornerRadius)))
            using (SolidBrush br = new SolidBrush(fill))
            using (Pen pen = new Pen(border, borderW))
            {
                g.FillPath(br, path);
                g.DrawPath(pen, path);
            }
        }
    }

    internal sealed class ModernCheckBox : CheckBox, IThemeable
    {
        private bool hovered;

        public ModernCheckBox()
        {
            SetStyle(ControlStyles.UserPaint |
                     ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            AutoSize = true;
            Cursor = Cursors.Hand;
        }

        public void ApplyTheme(ThemePalette palette)
        {
            BackColor = ThemeManager.ResolveParentBg(this, palette);
            ForeColor = Enabled ? palette.TextPrimary : palette.DisabledText;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovered = true;
            base.OnMouseEnter(e);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovered = false;
            base.OnMouseLeave(e);
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            Size textSz = TextRenderer.MeasureText(Text ?? string.Empty, Font,
                new Size(proposedSize.Width > 0 ? Math.Max(40, proposedSize.Width - ThemeManager.S(26)) : int.MaxValue, int.MaxValue),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int box = ThemeManager.S(16);
            int gap = ThemeManager.S(8);
            return new Size(box + gap + textSz.Width + ThemeManager.S(6), Math.Max(box + ThemeManager.S(4), textSz.Height + ThemeManager.S(4)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ThemePalette p = ThemeManager.Current;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bg = ThemeManager.ResolveParentBg(this, p);
            g.Clear(bg);

            int boxSz = ThemeManager.S(16);
            int boxY = Math.Max(1, (Height - boxSz) / 2);
            RectangleF boxRect = new RectangleF(1f, boxY, boxSz - 1f, boxSz - 1f);
            float r = ThemeManager.SF(4f);

            Color boxFill = !Enabled
                ? (Checked ? p.DisabledBg : p.InputDisabledBg)
                : (Checked ? p.Primary : p.InputBg);
            Color boxBorder = !Enabled
                ? p.Border
                : (Checked ? p.Primary : (hovered ? p.InputHoverBorder : p.InputBorder));

            using (GraphicsPath path = ThemeManager.CreateRoundedRect(boxRect, r))
            using (SolidBrush br = new SolidBrush(boxFill))
            using (Pen pen = new Pen(boxBorder, Math.Max(1.2f, 1.2f * ThemeManager.DpiScale)))
            {
                g.FillPath(br, path);
                g.DrawPath(pen, path);
            }

            if (Checked)
            {
                Color checkColor = Enabled ? p.OnPrimary : p.DisabledText;
                using (Pen ckPen = new Pen(checkColor, Math.Max(1.8f, 1.8f * ThemeManager.DpiScale)))
                {
                    ckPen.StartCap = LineCap.Round;
                    ckPen.EndCap = LineCap.Round;
                    ckPen.LineJoin = LineJoin.Round;
                    float x = boxRect.X;
                    float y = boxRect.Y;
                    float s = boxRect.Width;
                    g.DrawLines(ckPen, new PointF[]
                    {
                        new PointF(x + s * 0.22f, y + s * 0.52f),
                        new PointF(x + s * 0.42f, y + s * 0.72f),
                        new PointF(x + s * 0.78f, y + s * 0.30f)
                    });
                }
            }

            int textX = boxSz + ThemeManager.S(8);
            Rectangle textRect = new Rectangle(textX, 0, Math.Max(0, Width - textX), Height);
            TextRenderer.DrawText(g, Text ?? string.Empty, Font, textRect,
                Enabled ? p.TextPrimary : p.DisabledText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class ModernRadioButton : RadioButton, IThemeable
    {
        private bool hovered;

        public ModernRadioButton()
        {
            SetStyle(ControlStyles.UserPaint |
                     ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
        }

        public void ApplyTheme(ThemePalette palette)
        {
            BackColor = ThemeManager.ResolveParentBg(this, palette);
            ForeColor = Enabled ? palette.TextPrimary : palette.DisabledText;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovered = true;
            base.OnMouseEnter(e);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovered = false;
            base.OnMouseLeave(e);
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            Size textSz = TextRenderer.MeasureText(Text ?? string.Empty, Font,
                new Size(proposedSize.Width > 0 ? Math.Max(40, proposedSize.Width - ThemeManager.S(26)) : int.MaxValue, int.MaxValue),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int box = ThemeManager.S(16);
            int gap = ThemeManager.S(8);
            return new Size(box + gap + textSz.Width + ThemeManager.S(6), Math.Max(box + ThemeManager.S(4), textSz.Height + ThemeManager.S(4)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ThemePalette p = ThemeManager.Current;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bg = ThemeManager.ResolveParentBg(this, p);
            g.Clear(bg);

            int d = ThemeManager.S(16);
            int y = Math.Max(1, (Height - d) / 2);
            RectangleF outer = new RectangleF(1f, y, d - 1f, d - 1f);

            Color fill = Enabled ? p.InputBg : p.InputDisabledBg;
            Color border = !Enabled
                ? p.Border
                : (Checked ? p.Primary : (hovered ? p.InputHoverBorder : p.InputBorder));

            using (SolidBrush br = new SolidBrush(fill))
            using (Pen pen = new Pen(border, Math.Max(1.4f, 1.4f * ThemeManager.DpiScale)))
            {
                g.FillEllipse(br, outer);
                g.DrawEllipse(pen, outer);
            }

            if (Checked)
            {
                float inset = outer.Width * 0.27f;
                RectangleF dot = new RectangleF(outer.X + inset, outer.Y + inset,
                    outer.Width - inset * 2f, outer.Height - inset * 2f);
                using (SolidBrush dotBr = new SolidBrush(Enabled ? p.Primary : p.DisabledText))
                {
                    g.FillEllipse(dotBr, dot);
                }
            }

            int textX = d + ThemeManager.S(8);
            Rectangle textRect = new Rectangle(textX, 0, Math.Max(0, Width - textX), Height);
            TextFormatFlags flags = AutoSize
                ? (TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix)
                : (TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, Text ?? string.Empty, Font, textRect,
                Enabled ? p.TextPrimary : p.DisabledText, flags);
        }
    }

    internal sealed class WideDropDownComboBox : ComboBox, IThemeable
    {
        private const int WM_PAINT = 0x000F;
        private const int WM_NCPAINT = 0x0085;
        private const int WM_CTLCOLOREDIT = 0x0133;
        private const int WM_CTLCOLORSTATIC = 0x0138;
        private const int SW_HIDE = 0;
        private const int SW_SHOW = 5;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct COMBOBOXINFO
        {
            public int cbSize;
            public RECT rcItem;
            public RECT rcButton;
            public int stateButton;
            public IntPtr hwndCombo;
            public IntPtr hwndEdit;
            public IntPtr hwndList;
        }

        [DllImport("user32.dll")]
        private static extern bool GetComboBoxInfo(IntPtr hwndCombo, ref COMBOBOXINFO info);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindowDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int nWidth, int nHeight, bool bRepaint);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateSolidBrush(int crColor);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern int SetBkColor(IntPtr hdc, int crColor);

        [DllImport("gdi32.dll")]
        private static extern int SetTextColor(IntPtr hdc, int crColor);

        [DllImport("uxtheme.dll", EntryPoint = "SetWindowTheme", CharSet = CharSet.Unicode)]
        private static extern int SetListWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        private ToolTip tip;
        private string lastTipText = string.Empty;
        private bool hovered;
        private IntPtr editBrush = IntPtr.Zero;
        private Color editBrushColor = Color.Empty;

        public WideDropDownComboBox()
        {
            Font = ThemeManager.BodyFont;
            IntegralHeight = false;
            MaxDropDownItems = 16;
            DrawMode = DrawMode.OwnerDrawFixed;
            FlatStyle = FlatStyle.Flat;
            ItemHeight = Math.Max(ThemeManager.S(20), Font.Height + ThemeManager.S(3));
            tip = new ToolTip();
            tip.InitialDelay = 250;
            tip.AutoPopDelay = 12000;
            tip.ReshowDelay = 100;
            ApplyTheme(ThemeManager.Current);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && tip != null)
            {
                tip.Dispose();
                tip = null;
            }
            if (editBrush != IntPtr.Zero)
            {
                DeleteObject(editBrush);
                editBrush = IntPtr.Zero;
            }
            base.Dispose(disposing);
        }

        private IntPtr GetEditBrush(Color color)
        {
            if (editBrush != IntPtr.Zero && editBrushColor == color)
            {
                return editBrush;
            }
            if (editBrush != IntPtr.Zero)
            {
                DeleteObject(editBrush);
                editBrush = IntPtr.Zero;
            }
            editBrush = CreateSolidBrush(ColorTranslator.ToWin32(color));
            editBrushColor = color;
            return editBrush;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyPopupTheme(ThemeManager.Current);
            SyncEditChild();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            SyncEditChild();
            Invalidate();
        }

        private Rectangle ComputeInnerEditRect()
        {
            int padX = ThemeManager.S(9);
            int arrowAreaW = ThemeManager.S(26);
            int eh = Math.Min(Math.Max(10, Height - ThemeManager.S(8)), Font.Height + ThemeManager.S(2));
            int padY = Math.Max(ThemeManager.S(4), (Height - eh) / 2);
            int ew = Math.Max(10, Width - padX - arrowAreaW - ThemeManager.S(2));
            return new Rectangle(padX, padY, ew, Math.Max(8, eh));
        }

        private void SyncEditChild()
        {
            if (!IsHandleCreated || DropDownStyle != ComboBoxStyle.DropDown) return;
            try
            {
                COMBOBOXINFO info = new COMBOBOXINFO();
                info.cbSize = Marshal.SizeOf(typeof(COMBOBOXINFO));
                if (GetComboBoxInfo(Handle, ref info) && info.hwndEdit != IntPtr.Zero)
                {
                    if (!Enabled)
                    {
                        ShowWindow(info.hwndEdit, SW_HIDE);
                    }
                    else
                    {
                        Rectangle r = ComputeInnerEditRect();
                        MoveWindow(info.hwndEdit, r.X, r.Y, r.Width, r.Height, true);
                        ShowWindow(info.hwndEdit, SW_SHOW);
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        private void ApplyPopupTheme(ThemePalette palette)
        {
            ThemeManager.ApplyControlTheme(this, palette.IsDark ? "DarkMode_CFD" : "Explorer");
            try
            {
                if (IsHandleCreated)
                {
                    COMBOBOXINFO info = new COMBOBOXINFO();
                    info.cbSize = Marshal.SizeOf(typeof(COMBOBOXINFO));
                    if (GetComboBoxInfo(Handle, ref info) && info.hwndList != IntPtr.Zero)
                    {
                        SetListWindowTheme(info.hwndList, palette.IsDark ? "DarkMode_Explorer" : "Explorer", null);
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        public void ApplyTheme(ThemePalette palette)
        {
            BackColor = Enabled ? palette.InputBg : palette.InputDisabledBg;
            ForeColor = Enabled ? palette.TextPrimary : palette.DisabledText;
            FlatStyle = FlatStyle.Flat;
            ApplyPopupTheme(palette);
            SyncEditChild();
            Invalidate();
        }

        public int UpdateDropDownWidth()
        {
            int maxWidth = Math.Max(Width, ThemeManager.S(120));
            for (int i = 0; i < Items.Count; i++)
            {
                string label = GetItemText(Items[i]);
                if (string.IsNullOrEmpty(label)) continue;
                int w = TextRenderer.MeasureText(label, Font, new Size(int.MaxValue, Height),
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
                if (w > maxWidth)
                {
                    maxWidth = w;
                }
            }

            int desired = maxWidth + SystemInformation.VerticalScrollBarWidth + ThemeManager.S(28);
            int screenLimit = ThemeManager.S(1200);
            try
            {
                Screen scr = Screen.FromControl(this);
                if (scr != null)
                {
                    screenLimit = Math.Max(Width, scr.WorkingArea.Width - ThemeManager.S(32));
                }
            }
            catch (Exception)
            {
            }

            int finalWidth = Math.Max(Width, Math.Min(desired, screenLimit));
            DropDownWidth = finalWidth;
            return finalWidth;
        }

        protected override void OnDropDown(EventArgs e)
        {
            UpdateDropDownWidth();
            base.OnDropDown(e);
            Invalidate();
        }

        protected override void OnDropDownClosed(EventArgs e)
        {
            base.OnDropDownClosed(e);
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            ThemePalette p = ThemeManager.Current;
            BackColor = Enabled ? p.InputBg : p.InputDisabledBg;
            ForeColor = Enabled ? p.TextPrimary : p.DisabledText;
            SyncEditChild();
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovered = true;
            base.OnMouseEnter(e);
            RefreshToolTip();
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovered = false;
            base.OnMouseLeave(e);
            Invalidate();
        }

        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            base.OnSelectedIndexChanged(e);
            RefreshToolTip();
            Invalidate();
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            RefreshToolTip();
            if (!Enabled) Invalidate();
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            ThemePalette p = ThemeManager.Current;
            Graphics g = e.Graphics;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            bool isEditBox = (e.State & DrawItemState.ComboBoxEdit) != 0;
            bool isSelected = !isEditBox && (e.State & DrawItemState.Selected) != 0;
            Color bg = !Enabled
                ? p.InputDisabledBg
                : (isSelected ? p.PrimaryTint : p.InputBg);
            Color fg = !Enabled
                ? p.DisabledText
                : (isSelected ? p.Primary : p.TextPrimary);

            using (SolidBrush br = new SolidBrush(bg))
            {
                g.FillRectangle(br, e.Bounds);
            }

            if (e.Index >= 0 && e.Index < Items.Count)
            {
                string text = GetItemText(Items[e.Index]);
                int padX = ThemeManager.S(8);
                Rectangle txtRect = new Rectangle(e.Bounds.X + padX, e.Bounds.Y,
                    Math.Max(0, e.Bounds.Width - padX - ThemeManager.S(4)), e.Bounds.Height);
                TextRenderer.DrawText(g, text ?? string.Empty, Font, txtRect, fg,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_CTLCOLOREDIT || m.Msg == WM_CTLCOLORSTATIC)
            {
                ThemePalette p = ThemeManager.Current;
                Color fill = Enabled ? p.InputBg : p.InputDisabledBg;
                Color fg = Enabled ? p.TextPrimary : p.DisabledText;
                SetBkColor(m.WParam, ColorTranslator.ToWin32(fill));
                SetTextColor(m.WParam, ColorTranslator.ToWin32(fg));
                m.Result = GetEditBrush(fill);
                return;
            }
            if (m.Msg == WM_NCPAINT)
            {
                m.Result = IntPtr.Zero;
                if (IsHandleCreated && Width > 4 && Height > 4)
                {
                    PaintModernChrome();
                }
                return;
            }
            base.WndProc(ref m);
            if (m.Msg == WM_PAINT && IsHandleCreated && Width > 4 && Height > 4)
            {
                SyncEditChild();
                PaintModernChrome();
            }
        }

        private void PaintModernChrome()
        {
            ThemePalette p = ThemeManager.Current;
            Color outerBg = ThemeManager.ResolveParentBg(this, p);
            Color fill = Enabled ? p.InputBg : p.InputDisabledBg;
            bool active = Enabled && (Focused || DroppedDown);
            Color border = !Enabled
                ? p.Border
                : (active ? p.Primary : (hovered ? p.InputHoverBorder : p.InputBorder));
            float borderW = active ? Math.Max(1.5f, 1.4f * ThemeManager.DpiScale) : Math.Max(1f, 0.9f * ThemeManager.DpiScale);
            Color arrowColor = !Enabled ? p.DisabledText : (active ? p.Primary : p.TextSecondary);

            IntPtr hdc = GetWindowDC(Handle);
            if (hdc == IntPtr.Zero) return;
            try
            {
                using (Graphics g = Graphics.FromHdc(hdc))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

                    RectangleF rect = new RectangleF(0.6f, 0.6f, Width - 1.6f, Height - 1.6f);
                    float radius = ThemeManager.SF(8f);
                    int arrowAreaW = ThemeManager.S(26);

                    if (DropDownStyle == ComboBoxStyle.DropDownList || !Enabled)
                    {
                        using (SolidBrush outBr = new SolidBrush(outerBg))
                        {
                            g.FillRectangle(outBr, 0, 0, Width, Height);
                        }
                        using (GraphicsPath path = ThemeManager.CreateRoundedRect(rect, radius))
                        using (SolidBrush fillBr = new SolidBrush(fill))
                        using (Pen pen = new Pen(border, borderW))
                        {
                            g.FillPath(fillBr, path);
                            g.DrawPath(pen, path);
                        }

                        string text = DropDownStyle == ComboBoxStyle.DropDownList
                            ? (SelectedIndex >= 0 && SelectedIndex < Items.Count ? GetItemText(Items[SelectedIndex]) : (Text ?? string.Empty))
                            : (Text ?? string.Empty);
                        int padX = ThemeManager.S(10);
                        Rectangle txtRect = new Rectangle(padX, 0,
                            Math.Max(0, Width - padX - arrowAreaW), Height);
                        TextRenderer.DrawText(g, text ?? string.Empty, Font, txtRect,
                            Enabled ? p.TextPrimary : p.DisabledText,
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                        DrawChevron(g, Width - arrowAreaW / 2f - ThemeManager.SF(1f), Height / 2f, arrowColor);
                    }
                    else
                    {
                        Rectangle editRect = ComputeInnerEditRect();
                        g.ExcludeClip(editRect);
                        using (SolidBrush outBr = new SolidBrush(outerBg))
                        {
                            g.FillRectangle(outBr, 0, 0, Width, Height);
                        }
                        using (GraphicsPath path = ThemeManager.CreateRoundedRect(rect, radius))
                        using (SolidBrush fillBr = new SolidBrush(fill))
                        using (Pen pen = new Pen(border, borderW))
                        {
                            g.FillPath(fillBr, path);
                            g.DrawPath(pen, path);
                        }
                        DrawChevron(g, Width - arrowAreaW / 2f - ThemeManager.SF(1f), Height / 2f, arrowColor);
                    }
                }
            }
            finally
            {
                ReleaseDC(Handle, hdc);
            }
        }

        private static void DrawChevron(Graphics g, float cx, float cy, Color color)
        {
            float halfW = ThemeManager.SF(4.2f);
            float halfH = ThemeManager.SF(2.2f);
            using (Pen pen = new Pen(color, Math.Max(1.4f, 1.5f * ThemeManager.DpiScale)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new PointF[]
                {
                    new PointF(cx - halfW, cy - halfH),
                    new PointF(cx, cy + halfH),
                    new PointF(cx + halfW, cy - halfH)
                });
            }
        }

        private void RefreshToolTip()
        {
            if (tip == null || IsDisposed) return;
            string current = DropDownStyle == ComboBoxStyle.DropDownList
                ? (SelectedItem != null ? GetItemText(SelectedItem) : string.Empty)
                : (Text ?? string.Empty);
            if (!string.Equals(current, lastTipText, StringComparison.Ordinal))
            {
                lastTipText = current;
                tip.SetToolTip(this, current);
            }
        }
    }

    internal sealed class SmoothProgressBar : Control, IThemeable
    {
        private int minimum = 0;
        private int maximum = 100;
        private int targetValue = 0;
        private float displayRatio = 0f;
        private float startRatio = 0f;
        private float targetRatio = 0f;
        private float animElapsed = 0f;
        private const float AnimDurationMs = 150f;
        private bool indeterminate = false;
        private float marqueePos = -0.35f;
        private readonly Timer animTimer;

        public int Minimum
        {
            get { return minimum; }
            set
            {
                minimum = value;
                if (maximum < minimum) maximum = minimum;
                Invalidate();
            }
        }

        public int Maximum
        {
            get { return maximum; }
            set
            {
                maximum = Math.Max(minimum, value);
                UpdateTargetRatio();
                Invalidate();
            }
        }

        public int Value
        {
            get { return targetValue; }
            set
            {
                int clamped = Math.Max(minimum, Math.Min(maximum, value));
                if (clamped == targetValue) return;
                targetValue = clamped;
                UpdateTargetRatio();
            }
        }

        public bool Indeterminate
        {
            get { return indeterminate; }
            set
            {
                if (indeterminate == value) return;
                indeterminate = value;
                if (indeterminate && Visible)
                {
                    if (!animTimer.Enabled) animTimer.Start();
                }
                else if (!indeterminate)
                {
                    if (Math.Abs(displayRatio - targetRatio) < 0.002f)
                    {
                        animTimer.Stop();
                    }
                }
                Invalidate();
            }
        }

        public SmoothProgressBar()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            UpdateStyles();
            BackColor = Color.Transparent;
            Size = ThemeManager.SSize(300, 8);

            animTimer = new Timer();
            animTimer.Interval = 16;
            animTimer.Tick += OnAnimTick;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                animTimer.Stop();
                animTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        public void ApplyTheme(ThemePalette palette)
        {
            Invalidate();
        }

        public void ResetImmediate()
        {
            targetValue = minimum;
            displayRatio = 0f;
            startRatio = 0f;
            targetRatio = 0f;
            marqueePos = -0.35f;
            animTimer.Stop();
            Invalidate();
        }

        private void UpdateTargetRatio()
        {
            float range = maximum - minimum;
            float next = range <= 0f ? 0f : (targetValue - minimum) / range;
            startRatio = displayRatio;
            targetRatio = next;
            animElapsed = 0f;
            if (!indeterminate && Visible && Math.Abs(displayRatio - targetRatio) > 0.002f)
            {
                if (!animTimer.Enabled) animTimer.Start();
            }
            else if (!Visible)
            {
                displayRatio = targetRatio;
            }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
            {
                animTimer.Stop();
            }
            else if (indeterminate)
            {
                if (!animTimer.Enabled) animTimer.Start();
            }
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            if (!Visible)
            {
                animTimer.Stop();
                return;
            }
            if (indeterminate)
            {
                marqueePos += 0.018f;
                if (marqueePos > 1.05f) marqueePos = -0.35f;
                Invalidate();
                return;
            }

            animElapsed += 16f;
            float t = Math.Min(1f, animElapsed / AnimDurationMs);
            float eased = ThemeManager.EaseOutCubic(t);
            displayRatio = startRatio + (targetRatio - startRatio) * eased;
            if (t >= 1f)
            {
                displayRatio = targetRatio;
                animTimer.Stop();
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ThemePalette p = ThemeManager.Current;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float h = Math.Max(ThemeManager.SF(6f), Height - 1f);
            RectangleF track = new RectangleF(0f, (Height - h) / 2f, Math.Max(1f, Width - 1f), h);
            float r = h / 2f;

            using (GraphicsPath trackPath = ThemeManager.CreateRoundedRect(track, r))
            using (SolidBrush trackBrush = new SolidBrush(p.PrimaryTint))
            {
                g.FillPath(trackBrush, trackPath);
                g.SetClip(trackPath);

                using (SolidBrush fillBrush = new SolidBrush(p.Primary))
                {
                    if (indeterminate)
                    {
                        float barW = track.Width * 0.34f;
                        RectangleF barRect = new RectangleF(track.X + marqueePos * track.Width, track.Y, barW, track.Height);
                        using (GraphicsPath barPath = ThemeManager.CreateRoundedRect(barRect, r))
                        {
                            g.FillPath(fillBrush, barPath);
                        }
                    }
                    else if (displayRatio > 0.002f)
                    {
                        float barW = Math.Max(h, track.Width * displayRatio);
                        RectangleF barRect = new RectangleF(track.X, track.Y, barW, track.Height);
                        using (GraphicsPath barPath = ThemeManager.CreateRoundedRect(barRect, r))
                        {
                            g.FillPath(fillBrush, barPath);
                        }
                    }
                }
                g.ResetClip();
            }
        }
    }

    internal sealed class SidebarNavItem
    {
        public string Glyph { get; private set; }
        public string Title { get; private set; }
        public string Subtitle { get; private set; }

        public SidebarNavItem(string glyph, string title, string subtitle)
        {
            Glyph = glyph;
            Title = title;
            Subtitle = subtitle;
        }
    }

    internal sealed class SidebarNav : Control, IThemeable
    {
        private readonly List<SidebarNavItem> items = new List<SidebarNavItem>();
        private int selectedIndex = 0;
        private int hoveredIndex = -1;

        private readonly int itemHeight;
        private readonly int itemGap;
        private readonly int topPadding;
        private readonly int titleHeight;
        private readonly int subtitleHeight;

        private float indicatorY;
        private float indicatorStartY;
        private float indicatorTargetY;
        private float animElapsed;
        private const float AnimDurationMs = 180f;
        private readonly Timer animTimer;

        public event EventHandler SelectedIndexChanged;

        public List<SidebarNavItem> Items
        {
            get { return items; }
        }

        public int SelectedIndex
        {
            get { return selectedIndex; }
            set
            {
                if (value < 0 || value >= items.Count) return;
                if (selectedIndex == value) return;
                selectedIndex = value;
                StartIndicatorAnim();
                EventHandler h = SelectedIndexChanged;
                if (h != null) h(this, EventArgs.Empty);
                Invalidate();
            }
        }

        public SidebarNav()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw, true);
            UpdateStyles();

            titleHeight = ThemeManager.BodyBoldFont.Height + ThemeManager.S(2);
            subtitleHeight = ThemeManager.CaptionFont.Height + ThemeManager.S(2);
            itemHeight = Math.Max(ThemeManager.S(54), titleHeight + subtitleHeight + ThemeManager.S(16));
            itemGap = ThemeManager.S(6);
            topPadding = ThemeManager.S(12);

            Width = ThemeManager.S(196);
            Cursor = Cursors.Hand;

            indicatorY = GetItemTop(0);
            indicatorStartY = indicatorY;
            indicatorTargetY = indicatorY;

            animTimer = new Timer();
            animTimer.Interval = 16;
            animTimer.Tick += OnAnimTick;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                animTimer.Stop();
                animTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        public void FitWidthToItems(int minLogicalWidth)
        {
            int maxTextW = 0;
            for (int i = 0; i < items.Count; i++)
            {
                int tw = TextRenderer.MeasureText(items[i].Title ?? string.Empty, ThemeManager.BodyBoldFont,
                    new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
                int sw = TextRenderer.MeasureText(items[i].Subtitle ?? string.Empty, ThemeManager.CaptionFont,
                    new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
                if (tw > maxTextW) maxTextW = tw;
                if (sw > maxTextW) maxTextW = sw;
            }
            int desired = Math.Max(ThemeManager.S(minLogicalWidth), maxTextW + ThemeManager.S(68));
            if (Width != desired)
            {
                Width = desired;
            }
            Invalidate();
        }

        public void ApplyTheme(ThemePalette palette)
        {
            BackColor = palette.CanvasBg;
            ForeColor = palette.TextPrimary;
            Invalidate();
        }

        private int GetItemTop(int index)
        {
            return topPadding + index * (itemHeight + itemGap);
        }

        private void StartIndicatorAnim()
        {
            indicatorStartY = indicatorY;
            indicatorTargetY = GetItemTop(selectedIndex);
            animElapsed = 0f;
            if (!animTimer.Enabled) animTimer.Start();
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            animElapsed += 16f;
            float t = Math.Min(1f, animElapsed / AnimDurationMs);
            float eased = ThemeManager.EaseOutCubic(t);
            indicatorY = indicatorStartY + (indicatorTargetY - indicatorStartY) * eased;
            if (t >= 1f)
            {
                indicatorY = indicatorTargetY;
                animTimer.Stop();
            }
            Invalidate();
        }

        private int HitTestIndex(Point pt)
        {
            int padX = ThemeManager.S(10);
            for (int i = 0; i < items.Count; i++)
            {
                Rectangle r = new Rectangle(padX, GetItemTop(i), Width - padX * 2, itemHeight);
                if (r.Contains(pt)) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = HitTestIndex(e.Location);
            if (idx != hoveredIndex)
            {
                hoveredIndex = idx;
                Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoveredIndex != -1)
            {
                hoveredIndex = -1;
                Invalidate();
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            int idx = HitTestIndex(e.Location);
            if (idx >= 0)
            {
                SelectedIndex = idx;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ThemePalette p = ThemeManager.Current;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(p.CanvasBg);

            using (Pen divPen = new Pen(p.Border, 1f))
            {
                g.DrawLine(divPen, Width - 1, ThemeManager.S(8), Width - 1, Height - ThemeManager.S(8));
            }

            int padX = ThemeManager.S(10);
            int glyphX = ThemeManager.S(12);
            int glyphW = ThemeManager.S(26);
            int textX = ThemeManager.S(42);
            int textRightPad = ThemeManager.S(10);
            int textTopOffset = (itemHeight - (titleHeight + subtitleHeight)) / 2;

            for (int i = 0; i < items.Count; i++)
            {
                SidebarNavItem item = items[i];
                bool isSelected = (i == selectedIndex);
                bool isHovered = (i == hoveredIndex);
                RectangleF rect = new RectangleF(padX, GetItemTop(i), Width - padX * 2 - ThemeManager.S(2), itemHeight);

                if (isSelected || isHovered)
                {
                    Color fill = isSelected ? p.PrimaryTint : p.ListHoverBg;
                    using (GraphicsPath path = ThemeManager.CreateRoundedRect(rect, ThemeManager.SF(12f)))
                    using (SolidBrush br = new SolidBrush(fill))
                    {
                        g.FillPath(br, path);
                    }
                }

                Color glyphColor = isSelected ? p.Primary : p.TextSecondary;
                Color titleColor = isSelected ? p.Primary : p.TextPrimary;
                Color subColor = isSelected ? ThemeManager.LerpColor(p.Primary, p.TextSecondary, 0.45f) : p.TextMuted;

                Rectangle glyphRect = new Rectangle((int)rect.X + glyphX, (int)rect.Y, glyphW, (int)rect.Height);
                TextRenderer.DrawText(g, item.Glyph ?? string.Empty, ThemeManager.SidebarGlyphFont,
                    glyphRect, glyphColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

                int textW = Math.Max(0, (int)rect.Width - textX - textRightPad);
                Rectangle titleRect = new Rectangle((int)rect.X + textX, (int)rect.Y + textTopOffset, textW, titleHeight);
                TextRenderer.DrawText(g, item.Title ?? string.Empty, isSelected ? ThemeManager.BodyBoldFont : ThemeManager.BodyFont,
                    titleRect, titleColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

                Rectangle subRect = new Rectangle((int)rect.X + textX, (int)rect.Y + textTopOffset + titleHeight, textW, subtitleHeight);
                TextRenderer.DrawText(g, item.Subtitle ?? string.Empty, ThemeManager.CaptionFont,
                    subRect, subColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }

            if (items.Count > 0)
            {
                float barW = ThemeManager.SF(3.5f);
                float barInsetY = ThemeManager.SF(13f);
                RectangleF barRect = new RectangleF(padX + ThemeManager.SF(1f), indicatorY + barInsetY, barW, itemHeight - barInsetY * 2f);
                using (GraphicsPath barPath = ThemeManager.CreateRoundedRect(barRect, ThemeManager.SF(2f)))
                using (SolidBrush br = new SolidBrush(p.Primary))
                {
                    g.FillPath(br, barPath);
                }
            }
        }
    }

    internal sealed class ToastBanner : Control, IThemeable
    {
        private readonly Timer hideTimer;
        private PillVariant variant = PillVariant.Neutral;

        public ToastBanner()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            UpdateStyles();
            BackColor = Color.Transparent;
            Font = ThemeManager.BodyFont;
            Visible = false;
            Height = Math.Max(ThemeManager.S(38), Font.Height + ThemeManager.S(16));

            hideTimer = new Timer();
            hideTimer.Interval = 2500;
            hideTimer.Tick += delegate
            {
                hideTimer.Stop();
                Visible = false;
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                hideTimer.Stop();
                hideTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        public void ApplyTheme(ThemePalette palette)
        {
            Invalidate();
        }

        public void ShowToast(Control host, string message, PillVariant kind)
        {
            if (host == null || string.IsNullOrEmpty(message)) return;
            Text = message;
            variant = kind;

            int h = Math.Max(ThemeManager.S(38), Font.Height + ThemeManager.S(16));
            int textW = TextRenderer.MeasureText(message, Font, new Size(int.MaxValue, h),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
            int w = Math.Max(ThemeManager.S(180), Math.Min(host.ClientSize.Width - ThemeManager.S(48), textW + ThemeManager.S(48)));
            Size = new Size(w, h);
            Reposition(host);
            Visible = true;
            BringToFront();
            Invalidate();

            hideTimer.Stop();
            hideTimer.Start();
        }

        public void Reposition(Control host)
        {
            if (host == null) return;
            Location = new Point((host.ClientSize.Width - Width) / 2, host.ClientSize.Height - Height - ThemeManager.S(20));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ThemePalette p = ThemeManager.Current;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bg = p.ToastBg;
            Color fg = p.ToastText;
            Color dotColor = p.Primary;
            if (variant == PillVariant.Success) dotColor = p.Success;
            else if (variant == PillVariant.Warning) dotColor = p.Warning;
            else if (variant == PillVariant.Danger) dotColor = p.Danger;

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = ThemeManager.CreateRoundedRect(rect, rect.Height / 2f))
            using (SolidBrush br = new SolidBrush(bg))
            {
                g.FillPath(br, path);
            }

            float dotD = ThemeManager.SF(8f);
            using (SolidBrush dotBr = new SolidBrush(dotColor))
            {
                g.FillEllipse(dotBr, ThemeManager.SF(16f), (Height - dotD) / 2f, dotD, dotD);
            }

            int left = ThemeManager.S(30);
            Rectangle textRect = new Rectangle(left, 0, Math.Max(0, Width - left - ThemeManager.S(14)), Height);
            TextRenderer.DrawText(g, Text ?? string.Empty, Font, textRect, fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class CollapsibleSectionCard : RoundedCardPanel
    {
        private readonly Panel headerPanel;
        private readonly Label titleLabel;
        private readonly StatusPill summaryPill;
        private readonly Panel pillHolder;
        private readonly MaterialButton toggleBtn;
        private readonly Panel bodyPanel;
        private bool expanded;

        public event EventHandler ExpandedChanged;

        public Panel BodyPanel
        {
            get { return bodyPanel; }
        }

        public string SectionTitle
        {
            get { return titleLabel.Text; }
            set { titleLabel.Text = value; }
        }

        public bool Expanded
        {
            get { return expanded; }
            set
            {
                if (expanded == value) return;
                expanded = value;
                bodyPanel.Visible = expanded;
                toggleBtn.Text = expanded ? "收起 ▴" : "展开 ▾";
                toggleBtn.FitWidth(62, 10, 28);
                EventHandler h = ExpandedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        public CollapsibleSectionCard(string title)
        {
            Padding = ThemeManager.SPad(14, 10, 14, 10);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.AutoSize = true;
            root.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowCount = 2;
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);

            int headH = Math.Max(ThemeManager.S(34), ThemeManager.CardTitleFont.Height + ThemeManager.S(12));
            headerPanel = new Panel();
            headerPanel.Dock = DockStyle.Top;
            headerPanel.Height = headH;
            headerPanel.Margin = new Padding(0);
            headerPanel.Cursor = Cursors.Hand;
            root.Controls.Add(headerPanel, 0, 0);

            toggleBtn = new MaterialButton();
            toggleBtn.ButtonStyle = MaterialButtonStyle.Text;
            toggleBtn.Font = ThemeManager.CaptionBoldFont;
            toggleBtn.Text = "展开 ▾";
            toggleBtn.FitWidth(62, 10, 28);
            toggleBtn.Dock = DockStyle.Right;
            toggleBtn.Click += delegate { Expanded = !Expanded; };
            headerPanel.Controls.Add(toggleBtn);

            pillHolder = new Panel();
            pillHolder.Dock = DockStyle.Right;
            pillHolder.Width = 0;

            summaryPill = new StatusPill();
            summaryPill.Variant = PillVariant.Neutral;
            summaryPill.Text = string.Empty;
            summaryPill.Visible = false;
            summaryPill.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            pillHolder.Controls.Add(summaryPill);
            headerPanel.Controls.Add(pillHolder);

            titleLabel = new Label();
            titleLabel.Text = title;
            titleLabel.Font = ThemeManager.CardTitleFont;
            titleLabel.Dock = DockStyle.Fill;
            titleLabel.TextAlign = ContentAlignment.MiddleLeft;
            titleLabel.Cursor = Cursors.Hand;
            titleLabel.Click += delegate { Expanded = !Expanded; };
            headerPanel.Controls.Add(titleLabel);
            titleLabel.BringToFront();

            bodyPanel = new Panel();
            bodyPanel.Dock = DockStyle.Top;
            bodyPanel.AutoSize = true;
            bodyPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            bodyPanel.Margin = ThemeManager.SPad(0, 6, 0, 2);
            bodyPanel.Visible = false;
            root.Controls.Add(bodyPanel, 0, 1);

            UpdatePillPosition();
        }

        private void UpdatePillPosition()
        {
            if (!summaryPill.Visible)
            {
                pillHolder.Width = 0;
                return;
            }
            pillHolder.Width = summaryPill.Width + ThemeManager.S(8);
            summaryPill.Location = new Point(0, Math.Max(0, (headerPanel.Height - summaryPill.Height) / 2));
        }

        public void SetSummary(string text, PillVariant variant)
        {
            if (string.IsNullOrEmpty(text))
            {
                summaryPill.Visible = false;
                UpdatePillPosition();
                return;
            }
            summaryPill.Text = text;
            summaryPill.Variant = variant;
            summaryPill.FitToText(60, 10, 24);
            summaryPill.Visible = true;
            UpdatePillPosition();
        }

        public override void ApplyTheme(ThemePalette palette)
        {
            base.ApplyTheme(palette);
            Color fill = GetEffectiveFillColor(palette);
            headerPanel.BackColor = fill;
            titleLabel.BackColor = fill;
            titleLabel.ForeColor = palette.TextPrimary;
            pillHolder.BackColor = fill;
            bodyPanel.BackColor = fill;
            summaryPill.ApplyTheme(palette);
            toggleBtn.ApplyTheme(palette);
            ThemeManager.ApplyTree(bodyPanel, palette);
        }
    }
}
