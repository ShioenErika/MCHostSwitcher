using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MCHostSwitcher.UI
{
    internal interface IThemeable
    {
        void ApplyTheme(ThemePalette palette);
    }

    internal sealed class ThemePalette
    {
        public bool IsDark { get; private set; }
        public Color CanvasBg { get; private set; }
        public Color SurfaceBg { get; private set; }
        public Color SurfaceSubtleBg { get; private set; }
        public Color Border { get; private set; }
        public Color HoverBorder { get; private set; }

        public Color Primary { get; private set; }
        public Color PrimaryHover { get; private set; }
        public Color PrimaryPressed { get; private set; }
        public Color PrimaryTint { get; private set; }
        public Color PrimaryTintHover { get; private set; }
        public Color OnPrimary { get; private set; }

        public Color TextPrimary { get; private set; }
        public Color TextSecondary { get; private set; }
        public Color TextMuted { get; private set; }

        public Color Success { get; private set; }
        public Color SuccessBg { get; private set; }
        public Color Warning { get; private set; }
        public Color WarningBg { get; private set; }
        public Color Danger { get; private set; }
        public Color DangerBg { get; private set; }

        public Color InputBg { get; private set; }
        public Color InputDisabledBg { get; private set; }
        public Color InputBorder { get; private set; }
        public Color InputHoverBorder { get; private set; }
        public Color ListSelectedBg { get; private set; }
        public Color ListHoverBg { get; private set; }
        public Color GridLine { get; private set; }
        public Color ToastBg { get; private set; }
        public Color ToastText { get; private set; }
        public Color DisabledBg { get; private set; }
        public Color DisabledText { get; private set; }
        public Color DragOverlayTint { get; private set; }

        public static readonly ThemePalette Light = new ThemePalette
        {
            IsDark = false,
            CanvasBg = Color.FromArgb(0xF8, 0xF9, 0xFA),
            SurfaceBg = Color.FromArgb(0xFF, 0xFF, 0xFF),
            SurfaceSubtleBg = Color.FromArgb(0xF1, 0xF3, 0xF4),
            Border = Color.FromArgb(0xE0, 0xE3, 0xE7),
            HoverBorder = Color.FromArgb(0xAE, 0xCB, 0xFA),
            Primary = Color.FromArgb(0x1A, 0x73, 0xE8),
            PrimaryHover = Color.FromArgb(0x15, 0x57, 0xB0),
            PrimaryPressed = Color.FromArgb(0x17, 0x4E, 0xA6),
            PrimaryTint = Color.FromArgb(0xE8, 0xF0, 0xFE),
            PrimaryTintHover = Color.FromArgb(0xD2, 0xE3, 0xFC),
            OnPrimary = Color.FromArgb(0xFF, 0xFF, 0xFF),
            TextPrimary = Color.FromArgb(0x20, 0x21, 0x24),
            TextSecondary = Color.FromArgb(0x5F, 0x63, 0x68),
            TextMuted = Color.FromArgb(0x80, 0x86, 0x8B),
            Success = Color.FromArgb(0x1E, 0x8E, 0x3E),
            SuccessBg = Color.FromArgb(0xE6, 0xF4, 0xEA),
            Warning = Color.FromArgb(0xB0, 0x60, 0x00),
            WarningBg = Color.FromArgb(0xFE, 0xF7, 0xE0),
            Danger = Color.FromArgb(0xD9, 0x30, 0x25),
            DangerBg = Color.FromArgb(0xFC, 0xE8, 0xE6),
            InputBg = Color.FromArgb(0xFF, 0xFF, 0xFF),
            InputDisabledBg = Color.FromArgb(0xF1, 0xF3, 0xF4),
            InputBorder = Color.FromArgb(0xCF, 0xD5, 0xDC),
            InputHoverBorder = Color.FromArgb(0x98, 0xA2, 0xB3),
            ListSelectedBg = Color.FromArgb(0xE8, 0xF0, 0xFE),
            ListHoverBg = Color.FromArgb(0xF1, 0xF3, 0xF4),
            GridLine = Color.FromArgb(0xEB, 0xED, 0xF0),
            ToastBg = Color.FromArgb(0x32, 0x32, 0x32),
            ToastText = Color.FromArgb(0xFF, 0xFF, 0xFF),
            DisabledBg = Color.FromArgb(0xE8, 0xEA, 0xED),
            DisabledText = Color.FromArgb(0x9A, 0xA0, 0xA6),
            DragOverlayTint = Color.FromArgb(228, 0xE8, 0xF0, 0xFE)
        };

        public static readonly ThemePalette Dark = new ThemePalette
        {
            IsDark = true,
            CanvasBg = Color.FromArgb(0x13, 0x13, 0x14),
            SurfaceBg = Color.FromArgb(0x1E, 0x1F, 0x20),
            SurfaceSubtleBg = Color.FromArgb(0x28, 0x29, 0x2C),
            Border = Color.FromArgb(0x3C, 0x40, 0x43),
            HoverBorder = Color.FromArgb(0x8A, 0xB4, 0xF8),
            Primary = Color.FromArgb(0x8A, 0xB4, 0xF8),
            PrimaryHover = Color.FromArgb(0xAE, 0xCB, 0xFA),
            PrimaryPressed = Color.FromArgb(0x66, 0x9D, 0xF6),
            PrimaryTint = Color.FromArgb(0x1F, 0x34, 0x52),
            PrimaryTintHover = Color.FromArgb(0x28, 0x42, 0x67),
            OnPrimary = Color.FromArgb(0x13, 0x13, 0x14),
            TextPrimary = Color.FromArgb(0xE8, 0xEA, 0xED),
            TextSecondary = Color.FromArgb(0x9A, 0xA0, 0xA6),
            TextMuted = Color.FromArgb(0x7F, 0x87, 0x8F),
            Success = Color.FromArgb(0x81, 0xC9, 0x95),
            SuccessBg = Color.FromArgb(0x1B, 0x33, 0x25),
            Warning = Color.FromArgb(0xFD, 0xD6, 0x63),
            WarningBg = Color.FromArgb(0x3A, 0x2E, 0x14),
            Danger = Color.FromArgb(0xF2, 0x8B, 0x82),
            DangerBg = Color.FromArgb(0x3C, 0x1E, 0x1E),
            InputBg = Color.FromArgb(0x11, 0x12, 0x14),
            InputDisabledBg = Color.FromArgb(0x18, 0x19, 0x1C),
            InputBorder = Color.FromArgb(0x32, 0x35, 0x3B),
            InputHoverBorder = Color.FromArgb(0x52, 0x57, 0x61),
            ListSelectedBg = Color.FromArgb(0x1F, 0x34, 0x52),
            ListHoverBg = Color.FromArgb(0x2A, 0x2D, 0x32),
            GridLine = Color.FromArgb(0x30, 0x31, 0x34),
            ToastBg = Color.FromArgb(0xE8, 0xEA, 0xED),
            ToastText = Color.FromArgb(0x20, 0x21, 0x24),
            DisabledBg = Color.FromArgb(0x2D, 0x2E, 0x31),
            DisabledText = Color.FromArgb(0x6E, 0x73, 0x78),
            DragOverlayTint = Color.FromArgb(228, 0x1F, 0x34, 0x52)
        };
    }

    internal static class ThemeManager
    {
        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        private static ThemePalette current = ThemePalette.Light;

        public static readonly float DpiScale = DetectDpiScale();

        public static readonly Font AppTitleFont = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
        public static readonly Font PageTitleFont = new Font("Microsoft YaHei UI", 13.5F, FontStyle.Bold);
        public static readonly Font CardTitleFont = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold);
        public static readonly Font BodyFont = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular);
        public static readonly Font BodyBoldFont = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
        public static readonly Font CaptionFont = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular);
        public static readonly Font CaptionBoldFont = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
        public static readonly Font SidebarGlyphFont = new Font("Microsoft YaHei UI", 11.5F, FontStyle.Regular);
        public static readonly Font MonoFont = new Font("Consolas", 9F, FontStyle.Regular);
        public static readonly Font MonoBoldFont = new Font("Consolas", 9F, FontStyle.Bold);

        public static event EventHandler ThemeChanged;

        private static float DetectDpiScale()
        {
            float dpi = 96f;
            try
            {
                uint sys = GetDpiForSystem();
                if (sys >= 96u)
                {
                    dpi = sys;
                }
            }
            catch (Exception)
            {
                try
                {
                    using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                    {
                        if (g.DpiX >= 96f) dpi = g.DpiX;
                    }
                }
                catch (Exception)
                {
                }
            }
            float scale = dpi / 96f;
            return scale < 1f ? 1f : scale;
        }

        public static int S(int logicalPx)
        {
            return (int)Math.Round(logicalPx * DpiScale);
        }

        public static float SF(float logicalPx)
        {
            return logicalPx * DpiScale;
        }

        public static Padding SPad(int all)
        {
            int v = S(all);
            return new Padding(v, v, v, v);
        }

        public static Padding SPad(int left, int top, int right, int bottom)
        {
            return new Padding(S(left), S(top), S(right), S(bottom));
        }

        public static Size SSize(int width, int height)
        {
            return new Size(S(width), S(height));
        }

        public static ThemePalette Current
        {
            get { return current; }
        }

        public static bool IsDark
        {
            get { return current.IsDark; }
        }

        public static void SetDark(bool dark)
        {
            ThemePalette next = dark ? ThemePalette.Dark : ThemePalette.Light;
            if (object.ReferenceEquals(current, next))
            {
                return;
            }
            current = next;
            EventHandler handler = ThemeChanged;
            if (handler != null)
            {
                handler(null, EventArgs.Empty);
            }
        }

        public static void Toggle()
        {
            SetDark(!IsDark);
        }

        public static float EaseOutCubic(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            float inv = 1f - t;
            return 1f - inv * inv * inv;
        }

        public static Color LerpColor(Color a, Color b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            int r = (int)Math.Round(a.R + (b.R - a.R) * t);
            int g = (int)Math.Round(a.G + (b.G - a.G) * t);
            int bl = (int)Math.Round(a.B + (b.B - a.B) * t);
            int al = (int)Math.Round(a.A + (b.A - a.A) * t);
            return Color.FromArgb(ClampByte(al), ClampByte(r), ClampByte(g), ClampByte(bl));
        }

        private static int ClampByte(int v)
        {
            if (v < 0) return 0;
            if (v > 255) return 255;
            return v;
        }

        public static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (bounds.Width <= 0f || bounds.Height <= 0f)
            {
                path.AddRectangle(bounds);
                return path;
            }
            float d = radius * 2f;
            if (d > bounds.Width) d = bounds.Width;
            if (d > bounds.Height) d = bounds.Height;
            if (d <= 0.1f)
            {
                path.AddRectangle(bounds);
                return path;
            }

            RectangleF arc = new RectangleF(bounds.X, bounds.Y, d, d);
            path.AddArc(arc, 180f, 90f);
            arc.X = bounds.Right - d;
            path.AddArc(arc, 270f, 90f);
            arc.Y = bounds.Bottom - d;
            path.AddArc(arc, 0f, 90f);
            arc.X = bounds.X;
            path.AddArc(arc, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        public static void ApplyTree(Control root, ThemePalette palette)
        {
            if (root == null) return;
            IThemeable t = root as IThemeable;
            if (t != null)
            {
                t.ApplyTheme(palette);
            }
            foreach (Control child in root.Controls)
            {
                ApplyTree(child, palette);
            }
        }

        public static void ApplyTitleBarTheme(Form form)
        {
            if (form == null || form.IsDisposed) return;
            if (!form.IsHandleCreated)
            {
                EventHandler onCreated = null;
                onCreated = delegate
                {
                    form.HandleCreated -= onCreated;
                    ApplyTitleBarTheme(form);
                };
                form.HandleCreated += onCreated;
                return;
            }
            try
            {
                int dark = IsDark ? 1 : 0;
                if (DwmSetWindowAttribute(form.Handle, 20, ref dark, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(form.Handle, 19, ref dark, sizeof(int));
                }
                int captionColor = IsDark ? 0x00141313 : unchecked((int)0xFFFFFFFF);
                DwmSetWindowAttribute(form.Handle, 35, ref captionColor, sizeof(int));
            }
            catch (Exception)
            {
            }
        }

        public static void ApplyControlTheme(Control ctrl, string themeName)
        {
            if (ctrl == null || ctrl.IsDisposed || !ctrl.IsHandleCreated) return;
            try
            {
                SetWindowTheme(ctrl.Handle, themeName, null);
            }
            catch (Exception)
            {
            }
        }

        public static Color ResolveParentBg(Control ctrl, ThemePalette p)
        {
            Control anc = ctrl == null ? null : ctrl.Parent;
            while (anc != null)
            {
                RoundedCardPanel card = anc as RoundedCardPanel;
                if (card != null)
                {
                    return card.GetEffectiveFillColor(p);
                }
                if (anc.BackColor.A == 255 && anc.BackColor != Color.Transparent)
                {
                    return anc.BackColor;
                }
                anc = anc.Parent;
            }
            return p.CanvasBg;
        }
    }
}
