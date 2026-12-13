using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace SilentRDP.UI
{
    internal static class Theme
    {
        public static readonly Color BgWindow = Color.FromArgb(11, 15, 23);
        public static readonly Color BgSurface = Color.FromArgb(19, 25, 38);
        public static readonly Color BgCard = Color.FromArgb(24, 32, 48);
        public static readonly Color BgInput = Color.FromArgb(14, 19, 30);
        public static readonly Color BgHover = Color.FromArgb(37, 48, 71);
        public static readonly Color Border = Color.FromArgb(46, 59, 84);
        public static readonly Color BorderActive = Color.FromArgb(59, 130, 246);

        public static readonly Color Primary = Color.FromArgb(59, 130, 246);
        public static readonly Color PrimaryHover = Color.FromArgb(37, 99, 235);
        public static readonly Color Danger = Color.FromArgb(239, 68, 68);
        public static readonly Color DangerHover = Color.FromArgb(220, 38, 38);
        public static readonly Color Success = Color.FromArgb(34, 197, 94);
        public static readonly Color Warning = Color.FromArgb(245, 158, 11);

        public static readonly Color TextPrimary = Color.FromArgb(241, 245, 249);
        public static readonly Color TextSecondary = Color.FromArgb(148, 163, 184);
        public static readonly Color TextMuted = Color.FromArgb(100, 116, 139);

        private static readonly Dictionary<string, Font> FontCache = new Dictionary<string, Font>();

        private static Font GetCachedFont(string family, float size, FontStyle style)
        {
            string key = string.Concat(family, "|", size.ToString("F2", CultureInfo.InvariantCulture), "|", (int)style);
            lock (FontCache)
            {
                Font cached;
                if (FontCache.TryGetValue(key, out cached) && cached != null)
                {
                    return cached;
                }
                var created = new Font(family, size, style);
                FontCache[key] = created;
                return created;
            }
        }

        public static Font FontRegular(float size = 9.5f) => GetCachedFont("Segoe UI", size, FontStyle.Regular);
        public static Font FontMedium(float size = 9.5f) => GetCachedFont("Segoe UI Semibold", size, FontStyle.Regular);
        public static Font FontBold(float size = 10f) => GetCachedFont("Segoe UI", size, FontStyle.Bold);
        public static Font FontMono(float size = 9f) => GetCachedFont("Consolas", size, FontStyle.Regular);

        public static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
        {
            var path = new GraphicsPath();
            int w = Math.Max(1, bounds.Width);
            int h = Math.Max(1, bounds.Height);
            if (radius <= 0 || w < 2 || h < 2)
            {
                path.AddRectangle(new Rectangle(bounds.X, bounds.Y, w, h));
                return path;
            }

            int d = Math.Min(radius * 2, Math.Min(w, h));
            if (d < 2)
            {
                path.AddRectangle(new Rectangle(bounds.X, bounds.Y, w, h));
                return path;
            }

            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.X + w - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.X + w - d, bounds.Y + h - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class ModernButton : Control
    {
        private bool _hovered;
        private bool _pressed;

        public Color NormalColor { get; set; } = Theme.BgCard;
        public Color HoverColor { get; set; } = Theme.BgHover;
        public Color BorderColor { get; set; } = Theme.Border;
        public int CornerRadius { get; set; } = 6;
        public bool DrawBorder { get; set; } = true;

        public ModernButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
            SetStyle(ControlStyles.StandardDoubleClick, false);
            ForeColor = Theme.TextPrimary;
            Font = Theme.FontMedium(9f);
            Cursor = Cursors.Hand;
            Size = new Size(100, 32);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hovered = false;
            _pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _pressed = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 1 || Height <= 1) return;

            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = !Enabled ? Color.FromArgb(30, 36, 48) : (_pressed ? HoverColor : (_hovered ? HoverColor : NormalColor));
            Color fg = !Enabled ? Theme.TextMuted : ForeColor;

            if (CornerRadius <= 0)
            {
                using (var brush = new SolidBrush(fill))
                {
                    g.FillRectangle(brush, 0, 0, Width, Height);
                }
                if (DrawBorder)
                {
                    using (var pen = new Pen(BorderColor, 1f))
                        g.DrawRectangle(pen, rect);
                }
            }
            else
            {
                using (var path = Theme.CreateRoundedRect(rect, CornerRadius))
                using (var brush = new SolidBrush(fill))
                {
                    g.FillPath(brush, path);
                    if (DrawBorder)
                    {
                        using (var pen = new Pen(BorderColor, 1f))
                            g.DrawPath(pen, path);
                    }
                }
            }

            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class DarkContextMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkContextMenuRenderer() : base(new DarkColorTable()) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.TextPrimary : Theme.TextMuted;
            base.OnRenderItemText(e);
        }
    }

    internal sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.BgSurface;
        public override Color MenuBorder => Theme.Border;
        public override Color MenuItemBorder => Theme.Primary;
        public override Color MenuItemSelected => Theme.BgHover;
        public override Color ImageMarginGradientBegin => Theme.BgSurface;
        public override Color ImageMarginGradientMiddle => Theme.BgSurface;
        public override Color ImageMarginGradientEnd => Theme.BgSurface;
        public override Color SeparatorDark => Theme.Border;
        public override Color SeparatorLight => Theme.Border;
    }
}
