using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskDecor
{
    // One Windows 11-like look for every popup menu: light colours, taller rows,
    // rounded highlights and, on Windows 11, rounded window corners from DWM.
    // ContextMenuStrip stays in use because it never activates its owner; native
    // popup menus would need the desktop surface to become the foreground window.
    internal static class MenuStyle
    {
        internal static readonly Color Background = Color.FromArgb(249, 249, 249);
        internal static readonly Color Border = Color.FromArgb(214, 214, 214);
        internal static readonly Color Highlight = Color.FromArgb(234, 234, 234);
        internal static readonly Color Text = Color.FromArgb(26, 26, 26);
        internal static readonly Color DisabledText = Color.FromArgb(160, 160, 160);
        internal static readonly Color Separator = Color.FromArgb(224, 224, 224);
        internal static readonly Color Danger = Color.FromArgb(196, 43, 28);
        internal static readonly bool RoundedCorners =
            Environment.OSVersion.Version.Major > 10 ||
            (Environment.OSVersion.Version.Major == 10 && Environment.OSVersion.Version.Build >= 22000);

        private static ToolStripRenderer _renderer;
        private static Font _font;
        private static float _scale;

        public static ToolStripRenderer Renderer
        {
            get { return _renderer ?? (_renderer = new Win11MenuRenderer()); }
        }

        private static Font MenuFont
        {
            get { return _font ?? (_font = new Font("Microsoft YaHei UI", 9F)); }
        }

        internal static int Scale(int value)
        {
            if (_scale <= 0)
            {
                try { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) _scale = g.DpiX / 96F; }
                catch { _scale = 1F; }
            }
            return Math.Max(1, (int)Math.Round(value * _scale));
        }

        public static void Apply(ToolStripDropDown menu)
        {
            if (menu == null) return;
            menu.Renderer = Renderer;
            menu.Font = MenuFont;
            menu.Padding = new Padding(Scale(4), Scale(4), Scale(4), Scale(4));
            menu.HandleCreated -= RoundCorners;
            menu.HandleCreated += RoundCorners;
            menu.Opening -= StyleOnOpening;
            menu.Opening += StyleOnOpening;
            StyleItems(menu.Items);
        }

        public static void MarkDanger(ToolStripItem item)
        {
            if (item != null) item.ForeColor = Danger;
        }

        private static void StyleOnOpening(object sender, CancelEventArgs e)
        {
            var menu = sender as ToolStripDropDown;
            if (menu != null) StyleItems(menu.Items);
        }

        private static void StyleItems(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                var menuItem = item as ToolStripMenuItem;
                if (menuItem == null) continue;
                menuItem.Padding = new Padding(Scale(2), Scale(4), Scale(2), Scale(4));
                if (menuItem.HasDropDownItems) Apply(menuItem.DropDown);
            }
        }

        private static void RoundCorners(object sender, EventArgs e)
        {
            if (!RoundedCorners) return;
            try
            {
                int preference = 3; // DWMWCP_ROUNDSMALL, the radius Windows uses for menus.
                DwmSetWindowAttribute(((Control)sender).Handle, 33, ref preference, sizeof(int));
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private sealed class Win11MenuRenderer : ToolStripProfessionalRenderer
        {
            public Win11MenuRenderer() { RoundedEdges = false; }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                using (var brush = new SolidBrush(Background)) e.Graphics.FillRectangle(brush, e.AffectedBounds);
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                // DWM draws the border of rounded windows; a square one would show at the corners.
                if (RoundedCorners) return;
                Rectangle bounds = new Rectangle(Point.Empty, e.ToolStrip.Size);
                bounds.Width--; bounds.Height--;
                using (var pen = new Pen(Border)) e.Graphics.DrawRectangle(pen, bounds);
            }

            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected || !e.Item.Enabled) return;
                Rectangle bounds = new Rectangle(Point.Empty, e.Item.Size);
                bounds.Inflate(-Scale(2), 0);
                bounds.Width--; bounds.Height--;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath path = Rounded(bounds, Scale(4)))
                using (var brush = new SolidBrush(Highlight))
                    e.Graphics.FillPath(brush, path);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = !e.Item.Enabled ? DisabledText :
                    e.Item.ForeColor.ToArgb() == Danger.ToArgb() ? Danger : Text;
                base.OnRenderItemText(e);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                int y = e.Item.Height / 2;
                using (var pen = new Pen(Separator))
                    e.Graphics.DrawLine(pen, Scale(8), y, e.Item.Width - Scale(8), y);
            }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                Rectangle r = e.ImageRectangle;
                if (r.Width <= 0 || r.Height <= 0) return;
                int size = Math.Min(r.Width, r.Height);
                float x = r.Left + (r.Width - size) / 2F, y = r.Top + (r.Height - size) / 2F;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(e.Item.Enabled ? Text : DisabledText, Math.Max(1.4F, size / 10F)))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    e.Graphics.DrawLines(pen, new[]
                    {
                        new PointF(x + size * 0.22F, y + size * 0.52F),
                        new PointF(x + size * 0.42F, y + size * 0.70F),
                        new PointF(x + size * 0.78F, y + size * 0.32F)
                    });
                }
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                Rectangle r = e.ArrowRectangle;
                float cx = r.Left + r.Width / 2F, cy = r.Top + r.Height / 2F, s = Scale(3);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(e.Item.Enabled ? Color.FromArgb(96, 96, 96) : DisabledText, Math.Max(1.2F, Scale(1))))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    e.Graphics.DrawLines(pen, new[]
                    {
                        new PointF(cx - s / 2, cy - s), new PointF(cx + s / 2, cy), new PointF(cx - s / 2, cy + s)
                    });
                }
            }

            private static GraphicsPath Rounded(Rectangle r, int radius)
            {
                int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
                var path = new GraphicsPath();
                if (d <= 0) { path.AddRectangle(r); return path; }
                path.AddArc(r.Left, r.Top, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                return path;
            }
        }
    }
}
