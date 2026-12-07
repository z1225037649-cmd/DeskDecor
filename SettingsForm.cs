using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskDecor
{
    // The management window. Every size, margin and padding below is in 96-DPI
    // units; AutoScaleMode.Dpi scales them once when the layout resumes, and the
    // table layouts size each row from the (DPI-sized) font.
    internal sealed class SettingsForm : Form
    {
        private static readonly Color Background = Color.FromArgb(246, 248, 250);
        private static readonly Color TextColor = Color.FromArgb(37, 46, 58);
        private static readonly Color SecondaryText = Color.FromArgb(111, 121, 134);
        private static readonly Color WarningText = Color.FromArgb(170, 70, 28);
        private static readonly Color WarningBack = Color.FromArgb(253, 242, 233);
        private static readonly Color DangerText = Color.FromArgb(176, 38, 38);
        private static readonly Color CardBorder = Color.FromArgb(226, 231, 236);
        private static readonly Color ListBorder = Color.FromArgb(214, 220, 227);
        private static readonly Color DropBorder = Color.FromArgb(64, 124, 202);
        private const string FontName = "Microsoft YaHei UI";
        private const string DefaultStartupStatus = "移动软件目录后会自动关闭";
        private const string StartupHelp = "移动软件目录后自动关闭自启动；若软件已退出，下次手动打开时检查。";
        private const int EM_SETCUEBANNER = 0x1501;
        private const int PreferredListHeight = 176;
        private const int MinimumListHeight = 112;
        private static readonly int[] IconSizePresets = { 20, 24, 32, 48 };
        private static readonly string[] IconSizeNames = { "紧凑", "标准", "较大", "大" };

        private readonly AppSettings _settings;
        private readonly ShellIconCache _icons = new ShellIconCache();
        private readonly ImageList _images = new ImageList();
        private readonly ToolTip _settingsHelp = new ToolTip();
        private readonly Timer _noticeTimer = new Timer();
        private readonly List<Label> _headers = new List<Label>();
        private readonly Font _baseFont;
        private readonly Icon _appIcon;
        private Font _headerFont;
        private readonly TableLayoutPanel _root;
        private readonly Label _persistenceStatus;
        private readonly ComboBox _groups;
        private readonly SoftButton _renameGroup;
        private readonly SoftButton _autoArrange;
        private readonly SoftButton _addGroup;
        private readonly SoftButton _removeGroup;
        private readonly TextBox _search;
        private readonly CheckBox _searchAllGroups;
        private readonly Panel _listFrame;
        private readonly EntryList _list;
        private readonly ColumnHeader _nameColumn;
        private readonly ColumnHeader _groupColumn;
        private readonly ColumnHeader _pathColumn;
        private ContextMenuStrip _listMenu;
        private readonly SoftButton _addFile;
        private readonly SoftButton _addFolder;
        private readonly SoftButton _removeEntries;
        private readonly Label _notice;
        private readonly ComboBox _iconSize;
        private readonly ComboBox _labelMode;
        private readonly NumericUpDown _opacity;
        private readonly NumericUpDown _backdrop;
        private readonly CheckBox _hideArrows;
        private readonly CheckBox _overlayVisible;
        private readonly CheckBox _layoutLocked;
        private readonly CheckBox _singleClick;
        private readonly CheckBox _transparentTaskbar;
        private readonly Label _taskbarStatus;
        private readonly CheckBox _hideDesktopIcons;
        private readonly CheckBox _startup;
        private readonly Label _startupStatus;
        private readonly SoftButton _done;
        private bool _syncingFeatures;
        private bool _syncingGroups;

        public event EventHandler SettingsChanged;
        public event EventHandler ToggleOverlayRequested;
        public event EventHandler AutoArrangeRequested;
        public event EventHandler TaskbarTransparencyChanged;
        public event EventHandler DesktopIconsVisibilityChanged;
        public event EventHandler DoneRequested;
        public event EventHandler StartupChanged;
        public event EventHandler RenameGroupRequested;
        public event EventHandler GroupChanged;
        public event EventHandler AddGroupRequested;
        public event EventHandler RemoveGroupRequested;
        public event EventHandler AppearanceChanged;
        // Layout lock or single-click opening changed; the value is already in the settings.
        public event EventHandler OptionsChanged;

        public bool StartupEnabled { get { return _startup.Checked; } }

        public int IconSize
        {
            get
            {
                IconSizeChoice choice = _iconSize.SelectedItem as IconSizeChoice;
                return choice == null ? _settings.IconSize : choice.Value;
            }
        }

        public int ItemOpacity { get { return (int)_opacity.Value; } }

        public SettingsForm(AppSettings settings)
        {
            _settings = settings;
            _icons.HideShortcutArrows = settings.HideShortcutArrows;
            _images.ColorDepth = ColorDepth.Depth32Bit;
            _images.ImageSize = SystemInformation.SmallIconSize;
            _noticeTimer.Interval = 4000;
            _noticeTimer.Tick += delegate { _noticeTimer.Stop(); _notice.Text = string.Empty; };

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            _baseFont = new Font(FontName, 9F);
            Font = _baseFont;
            BackColor = Background;
            ForeColor = TextColor;
            Text = EntryActions.AppName;
            _appIcon = AppIcon.LoadAll();
            Icon = _appIcon;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(680, 600);

            _root = Table(1);
            _root.RowCount = 7;
            _root.Dock = DockStyle.Fill;
            _root.AutoSize = false;
            _root.Padding = new Padding(16, 12, 16, 14);
            _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            // 1. Persistence warning: wraps, hidden while empty.
            _persistenceStatus = new Label
            {
                AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Visible = false,
                ForeColor = WarningText, BackColor = WarningBack, Padding = new Padding(10, 6, 10, 6),
                Margin = new Padding(0, 0, 0, 10)
            };

            // 2. Group row.
            TableLayoutPanel groupRow = Table(5);
            groupRow.Margin = new Padding(0, 0, 0, 8);
            groupRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 4; i++) groupRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _groups = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right,
                Margin = new Padding(0, 0, 4, 0), AccessibleName = "分组"
            };
            _groups.SelectedIndexChanged += delegate
            {
                GroupChoice choice = _groups.SelectedItem as GroupChoice;
                if (!_syncingGroups && choice != null)
                {
                    _settings.ActiveGroupId = choice.Id;
                    RefreshList();
                    if (GroupChanged != null) GroupChanged(this, EventArgs.Empty);
                }
            };
            _renameGroup = Button("重命名", delegate
            {
                if (RenameGroupRequested != null) RenameGroupRequested(this, EventArgs.Empty);
            });
            _autoArrange = Button("自动排列", delegate
            {
                if (AutoArrangeRequested != null) AutoArrangeRequested(this, EventArgs.Empty);
            });
            _addGroup = Button("新建分组", delegate
            {
                if (AddGroupRequested != null) AddGroupRequested(this, EventArgs.Empty);
            });
            _removeGroup = Button("删除分组", delegate
            {
                if (RemoveGroupRequested != null) RemoveGroupRequested(this, EventArgs.Empty);
            });
            _removeGroup.Quiet = true;
            _removeGroup.ForeColor = DangerText;
            _settingsHelp.SetToolTip(_renameGroup, "在桌面上直接修改当前分组的名称");
            _settingsHelp.SetToolTip(_autoArrange, "按顺序重新排列当前分组中的入口");
            _settingsHelp.SetToolTip(_removeGroup, "分组中的入口会移到其他分组，不能删除最后一个分组");
            groupRow.Controls.Add(_groups, 0, 0);
            groupRow.Controls.Add(_renameGroup, 1, 0);
            groupRow.Controls.Add(_autoArrange, 2, 0);
            groupRow.Controls.Add(_addGroup, 3, 0);
            groupRow.Controls.Add(_removeGroup, 4, 0);

            // 3. Search row.
            TableLayoutPanel searchRow = Table(2);
            searchRow.Margin = new Padding(0, 0, 0, 8);
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _search = new TextBox
            {
                Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, 12, 0),
                AccessibleName = "搜索名称或路径"
            };
            _search.HandleCreated += delegate
            {
                SendMessage(_search.Handle, EM_SETCUEBANNER, (IntPtr)1, "搜索名称或路径");
            };
            _search.TextChanged += delegate { RefreshList(); };
            _search.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) e.SuppressKeyPress = true;
            };
            _searchAllGroups = new CheckBox
            {
                Text = "全部分组", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 2, 0)
            };
            _settingsHelp.SetToolTip(_searchAllGroups, "在所有分组中搜索，并显示入口所在的分组");
            _searchAllGroups.CheckedChanged += delegate { RefreshList(); };
            searchRow.Controls.Add(_search, 0, 0);
            searchRow.Controls.Add(_searchAllGroups, 1, 0);

            // 4. Entry list inside a 1 px light frame.
            _listFrame = new Panel
            {
                Dock = DockStyle.Fill, Padding = new Padding(1), BackColor = ListBorder, Margin = Padding.Empty,
                Size = new Size(640, PreferredListHeight)
            };
            _list = new EntryList
            {
                View = View.Details, FullRowSelect = true, MultiSelect = true, HideSelection = false,
                BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, BackColor = Color.White, ForeColor = TextColor,
                HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true, AllowDrop = true,
                SmallImageList = _images, AccessibleName = "入口列表"
            };
            _nameColumn = new ColumnHeader { Text = "名称", Width = 240 };
            _groupColumn = new ColumnHeader { Text = "分组", Width = 120 };
            _pathColumn = new ColumnHeader { Text = "位置", Width = 390 };
            _list.Columns.Add(_nameColumn);
            _list.Columns.Add(_pathColumn);
            _list.HandleReady += delegate
            {
                LoadIcons();
                UpdateColumnWidths();
            };
            _list.Resize += delegate { UpdateColumnWidths(); };
            _list.ClientSizeChanged += delegate { UpdateColumnWidths(); };
            _list.DoubleClick += delegate { RenameSelectedItem(); };
            _list.MouseUp += ListMouseUp;
            _list.KeyDown += ListKeyDown;
            _list.SelectedIndexChanged += delegate { UpdateEntryButtons(); };
            _list.DragEnter += ListDragOver;
            _list.DragOver += ListDragOver;
            _list.DragLeave += delegate { SetDropHighlight(false); };
            _list.DragDrop += ListDragDrop;
            _listFrame.Controls.Add(_list);

            // 5. Entry row.
            TableLayoutPanel entryRow = Table(4);
            entryRow.Margin = new Padding(0, 8, 0, 0);
            for (int i = 0; i < 3; i++) entryRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            entryRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _addFile = Button("＋ 添加文件…", delegate { BeginAddShortcut(); });
            _addFolder = Button("＋ 添加文件夹…", delegate { BeginAddFolder(); });
            _removeEntries = Button("移除入口", delegate { RemoveSelected(); });
            _addFile.Margin = new Padding(0, 0, 6, 0);
            _addFolder.Margin = new Padding(0, 0, 6, 0);
            _removeEntries.Margin = new Padding(0, 0, 12, 0);
            _removeEntries.Enabled = false;
            _settingsHelp.SetToolTip(_removeEntries, "只从桌面分组中移除，不会删除原文件");
            _notice = new Label
            {
                AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
                ForeColor = TextColor, Margin = Padding.Empty, Size = new Size(160, 24)
            };
            entryRow.Controls.Add(_addFile, 0, 0);
            entryRow.Controls.Add(_addFolder, 1, 0);
            entryRow.Controls.Add(_removeEntries, 2, 0);
            entryRow.Controls.Add(_notice, 3, 0);

            // 6-8. Sections: appearance across the top, desktop and system below.
            // The appearance card uses the same 45/55 split as the cards below it;
            // its second column starts 16 units in so both columns line up.
            TableLayoutPanel sections = Table(2);
            sections.RowCount = 2;
            sections.Margin = new Padding(0, 14, 0, 0);
            sections.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45F));
            sections.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55F));

            SectionCard appearance = Card("外观", 2);
            appearance.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45F));
            appearance.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55F));
            _iconSize = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 124 };
            _iconSize.SelectedIndexChanged += delegate
            {
                IconSizeChoice choice = _iconSize.SelectedItem as IconSizeChoice;
                if (_syncingFeatures || choice == null) return;
                _settings.IconSize = choice.Value;
                RaiseAppearanceChanged();
            };
            _labelMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 124 };
            _labelMode.Items.Add(new LabelModeChoice(LabelModes.SingleLine, "单行"));
            _labelMode.Items.Add(new LabelModeChoice(LabelModes.TwoLines, "两行"));
            _labelMode.Items.Add(new LabelModeChoice(LabelModes.Hidden, "不显示"));
            _labelMode.SelectedIndexChanged += delegate
            {
                LabelModeChoice choice = _labelMode.SelectedItem as LabelModeChoice;
                if (_syncingFeatures || choice == null) return;
                _settings.LabelMode = choice.Value;
                RaiseAppearanceChanged();
            };
            _opacity = new NumericUpDown
            {
                Minimum = 25, Maximum = 100, Increment = 5, Value = 100, Width = 64, AccessibleName = "不透明度"
            };
            _opacity.ValueChanged += delegate
            {
                if (_syncingFeatures) return;
                _settings.Opacity = (int)_opacity.Value;
                RaiseAppearanceChanged();
            };
            _backdrop = new NumericUpDown
            {
                Minimum = 0, Maximum = AppSettings.MaximumBackdropOpacity, Increment = 5, Value = 0, Width = 64,
                AccessibleName = "分组底板"
            };
            _backdrop.ValueChanged += delegate
            {
                if (_syncingFeatures) return;
                _settings.BackdropOpacity = (int)_backdrop.Value;
                RaiseAppearanceChanged();
            };
            _hideArrows = Check("隐藏快捷方式箭头");
            _hideArrows.Margin = new Padding(0, 6, 0, 0);
            _hideArrows.CheckedChanged += delegate
            {
                if (_syncingFeatures) return;
                _settings.HideShortcutArrows = _hideArrows.Checked;
                SyncIconArrows();
                RaiseAppearanceChanged();
            };
            appearance.Controls.Add(Field("图标大小", _iconSize, 0), 0, 1);
            appearance.Controls.Add(Field("不透明度", Inline(_opacity, Caption("%", 4)), 16), 1, 1);
            appearance.Controls.Add(Field("名称显示", _labelMode, 0), 0, 2);
            Label backdropHint = Caption("0 为透明", 10);
            backdropHint.ForeColor = SecondaryText;
            appearance.Controls.Add(Field("分组底板", Inline(_backdrop, Caption("%", 4), backdropHint), 16), 1, 2);
            appearance.Controls.Add(_hideArrows, 0, 3);
            appearance.SetColumnSpan(_hideArrows, 2);
            appearance.Margin = new Padding(0, 0, 0, 10);

            SectionCard desktop = Card("桌面", 1);
            desktop.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _overlayVisible = Check("显示桌面分组");
            _overlayVisible.Checked = true;
            _overlayVisible.CheckedChanged += delegate
            {
                if (!_syncingFeatures && ToggleOverlayRequested != null) ToggleOverlayRequested(this, EventArgs.Empty);
            };
            _layoutLocked = Check("锁定分组位置");
            _settingsHelp.SetToolTip(_layoutLocked, "锁定后不能拖动或缩放分组，也不能拖动调整入口顺序");
            _layoutLocked.CheckedChanged += delegate
            {
                if (_syncingFeatures) return;
                _settings.LayoutLocked = _layoutLocked.Checked;
                RaiseOptionsChanged();
            };
            _singleClick = Check("单击打开入口");
            _singleClick.CheckedChanged += delegate
            {
                if (_syncingFeatures) return;
                _settings.SingleClickOpen = _singleClick.Checked;
                RaiseOptionsChanged();
            };
            desktop.Controls.Add(_overlayVisible, 0, 1);
            desktop.Controls.Add(_layoutLocked, 0, 2);
            desktop.Controls.Add(_singleClick, 0, 3);
            desktop.Margin = new Padding(0, 0, 5, 0);

            SectionCard system = Card("系统", 2);
            system.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            system.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _transparentTaskbar = Check("任务栏透明");
            _transparentTaskbar.CheckedChanged += delegate
            {
                if (!_syncingFeatures && TaskbarTransparencyChanged != null)
                    TaskbarTransparencyChanged(this, EventArgs.Empty);
            };
            _taskbarStatus = Status();
            _hideDesktopIcons = Check("隐藏系统桌面图标");
            _hideDesktopIcons.CheckedChanged += delegate
            {
                if (!_syncingFeatures && DesktopIconsVisibilityChanged != null)
                    DesktopIconsVisibilityChanged(this, EventArgs.Empty);
            };
            _startup = Check("开机自启动");
            _startup.CheckedChanged += delegate
            {
                if (!_syncingFeatures && StartupChanged != null) StartupChanged(this, EventArgs.Empty);
            };
            _startupStatus = Status();
            _settingsHelp.SetToolTip(_startup, StartupHelp);
            _settingsHelp.SetToolTip(_startupStatus, StartupHelp);
            system.Controls.Add(_transparentTaskbar, 0, 1);
            system.Controls.Add(_taskbarStatus, 1, 1);
            system.Controls.Add(_hideDesktopIcons, 0, 2);
            system.SetColumnSpan(_hideDesktopIcons, 2);
            system.Controls.Add(_startup, 0, 3);
            system.Controls.Add(_startupStatus, 1, 3);
            system.Margin = new Padding(5, 0, 0, 0);

            sections.Controls.Add(appearance, 0, 0);
            sections.SetColumnSpan(appearance, 2);
            sections.Controls.Add(desktop, 0, 1);
            sections.Controls.Add(system, 1, 1);

            // 9. Footer.
            TableLayoutPanel footer = Table(2);
            footer.Margin = new Padding(0, 14, 0, 0);
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Label hint = new Label
            {
                Text = "把文件拖到桌面分组或上方列表即可添加 · 右键入口可查看更多操作", AutoSize = true,
                Anchor = AnchorStyles.Left | AnchorStyles.Right, ForeColor = SecondaryText, Margin = new Padding(0, 0, 12, 0)
            };
            _done = Button("完成", delegate
            {
                if (DoneRequested != null) DoneRequested(this, EventArgs.Empty);
                Hide();
            });
            _done.Primary = true;
            _done.Padding = new Padding(26, 0, 26, 0);
            _done.Margin = Padding.Empty;
            footer.Controls.Add(hint, 0, 0);
            footer.Controls.Add(_done, 1, 0);

            _root.Controls.Add(_persistenceStatus, 0, 0);
            _root.Controls.Add(groupRow, 0, 1);
            _root.Controls.Add(searchRow, 0, 2);
            _root.Controls.Add(_listFrame, 0, 3);
            _root.Controls.Add(entryRow, 0, 4);
            _root.Controls.Add(sections, 0, 5);
            _root.Controls.Add(footer, 0, 6);
            for (int i = 0; i < 7; i++)
                _root.RowStyles.Add(i == 3 ? new RowStyle(SizeType.Percent, 100F) : new RowStyle(SizeType.AutoSize));
            Controls.Add(_root);

            SetStartupEnabled(false);
            RefreshOptions();
            RefreshList();
            RefreshGroups();
            ResumeLayout(false);
            FitToContent();
            PerformLayout();
        }

        // Sizes the window for the scaled content: the list gets its preferred
        // height, and the minimum size keeps a usable list. Both stay within the
        // working area of the screen the window will be centered on.
        private void FitToContent()
        {
            float scale = CurrentAutoScaleDimensions.Height / 96F;
            if (scale <= 0) scale = 1F;
            int width = ClientSize.Width;
            // Measure everything except the list, which takes the remaining height.
            _listFrame.Visible = false;
            int chrome = _root.GetPreferredSize(new Size(width, 0)).Height;
            _listFrame.Visible = true;
            int minimumHeight = chrome + (int)Math.Round(MinimumListHeight * scale);
            Size minimum = SizeFromClientSize(new Size((int)Math.Round(600 * scale), minimumHeight));
            ClientSize = new Size(width, chrome + (int)Math.Round(PreferredListHeight * scale));
            Rectangle area = Screen.FromPoint(Control.MousePosition).WorkingArea;
            MinimumSize = new Size(Math.Min(minimum.Width, area.Width), Math.Min(minimum.Height, area.Height));
            if (Width > area.Width) Width = area.Width;
            if (Height > area.Height) Height = area.Height;
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            Font old = _headerFont;
            _headerFont = new Font(Font.FontFamily, Font.Size, FontStyle.Bold, Font.Unit);
            foreach (Label header in _headers) header.Font = _headerFont;
            if (old != null) old.Dispose();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && DoneRequested != null)
                DoneRequested(this, EventArgs.Empty);
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_listMenu != null) _listMenu.Dispose();
                _noticeTimer.Dispose();
                _settingsHelp.Dispose();
                if (_groupColumn.ListView == null) _groupColumn.Dispose();
            }
            base.Dispose(disposing);
            if (disposing)
            {
                _images.Dispose();
                _icons.Dispose();
                if (_headerFont != null) _headerFont.Dispose();
                _headerFont = null;
                _baseFont.Dispose();
                if (_appIcon != null) _appIcon.Dispose();
            }
        }

        private SoftButton Button(string text, EventHandler click)
        {
            var button = new SoftButton
            {
                Text = text, AutoSize = true, Anchor = AnchorStyles.None, Margin = new Padding(6, 0, 0, 0)
            };
            button.Click += click;
            return button;
        }

        private static TableLayoutPanel Table(int columns)
        {
            return new TableLayoutPanel
            {
                ColumnCount = columns, RowCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = Padding.Empty
            };
        }

        private SectionCard Card(string title, int columns)
        {
            var card = new SectionCard
            {
                ColumnCount = columns, RowCount = 4, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill, Padding = new Padding(14, 10, 14, 12)
            };
            var header = new Label { Text = title, AutoSize = true, Margin = new Padding(0, 0, 0, 6), Font = _headerFont };
            _headers.Add(header);
            card.Controls.Add(header, 0, 0);
            card.SetColumnSpan(header, columns);
            return card;
        }

        private static CheckBox Check(string text)
        {
            return new CheckBox
            {
                Text = text, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top, Margin = new Padding(0, 2, 0, 2)
            };
        }

        private static Label Status()
        {
            return new Label
            {
                AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top,
                ForeColor = SecondaryText, Margin = new Padding(12, 4, 0, 2)
            };
        }

        private static Label Caption(string text, int left)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(left, 0, 0, 0) };
        }

        private static TableLayoutPanel Field(string caption, Control input, int left)
        {
            TableLayoutPanel field = Table(2);
            field.Dock = DockStyle.None;
            field.Anchor = AnchorStyles.Left;
            field.Margin = new Padding(left, 3, 0, 3);
            field.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            field.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Label label = Caption(caption, 0);
            label.Margin = new Padding(0, 0, 8, 0);
            input.Anchor = AnchorStyles.Left;
            input.Margin = Padding.Empty;
            if (string.IsNullOrEmpty(input.AccessibleName)) input.AccessibleName = caption;
            field.Controls.Add(label, 0, 0);
            field.Controls.Add(input, 1, 0);
            return field;
        }

        private static TableLayoutPanel Inline(params Control[] controls)
        {
            TableLayoutPanel row = Table(controls.Length);
            row.Dock = DockStyle.None;
            row.Anchor = AnchorStyles.Left;
            for (int i = 0; i < controls.Length; i++)
            {
                row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                if (i == 0) { controls[i].Anchor = AnchorStyles.Left; controls[i].Margin = Padding.Empty; }
                row.Controls.Add(controls[i], i, 0);
            }
            return row;
        }

        private void RaiseAppearanceChanged()
        {
            if (AppearanceChanged != null) AppearanceChanged(this, EventArgs.Empty);
        }

        private void RaiseOptionsChanged()
        {
            if (OptionsChanged != null) OptionsChanged(this, EventArgs.Empty);
        }

        public void SetOverlayVisible(bool visible)
        {
            bool previous = _syncingFeatures;
            _syncingFeatures = true;
            try { _overlayVisible.Checked = visible; }
            finally { _syncingFeatures = previous; }
        }

        public void RefreshItems()
        {
            RefreshList();
            RefreshGroups();
        }

        public string ActiveGroupId
        {
            get
            {
                GroupChoice choice = _groups == null ? null : _groups.SelectedItem as GroupChoice;
                return choice == null ? _settings.ActiveGroupId : choice.Id;
            }
        }

        public void RefreshGroups()
        {
            if (_groups == null) return;
            string selected = _settings.ActiveGroupId;
            _syncingGroups = true;
            _groups.BeginUpdate();
            try
            {
                _groups.Items.Clear();
                foreach (GroupLayout group in _settings.Groups)
                    _groups.Items.Add(new GroupChoice(group.Id, group.DisplayTitle));
                for (int i = 0; i < _groups.Items.Count; i++)
                    if (string.Equals(((GroupChoice)_groups.Items[i]).Id, selected, StringComparison.OrdinalIgnoreCase))
                    { _groups.SelectedIndex = i; break; }
                if (_groups.SelectedIndex < 0 && _groups.Items.Count > 0) _groups.SelectedIndex = 0;
            }
            finally { _groups.EndUpdate(); _syncingGroups = false; }
            _removeGroup.Enabled = _settings.Groups.Count > 1;
            UpdateGroupCells();
        }

        private sealed class GroupChoice
        {
            public readonly string Id;
            private readonly string _title;
            public GroupChoice(string id, string title) { Id = id; _title = title; }
            public override string ToString() { return _title; }
        }

        private sealed class IconSizeChoice
        {
            public readonly int Value;
            private readonly string _text;
            public IconSizeChoice(int value, string text) { Value = value; _text = text; }
            public override string ToString() { return _text; }
        }

        private sealed class LabelModeChoice
        {
            public readonly int Value;
            private readonly string _text;
            public LabelModeChoice(int value, string text) { Value = value; _text = text; }
            public override string ToString() { return _text; }
        }

        public void SetPersistenceStatus(string status)
        {
            if (_persistenceStatus == null) return;
            _persistenceStatus.Text = status ?? string.Empty;
            _persistenceStatus.Visible = !string.IsNullOrEmpty(status);
        }

        public void SetStartupEnabled(bool enabled, string status = null)
        {
            bool previous = _syncingFeatures;
            _syncingFeatures = true;
            try
            {
                _startup.Checked = enabled;
                _startupStatus.Text = status ?? DefaultStartupStatus;
                _startupStatus.ForeColor = status == null ? SecondaryText : WarningText;
            }
            finally { _syncingFeatures = previous; }
        }

        public void SetFeatureStates(bool transparentTaskbar, bool hideDesktopIcons, string taskbarStatus)
        {
            bool previous = _syncingFeatures;
            _syncingFeatures = true;
            try
            {
                _transparentTaskbar.Checked = transparentTaskbar;
                _hideDesktopIcons.Checked = hideDesktopIcons;
                _taskbarStatus.Text = taskbarStatus ?? string.Empty;
            }
            finally { _syncingFeatures = previous; }
        }

        public void SetAppearance(int iconSize, int opacity)
        {
            bool previous = _syncingFeatures;
            _syncingFeatures = true;
            try
            {
                SyncIconSize(iconSize);
                _opacity.Value = Clamp(_opacity, opacity);
            }
            finally { _syncingFeatures = previous; }
        }

        // Re-reads the appearance and desktop options from the settings, for
        // changes made from the tray or the desktop. Raises no events.
        public void RefreshOptions()
        {
            bool previous = _syncingFeatures;
            _syncingFeatures = true;
            try
            {
                SyncIconSize(_settings.IconSize);
                int mode = 0;
                for (int i = 0; i < _labelMode.Items.Count; i++)
                    if (((LabelModeChoice)_labelMode.Items[i]).Value == _settings.LabelMode) mode = i;
                _labelMode.SelectedIndex = mode;
                _opacity.Value = Clamp(_opacity, _settings.Opacity);
                _backdrop.Value = Clamp(_backdrop, _settings.BackdropOpacity);
                _hideArrows.Checked = _settings.HideShortcutArrows;
                _layoutLocked.Checked = _settings.LayoutLocked;
                _singleClick.Checked = _settings.SingleClickOpen;
            }
            finally { _syncingFeatures = previous; }
            SyncIconArrows();
        }

        private static decimal Clamp(NumericUpDown box, int value)
        {
            return Math.Max(box.Minimum, Math.Min(box.Maximum, value));
        }

        // Presets, plus "自定义（N）" in sorted position for any other saved size.
        private void SyncIconSize(int value)
        {
            value = Math.Max(AppSettings.MinimumIconSize, Math.Min(AppSettings.MaximumIconSize, value));
            IconSizeChoice current = _iconSize.SelectedItem as IconSizeChoice;
            if (current != null && current.Value == value) return;
            _iconSize.BeginUpdate();
            try
            {
                _iconSize.Items.Clear();
                bool placed = Array.IndexOf(IconSizePresets, value) >= 0;
                for (int i = 0; i < IconSizePresets.Length; i++)
                {
                    if (!placed && value < IconSizePresets[i])
                    {
                        _iconSize.Items.Add(new IconSizeChoice(value, "自定义（" + value + "）"));
                        placed = true;
                    }
                    _iconSize.Items.Add(new IconSizeChoice(IconSizePresets[i], IconSizeNames[i] + "（" + IconSizePresets[i] + "）"));
                }
                if (!placed) _iconSize.Items.Add(new IconSizeChoice(value, "自定义（" + value + "）"));
                for (int i = 0; i < _iconSize.Items.Count; i++)
                    if (((IconSizeChoice)_iconSize.Items[i]).Value == value) { _iconSize.SelectedIndex = i; break; }
            }
            finally { _iconSize.EndUpdate(); }
        }

        private void SyncIconArrows()
        {
            if (_icons.HideShortcutArrows == _settings.HideShortcutArrows) return;
            _icons.HideShortcutArrows = _settings.HideShortcutArrows;
            _images.Images.Clear();
            LoadIcons();
        }

        public void BeginAddFolder()
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog { Description = "选择要显示在桌面上的文件夹" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                ImportPaths(new[] { dlg.SelectedPath });
            }
        }

        public void BeginAddShortcut()
        {
            using (OpenFileDialog dlg = new OpenFileDialog
            {
                Multiselect = true, Title = "选择快捷方式或文件", DereferenceLinks = false,
                Filter = "快捷方式和文件|*.lnk;*.url;*.exe;*.bat;*.cmd;*.pdf;*.doc;*.docx;*.xlsx;*.jpg;*.png|所有文件|*.*"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                ImportPaths(dlg.FileNames);
            }
        }

        // Adds paths to the active group. Paths saved in another group move here.
        private void ImportPaths(string[] paths)
        {
            if (paths == null || paths.Length == 0) return;
            var before = new Dictionary<DesktopItem, string>();
            foreach (DesktopItem item in _settings.Items)
                if (item != null && !before.ContainsKey(item)) before.Add(item, item.GroupId);
            EntryImportResult result = DesktopEntries.Import(_settings, paths, _settings.ActiveGroupId);
            if (result.Changed)
            {
                Changed();
                SelectEntries(delegate(DesktopItem item)
                {
                    string group;
                    return !before.TryGetValue(item, out group) ||
                        !string.Equals(group, item.GroupId, StringComparison.OrdinalIgnoreCase);
                });
            }
            ShowNotice(ImportNotice(result));
        }

        private static string ImportNotice(EntryImportResult result)
        {
            if (result.Added > 0 && result.Moved > 0)
                return "已添加 " + result.Added + " 个入口，并移动 " + result.Moved + " 个入口到此分组";
            if (result.Added > 0) return "已添加 " + result.Added + " 个入口";
            if (result.Moved > 0) return "已移动 " + result.Moved + " 个入口到此分组";
            if (result.AlreadyInGroup > 0) return result.AlreadyInGroup == 1 ? "该入口已在当前分组中" : "这些入口已在当前分组中";
            return "无法添加这些项目";
        }

        private void ShowNotice(string text)
        {
            _noticeTimer.Stop();
            _notice.Text = text ?? string.Empty;
            if (_notice.Text.Length > 0) _noticeTimer.Start();
        }

        private static DragDropEffects DropEffect(DragEventArgs e)
        {
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return DragDropEffects.None;
            if ((e.AllowedEffect & DragDropEffects.Link) != 0) return DragDropEffects.Link;
            if ((e.AllowedEffect & DragDropEffects.Copy) != 0) return DragDropEffects.Copy;
            return DragDropEffects.None;
        }

        private void ListDragOver(object sender, DragEventArgs e)
        {
            e.Effect = DropEffect(e);
            SetDropHighlight(e.Effect != DragDropEffects.None);
        }

        private void ListDragDrop(object sender, DragEventArgs e)
        {
            SetDropHighlight(false);
            DragDropEffects effect = DropEffect(e);
            e.Effect = effect;
            if (effect == DragDropEffects.None) return;
            ImportPaths(e.Data.GetData(DataFormats.FileDrop) as string[]);
        }

        private void SetDropHighlight(bool active)
        {
            _listFrame.BackColor = active ? DropBorder : ListBorder;
        }

        private void RemoveSelected()
        {
            List<DesktopItem> selected = SelectedEntries();
            if (selected.Count == 0) return;
            int removed = 0;
            foreach (DesktopItem item in selected)
                if (DesktopEntries.Remove(_settings, item)) removed++;
            Changed();
            if (removed > 0) ShowNotice("已移除 " + removed + " 个入口，原文件保留");
        }

        private void MoveEntries(List<DesktopItem> entries, GroupLayout destination)
        {
            if (!_settings.Groups.Contains(destination)) return;
            int moved = 0;
            foreach (DesktopItem item in entries)
            {
                if (!_settings.Items.Contains(item) ||
                    string.Equals(item.GroupId, destination.Id, StringComparison.OrdinalIgnoreCase)) continue;
                item.GroupId = destination.Id;
                moved++;
            }
            Changed();
            if (moved > 0) ShowNotice("已移动 " + moved + " 个入口到「" + destination.DisplayTitle + "」");
        }

        private void Changed()
        {
            RefreshList();
            if (SettingsChanged != null) SettingsChanged(this, EventArgs.Empty);
        }

        private List<DesktopItem> SelectedEntries()
        {
            var entries = new List<DesktopItem>();
            foreach (ListViewItem row in _list.SelectedItems)
            {
                DesktopItem item = row.Tag as DesktopItem;
                if (item != null) entries.Add(item);
            }
            return entries;
        }

        private DesktopItem SingleSelectedEntry()
        {
            return _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as DesktopItem : null;
        }

        private void SelectEntries(Predicate<DesktopItem> match)
        {
            ListViewItem last = null;
            _list.SelectedItems.Clear();
            foreach (ListViewItem row in _list.Items)
            {
                DesktopItem item = row.Tag as DesktopItem;
                if (item == null || !match(item)) continue;
                row.Selected = true;
                last = row;
            }
            if (last != null) last.EnsureVisible();
            UpdateEntryButtons();
        }

        private void UpdateEntryButtons()
        {
            _removeEntries.Enabled = _list.SelectedItems.Count > 0;
        }

        private void ListMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) return;
            ListViewItem row = _list.GetItemAt(e.X, e.Y);
            if (row == null) return;
            if (!row.Selected) { _list.SelectedItems.Clear(); row.Selected = true; }
            // The previous menu may still be finishing its click message, so it is
            // released here (or in Dispose) and never in its own Closed event.
            if (_listMenu != null) _listMenu.Dispose();
            ContextMenuStrip menu = _listMenu = BuildListMenu(SelectedEntries());
            menu.Show(_list, e.Location);
        }

        private ContextMenuStrip BuildListMenu(List<DesktopItem> selected)
        {
            bool single = selected.Count == 1;
            var menu = new ContextMenuStrip();
            menu.Items.Add("打开", null, delegate { EntryActions.Open(SingleSelectedEntry()); }).Enabled = single;
            menu.Items.Add("打开所在文件夹", null, delegate { EntryActions.ShowInFolder(SingleSelectedEntry()); }).Enabled = single;
            menu.Items.Add("重命名…", null, delegate { RenameSelectedItem(); }).Enabled = single;
            bool allGroups = _searchAllGroups.Checked;
            var move = new ToolStripMenuItem("移动到分组");
            foreach (GroupLayout group in _settings.Groups)
            {
                GroupLayout destination = group;
                if (!allGroups && string.Equals(destination.Id, _settings.ActiveGroupId, StringComparison.OrdinalIgnoreCase)) continue;
                ToolStripItem target = move.DropDownItems.Add(destination.DisplayTitle, null,
                    delegate { MoveEntries(selected, destination); });
                if (allGroups)
                    target.Enabled = selected.Exists(item =>
                        !string.Equals(item.GroupId, destination.Id, StringComparison.OrdinalIgnoreCase));
            }
            if (move.DropDownItems.Count > 0 && _settings.Groups.Count > 1) menu.Items.Add(move);
            else move.Dispose();
            menu.Items.Add(new ToolStripSeparator());
            ToolStripItem remove = menu.Items.Add("移除入口", null, delegate { RemoveSelected(); });
            MenuStyle.MarkDanger(remove);
            MenuStyle.Apply(menu);
            return menu;
        }

        private void ListKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyData == Keys.F2)
            {
                RenameSelectedItem();
                e.Handled = true;
            }
            else if (e.KeyData == Keys.Delete)
            {
                RemoveSelected();
                e.Handled = true;
            }
            else if (e.KeyData == Keys.Enter)
            {
                DesktopItem item = SingleSelectedEntry();
                if (item != null) EntryActions.Open(item);
                e.Handled = true;
            }
            else if (e.KeyData == (Keys.Control | Keys.A))
            {
                foreach (ListViewItem row in _list.Items) row.Selected = true;
                e.Handled = true;
            }
        }

        private void RefreshList()
        {
            if (_list == null) return;
            bool allGroups = _searchAllGroups != null && _searchAllGroups.Checked;
            string query = _search == null ? string.Empty : _search.Text.Trim();
            bool icons = _list.IsHandleCreated;
            _list.BeginUpdate();
            try
            {
                _list.Items.Clear();
                RetainEntryIcons();
                SetGroupColumn(allGroups);
                foreach (DesktopItem item in _settings.Items)
                {
                    if (item == null || string.IsNullOrEmpty(item.Path)) continue;
                    if (!allGroups && !string.Equals(item.GroupId, _settings.ActiveGroupId, StringComparison.OrdinalIgnoreCase)) continue;
                    string name;
                    if (!TryDisplayName(item, out name)) continue;
                    if (query.Length > 0 && name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) < 0 &&
                        item.Path.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                    var row = new ListViewItem(name);
                    if (allGroups) row.SubItems.Add(GroupTitle(item.GroupId));
                    row.SubItems.Add(item.Path);
                    row.Tag = item;
                    if (icons) row.ImageKey = IconKey(item.Path);
                    _list.Items.Add(row);
                }
            }
            finally { _list.EndUpdate(); }
            UpdateColumnWidths();
            UpdateEntryButtons();
        }

        private void RetainEntryIcons()
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DesktopItem item in _settings.Items)
                if (item != null && !string.IsNullOrEmpty(item.Path)) paths.Add(item.Path);
            _icons.RetainPaths(paths);
            // Rows are rebuilt after this, so removing an image cannot leave a row
            // pointing to a shifted image index. Search-hidden entries stay cached.
            for (int i = _images.Images.Count - 1; i >= 0; i--)
                if (!paths.Contains(_images.Images.Keys[i])) _images.Images.RemoveAt(i);
        }

        // Metadata files such as desktop.ini are never shown.
        private static bool TryDisplayName(DesktopItem item, out string name)
        {
            name = item.Path;
            try
            {
                if (DesktopEntries.IsMetadata(item.Path)) return false;
                name = DesktopEntries.DisplayName(item);
            }
            catch (ArgumentException) { }
            return true;
        }

        private string GroupTitle(string id)
        {
            foreach (GroupLayout group in _settings.Groups)
                if (group != null && string.Equals(group.Id, id, StringComparison.OrdinalIgnoreCase)) return group.DisplayTitle;
            return string.Empty;
        }

        private void SetGroupColumn(bool visible)
        {
            bool shown = _groupColumn.ListView != null;
            if (visible == shown) return;
            if (visible) _list.Columns.Insert(1, _groupColumn);
            else _list.Columns.Remove(_groupColumn);
        }

        // Group titles in the all-groups list follow renames without rebuilding rows.
        private void UpdateGroupCells()
        {
            if (_list == null || _groupColumn.ListView == null) return;
            foreach (ListViewItem row in _list.Items)
            {
                DesktopItem item = row.Tag as DesktopItem;
                if (item != null && row.SubItems.Count > 1) row.SubItems[1].Text = GroupTitle(item.GroupId);
            }
        }

        private void UpdateColumnWidths()
        {
            if (_list == null) return;
            int width = _list.ClientSize.Width;
            if (width <= 0) return;
            bool grouped = _groupColumn.ListView != null;
            int name = (int)(width * (grouped ? 0.36 : 0.40));
            int group = grouped ? (int)(width * 0.20) : 0;
            int path = Math.Max(0, width - name - group);
            if (_nameColumn.Width != name) _nameColumn.Width = name;
            if (grouped && _groupColumn.Width != group) _groupColumn.Width = group;
            if (_pathColumn.Width != path) _pathColumn.Width = path;
        }

        // Icons load only once the list has a window, from the cache this form owns.
        private void LoadIcons()
        {
            if (!_list.IsHandleCreated) return;
            foreach (ListViewItem row in _list.Items)
            {
                DesktopItem item = row.Tag as DesktopItem;
                if (item != null) row.ImageKey = IconKey(item.Path);
            }
        }

        private string IconKey(string path)
        {
            if (_images.Images.ContainsKey(path)) return path;
            try
            {
                // With its handle created the image list copies each bitmap, so the
                // cache keeps sole ownership of the images it returns.
                if (_images.Handle == IntPtr.Zero) return string.Empty;
                _images.Images.Add(path, _icons.GetScaled(path, _images.ImageSize.Width));
                return path;
            }
            catch (Exception) { return string.Empty; }
        }

        private void RenameSelectedItem()
        {
            if (_list.SelectedItems.Count != 1) return;
            DesktopItem item = _list.SelectedItems[0].Tag as DesktopItem;
            if (item == null) return;
            string current = DesktopEntries.DisplayName(item);
            using (Font font = new Font(FontName, 9F))
            using (Form dialog = new Form())
            {
                TextBox input = BuildRenameDialog(dialog, font, current);
                if (dialog.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(input.Text)) return;
                string value = input.Text.Trim();
                if (value == current) return;
                item.Label = value;
                Changed();
            }
        }

        private static TextBox BuildRenameDialog(Form dialog, Font font, string current)
        {
            dialog.SuspendLayout();
            dialog.AutoScaleDimensions = new SizeF(96F, 96F);
            dialog.AutoScaleMode = AutoScaleMode.Dpi;
            dialog.Font = font;
            dialog.Text = "重命名入口";
            dialog.BackColor = Background;
            dialog.ForeColor = TextColor;
            dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
            dialog.StartPosition = FormStartPosition.CenterParent;
            dialog.MinimizeBox = false;
            dialog.MaximizeBox = false;
            dialog.ShowInTaskbar = false;
            dialog.AutoSize = true;
            dialog.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            TableLayoutPanel layout = Table(1);
            layout.Dock = DockStyle.None;
            layout.Location = Point.Empty;
            layout.Padding = new Padding(18, 14, 18, 16);
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var label = new Label { Text = "显示名称（不会改动原文件）", AutoSize = true, Margin = new Padding(0, 0, 0, 6) };
            var input = new TextBox { Text = current, Width = 340, Margin = new Padding(0, 0, 0, 16), AccessibleName = "显示名称" };
            var buttons = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft, WrapContents = false, AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.Right, Margin = Padding.Empty
            };
            var cancel = new SoftButton { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel, Margin = Padding.Empty };
            var ok = new SoftButton { Text = "保存", AutoSize = true, Primary = true, DialogResult = DialogResult.OK, Margin = new Padding(0, 0, 8, 0) };
            cancel.Padding = new Padding(20, 0, 20, 0);
            ok.Padding = new Padding(20, 0, 20, 0);
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            layout.Controls.Add(label, 0, 0);
            layout.Controls.Add(input, 0, 1);
            layout.Controls.Add(buttons, 0, 2);
            dialog.Controls.Add(layout);
            dialog.AcceptButton = ok;
            dialog.CancelButton = cancel;
            dialog.Shown += delegate { input.SelectAll(); input.Focus(); };
            dialog.ResumeLayout(false);
            dialog.PerformLayout();
            return input;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, string lParam);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string subAppName, string subIdList);

        // Double-buffered list with the Explorer item style. HandleReady fires
        // after the base class has inserted its columns and rows.
        private sealed class EntryList : ListView
        {
            public event EventHandler HandleReady;

            public EntryList() { DoubleBuffered = true; }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                try { SetWindowTheme(Handle, "Explorer", null); }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
                if (HandleReady != null) HandleReady(this, EventArgs.Empty);
            }
        }

        // White section panel with a rounded 1 px border.
        private sealed class SectionCard : TableLayoutPanel
        {
            public SectionCard()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                BackColor = Color.White;
                Margin = Padding.Empty;
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(Parent == null ? Background : Parent.BackColor);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float radius = 6F * SoftButton.FontScale(Font);
                using (GraphicsPath path = SoftButton.RoundedPath(new RectangleF(0.5F, 0.5F, Width - 1F, Height - 1F), radius))
                using (var fill = new SolidBrush(BackColor))
                using (var border = new Pen(CardBorder))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(border, path);
                }
            }
        }
    }
}
