using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;
using DeskDecor;

internal static class RenderingInteractionRegression
{
    private static Bitmap Surface;
    private static Graphics Canvas;
    private static int Frames;
    private static bool Baseline;
    private static int Saves;
    private static int IconLoads;

    private static void Expect(bool condition, string message)
    { if (!condition) throw new Exception(message); }

    private static object Call(object target, string name, params object[] args)
    { return target.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(target, args); }

    private static T Field<T>(object target, string name)
    { return (T)target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(target); }

    private static Bitmap Icon(string path)
    {
        IconLoads++;
        var bitmap = new Bitmap(32, 32, PixelFormat.Format32bppPArgb);
        using (Graphics graphics = Graphics.FromImage(bitmap)) graphics.Clear(Color.OrangeRed);
        return bitmap;
    }

    // Replace only the HWND presentation boundary in the copied test source.
    // Actual redraw scheduling and PaintSurface still run for every frame.
    internal static bool Render(OverlayForm overlay)
    {
        if (Canvas != null)
        {
            Frames++;
            Canvas.Clear(Color.Transparent);
            overlay.PaintSurface(Canvas);
        }
        return true;
    }

    private static string Digest()
    {
        using (var stream = new MemoryStream())
        using (SHA256 hash = SHA256.Create())
        {
            Surface.Save(stream, ImageFormat.Png);
            return Convert.ToBase64String(hash.ComputeHash(stream.ToArray()));
        }
    }

    private static string RegionDigest(GroupLayout group)
    {
        var region = Rectangle.Intersect(new Rectangle(group.X - 4, group.Y - 4, group.Width + 8, group.Height + 8),
            new Rectangle(Point.Empty, Surface.Size));
        using (Bitmap part = Surface.Clone(region, PixelFormat.Format32bppArgb))
        using (var stream = new MemoryStream())
        using (SHA256 hash = SHA256.Create())
        {
            part.Save(stream, ImageFormat.Png);
            return Convert.ToBase64String(hash.ComputeHash(stream.ToArray()));
        }
    }

    private static void Report(string scenario, OverlayForm overlay, int maximumFrames)
    {
        Expect(Baseline || Frames <= maximumFrames, scenario + " must paint at most " + maximumFrames + " final frame(s)");
        Expect(!overlay.IsHandleCreated && !overlay.Visible, "Interaction tests must not create a desktop window");
        Console.WriteLine("FRAMES " + scenario + " " + Frames);
        Console.WriteLine("PIXELS " + scenario + " " + Digest());
        Frames = 0;
    }

    private static void Move(OverlayForm overlay, Point point, MouseButtons button)
    { Call(overlay, "OnMouseMove", new MouseEventArgs(button, 0, point.X, point.Y, 0)); }

