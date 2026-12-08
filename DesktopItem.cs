using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;

namespace DeskDecor
{
    [Serializable]
    public sealed class DesktopItem : EventArgs
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public string Label { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public string GroupId { get; set; }

        public DesktopItem() { }

        public DesktopItem(string path, int x, int y)
        {
            Path = path;
            Name = System.IO.Path.GetFileName(path.TrimEnd(System.IO.Path.DirectorySeparatorChar));
            if (string.IsNullOrEmpty(Name)) Name = path;
            Label = string.Empty;
            X = x;
            Y = y;
        }
    }

    [Serializable]
    public sealed class GroupLayout
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool Collapsed { get; set; }
        public int Dpi { get; set; }

        public string DisplayTitle { get { return string.IsNullOrWhiteSpace(Title) ? "快捷入口" : Title; } }

        public GroupLayout()
        {
            Id = Guid.NewGuid().ToString("N");
            Dpi = 96;
        }
    }

    // Stored as an int so a value written by a newer version cannot make this
    // version reject the whole settings file.
    public static class LabelModes
    {
        public const int SingleLine = 0;
        public const int TwoLines = 1;
        public const int Hidden = 2;
    }

    [Serializable]
    public sealed class AppSettings
    {
        public const int MinimumIconSize = 16;
        public const int MaximumIconSize = 48;
        public const int MaximumBackdropOpacity = 80;

        public List<DesktopItem> Items { get; set; }
        public GroupLayout Group { get; set; }
        public List<GroupLayout> Groups { get; set; }
        public string ActiveGroupId { get; set; }
        public bool TaskbarTransparent { get; set; }
        public bool DesktopIconsHidden { get; set; }
        public bool DesktopInitialized { get; set; }
        public int IconSize { get; set; }
        public int Opacity { get; set; }
        public int LabelMode { get; set; }
        // Percentage of a dark fill behind each group. 0 keeps groups transparent.
        public int BackdropOpacity { get; set; }
        public bool HideShortcutArrows { get; set; }
        public bool LayoutLocked { get; set; }
        public bool SingleClickOpen { get; set; }

        public AppSettings()
        {
            Items = new List<DesktopItem>();
            Group = new GroupLayout();
            Groups = new List<GroupLayout>();
            IconSize = 24;
            Opacity = 100;
            TaskbarTransparent = false;
            LabelMode = LabelModes.SingleLine;
        }

        public void Normalize()
        {
            IconSize = Math.Max(MinimumIconSize, Math.Min(MaximumIconSize, IconSize <= 0 ? 24 : IconSize));
            Opacity = Math.Max(25, Math.Min(100, Opacity <= 0 ? 100 : Opacity));
            if (LabelMode < LabelModes.SingleLine || LabelMode > LabelModes.Hidden) LabelMode = LabelModes.SingleLine;
            BackdropOpacity = Math.Max(0, Math.Min(MaximumBackdropOpacity, BackdropOpacity));
            if (Items == null) Items = new List<DesktopItem>();
            if (Group == null) Group = new GroupLayout();
            if (Groups == null) Groups = new List<GroupLayout>();
            if (Groups.Count == 0) Groups.Add(Group);
            if (Groups[0] == null) Groups[0] = Group;
            Group = Groups[0];
            var groupIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (GroupLayout group in Groups)
            {
                if (group == null) throw new InvalidDataException("配置中包含空分组。");
                if (string.IsNullOrWhiteSpace(group.Id) || !groupIds.Add(group.Id))
                {
                    do { group.Id = Guid.NewGuid().ToString("N"); }
                    while (!groupIds.Add(group.Id));
                }
                if (group.Dpi < 48 || group.Dpi > 768) group.Dpi = 96;
            }
            if (!groupIds.Contains(ActiveGroupId)) ActiveGroupId = Group.Id;
            foreach (DesktopItem item in Items)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Path))
                    throw new InvalidDataException("配置中包含无效的桌面项目。");
                if (!groupIds.Contains(item.GroupId)) item.GroupId = Group.Id;
            }
        }
    }

    internal static class SettingsStore
    {
        public static AppSettings Load(string path)
        {
            string warning;
            bool recovered;
            return Load(path, out warning, out recovered);
        }

        public static AppSettings Load(string path, out string warning, out bool recoveredFromBackup)
        {
            warning = null;
            recoveredFromBackup = false;
            if (!File.Exists(path))
            {
                string missingBackup = path + ".bak";
                if (!File.Exists(missingBackup)) return new AppSettings();
                try
                {
                    AppSettings recovered = ReadValidated(missingBackup);
                    recoveredFromBackup = true;
                    warning = "配置文件缺失，已从上次有效备份恢复。";
                    try { RestorePrimary(path, missingBackup); }
                    catch (Exception ex) { warning += " 恢复内容已载入，但未能修复主文件：" + ex.Message; }
                    return recovered;
                }
                catch (Exception ex)
                {
                    warning = "配置文件缺失，备份也无法读取。备份已保留；本次使用空白配置。" + ex.Message;
                    return new AppSettings();
                }
            }

            Exception primaryError;
            try { return ReadValidated(path); }
            catch (Exception ex) { primaryError = ex; }

            string backup = path + ".bak";
            if (File.Exists(backup))
            {
                try
                {
                    AppSettings restored = ReadValidated(backup);
                    recoveredFromBackup = true;
                    warning = "配置文件无法读取，已从上次有效备份恢复。";
                    try { RestorePrimary(path, backup); }
                    catch (Exception ex)
                    {
                        warning += " 恢复内容已载入，但未能修复主文件：" + ex.Message;
                    }
                    return restored;
                }
                catch (Exception backupError)
                {
                    warning = "配置文件和备份均无法读取。原文件已保留；本次使用空白配置。主文件：" +
                        primaryError.Message + "；备份：" + backupError.Message;
                    return new AppSettings();
                }
            }

            warning = "配置文件无法读取，原文件已保留；本次使用空白配置。" + primaryError.Message;
            return new AppSettings();
        }

        public static void Save(string path, AppSettings settings)
        {
            Save(path, settings, false);
        }

        public static void Save(string path, AppSettings settings, bool preserveBackup)
        {
            if (settings == null) throw new ArgumentNullException("settings");
            string temp = path + ".tmp";
            string backup = path + ".bak";
            try
            {
                using (FileStream stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    new XmlSerializer(typeof(AppSettings)).Serialize(stream, settings);
                    stream.Flush(true);
                }

                // Verify the complete serialized document before touching the last
                // known-good copy. Replace is a same-volume atomic operation.
                ReadValidated(temp);
                if (!File.Exists(path))
                    File.Move(temp, path);
                else
                {
                    // Never roll an unreadable primary over a recoverable backup.
                    // Keep the original bytes separately before either damaged copy
                    // is replaced by later edits to the fallback settings.
                    bool primaryValid = PreserveUnreadable(path);
                    string nextBackup = preserveBackup || !primaryValid ? null : backup;
                    if (nextBackup != null && File.Exists(backup)) PreserveUnreadable(backup);
                    File.Replace(temp, path, nextBackup, true);
                }
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        private static AppSettings ReadValidated(string path)
        {
            AppSettings settings;
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                settings = (AppSettings)new XmlSerializer(typeof(AppSettings)).Deserialize(stream);
            if (settings == null) throw new InvalidDataException("配置为空。");
            settings.Normalize();
            return settings;
        }

        // Validation errors indicate damaged contents; I/O/access failures must
        // propagate so a temporarily unreadable file is never replaced as defaults.
        private static bool PreserveUnreadable(string path)
        {
            try { ReadValidated(path); return true; }
            catch (InvalidOperationException ex)
            {
                // XmlSerializer can wrap a failed stream read as well as invalid XML.
                for (Exception cause = ex.InnerException; cause != null; cause = cause.InnerException)
                    if (cause is IOException || cause is UnauthorizedAccessException || cause is System.Security.SecurityException)
                        throw;
            }
            catch (InvalidDataException) { }
            string preserved = path + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff") +
                "-" + Guid.NewGuid().ToString("N") + ".xml";
            File.Copy(path, preserved, false);
            return false;
        }

        private static void RestorePrimary(string path, string backup)
        {
            string temp = path + ".recover.tmp";
            try
            {
                using (FileStream input = new FileStream(backup, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (FileStream output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                    output.Flush(true);
                }
                ReadValidated(temp);
                if (File.Exists(path))
                {
                    PreserveUnreadable(path);
                    File.Replace(temp, path, null, true);
                }
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
