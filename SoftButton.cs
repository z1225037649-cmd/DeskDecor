using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DeskDecor
{
    // Rounded flat button. With AutoSize it measures its text plus Padding and
    // keeps a minimum height of 30 px at 96 DPI. The minimum height and the
    // corner radius follow the font's pixel size, so they scale with DPI the
    // same way the text does.
    internal sealed class SoftButton : Button
    {
        private const float MinimumHeightAt96 = 30F;
        private const float RadiusAt96 = 5F;
        private static readonly Color DisabledText = Color.FromArgb(160, 168, 178);
        private static float _screenDpi;
        private bool _hovered, _pressed, _primary, _quiet;

        public SoftButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            UseVisualStyleBackColor = false;
            Padding = new Padding(12, 0, 12, 0);
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
        }

        // Dark filled button for the main action of a window.
        public bool Primary
        {
            get { return _primary; }
            set
            {
                if (_primary == value) return;
                _primary = value;
                Invalidate();
            }
        }

        // No border or fill until hovered; the text is drawn in ForeColor.
        public bool Quiet
        {
            get { return _quiet; }
            set
            {
                if (_quiet == value) return;
                _quiet = value;
                Invalidate();
            }
        }

        // 1.0 for a 9 pt font at 96 DPI. A form that scales its font with DPI
        // therefore scales every size derived from this value too.
        internal static float FontScale(Font font)
        {
            if (font == null) return 1F;
            if (_screenDpi <= 0)
            {
                try { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) _screenDpi = g.DpiY; }
                catch (Exception) { _screenDpi = 96F; }
                if (_screenDpi <= 0) _screenDpi = 96F;
            }
            return Math.Max(0.5F, font.SizeInPoints * _screenDpi / 72F / 12F);
        }

        internal static GraphicsPath RoundedPath(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2F, Math.Min(r.Width, r.Height));
            if (d <= 1F)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            float scale = FontScale(Font);
            Size text = TextRenderer.MeasureText(string.IsNullOrEmpty(Text) ? " " : Text, Font,
                new Size(int.MaxValue, int.MaxValue), TextFlags);
            int width = text.Width + Padding.Horizontal + 2;
            int height = Math.Max(text.Height + Padding.Vertical + (int)Math.Round(10 * scale),
                (int)Math.Round(MinimumHeightAt96 * scale));
            if (MinimumSize.Width > 0) width = Math.Max(width, MinimumSize.Width);
            if (MinimumSize.Height > 0) height = Math.Max(height, MinimumSize.Height);
            if (MaximumSize.Width > 0) width = Math.Min(width, MaximumSize.Width);
            if (MaximumSize.Height > 0) height = Math.Min(height, MaximumSize.Height);
            return new Size(width, height);
        }

        private TextFormatFlags TextFlags
        {
            get
            {
                TextFormatFlags flags = TextFormatFlags.SingleLine;
                if (!UseMnemonic) flags |= TextFormatFlags.NoPrefix;
                else if (!ShowKeyboardCues) flags |= TextFormatFlags.HidePrefix;
                return flags;
            }
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _pressed = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnEnabledChanged(EventArgs e)
        {
            _hovered = _pressed = false;
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color outside = Parent == null ? BackColor : Parent.BackColor;
            g.Clear(outside);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = FontScale(Font);
            Color fill, border, text;
            if (_quiet)
            {
                fill = !Enabled ? Color.Empty : Mix(ForeColor, outside, _pressed ? 0.16F : _hovered ? 0.08F : 0F);
                border = Color.Empty;
                text = Enabled ? ForeColor : DisabledText;
            }
            else if (_primary)
            {
                fill = !Enabled ? Color.FromArgb(184, 192, 201) :
                    Color.FromArgb(_pressed ? 17 : _hovered ? 49 : 33, 48, 61);
                border = fill;
                text = Color.White;
            }
            else
            {
                fill = !Enabled ? Color.FromArgb(243, 245, 247) : _pressed ? Color.FromArgb(229, 234, 239) :
                    _hovered ? Color.FromArgb(241, 244, 247) : Color.White;
                border = Enabled ? Color.FromArgb(214, 220, 227) : Color.FromArgb(229, 233, 237);
                text = Enabled ? Color.FromArgb(48, 57, 68) : DisabledText;
            }
            if (!fill.IsEmpty && fill.ToArgb() != outside.ToArgb() || !border.IsEmpty)
            {
                using (GraphicsPath path = RoundedPath(new RectangleF(0.5F, 0.5F, Width - 1F, Height - 1F),
                    Math.Max(2F, RadiusAt96 * scale)))
                {
                    if (!fill.IsEmpty)
                        using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                    if (!border.IsEmpty)
                        using (var pen = new Pen(border)) g.DrawPath(pen, path);
                }
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, text,
                TextFlags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues)
            {
                int inset = Math.Max(2, (int)Math.Round(4 * scale));
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -inset, -inset));
            }
        }

        private static Color Mix(Color top, Color bottom, float amount)
        {
            if (amount <= 0F) return Color.Empty;
            return Color.FromArgb(
                (int)Math.Round(bottom.R + (top.R - bottom.R) * amount),
                (int)Math.Round(bottom.G + (top.G - bottom.G) * amount),
                (int)Math.Round(bottom.B + (top.B - bottom.B) * amount));
        }
    }
}