    private static void Run()
    {
        var settings = new AppSettings { DesktopInitialized = true };
        settings.Groups.Add(settings.Group);
        var second = new GroupLayout { Title = "Other", X = 550, Y = 30, Width = 360, Height = 500 };
        settings.Groups.Add(second);
        settings.ActiveGroupId = settings.Group.Id;
        for (int i = 0; i < 6; i++)
            settings.Items.Add(new DesktopItem(@"C:\synthetic-interaction-" + i + ".txt", 0, 0)
                { GroupId = i < 3 ? settings.Group.Id : second.Id });
        using (var overlay = new OverlayForm(settings))
        using (Surface = new Bitmap(1200, 900, PixelFormat.Format32bppPArgb))
        using (Canvas = Graphics.FromImage(Surface))
        {
            ((ShellIconCache)Field<object>(overlay, "_icons")).Dispose();
            typeof(OverlayForm).GetField("_icons", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(overlay, new ShellIconCache(Icon));
            settings.Group.X = 30; settings.Group.Y = 30; settings.Group.Width = 360; settings.Group.Height = 500;
            settings.Group.Dpi = second.Dpi = 96;
            overlay.RefreshItemsLayout();
            overlay.ItemMoved += delegate { Saves++; };
            overlay.ActiveGroupChanged += delegate { Saves++; };
            DesktopItem target = settings.Items[3];
            Point hover = new Point(target.X + 5, target.Y + 5);
            overlay.InvalidateSurface();
            string firstIdle = RegionDigest(settings.Group), secondIdle = RegionDigest(second);
            Frames = 0;
            Move(overlay, hover, MouseButtons.None);
            // Hover highlights only the group under the pointer and never selects it.
            Expect(settings.ActiveGroupId == settings.Group.Id && Saves == 0 &&
                Field<string>(overlay, "_selectedGroupId") == settings.Group.Id,
                "Hovering another group must not change the active group or save settings");
            Expect(Field<string>(overlay, "_hoverGroupId") == second.Id && Field<DesktopItem>(overlay, "_hoveredItem") == target,
                "Hover state must belong to the group under the pointer");
            Expect(Baseline || (RegionDigest(settings.Group) == firstIdle && RegionDigest(second) != secondIdle),
                "Hover feedback must change only the hovered group's pixels");
            Report("cross-group-hover", overlay, 1);
            for (int i = 0; i < 200; i++) Move(overlay, new Point(hover.X + i % 2, hover.Y), MouseButtons.None);
            Report("steady-hover-200-events", overlay, 0);

            Call(overlay, "UpdateHover", new Point(int.MinValue, int.MinValue));
            Point press = new Point(second.X + 15, second.Y + 15);
            // A real press on the group body selects it once and starts moving it.
            Call(overlay, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, press.X, press.Y, 0));
            Expect(settings.ActiveGroupId == second.Id && Saves == 1 && Field<bool>(overlay, "_movingGroup"),
                "Pressing a group must select it once and begin the move gesture");
            int oldX = second.X, oldItemX = target.X;
            Frames = 0;
            Move(overlay, new Point(press.X + 12, press.Y + 10), MouseButtons.Left);
            Expect(second.X == oldX + 12 && target.X == oldItemX + 12 && Saves == 1,
                "Group dragging must move items but defer saving until release");
            Report("group-drag-start", overlay, 1);
            Call(overlay, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, press.X + 12, press.Y + 10, 0));
            Expect(Saves == 2, "Group dragging must save once on release");

            Call(overlay, "UpdateHover", new Point(int.MinValue, int.MinValue));
            var gesture = Field<ItemReorderGesture>(overlay, "_reorder");
            DesktopItem source = settings.Items[3];
            DesktopItem last = settings.Items[5];
            Point sourcePoint = new Point(source.X + 5, source.Y + 5);
            Point drop = new Point(last.X + 70, last.Y + 15);
            gesture.Begin(source, sourcePoint, new Size(4, 4));
            Move(overlay, drop, MouseButtons.Left);
            Expect(gesture.Dragging && Saves == 2, "Item preview must not save before release");
            Frames = 0;
            Call(overlay, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, drop.X, drop.Y, 0));
            Expect(Saves == 3 && settings.Items[5] == source && !gesture.Dragging,
                "Item release must commit the final insertion once");
            Report("item-drop", overlay, 1);

            Move(overlay, new Point(second.X + 15, second.Y + 15), MouseButtons.None);
            Frames = 0;
            Call(overlay, "ToggleCollapsed");
            Expect(second.Collapsed && Saves == 4, "Collapse must save once");
            Report("collapse", overlay, 1);

