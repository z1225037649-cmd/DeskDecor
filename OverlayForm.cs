using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace DeskDecor
{
    internal sealed class OverlayForm : Form
    {
        private int Scale(int value) { return MonitorDpi.Scale(value, ActiveGroup.Dpi); }
        private TileMetrics Metrics { get { return TileMetrics.For(ActiveGroup.Dpi, Settings); } }
        private int TileWidth { get { return Metrics.TileWidth; } }
        private int TileHeight { get { return Metrics.TileHeight; } }
        private int ColumnPitch { get { return Metrics.ColumnPitch; } }
        private int RowPitch { get { return Metrics.RowPitch; } }
        private int GroupPadding { get { return Scale(18); } }
        private int ResizeHandleSize { get { return Scale(22); } }
        private int GroupHeaderHeight { get { return Scale(34); } }
        private int CollapsedHeight { get { return Scale(42); } }
        private readonly LayeredSurface _surface = new LayeredSurface();
        private readonly ShellIconCache _icons = new ShellIconCache();
        private readonly Font _labelFont = new Font("Microsoft YaHei UI", 12F, FontStyle.Regular, GraphicsUnit.Pixel);
        private readonly ToolTip _tooltip = new ToolTip { InitialDelay = 650, ReshowDelay = 250, AutoPopDelay = 6000, ShowAlways = true };
        // Hover state belongs to the group under the pointer. It never changes the
        // active group; only a click, a drop or the settings window does that.
        private DesktopItem _hoveredItem;
        private string _hoverGroupId;
        private bool _resizeHovered;
        private bool _collapseHovered;
        private bool _titleHovered;
        private InlineTitleEditor _editor;
        private string _editingGroupId;
        private DesktopItem _editingItem;
        private bool _collapsePressed;
        private string _dropGroupId;
        private bool _suppressContextMenu;
        private readonly ContextMenuStrip _itemMenu = new ContextMenuStrip();
        private readonly ContextMenuStrip _headerMenu = new ContextMenuStrip();
        private ToolStripMenuItem _moveMenu;
        private ToolStripMenuItem _lockMenu;
        private ToolStripMenuItem _deleteGroupMenu;
        private DesktopItem _contextItem;
        // A press on an entry while the layout is locked: no reordering, only a click.
        private DesktopItem _pressedItem;
        private string _noticeGroupId;
        private string _noticeText;
        private readonly Timer _noticeTimer = new Timer { Interval = 1800 };
        private readonly Dictionary<LabelGeometryKey, LabelGeometry> _labelGeometry =
            new Dictionary<LabelGeometryKey, LabelGeometry>();
        private readonly Queue<LabelGeometryKey> _labelGeometryOrder = new Queue<LabelGeometryKey>();
        private int _redrawDepth;
        private bool _redrawPending;
        private bool _movingGroup;
        private bool _resizingGroup;
        private readonly ItemReorderGesture _reorder = new ItemReorderGesture();
        private readonly Timer _dragCancelTimer = new Timer { Interval = 40 };
        private Point _dragStart;
        private GroupLayout _groupStart;
        private readonly List<Point> _itemStart = new List<Point>();
        private Rectangle _lastDesktopBounds;
        private string _selectedGroupId;
        private GroupLayout _renderingGroup;

        public AppSettings Settings { get; private set; }
        public bool LayoutWasRecovered { get; private set; }
        private GroupLayout ActiveGroup
        {
            get
            {
                if (_renderingGroup != null) return _renderingGroup;
                GroupLayout selected = FindGroup(_selectedGroupId);
                return selected ?? Settings.Group;
            }
        }
        public event EventHandler<DesktopItem> ItemActivated;
        public event EventHandler ItemMoved;
        public event EventHandler ItemsChanged;
        public event EventHandler ActiveGroupChanged;
        public event EventHandler GroupTitleChanged;
        // Raised after the desktop menu changes a preference such as the layout lock.
        public event EventHandler OptionsChanged;

        public OverlayForm(AppSettings settings)
        {
            Settings = settings;
            Settings.Normalize();
            _selectedGroupId = Settings.ActiveGroupId;
            Text = "DeskDecor.DesktopSurface";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = false;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Bounds = SystemInformation.VirtualScreen;
            _lastDesktopBounds = Bounds;
            AllowDrop = true;
            if (!Settings.DesktopInitialized && Settings.Items.Count == 0) AddDefaultDesktopItems();
            Settings.DesktopInitialized = true;
            foreach (GroupLayout group in Settings.Groups) EnsureGroupBounds(group);
            LayoutWasRecovered = RestoreLayoutToVisibleMonitor();
            foreach (GroupLayout group in Settings.Groups) LayoutItemsInGroup(group);
            BuildMenus();
            _noticeTimer.Tick += delegate
            {
                _noticeTimer.Stop();
                _noticeGroupId = null;
                _noticeText = null;
                Redraw();
            };
            _dragCancelTimer.Tick += delegate
            {
                // The desktop surface does not take keyboard focus. Check Escape
                // only during this captured gesture, without a global hotkey.
                if (_reorder.Source != null && (Native.GetAsyncKeyState(0x1B) & 0x8000) != 0)
                    CancelItemDrag();
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        private void BuildMenus()
        {
            _itemMenu.Items.Add("打开", null, delegate
            {
                DesktopItem target = _contextItem;
                if (target != null && Settings.Items.Contains(target) && ItemActivated != null) ItemActivated(this, target);
            });
            _itemMenu.Items.Add("打开所在文件夹", null, delegate { EntryActions.ShowInFolder(_contextItem); });
            _itemMenu.Items.Add("重命名…", null, delegate { RenameItem(_contextItem); });
            _moveMenu = new ToolStripMenuItem("移动到分组");
            _itemMenu.Items.Add(_moveMenu);
            _itemMenu.Items.Add(new ToolStripSeparator());
            ToolStripItem remove = _itemMenu.Items.Add("移除入口（保留原文件）", null, delegate
            {
                DesktopItem target = _contextItem;
                _contextItem = null;
                if (DesktopEntries.Remove(Settings, target)) NotifyItemsChanged();
            });
            MenuStyle.MarkDanger(remove);
            _itemMenu.Closed += delegate { _tooltip.Active = true; };

            _headerMenu.Items.Add("重命名分组", null, delegate { RenameGroup(); });
            _headerMenu.Items.Add("新建分组", null, delegate { AddGroupFromDesktop(); });
            _headerMenu.Items.Add("自动排列", null, delegate { ArrangeItems(); });
            _lockMenu = new ToolStripMenuItem("锁定分组位置");
            _lockMenu.Click += delegate { SetLayoutLocked(!Settings.LayoutLocked); };
            _headerMenu.Items.Add(_lockMenu);
            _headerMenu.Items.Add(new ToolStripSeparator());
            _deleteGroupMenu = new ToolStripMenuItem("删除分组（入口移到其他分组）");
            _deleteGroupMenu.Click += delegate { RemoveActiveGroup(); };
            MenuStyle.MarkDanger(_deleteGroupMenu);
            _headerMenu.Items.Add(_deleteGroupMenu);
            _headerMenu.Closed += delegate { _tooltip.Active = true; };
            MenuStyle.Apply(_itemMenu);
            MenuStyle.Apply(_headerMenu);
        }

        private void ShowItemMenu(DesktopItem item, Point location)
        {
            _contextItem = item;
            var stale = new List<ToolStripItem>();
            foreach (ToolStripItem old in _moveMenu.DropDownItems) stale.Add(old);
            _moveMenu.DropDownItems.Clear();
            foreach (ToolStripItem old in stale) old.Dispose();
            foreach (GroupLayout group in Settings.Groups)
            {
                if (string.Equals(group.Id, item.GroupId, StringComparison.OrdinalIgnoreCase)) continue;
                GroupLayout destination = group;
                _moveMenu.DropDownItems.Add(destination.DisplayTitle, null, delegate { MoveItemToGroup(item, destination.Id); });
            }
            _moveMenu.Visible = _moveMenu.DropDownItems.Count > 0;
            _tooltip.Active = false;
            _itemMenu.Show(this, location);
        }

        private void ShowGroupMenu(Point location)
        {
            _lockMenu.Checked = Settings.LayoutLocked;
            _deleteGroupMenu.Enabled = Settings.Groups.Count > 1;
            _tooltip.Active = false;
            _headerMenu.Show(this, location);
        }

        private void AddDefaultDesktopItems()
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string publicDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            AddItemsFrom(desktop);
            if (!string.Equals(desktop, publicDesktop, StringComparison.OrdinalIgnoreCase)) AddItemsFrom(publicDesktop);
        }

        private void AddItemsFrom(string directory)
        {
            try
            {
                foreach (string path in Directory.GetFileSystemEntries(directory))
                {
                    if (IsDesktopMetadata(path)) continue;
                    if (Settings.Items.Exists(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
                    int n = Settings.Items.Count;
                    Settings.Items.Add(new DesktopItem(path, 24 + (n / 10) * 66, 24 + (n % 10) * 74)
                        { GroupId = Settings.Group.Id });
                }
            }
            catch { }
        }

        private GroupLayout FindGroup(string id)
        {
            if (Settings.Groups != null && id != null)
                foreach (GroupLayout group in Settings.Groups)
                    if (group != null && string.Equals(group.Id, id, StringComparison.OrdinalIgnoreCase))
                        return group;
            return null;
        }

        // Evaluates the geometry helpers for one group, restoring the previous
        // group afterwards so the scopes can nest.
        private GroupScope ForGroup(GroupLayout group) { return new GroupScope(this, group); }

        private struct GroupScope : IDisposable
        {
            private readonly OverlayForm _owner;
            private readonly GroupLayout _previous;
            public GroupScope(OverlayForm owner, GroupLayout group)
            {
                _owner = owner;
                _previous = owner._renderingGroup;
                owner._renderingGroup = group;
            }
            public void Dispose() { _owner._renderingGroup = _previous; }
        }

        private bool IsGroup(GroupLayout group, string id)
        {
            return group != null && id != null && string.Equals(group.Id, id, StringComparison.OrdinalIgnoreCase);
        }

        private void EnsureGroupBounds()
        {
            EnsureGroupBounds(ActiveGroup);
        }

        private void EnsureGroupBounds(GroupLayout group)
        {
            if (group.Width > 0 && group.Height > 0) return;
            using (ForGroup(group))
            {
                List<DesktopItem> items = DisplayItems();
                int left = int.MaxValue, top = int.MaxValue, right = 0, bottom = 0;
                foreach (DesktopItem item in items)
                {
                    left = Math.Min(left, item.X);
                    top = Math.Min(top, item.Y);
                    right = Math.Max(right, item.X + TileWidth);
                    bottom = Math.Max(bottom, item.Y + TileHeight);
                }
                if (left == int.MaxValue)
                {
                    group.X = 20; group.Y = 20;
                    group.Width = 300; group.Height = 180;
                    return;
                }
                group.X = Math.Max(8, left - 12);
                group.Y = Math.Max(8, top - GroupHeaderHeight - 8);
                group.Width = right - group.X + 12;
                group.Height = bottom - group.Y + 12;
            }
        }

        public void InvalidateSurface() { Redraw(); }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_LAYERED | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            DesktopFeatures.AttachOverlayToDesktop(Handle, Bounds);
            Redraw();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            DesktopFeatures.AttachOverlayToDesktop(Handle, Bounds);
            Redraw();
        }

        public void EnsureDesktopAttached()
        {
            if (IsHandleCreated && Visible)
                DesktopFeatures.AttachOverlayToDesktop(Handle, SystemInformation.VirtualScreen);
        }

        public void RefreshDesktopLayout()
        {
            if (IsDisposed || !IsHandleCreated) return;
            Rectangle desktop = SystemInformation.VirtualScreen;
            bool desktopChanged = desktop != _lastDesktopBounds;
            if (desktopChanged)
            {
                _lastDesktopBounds = desktop;
                Bounds = desktop;
            }
            // Explorer can recreate its desktop owner without changing monitor
            // geometry. Attachment is idempotent and repairs that lost owner.
            EnsureDesktopAttached();
            bool iconsChanged = _icons.RefreshChanged();
            bool recovered = RestoreLayoutToVisibleMonitor();
            if (recovered)
            {
                foreach (GroupLayout group in Settings.Groups) LayoutItemsInGroup(group);
                if (ItemMoved != null) ItemMoved(this, EventArgs.Empty);
            }
            if (desktopChanged || recovered || iconsChanged)
            {
                Redraw();
            }
        }

        private bool RestoreLayoutToVisibleMonitor()
        {
            Rectangle virtualScreen = SystemInformation.VirtualScreen;
            var areas = new List<Rectangle>();
            foreach (Screen screen in Screen.AllScreens)
            {
                Rectangle area = screen.WorkingArea;
                area.Offset(-virtualScreen.Left, -virtualScreen.Top);
                areas.Add(area);
            }
            bool recovered = false;
            foreach (GroupLayout group in Settings.Groups)
            {
                var groupItems = Settings.Items.FindAll(item => !IsDesktopMetadata(item.Path) &&
                    string.Equals(item.GroupId, group.Id, StringComparison.OrdinalIgnoreCase));
                int dpi = MonitorDpi.AtPoint(new Point(virtualScreen.Left + group.X + Math.Max(1, group.Width) / 2,
                    virtualScreen.Top + group.Y + MonitorDpi.Scale(34, group.Dpi) / 2));
                if (MonitorDpi.UpdateGroupDpi(group, groupItems, dpi, MonitorDpi.Scale(150, dpi), MonitorDpi.Scale(100, dpi)))
                    recovered = true;
                if (DesktopLayoutRecovery.Restore(group, groupItems, areas, Settings.IconSize, Settings.LabelMode)) recovered = true;
            }
            if (recovered) LayoutWasRecovered = true;
            return recovered;
        }

        public void SetActiveGroup(string id)
        {
            if (!Settings.Groups.Exists(group => string.Equals(group.Id, id, StringComparison.OrdinalIgnoreCase))) return;
            if (string.Equals(_selectedGroupId, id, StringComparison.OrdinalIgnoreCase))
            {
                Settings.ActiveGroupId = id;
                return;
            }
            _selectedGroupId = id;
            Settings.ActiveGroupId = id;
            Redraw();
            if (ActiveGroupChanged != null) ActiveGroupChanged(this, EventArgs.Empty);
        }

        public void AddGroup(string title)
        {
            GroupLayout anchor = ActiveGroup;
            Rectangle virtualScreen = SystemInformation.VirtualScreen;
            int dpi = MonitorDpi.AtPoint(new Point(virtualScreen.Left + anchor.X + Math.Max(1, anchor.Width) / 2,
                virtualScreen.Top + anchor.Y + MonitorDpi.Scale(17, anchor.Dpi)));
            var size = new Size(MonitorDpi.Scale(300, dpi), MonitorDpi.Scale(180, dpi));
            Point location = FindFreeSpot(size, new Point(anchor.X + anchor.Width + MonitorDpi.Scale(16, dpi), anchor.Y));
            var group = new GroupLayout
            {
                Title = title,
                X = location.X,
                Y = location.Y,
                Width = size.Width,
                Height = size.Height,
                Dpi = dpi
            };
            Settings.Groups.Add(group);
            SetActiveGroup(group.Id);
        }

        private void AddGroupFromDesktop()
        {
            // SetActiveGroup inside AddGroup raises ActiveGroupChanged, which saves.
            AddGroup("新分组 " + (Settings.Groups.Count + 1));
            RenameGroup();
        }

        // The free position on any monitor that is closest to the preferred point.
        private Point FindFreeSpot(Size size, Point preferred)
        {
            Rectangle virtualScreen = SystemInformation.VirtualScreen;
            int gap = Math.Max(8, size.Width / 20);
            var occupied = new List<Rectangle>();
            foreach (GroupLayout group in Settings.Groups)
                using (ForGroup(group))
                {
                    Rectangle bounds = GroupBounds();
                    bounds.Inflate(gap, gap);
                    occupied.Add(bounds);
                }
            bool found = false;
            Point best = preferred;
            long bestDistance = long.MaxValue;
            int step = Math.Max(8, size.Width / 12);
            foreach (Screen screen in Screen.AllScreens)
            {
                Rectangle area = screen.WorkingArea;
                area.Offset(-virtualScreen.Left, -virtualScreen.Top);
                for (int y = area.Top + gap; y + size.Height <= area.Bottom - gap; y += step)
                    for (int x = area.Left + gap; x + size.Width <= area.Right - gap; x += step)
                    {
                        var candidate = new Rectangle(x, y, size.Width, size.Height);
                        bool free = true;
                        foreach (Rectangle other in occupied)
                            if (other.IntersectsWith(candidate)) { free = false; break; }
                        if (!free) continue;
                        long dx = x - preferred.X, dy = y - preferred.Y;
                        long distance = dx * dx + dy * dy;
                        if (distance >= bestDistance) continue;
                        bestDistance = distance;
                        best = candidate.Location;
                        found = true;
                    }
            }
            if (found) return best;
            int n = Settings.Groups.Count;
            return new Point(28 + (n % 5) * 320, 28 + (n / 5) * 240);
        }

        public bool RemoveActiveGroup()
        {
            if (Settings.Groups.Count <= 1) return false;
            GroupLayout removed = ActiveGroup;
            GroupLayout fallback = Settings.Groups.Find(group => group != removed);
            foreach (DesktopItem item in Settings.Items)
                if (string.Equals(item.GroupId, removed.Id, StringComparison.OrdinalIgnoreCase))
                    item.GroupId = fallback.Id;
            Settings.Groups.Remove(removed);
            Settings.Group = Settings.Groups[0];
            _selectedGroupId = fallback.Id;
            Settings.ActiveGroupId = fallback.Id;
            if (_hoverGroupId != null && IsGroup(removed, _hoverGroupId)) _hoverGroupId = null;
            LayoutItemsInGroup(fallback);
            Redraw();
            if (ItemMoved != null) ItemMoved(this, EventArgs.Empty);
            if (ItemsChanged != null) ItemsChanged(this, EventArgs.Empty);
            return true;
        }

        // Topmost group first, matching the paint order.
        private GroupLayout GroupAt(Point point)
        {
            for (int i = Settings.Groups.Count - 1; i >= 0; i--)
            {
                GroupLayout group = Settings.Groups[i];
                using (ForGroup(group))
                    if (GroupBounds().Contains(point)) return group;
            }
            return null;
        }

        // Mouse input passes through to the desktop except over groups and entries.
        private bool HitsSurface(Point point)
        {
            foreach (GroupLayout group in Settings.Groups)
                using (ForGroup(group))
                {
                    if (GroupBounds().Contains(point)) return true;
                    if (group.Collapsed) continue;
                    foreach (DesktopItem item in Settings.Items)
                        if (string.Equals(item.GroupId, group.Id, StringComparison.OrdinalIgnoreCase) &&
                            !IsDesktopMetadata(item.Path) && TileBounds(item).Contains(point)) return true;
                }
            return false;
        }

        private bool ActivateGroupAt(Point point)
        {
            GroupLayout group = GroupAt(point);
            if (group == null || IsGroup(group, _selectedGroupId)) return false;
            SetActiveGroup(group.Id);
            return true;
        }

        public void MoveItemToGroup(DesktopItem item, string groupId)
        {
            if (item == null || !Settings.Groups.Exists(group => string.Equals(group.Id, groupId, StringComparison.OrdinalIgnoreCase))) return;
            if (string.Equals(item.GroupId, groupId, StringComparison.OrdinalIgnoreCase)) return;
            item.GroupId = groupId;
            RefreshItemsLayout();
            if (ItemMoved != null) ItemMoved(this, EventArgs.Empty);
            if (ItemsChanged != null) ItemsChanged(this, EventArgs.Empty);
        }

        public void SetLayoutLocked(bool locked)
        {
            if (Settings.LayoutLocked == locked) return;
            Settings.LayoutLocked = locked;
            RefreshOptions();
            if (OptionsChanged != null) OptionsChanged(this, EventArgs.Empty);
        }

        public void RefreshOptions()
        {
            using (BatchRedraw())
            {
                CancelItemDrag();
                FinishGroupGesture();
                _collapsePressed = false;
                _pressedItem = null;
                Capture = false;
                Cursor = Cursors.Default;
                _resizeHovered = false;
                Redraw();
            }
        }

        public void ShowDesktopSurface()
        {
            if (!Visible) Show();
            EnsureDesktopAttached();
            Redraw();
        }

        private void Redraw()
        {
            if (_redrawDepth != 0) { _redrawPending = true; return; }
            if (!IsHandleCreated || IsDisposed) return;
            Bitmap bitmap = _surface.Begin(Width, Height);
            if (bitmap == null) return;
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Transparent);
                PaintSurface(g);
            }
            // This is a top-level popup, so the bitmap uses screen coordinates.
            Rectangle desktop = SystemInformation.VirtualScreen;
            Point screenOrigin = desktop.Location;
            bool pushed = _surface.Push(Handle, screenOrigin.X, screenOrigin.Y);
            if (!pushed)
            {
                try
                {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DeskDecor.debug.log"),
                        DateTime.Now.ToString("s") + " UpdateLayeredWindow failed: " + _surface.LastError +
                        " hwnd=" + Handle + " origin=" + screenOrigin + Environment.NewLine);
                }
                catch { }
            }
        }

        internal void PaintSurface(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            // Changing this option releases the cached icons so they reload below.
            _icons.HideShortcutArrows = Settings.HideShortcutArrows;
            RectangleF visible = g.VisibleClipBounds;
            GroupLayout previous = _renderingGroup;
            try
            {
                foreach (GroupLayout group in Settings.Groups)
                {
                    _renderingGroup = group;
                    List<DesktopItem> items = DisplayItems();
                    DrawGroupFrame(g);
                    DrawGroupHeader(g, items.Count);
                    if (group.Collapsed) continue;
                    if (items.Count == 0) DrawEmptyHint(g);
                    foreach (DesktopItem item in items)
                    {
                        // Include a conservative margin for the label outline,
                        // shadow and hover border at the edge of the surface.
                        Rectangle bounds = TileBounds(item);
                        bounds.Inflate(Scale(4), Scale(4));
                        if (visible.IntersectsWith(bounds)) DrawItem(g, item);
                    }
                    if (_reorder.Dragging && _reorder.Source != null && IsGroup(group, _selectedGroupId))
                    {
                        DrawDropIndicator(g, items);
                        DesktopItem source = _reorder.Source;
                        Rectangle ghost = new Rectangle(_reorder.Pointer.X - (_reorder.PressPoint.X - source.X),
                            _reorder.Pointer.Y - (_reorder.PressPoint.Y - source.Y), TileWidth, TileHeight);
                        DrawItem(g, source, ghost, 195, false);
                    }
                }
            }
            finally { _renderingGroup = previous; }
        }

        // Mouse gestures can change hover, geometry and ordering together. Draw
        // their final state once, synchronously before the event returns.
        private RedrawScope BatchRedraw() { return new RedrawScope(this); }

        private struct RedrawScope : IDisposable
        {
            private readonly OverlayForm _owner;
            public RedrawScope(OverlayForm owner)
            { _owner = owner; owner._redrawDepth++; }
            public void Dispose()
            {
                if (--_owner._redrawDepth == 0 && _owner._redrawPending)
                {
                    _owner._redrawPending = false;
                    _owner.Redraw();
                }
            }
        }

        private static bool IsDesktopMetadata(string path)
        {
            return DesktopEntries.IsMetadata(path);
        }

        private void DrawItem(Graphics g, DesktopItem item)
        {
            DrawItem(g, item, TileBounds(item), _reorder.Dragging && item == _reorder.Source ? 85 : 255,
                !_reorder.Dragging && item == _hoveredItem);
        }

        private void DrawItem(Graphics g, DesktopItem item, Rectangle tile, int opacity, bool hovered)
        {
            TileMetrics metrics = Metrics;
            int iconSize = metrics.IconPixels;
            opacity = opacity * Math.Max(25, Math.Min(100, Settings.Opacity <= 0 ? 100 : Settings.Opacity)) / 100;
            if (hovered)
            {
                using (GraphicsPath hover = RoundedRectangle(new RectangleF(tile.X, tile.Y, tile.Width, tile.Height), Scale(10)))
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(22, Color.White)))
                using (Pen line = new Pen(Color.FromArgb(40, Color.White)))
                { g.FillPath(fill, hover); g.DrawPath(line, hover); }
            }
            Rectangle iconRect = new Rectangle(tile.Left + (metrics.TileWidth - iconSize) / 2, tile.Top + metrics.IconTop, iconSize, iconSize);
            Bitmap icon = _icons.GetScaled(item.Path, iconSize);
            using (ImageAttributes attributes = new ImageAttributes())
            {
                ColorMatrix matrix = new ColorMatrix();
                matrix.Matrix33 = opacity / 255F;
                attributes.SetColorMatrix(matrix);
                g.DrawImage(icon, iconRect, 0, 0, icon.Width, icon.Height, GraphicsUnit.Pixel, attributes);
            }
            if (!metrics.ShowsLabel || item == _editingItem) return;
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = metrics.WrapsLabel ? StringFormatFlags.LineLimit : StringFormatFlags.NoWrap })
            {
                RectangleF labelBounds = new RectangleF(tile.Left + Scale(1), tile.Top + metrics.LabelTop,
                    metrics.TileWidth - Scale(2), metrics.LabelHeight);
                DrawOutlinedLabel(g, DesktopEntries.DisplayName(item), labelBounds, sf, opacity);
            }
        }

        private void DrawOutlinedLabel(Graphics g, string text, RectangleF bounds, StringFormat format, int opacity)
        {
            var key = new LabelGeometryKey(text, bounds.Size, Scale((int)_labelFont.Size), format);
            LabelGeometry geometry;
            if (!_labelGeometry.TryGetValue(key, out geometry))
            {
                // Cache at the origin so moving a group reuses its glyphs. Bound
                // native path resources even after many edits and size changes.
                geometry = new LabelGeometry(text, _labelFont, key.FontSize, bounds.Size, format);
                if (_labelGeometry.Count == 512)
                {
                    LabelGeometryKey oldest = _labelGeometryOrder.Dequeue();
                    _labelGeometry[oldest].Dispose();
                    _labelGeometry.Remove(oldest);
                }
                _labelGeometry.Add(key, geometry);
                _labelGeometryOrder.Enqueue(key);
            }
            using (var outline = new Pen(Color.FromArgb(195 * opacity / 255, 0, 0, 0), 1.5F))
            using (var shadow = new SolidBrush(Color.FromArgb(90 * opacity / 255, 0, 0, 0)))
            using (var fill = new SolidBrush(Color.FromArgb(250 * opacity / 255, Color.White)))
            {
                outline.LineJoin = LineJoin.Round;
                GraphicsState state = g.Save();
                try
                {
                    g.TranslateTransform(bounds.X, bounds.Y);
                    g.FillPath(shadow, geometry.Shadow);
                    g.DrawPath(outline, geometry.Text);
                    g.FillPath(fill, geometry.Text);
                }
                finally { g.Restore(state); }
            }
        }

        private struct LabelGeometryKey : IEquatable<LabelGeometryKey>
        {
            private readonly string _text;
            private readonly SizeF _bounds;
            public readonly int FontSize;
            private readonly StringAlignment _alignment, _lineAlignment;
            private readonly StringTrimming _trimming;
            private readonly StringFormatFlags _flags;

            public LabelGeometryKey(string text, SizeF bounds, int fontSize, StringFormat format)
            {
                _text = text; _bounds = bounds; FontSize = fontSize;
                _alignment = format.Alignment; _lineAlignment = format.LineAlignment;
                _trimming = format.Trimming; _flags = format.FormatFlags;
            }

            public bool Equals(LabelGeometryKey other)
            {
                return _text == other._text && _bounds == other._bounds && FontSize == other.FontSize &&
                    _alignment == other._alignment && _lineAlignment == other._lineAlignment &&
                    _trimming == other._trimming && _flags == other._flags;
            }

            public override bool Equals(object other)
            { return other is LabelGeometryKey && Equals((LabelGeometryKey)other); }

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = _text == null ? 0 : _text.GetHashCode();
                    hash = hash * 397 ^ _bounds.GetHashCode();
                    hash = hash * 397 ^ FontSize;
                    hash = hash * 397 ^ (int)_alignment;
                    hash = hash * 397 ^ (int)_lineAlignment;
                    hash = hash * 397 ^ (int)_trimming;
                    return hash * 397 ^ (int)_flags;
                }
            }
        }

        private sealed class LabelGeometry : IDisposable
        {
            public readonly GraphicsPath Text;
            public readonly GraphicsPath Shadow;

            public LabelGeometry(string text, Font font, int fontSize, SizeF bounds, StringFormat format)
            {
                Text = new GraphicsPath();
                try
                {
                    Text.AddString(text, font.FontFamily, (int)font.Style, fontSize,
                        new RectangleF(PointF.Empty, bounds), format);
                    Shadow = (GraphicsPath)Text.Clone();
                    using (var offset = new Matrix())
                    {
                        offset.Translate(0, 1.4F);
                        Shadow.Transform(offset);
                    }
                }
                catch { Dispose(); throw; }
            }

            public void Dispose()
            {
                Text.Dispose();
                if (Shadow != null) Shadow.Dispose();
            }
        }

        private void DrawDropIndicator(Graphics g, List<DesktopItem> items)
        {
            int slot = _reorder.DropIndex;
            int from = items.IndexOf(_reorder.Source);
            if (slot < 0 || items.Count == 0 || slot == from || slot == from + 1) return;
            Rectangle tile = TileBounds(items[Math.Min(slot, items.Count - 1)]);
            int x = slot < items.Count ? tile.Left - Scale(3) : tile.Right + Scale(3);
            using (Pen shadow = new Pen(Color.FromArgb(150, 10, 18, 28), 4F))
            using (Pen line = new Pen(Color.FromArgb(240, 235, 247, 255), 2F))
            {
                shadow.StartCap = shadow.EndCap = line.StartCap = line.EndCap = LineCap.Round;
                g.DrawLine(shadow, x, tile.Top + Scale(6), x, tile.Bottom - Scale(6));
                g.DrawLine(line, x, tile.Top + Scale(6), x, tile.Bottom - Scale(6));
            }
        }

        private void DrawGroupFrame(Graphics g)
        {
            GroupLayout group = ActiveGroup;
            bool hovered = IsGroup(group, _hoverGroupId);
            bool drop = IsGroup(group, _dropGroupId);
            bool resizing = _resizingGroup && IsGroup(group, _selectedGroupId);
            Rectangle frame = GroupBounds();
            frame.Width--; frame.Height--;
            int backdrop = Math.Max(0, Math.Min(AppSettings.MaximumBackdropOpacity, Settings.BackdropOpacity));
            // Without a backdrop, a nonzero alpha keeps transparent interior pixels
            // hit-testable while remaining visually clear.
            Color fillColor = backdrop > 0 ? Color.FromArgb(backdrop * 255 / 100, 18, 22, 28) : Color.FromArgb(1, 255, 255, 255);
            using (GraphicsPath outline = RoundedRectangle(frame, Scale(16)))
            using (SolidBrush hitSurface = new SolidBrush(fillColor))
            using (LinearGradientBrush borderBrush = new LinearGradientBrush(frame,
                Color.FromArgb(drop ? 220 : hovered ? 125 : 58, Color.White),
                Color.FromArgb(drop ? 160 : hovered ? 65 : 25, Color.White), LinearGradientMode.Vertical))
            using (Pen border = new Pen(borderBrush, Scale(1)))
            {
                g.FillPath(hitSurface, outline);
                g.DrawPath(border, outline);
            }
            if (!group.Collapsed && ((hovered && !Settings.LayoutLocked) || resizing))
            {
                using (Pen corner = new Pen(Color.FromArgb((hovered && _resizeHovered) || resizing ? 230 : 115, Color.White), 2f))
                {
                    corner.StartCap = corner.EndCap = LineCap.Round;
                    int inset = Scale(20), size = Scale(12);
                    g.DrawArc(corner, frame.Right - inset, frame.Bottom - inset, size, size, 0, 90);
                }
            }
        }

        private Rectangle CollapseButtonBounds()
        {
            return new Rectangle(ActiveGroup.X + ActiveGroup.Width - Scale(72), ActiveGroup.Y + Scale(7), Scale(60), Scale(26));
        }

        private Rectangle TitleBounds()
        {
            return new Rectangle(ActiveGroup.X + Scale(18), ActiveGroup.Y + Scale(6),
                Math.Max(1, ActiveGroup.Width - Scale(104)), Scale(26));
        }

        private Rectangle CollapseLabelBounds()
        {
            Rectangle button = CollapseButtonBounds();
            return new Rectangle(button.Left + Scale(9), button.Top, Scale(32), button.Height);
        }

        public void RenameGroup()
        {
            GroupLayout group = ActiveGroup;
            BeginInlineEdit(group, null, group.DisplayTitle, TitleBounds());
        }

        public void RenameItem(DesktopItem item)
        {
            if (item == null || !Settings.Items.Contains(item)) return;
            GroupLayout group = FindGroup(item.GroupId);
            if (group == null) return;
            Rectangle bounds;
            using (ForGroup(group)) bounds = ItemEditorBounds(item);
            BeginInlineEdit(group, item, DesktopEntries.DisplayName(item), bounds);
        }

        private Rectangle ItemEditorBounds(DesktopItem item)
        {
            TileMetrics metrics = Metrics;
            Rectangle tile = TileBounds(item);
            int width = Math.Max(metrics.TileWidth + Scale(48), Scale(150));
            int top = metrics.ShowsLabel ? tile.Top + metrics.LabelTop - Scale(3) : tile.Bottom + Scale(2);
            int left = Math.Max(0, Math.Min(Math.Max(0, Width - width), tile.Left + (tile.Width - width) / 2));
            return new Rectangle(left, top, width, Scale(26));
        }

        // Group titles and entry names are edited in a small independent window
        // over the desktop text. Empty group titles restore the default title;
        // an empty entry name keeps the current one.
        private void BeginInlineEdit(GroupLayout group, DesktopItem item, string text, Rectangle bounds)
        {
            if (_editor != null && !_editor.IsDisposed)
            {
                _editor.Activate();
                return;
            }
            CancelItemDrag();
            FinishGroupGesture();
            _collapsePressed = false;
            _pressedItem = null;
            Capture = false;
            _tooltip.Active = false;
            bounds.Location = PointToScreen(bounds.Location);
            var editor = new InlineTitleEditor(text, bounds);
            _editor = editor;
            _editingGroupId = group.Id;
            _editingItem = item;
            editor.FormClosed += delegate
            {
                _editor = null;
                _editingGroupId = null;
                _editingItem = null;
                _tooltip.Active = true;
                bool changed = false;
                if (editor.SaveChanges)
                {
                    string value = editor.Value;
                    if (item == null)
                    {
                        changed = group.Title != value;
                        if (changed) group.Title = value;
                    }
                    else if (value.Length > 0 && value != DesktopEntries.DisplayName(item) && Settings.Items.Contains(item))
                    {
                        item.Label = value;
                        changed = true;
                    }
                }
                if (!IsDisposed && !Disposing)
                {
                    EnsureDesktopAttached();
                    Redraw();
                    if (changed && ItemMoved != null) ItemMoved(this, EventArgs.Empty);
                    if (changed && item == null && GroupTitleChanged != null) GroupTitleChanged(this, EventArgs.Empty);
                    if (changed && item != null && ItemsChanged != null) ItemsChanged(this, EventArgs.Empty);
                }
            };
            Redraw();
            // A keyboard-active window owned by this surface also raises the
            // surface and its Explorer owner. Keep the tiny editor independent.
            editor.Show();
            EnsureDesktopAttached();
        }

        private void DrawGroupHeader(Graphics g, int itemCount)
        {
            GroupLayout group = ActiveGroup;
            bool hovered = IsGroup(group, _hoverGroupId);
            bool drop = IsGroup(group, _dropGroupId);
            bool notice = _noticeText != null && IsGroup(group, _noticeGroupId);
            // The count and the collapse button appear only while the group is in use.
            bool details = hovered || drop || (_collapsePressed && IsGroup(group, _selectedGroupId));
            Rectangle button = CollapseButtonBounds();
            if (details && hovered && _collapseHovered)
            {
                using (GraphicsPath path = RoundedRectangle(button, Scale(8)))
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(22, Color.White)))
                    g.FillPath(fill, path);
            }
            using (StringFormat format = new StringFormat { LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                string title = drop ? "松开添加" : notice ? _noticeText : group.DisplayTitle;
                if (details && !notice) title += " · " + itemCount;
                bool editingTitle = _editor != null && _editingItem == null && IsGroup(group, _editingGroupId);
                if (!editingTitle) DrawOutlinedLabel(g, title, TitleBounds(), format, 255);
                if (details) DrawOutlinedLabel(g, group.Collapsed ? "展开" : "收起", CollapseLabelBounds(), format, 255);
            }
            if (!details) return;
            using (Pen pen = new Pen(Color.FromArgb(225, Color.White), 1.4F))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                int x = button.Right - Scale(14), y = button.Top + Scale(13);
                int dy = group.Collapsed ? -Scale(2) : Scale(2);
                g.DrawLines(pen, new[] { new Point(x - Scale(4), y + dy), new Point(x, y - dy), new Point(x + Scale(4), y + dy) });
            }
        }

        private void DrawEmptyHint(Graphics g)
        {
            Rectangle group = GroupBounds();
            Rectangle body = Rectangle.FromLTRB(group.Left + Scale(8), group.Top + GroupHeaderHeight,
                group.Right - Scale(8), group.Bottom - Scale(8));
            if (body.Width < Scale(40) || body.Height < Scale(16)) return;
            using (StringFormat format = new StringFormat { Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap })
                DrawOutlinedLabel(g, "把文件拖到这里", body, format, 150);
        }

        private void ShowNotice(GroupLayout group, string text)
        {
            _noticeGroupId = group.Id;
            _noticeText = text;
            _noticeTimer.Stop();
            _noticeTimer.Start();
            Redraw();
        }

        private void ToggleCollapsed()
        {
            using (BatchRedraw())
            {
                CancelItemDrag();
                ActiveGroup.Collapsed = !ActiveGroup.Collapsed;
                UpdateHover(new Point(int.MinValue, int.MinValue));
                Redraw();
                if (ItemMoved != null) ItemMoved(this, EventArgs.Empty);
            }
        }

        public void RefreshItemsLayout()
        {
            using (BatchRedraw())
            {
                _icons.RetainPaths(Settings.Items.ConvertAll(item => item.Path));
                CancelItemDrag();
                foreach (GroupLayout group in Settings.Groups) LayoutItemsInGroup(group);
                Redraw();
            }
        }

        private void NotifyItemsChanged()
        {
            RefreshItemsLayout();
            if (ItemMoved != null) ItemMoved(this, EventArgs.Empty);
            if (ItemsChanged != null) ItemsChanged(this, EventArgs.Empty);
        }

        private void SetDropGroup(string id)
        {
            if (string.Equals(_dropGroupId, id, StringComparison.OrdinalIgnoreCase)) return;
            _dropGroupId = id;
            Redraw();
        }

        private void UpdateExternalDrag(DragEventArgs e)
        {
            Point p = PointToClient(new Point(e.X, e.Y));
            GroupLayout target = e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop) ? GroupAt(p) : null;
            e.Effect = target == null ? DragDropEffects.None :
                (e.AllowedEffect & DragDropEffects.Link) != 0 ? DragDropEffects.Link :
                (e.AllowedEffect & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : DragDropEffects.None;
            SetDropGroup(e.Effect == DragDropEffects.None ? null : target.Id);
        }

        protected override void OnDragEnter(DragEventArgs e)
        {
            base.OnDragEnter(e);
            _tooltip.Active = false;
            UpdateExternalDrag(e);
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e);
            UpdateExternalDrag(e);
        }

        protected override void OnDragLeave(EventArgs e)
        {
            base.OnDragLeave(e);
            _tooltip.Active = true;
            SetDropGroup(null);
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            UpdateExternalDrag(e);
            GroupLayout target = FindGroup(_dropGroupId);
            try
            {
                if (e.Effect == DragDropEffects.None || target == null) return;
                ImportInto(target, e.Data.GetData(DataFormats.FileDrop) as string[]);
            }
            finally
            {
                _tooltip.Active = true;
                SetDropGroup(null);
            }
        }

        // Dropped paths join the group under the pointer. Entries already saved in
        // another group move here; entries already in this group show a notice.
        internal EntryImportResult ImportInto(GroupLayout target, string[] paths)
        {
            EntryImportResult result = DesktopEntries.Import(Settings, paths, target.Id);
            if (!result.Changed)
            {
                ShowNotice(target, result.AlreadyInGroup > 0 ? "已在此分组中" : "无法添加这些项目");
                return result;
            }
            target.Collapsed = false;
            // Commit the selection and entries together. ItemsChanged refreshes
            // the group selector; ItemMoved saves once and retains the pre-drop backup.
            _selectedGroupId = target.Id;
            Settings.ActiveGroupId = target.Id;
            NotifyItemsChanged();
            return result;
        }

        private static GraphicsPath RoundedRectangle(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            GraphicsPath path = new GraphicsPath();
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private Rectangle TileBounds(DesktopItem item)
        {
            return new Rectangle(item.X, item.Y, TileWidth, TileHeight);
        }

        public void ArrangeItems()
        {
            EnsureGroupBounds();
            LayoutItemsInGroup();
            Redraw();
            if (ItemMoved != null) ItemMoved(this, EventArgs.Empty);
        }

        private void LayoutItemsInGroup()
        {
            LayoutItemsInGroup(ActiveGroup);
        }

        private void LayoutItemsInGroup(GroupLayout group)
        {
            using (ForGroup(group))
            {
                int columns = ColumnCount();
                int inset = Math.Max(GroupPadding, (group.Width - (columns - 1) * ColumnPitch - TileWidth) / 2);
                int n = 0;
                foreach (DesktopItem item in Settings.Items)
                {
                    if (IsDesktopMetadata(item.Path) || !string.Equals(item.GroupId, group.Id, StringComparison.OrdinalIgnoreCase)) continue;
                    item.X = group.X + inset + (n % columns) * ColumnPitch;
                    item.Y = group.Y + GroupHeaderHeight + GroupPadding + (n / columns) * RowPitch;
                    n++;
                }
                int rows = (n + columns - 1) / columns;
                group.Height = Math.Max(group.Height, GroupHeaderHeight + GroupPadding * 2 + Math.Max(0, rows - 1) * RowPitch + TileHeight);
            }
        }

        private int ColumnCount()
        {
            return Math.Max(1, (ActiveGroup.Width - GroupPadding * 2 + ColumnPitch - TileWidth) / ColumnPitch);
        }

        private List<DesktopItem> DisplayItems()
        {
            string groupId = ActiveGroup.Id;
            return Settings.Items.FindAll(item => string.Equals(item.GroupId, groupId, StringComparison.OrdinalIgnoreCase) &&
                !IsDesktopMetadata(item.Path));
        }

        private void UpdateItemDrag(Point p)
        {
            _reorder.Update(p, DisplayItems(), GroupBounds(), ColumnCount(),
                new Size(ColumnPitch, RowPitch), new Size(TileWidth, TileHeight));
            if (_reorder.Dragging)
            {
                _tooltip.Active = false;
                Cursor = _reorder.DropIndex < 0 ? Cursors.No : Cursors.Default;
                Redraw();
            }
        }

        private void CancelItemDrag()
        {
            if (_reorder.Source == null) return;
            _reorder.Cancel();
            _dragCancelTimer.Stop();
            _tooltip.Active = true;
            Capture = false;
            Cursor = Cursors.Default;
            Redraw();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right)
            {
                _suppressContextMenu = _reorder.Source != null;
                Point screen = PointToScreen(e.Location);
                screen.Offset(-Bounds.Left, -Bounds.Top);
                ActivateGroupAt(screen);
                CancelItemDrag();
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            Point p = PointToScreen(e.Location);
            p.Offset(-Bounds.Left, -Bounds.Top);
            ActivateGroupAt(p);
            if (CollapseButtonBounds().Contains(p))
            {
                _collapsePressed = true;
                Capture = true;
                return;
            }
            if (e.Clicks >= 2 && TitleBounds().Contains(p))
            {
                RenameGroup();
                return;
            }

            bool locked = Settings.LayoutLocked;
            for (int i = Settings.Items.Count - 1; !ActiveGroup.Collapsed && i >= 0; i--)
            {
                DesktopItem item = Settings.Items[i];
                if (!string.Equals(item.GroupId, ActiveGroup.Id, StringComparison.OrdinalIgnoreCase)) continue;
                if (IsDesktopMetadata(item.Path)) continue;
                if (!TileBounds(item).Contains(p)) continue;
                if (e.Clicks >= 2)
                {
                    // In single-click mode the first release already opened the entry.
                    if (!Settings.SingleClickOpen && ItemActivated != null) ItemActivated(this, item);
                    return;
                }
                if (locked)
                {
                    _pressedItem = item;
                    Capture = true;
                    return;
                }
                _reorder.Begin(item, p, SystemInformation.DragSize);
                _dragCancelTimer.Start();
                Capture = true;
                return;
            }
            if (locked) return;

            Rectangle handle = ResizeHandleBounds();
            if (!ActiveGroup.Collapsed && handle.Contains(p))
            {
                BeginGroupGesture(p, false, true);
                return;
            }

            Rectangle group = GroupBounds();
            if (group.Contains(p))
            {
                BeginGroupGesture(p, true, false);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            using (BatchRedraw())
            {
                base.OnMouseMove(e);
                Point p = PointToScreen(e.Location);
                p.Offset(-Bounds.Left, -Bounds.Top);
                if (_reorder.Source != null)
                {
                    if (e.Button != MouseButtons.Left) return;
                    UpdateItemDrag(p);
                    return;
                }
                UpdateHover(p);
                if (_collapsePressed || _pressedItem != null) return;
                if (!_movingGroup && !_resizingGroup)
                {
                    Cursor = _collapseHovered ? Cursors.Hand
                        : _resizeHovered ? Cursors.SizeNWSE
                        : _hoveredItem != null ? Cursors.Default
                        : _hoverGroupId != null && !Settings.LayoutLocked ? Cursors.SizeAll : Cursors.Default;
                    return;
                }
                if (e.Button != MouseButtons.Left) return;
                int dx = p.X - _dragStart.X;
                int dy = p.Y - _dragStart.Y;
                if (_movingGroup)
                {
                    ActiveGroup.X = Math.Max(0, _groupStart.X + dx);
                    ActiveGroup.Y = Math.Max(0, _groupStart.Y + dy);
                    // Every entry follows the group's actual displacement, including
                    // at the desktop edge where the requested movement is clamped.
                    dx = ActiveGroup.X - _groupStart.X;
                    dy = ActiveGroup.Y - _groupStart.Y;
                    List<DesktopItem> groupItems = DisplayItems();
                    for (int i = 0; i < groupItems.Count && i < _itemStart.Count; i++)
                    {
                        groupItems[i].X = _itemStart[i].X + dx;
                        groupItems[i].Y = _itemStart[i].Y + dy;
                    }
                }
                else
                {
                    int minHeight = MinimumGroupHeight();
                    int minWidth = Scale(150);
                    Rectangle desktop = SystemInformation.VirtualScreen;
                    int maxWidth = Math.Max(minWidth, desktop.Width - ActiveGroup.X - Scale(8));
                    int maxHeight = Math.Max(minHeight, desktop.Height - ActiveGroup.Y - Scale(8));
                    ActiveGroup.Width = Math.Max(minWidth, Math.Min(maxWidth, _groupStart.Width + dx));
                    int requestedHeight = Math.Max(100, Math.Min(maxHeight, _groupStart.Height + dy));
                    ActiveGroup.Height = requestedHeight;
                    LayoutItemsInGroup();
                }
                Redraw();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            using (BatchRedraw())
            {
                base.OnMouseUp(e);
                if (e.Button == MouseButtons.Right)
                {
                    Point screen = PointToScreen(e.Location);
                    screen.Offset(-Bounds.Left, -Bounds.Top);
                    ActivateGroupAt(screen);
                    bool suppress = _suppressContextMenu;
                    _suppressContextMenu = false;
                    if (suppress) return;
                    if (!ActiveGroup.Collapsed)
                        foreach (DesktopItem item in DisplayItems())
                            if (TileBounds(item).Contains(screen))
                            {
                                ShowItemMenu(item, e.Location);
                                return;
                            }
                    if (GroupBounds().Contains(screen)) ShowGroupMenu(e.Location);
                    return;
                }
                if (e.Button != MouseButtons.Left) return;
                if (_collapsePressed)
                {
                    bool toggle = CollapseButtonBounds().Contains(e.Location);
                    _collapsePressed = false;
                    Capture = false;
                    if (toggle) ToggleCollapsed();
                    return;
                }
                if (_pressedItem != null)
                {
                    DesktopItem pressed = _pressedItem;
                    _pressedItem = null;
                    Capture = false;
                    if (Settings.SingleClickOpen && TileBounds(pressed).Contains(e.Location) && ItemActivated != null)
                        ItemActivated(this, pressed);
                    return;
                }
                if (_reorder.Source != null)
                {
                    Point p = e.Location;
                    // Recompute the final slot from the actual release, not a target
                    // crossed earlier while the button was held.
                    UpdateItemDrag(p);
                    DesktopItem source = _reorder.Source;
                    bool dragged = _reorder.Dragging;
                    bool changed = _reorder.Commit(Settings.Items, DisplayItems());
                    _dragCancelTimer.Stop();
                    _tooltip.Active = true;
                    Capture = false;
                    Cursor = Cursors.Default;
                    if (changed) LayoutItemsInGroup();
                    UpdateHover(p);
                    Redraw();
                    if (changed && ItemMoved != null) ItemMoved(this, EventArgs.Empty);
                    if (!dragged && Settings.SingleClickOpen && TileBounds(source).Contains(p) && ItemActivated != null)
                        ItemActivated(this, source);
                    return;
                }
                FinishGroupGesture();
            }
        }

        private void UpdateHover(Point p)
        {
            GroupLayout group;
            if (_movingGroup || _resizingGroup || _collapsePressed || _pressedItem != null)
            {
                // Keep the highlight on the group being dragged or pressed.
                group = ActiveGroup;
                using (ForGroup(group)) if (!GroupBounds().Contains(p) && !_resizingGroup) group = null;
            }
            else group = GroupAt(p);
            DesktopItem hovered = null;
            bool resize = false, collapse = false, title = false;
            if (group != null)
                using (ForGroup(group))
                {
                    if (!group.Collapsed)
                        foreach (DesktopItem item in DisplayItems())
                            if (TileBounds(item).Contains(p)) { hovered = item; break; }
                    resize = !group.Collapsed && !Settings.LayoutLocked && ResizeHandleBounds().Contains(p);
                    collapse = CollapseButtonBounds().Contains(p);
                    title = TitleBounds().Contains(p);
                }
            string groupId = group == null ? null : group.Id;
            if (hovered == _hoveredItem && string.Equals(groupId, _hoverGroupId, StringComparison.OrdinalIgnoreCase) &&
                resize == _resizeHovered && collapse == _collapseHovered && title == _titleHovered) return;
            if (hovered != _hoveredItem || collapse != _collapseHovered || title != _titleHovered)
                _tooltip.SetToolTip(this, collapse ? (group.Collapsed ? "展开内容" : "收起内容") :
                    title ? "双击修改分组名称，右键查看更多操作" :
                    hovered == null ? null : DesktopEntries.DisplayName(hovered) + "\n" + hovered.Path);
            _hoveredItem = hovered;
            _hoverGroupId = groupId;
            _resizeHovered = resize;
            _collapseHovered = collapse;
            _titleHovered = title;
            Redraw();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!Capture) UpdateHover(new Point(int.MinValue, int.MinValue));
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture)
            {
                _collapsePressed = false;
                _pressedItem = null;
                CancelItemDrag();
                FinishGroupGesture();
            }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
            {
                using (BatchRedraw())
                {
                    if (_editor != null) _editor.Finish(true);
                    CancelItemDrag();
                    FinishGroupGesture();
                    _collapsePressed = false;
                    _pressedItem = null;
                    Capture = false;
                }
            }
        }

        private void FinishGroupGesture()
        {
            if (!_movingGroup && !_resizingGroup) return;
            using (BatchRedraw())
            {
                // Group geometry is applied live. On interruption, retain and save
                // it just as on release. Clear state first: releasing capture can
                // synchronously reenter OnMouseCaptureChanged.
                _movingGroup = _resizingGroup = false;
                _groupStart = null;
                _itemStart.Clear();
                Capture = false;
                Cursor = Cursors.Default;
                UpdateHover(new Point(int.MinValue, int.MinValue));
                Redraw();
                if (ItemMoved != null) ItemMoved(this, EventArgs.Empty);
            }
        }

        private void BeginGroupGesture(Point p, bool move, bool resize)
        {
            _movingGroup = move;
            _resizingGroup = resize;
            _dragStart = p;
            _groupStart = new GroupLayout
            {
                X = ActiveGroup.X,
                Y = ActiveGroup.Y,
                Width = ActiveGroup.Width,
                Height = ActiveGroup.Height
            };
            _itemStart.Clear();
            foreach (DesktopItem item in DisplayItems()) _itemStart.Add(new Point(item.X, item.Y));
            Capture = true;
        }

        private Rectangle GroupBounds()
        {
            return new Rectangle(ActiveGroup.X, ActiveGroup.Y,
                Math.Max(1, ActiveGroup.Width), ActiveGroup.Collapsed ? CollapsedHeight : Math.Max(1, ActiveGroup.Height));
        }

        private Rectangle ResizeHandleBounds()
        {
            Rectangle group = GroupBounds();
            return new Rectangle(group.Right - ResizeHandleSize, group.Bottom - ResizeHandleSize,
                ResizeHandleSize, ResizeHandleSize);
        }

        private int MinimumGroupHeight()
        {
            int height = GroupHeaderHeight + Scale(40);
            foreach (DesktopItem item in DisplayItems())
                height = Math.Max(height, item.Y - ActiveGroup.Y + TileHeight + Scale(10));
            return height;
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_DISPLAYCHANGE = 0x007E;
            const int WM_DPICHANGED = 0x02E0;
            if (m.Msg == WM_DISPLAYCHANGE || m.Msg == WM_DPICHANGED)
            {
                base.WndProc(ref m);
                _lastDesktopBounds = Rectangle.Empty;
                RefreshDesktopLayout();
                return;
            }
            if (m.Msg == 0x0021) // WM_MOUSEACTIVATE: dragging must not raise the desktop surface.
            {
                m.Result = (IntPtr)3; // MA_NOACTIVATE, deliver the mouse event.
                return;
            }
            if (m.Msg == Native.WM_NCHITTEST)
            {
                int packed = m.LParam.ToInt32();
                Point p = new Point(unchecked((short)(packed & 0xffff)), unchecked((short)((packed >> 16) & 0xffff)));
                p.Offset(-Bounds.Left, -Bounds.Top);
                m.Result = (IntPtr)(HitsSurface(p) ? Native.HTCLIENT : Native.HTTRANSPARENT);
                return;
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_editor != null) _editor.Finish(false);
                _reorder.Cancel();
                _dragCancelTimer.Stop();
                _dragCancelTimer.Dispose();
                _noticeTimer.Stop();
                _noticeTimer.Dispose();
                _itemMenu.Dispose();
                _headerMenu.Dispose();
                _tooltip.Dispose();
                _icons.Dispose();
                foreach (LabelGeometry geometry in _labelGeometry.Values) geometry.Dispose();
                _labelGeometry.Clear();
                _labelGeometryOrder.Clear();
                _labelFont.Dispose();
                _surface.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
