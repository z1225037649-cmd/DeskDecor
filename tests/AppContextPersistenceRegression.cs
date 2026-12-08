using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using DeskDecor;

internal static class AppContextPersistenceRegression
{
    internal sealed class StartupStore : IStartupStore
    {
        private string _value;
        public string Read() { return _value; }
        public void Write(string value) { _value = value; }
        public void Delete() { _value = null; }
    }

    private static void Expect(bool condition, string message)
    { if (!condition) throw new Exception(message); }

    private static Button FindButton(Control parent, string text)
    {
        foreach (Control control in parent.Controls)
        {
            Button button = control as Button;
            if (button != null && button.Text == text) return button;
            Button nested = FindButton(control, text);
            if (nested != null) return nested;
        }
        return null;
    }

    [STAThread] private static void Main()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fixture.settings.xml");
        DeskDecor.AppContext context = null;
        using (var show = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset))
        {
            try
            {
                var settings = new AppSettings { DesktopInitialized = true };
                settings.Group.Title = "Source";
                settings.Group.X = 20; settings.Group.Y = 20;
                settings.Group.Width = 320; settings.Group.Height = 300;
                var target = new GroupLayout { Title = "Target", X = 500, Y = 20, Width = 320, Height = 300 };
                settings.Groups.Add(settings.Group); settings.Groups.Add(target);
                settings.ActiveGroupId = settings.Group.Id;
                settings.Items.Add(new DesktopItem(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "one.txt"), 0, 0) { GroupId = settings.Group.Id });
                settings.Items.Add(new DesktopItem(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "two.txt"), 0, 0) { GroupId = target.Id });
                SettingsStore.Save(path, settings);
                context = new DeskDecor.AppContext(path, show);
                typeof(DeskDecor.AppContext).GetMethod("ShowSettings", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(context, new object[] { false });
                var form = (SettingsForm)typeof(DeskDecor.AppContext).GetField("_settingsForm", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(context);
                var overlay = (OverlayForm)typeof(DeskDecor.AppContext).GetField("_overlay", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(context);
                Button delete = FindButton(form, "删除分组");
                Expect(delete != null, "The real settings delete button must exist");
                byte[] before = File.ReadAllBytes(path);
                typeof(Control).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(delete, new object[] { EventArgs.Empty });
                AppSettings current = SettingsStore.Load(path);
                Expect(current.Groups.Count == 1 && current.Groups[0].Id == target.Id && current.Items.Count == 2 &&
                    current.Items.TrueForAll(item => item.GroupId == target.Id), "The actual AppContext event chain must migrate and save every entry");
                Expect(File.Exists(path + ".bak") && Convert.ToBase64String(before) == Convert.ToBase64String(File.ReadAllBytes(path + ".bak")),
                    "One group deletion must retain the exact pre-deletion primary as its rolling backup");
                Expect(!form.Visible && !overlay.Visible && !overlay.IsHandleCreated,
                    "Application event-chain checks must not show or attach test windows");
                Console.WriteLine("PASS: actual AppContext deletion event chain saves once and retains the exact pre-deletion backup");

                string importedPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "imported.txt");
                File.WriteAllText(importedPath, "cross-group import fixture");
                overlay.AddGroup("Drop target");
                GroupLayout dropTarget = overlay.Settings.Groups.Find(group => group.Id != target.Id);
                dropTarget.Collapsed = true;
                overlay.SetActiveGroup(target.Id);
                before = File.ReadAllBytes(path);
                EntryImportResult imported = overlay.ImportInto(dropTarget, new[] { importedPath });
                current = SettingsStore.Load(path);
                Expect(imported.Changed && current.ActiveGroupId == dropTarget.Id && current.Items.Count == 3 &&
                    current.Items.Exists(item => item.Path == importedPath && item.GroupId == dropTarget.Id) &&
                    !current.Groups.Find(group => group.Id == dropTarget.Id).Collapsed,
                    "Importing into an inactive collapsed group must select, expand and save that group with its new entry");
                Expect(form.ActiveGroupId == dropTarget.Id &&
                    Convert.ToBase64String(before) == Convert.ToBase64String(File.ReadAllBytes(path + ".bak")),
                    "A cross-group drop must refresh the selector and retain the exact pre-import configuration");

                overlay.SetActiveGroup(target.Id);
                before = File.ReadAllBytes(path);
                string movedPath = overlay.Settings.Items[0].Path;
                overlay.ImportInto(dropTarget, new[] { movedPath });
                current = SettingsStore.Load(path);
                Expect(current.Items.Count == 3 && current.Items.Exists(item => item.Path == movedPath && item.GroupId == dropTarget.Id) &&
                    current.Items[current.Items.Count - 1].Path == movedPath &&
                    Convert.ToBase64String(before) == Convert.ToBase64String(File.ReadAllBytes(path + ".bak")),
                    "Moving an existing entry through a drop must preserve its pre-move assignment in the backup");
                Console.WriteLine("PASS: cross-group imports and moves save once and preserve the exact pre-drop backup");

                context.ExitThread();
                context = null;
                string damagedPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "damaged.settings.xml");
                string damagedPrimary = "<AppSettings><Items>original damaged primary";
                string damagedBackup = "<AppSettings><Groups>original damaged backup";
                File.WriteAllText(damagedPath, damagedPrimary);
                File.WriteAllText(damagedPath + ".bak", damagedBackup);
                context = new DeskDecor.AppContext(damagedPath, show);
                overlay = (OverlayForm)typeof(DeskDecor.AppContext).GetField("_overlay", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(context);
                overlay.SetLayoutLocked(true);
                overlay.SetLayoutLocked(false);
                overlay.SetLayoutLocked(true);
                string[] preserved = Directory.GetFiles(AppDomain.CurrentDomain.BaseDirectory, "damaged.settings.xml*");
                Expect(Array.Exists(preserved, file => File.ReadAllText(file) == damagedPrimary) &&
                    Array.Exists(preserved, file => File.ReadAllText(file) == damagedBackup),
                    "The actual startup and repeated preference-save chain must retain both damaged originals");
                Expect(SettingsStore.Load(damagedPath).LayoutLocked && !overlay.Visible && !overlay.IsHandleCreated,
                    "Preference edits after failed recovery must still persist without presenting the fixture");
                Console.WriteLine("PASS: actual AppContext startup and repeated preference saves retain both damaged configuration originals");
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("FAIL: " + (error.InnerException ?? error).Message);
                Environment.ExitCode = 1;
            }
            finally { if (context != null) context.ExitThread(); }
        }
    }
}