            second.Collapsed = false;
            Call(overlay, "UpdateHover", new Point(int.MinValue, int.MinValue));
            Call(overlay, "BeginGroupGesture", new Point(second.X + second.Width, second.Y + second.Height), false, true);
            overlay.InvalidateSurface();
            string resizing = Digest();
            Frames = 0;
            Call(overlay, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, 0, 0, 0));
            Expect(Saves == 5 && !Field<bool>(overlay, "_resizingGroup"), "Resize release must end the gesture and save once");
            if (!Baseline)
            {
                Expect(Frames == 1 && resizing != Digest(), "Resize release must repaint the gesture highlight without depending on settings persistence");
                string released = Digest();
                Canvas.Clear(Color.Transparent);
                overlay.PaintSurface(Canvas);
                Expect(released == Digest(), "The rendered release frame must equal the final gesture state");
            }
            Expect(!overlay.IsHandleCreated, "Resize-release checks must not create a window");
        }
        Canvas = null; Surface = null;
        Console.WriteLine("PASS: real mouse events retain final pixels, group activation, drop order and save timing without visible windows");
    }

    private static void CheckOffscreenIcons()
    {
        var settings = new AppSettings { DesktopInitialized = true };
        settings.Groups.Add(settings.Group);
        settings.ActiveGroupId = settings.Group.Id;
        for (int i = 0; i < 3; i++)
            settings.Items.Add(new DesktopItem(@"C:\synthetic-clipping-" + i + ".txt", 0, 0) { GroupId = settings.Group.Id });
        using (var overlay = new OverlayForm(settings))
        using (Surface = new Bitmap(1200, 900, PixelFormat.Format32bppPArgb))
        using (Canvas = Graphics.FromImage(Surface))
        {
            Field<ShellIconCache>(overlay, "_icons").Dispose();
            typeof(OverlayForm).GetField("_icons", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(overlay, new ShellIconCache(Icon));
            settings.Group.Dpi = 96;
            settings.Items[0].X = 100; settings.Items[0].Y = 100;
            settings.Items[1].X = 1400; settings.Items[1].Y = 100;
            settings.Items[2].X = 100; settings.Items[2].Y = 1000;
            IconLoads = Frames = 0;
            overlay.InvalidateSurface();
            Expect(Baseline || IconLoads == 1, "Fully clipped entries must not load their icons");
            Console.WriteLine("ICON_LOADS initially-visible " + IconLoads);
            Report("clipped-entries", overlay, 1);
            settings.Items[1].X = 300;
            settings.Items[2].Y = 300;
            overlay.InvalidateSurface();
            Expect(IconLoads == 3, "Entries moving into view must load their icons and render immediately");
            Report("entries-enter-view", overlay, 1);
        }
        Canvas = null; Surface = null;
        Console.WriteLine("PASS: icon visibility cases render correctly and newly visible entries appear immediately");
    }

    private static void Press(OverlayForm overlay, Point point, int clicks)
    { Call(overlay, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, clicks, point.X, point.Y, 0)); }

    private static void Release(OverlayForm overlay, Point point)
    { Call(overlay, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)); }

    private static void CheckOptions()
    {
        var settings = new AppSettings { DesktopInitialized = true };
        settings.Groups.Add(settings.Group);
        var second = new GroupLayout { Title = "Other", X = 550, Y = 30, Width = 360, Height = 500 };
        settings.Groups.Add(second);
        settings.ActiveGroupId = settings.Group.Id;
        for (int i = 0; i < 4; i++)
            settings.Items.Add(new DesktopItem(@"C:\synthetic-options-" + i + ".txt", 0, 0)
                { GroupId = i < 2 ? settings.Group.Id : second.Id });
        using (var overlay = new OverlayForm(settings))
        using (Surface = new Bitmap(1200, 900, PixelFormat.Format32bppPArgb))
        using (Canvas = Graphics.FromImage(Surface))
        {
            Field<ShellIconCache>(overlay, "_icons").Dispose();
            typeof(OverlayForm).GetField("_icons", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(overlay, new ShellIconCache(Icon));
            settings.Group.X = 30; settings.Group.Y = 30; settings.Group.Width = 360; settings.Group.Height = 500;
            settings.Group.Dpi = second.Dpi = 96;
            overlay.RefreshItemsLayout();
            int opened = 0, saves = 0, options = 0;
            overlay.ItemActivated += delegate { opened++; };
            overlay.ItemMoved += delegate { saves++; };
            overlay.ActiveGroupChanged += delegate { saves++; };
            overlay.OptionsChanged += delegate { options++; };

            settings.LayoutLocked = true;
            Point body = new Point(second.X + 15, second.Y + 15);
            Press(overlay, body, 1);
            Move(overlay, new Point(body.X + 30, body.Y + 20), MouseButtons.Left);
            Release(overlay, new Point(body.X + 30, body.Y + 20));
            Expect(second.X == 550 && second.Y == 30 && !Field<bool>(overlay, "_movingGroup") && saves == 1 &&
                settings.ActiveGroupId == second.Id, "A locked group must be selectable but must not move");
            DesktopItem entry = settings.Items[2];
            Point onEntry = new Point(entry.X + 5, entry.Y + 5);
            Press(overlay, onEntry, 1);
            Move(overlay, new Point(onEntry.X + 90, onEntry.Y), MouseButtons.Left);
            Release(overlay, new Point(onEntry.X + 90, onEntry.Y));
            Expect(settings.Items[2] == entry && Field<ItemReorderGesture>(overlay, "_reorder").Source == null &&
                opened == 0 && saves == 1, "A locked layout must not start reordering entries");
            Press(overlay, onEntry, 2);
            Release(overlay, onEntry);
            Expect(opened == 1, "Double-click must still open an entry while locked");

            settings.LayoutLocked = false;
            settings.SingleClickOpen = true;
            Press(overlay, onEntry, 1);
            Release(overlay, onEntry);
            Expect(opened == 2, "Single-click mode must open on release without a drag");
            Press(overlay, onEntry, 2);
            Release(overlay, onEntry);
            Expect(opened == 2, "Single-click mode must ignore the second click of a double-click");
            Press(overlay, onEntry, 1);
            Move(overlay, new Point(onEntry.X + 90, onEntry.Y + 4), MouseButtons.Left);
            Release(overlay, new Point(onEntry.X + 90, onEntry.Y + 4));
            Expect(opened == 2, "Dragging an entry must not open it in single-click mode");
            settings.LayoutLocked = true;
            onEntry = new Point(entry.X + 5, entry.Y + 5);
            Press(overlay, onEntry, 1);
            Release(overlay, onEntry);
            Expect(opened == 3, "Single-click mode must also open entries while locked");

            overlay.SetLayoutLocked(false);
            overlay.SetLayoutLocked(false);
            Expect(options == 1 && !settings.LayoutLocked, "Changing the lock must raise one options notification");

            EntryImportResult moved = overlay.ImportInto(settings.Group, new[] { entry.Path });
            Expect(moved.Moved == 1 && moved.Added == 0 && entry.GroupId == settings.Group.Id &&
                settings.Items[settings.Items.Count - 1] == entry && settings.ActiveGroupId == settings.Group.Id,
                "Dropping an entry saved in another group must move it to the end of the target group and select it");
            EntryImportResult repeated = overlay.ImportInto(settings.Group, new[] { entry.Path.ToUpperInvariant() });
            Expect(!repeated.Changed && repeated.AlreadyInGroup == 1 && Field<string>(overlay, "_noticeText") == "已在此分组中",
                "Dropping an entry already in the group must only show a notice");
            Expect(!overlay.IsHandleCreated && !overlay.Visible, "Option checks must not create a desktop window");
        }
        Canvas = null; Surface = null;
        Console.WriteLine("PASS: locked layout, single-click opening, lock notifications and drop moves behave without visible windows");
    }

    private sealed class GeometrySnapshot
    {
        private readonly Rectangle _group;
        private readonly Point[] _items;

        public GeometrySnapshot(AppSettings settings)
        {
            GroupLayout group = settings.Group;
            _group = new Rectangle(group.X, group.Y, group.Width, group.Height);
            _items = settings.Items.ConvertAll(item => new Point(item.X, item.Y)).ToArray();
        }

        public void ExpectMatches(AppSettings settings, string message)
        {
            GroupLayout group = settings.Group;
            Expect(_group == new Rectangle(group.X, group.Y, group.Width, group.Height), message + ": group bounds");
            Expect(_items.Length == settings.Items.Count, message + ": item count");
            for (int i = 0; i < _items.Length; i++)
                Expect(_items[i] == new Point(settings.Items[i].X, settings.Items[i].Y), message + ": item " + i);
        }
    }

    private sealed class GroupGestureFixture : IDisposable
    {
        public readonly AppSettings Settings;
        public readonly OverlayForm Overlay;
        public GroupLayout Group { get { return Settings.Group; } }
        public int Saves;
        public GeometrySnapshot Saved;

        public GroupGestureFixture()
        {
            Settings = new AppSettings { DesktopInitialized = true };
            Settings.Groups.Add(Group);
            Settings.ActiveGroupId = Group.Id;
            for (int i = 0; i < 6; i++)
                Settings.Items.Add(new DesktopItem(@"C:\synthetic-group-gesture-" + i + ".txt", 0, 0) { GroupId = Group.Id });
            Overlay = new OverlayForm(Settings);
            Group.X = 30; Group.Y = 30; Group.Width = 360; Group.Height = 260; Group.Dpi = 96;
            Overlay.RefreshItemsLayout();
            Overlay.ItemMoved += delegate { Saves++; Saved = new GeometrySnapshot(Settings); };
        }

        public Point Begin(bool resize)
        {
            Point press = resize ? new Point(Group.X + Group.Width - 2, Group.Y + Group.Height - 2)
                : new Point(Group.X + 170, Group.Y + 15);
            Press(Overlay, press, 1);
            Expect(Field<bool>(Overlay, resize ? "_resizingGroup" : "_movingGroup"),
                "A real mouse press must begin the requested group gesture");
            return press;
        }

        public void ExpectEnded(string message)
        {
            Expect(!Field<bool>(Overlay, "_movingGroup") && !Field<bool>(Overlay, "_resizingGroup") && !Overlay.Capture,
                message + ": gesture flags and capture must be cleared");
            Expect(Field<GroupLayout>(Overlay, "_groupStart") == null &&
                Field<System.Collections.Generic.List<Point>>(Overlay, "_itemStart").Count == 0,
                message + ": stale geometry snapshots must be cleared");
            Expect(Overlay.Cursor == Cursors.Default && Field<string>(Overlay, "_hoverGroupId") == null &&
                Field<DesktopItem>(Overlay, "_hoveredItem") == null && !Field<bool>(Overlay, "_resizeHovered") &&
                !Field<bool>(Overlay, "_collapseHovered") && !Field<bool>(Overlay, "_titleHovered"),
                message + ": gesture cursor and highlight must be cleared");
        }

        public void Dispose()
        {
            Expect(!Overlay.IsHandleCreated && !Overlay.Visible, "Group gesture checks must not create a desktop window");
            Overlay.Dispose();
        }
    }

    private static void CheckGroupEdgeMovement()
    {
        foreach (Point edge in new[] { new Point(0, 60), new Point(210, 0), Point.Empty })
            using (var f = new GroupGestureFixture())
            {
                Point original = new Point(f.Group.X, f.Group.Y);
                Point[] offsets = f.Settings.Items.ConvertAll(item => new Point(item.X - original.X, item.Y - original.Y)).ToArray();
                Point press = f.Begin(false);
                Point[] path = { edge, new Point(edge.X - 70, edge.Y - 70), new Point(press.X + 15, press.Y + 20), edge };
                foreach (Point pointer in path)
                {
                    Move(f.Overlay, pointer, MouseButtons.Left);
                    Expect(f.Group.X == Math.Max(0, original.X + pointer.X - press.X) &&
                        f.Group.Y == Math.Max(0, original.Y + pointer.Y - press.Y), "Group position must clamp to the desktop origin");
                    for (int i = 0; i < offsets.Length; i++)
                    {
                        DesktopItem item = f.Settings.Items[i];
                        Expect(new Point(item.X - f.Group.X, item.Y - f.Group.Y) == offsets[i],
                            "Edge clamping and moving away from the edge must preserve every entry's relative position");
                        Rectangle tile = (Rectangle)Call(f.Overlay, "TileBounds", item);
                        for (int j = 0; j < i; j++)
                            Expect(!tile.IntersectsWith((Rectangle)Call(f.Overlay, "TileBounds", f.Settings.Items[j])),
                                "Group dragging must preserve nonoverlapping entries across rows and columns");
                    }
                    Expect(f.Saves == 0, "Edge movement must defer persistence until gesture completion");
                }
                var final = new GeometrySnapshot(f.Settings);
                Release(f.Overlay, edge);
                Expect(f.Saves == 1 && f.Saved != null, "Edge release must save once");
                final.ExpectMatches(f.Settings, "Normal release must retain the clamped geometry");
                f.Saved.ExpectMatches(f.Settings, "Saved edge geometry must match all final coordinates");
                f.ExpectEnded("Edge release");
            }
        Console.WriteLine("PASS: left/top/corner drags preserve all entry offsets and spacing, resume away from edges and save final geometry once");
    }

    private static void CheckGroupGestureEndings()
    {
        foreach (bool resize in new[] { false, true })
            foreach (string ending in new[] { "capture-loss", "hide", "options", "release" })
                using (var f = new GroupGestureFixture())
                {
                    Point press = f.Begin(resize);
                    // Narrowing changes the number of columns and moves entries to
                    // different rows, so preserving only the group's size cannot pass.
                    Point finish = resize ? new Point(press.X - 100, press.Y - 20) : new Point(press.X + 35, press.Y + 25);
                    Move(f.Overlay, finish, MouseButtons.Left);
                    Expect(resize ? f.Group.Width == 260 : f.Group.X == 65 && f.Group.Y == 55,
                        "The gesture must change geometry before ending");
                    Expect(f.Saves == 0, "Live geometry must remain unsaved until the gesture ends");
                    var final = new GeometrySnapshot(f.Settings);
                    if (ending == "capture-loss") Call(f.Overlay, "OnMouseCaptureChanged", EventArgs.Empty);
                    else if (ending == "hide") Call(f.Overlay, "OnVisibleChanged", EventArgs.Empty);
                    else if (ending == "options") f.Overlay.RefreshOptions();
                    else Release(f.Overlay, finish);
                    string scenario = (resize ? "resize " : "move ") + ending;
                    Expect(f.Saves == 1 && f.Saved != null, scenario + ": completion must save once");
                    final.ExpectMatches(f.Settings, scenario + ": completion must retain live geometry");
                    f.Saved.ExpectMatches(f.Settings, scenario + ": persistence must see final group and entry geometry");
                    f.ExpectEnded(scenario);
                    // WinForms may report capture loss during or after release/hide.
                    // Repeated notifications must not complete the same gesture twice.
                    Call(f.Overlay, "OnMouseCaptureChanged", EventArgs.Empty);
                    Call(f.Overlay, "OnVisibleChanged", EventArgs.Empty);
                    Move(f.Overlay, new Point(press.X + 90, press.Y + 90), MouseButtons.Left);
                    Release(f.Overlay, finish);
                    final.ExpectMatches(f.Settings, scenario + ": later mouse input must not replay an old snapshot");
                    Expect(f.Saves == 1, scenario + ": later notifications and release must not save again");
                    Point nextPress = f.Begin(resize);
                    Move(f.Overlay, new Point(nextPress.X + 12, nextPress.Y + 10), MouseButtons.Left);
                    var next = new GeometrySnapshot(f.Settings);
                    Release(f.Overlay, nextPress);
                    Expect(f.Saves == 2, scenario + ": a fresh gesture must still complete normally");
                    next.ExpectMatches(f.Settings, scenario + ": normal mouse-up must not roll back the new gesture");
                    f.Saved.ExpectMatches(f.Settings, scenario + ": the next save must use fresh geometry");
                    f.ExpectEnded(scenario + " then new release");
                    Console.WriteLine("PASS: " + scenario + " retains geometry, clears state, saves once and permits a fresh gesture");
                }
    }

    [STAThread] private static int Main(string[] args)
    {
        Baseline = args.Length != 0 && args[0] == "baseline";
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        try
        {
            Run(); CheckOffscreenIcons();
            if (!Baseline) { CheckOptions(); CheckGroupEdgeMovement(); CheckGroupGestureEndings(); }
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error.InnerException ?? error); return 1; }
    }
}
