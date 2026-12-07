using System;
using System.Collections.Generic;
using System.IO;

namespace DeskDecor
{
    // Result of adding dropped or chosen paths to one group.
    internal struct EntryImportResult
    {
        public int Added;
        public int Moved;
        public int AlreadyInGroup;
        public bool Changed { get { return Added + Moved > 0; } }
    }

    internal static class DesktopEntries
    {
        public static bool IsMetadata(string path)
        {
            string name = Path.GetFileName(path);
            return string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "Thumbs.db", StringComparison.OrdinalIgnoreCase);
        }

        // The name shown on the desktop and in the settings list: the custom label,
        // otherwise the file name without the .lnk/.url shortcut extension.
        public static string DisplayName(DesktopItem item)
        {
            if (item == null) return string.Empty;
            if (!string.IsNullOrWhiteSpace(item.Label)) return item.Label;
            string path = item.Path ?? string.Empty;
            string label = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            string extension = Path.GetExtension(label);
            if (string.Equals(extension, ".lnk", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(extension, ".url", StringComparison.OrdinalIgnoreCase))
                label = Path.GetFileNameWithoutExtension(label);
            return string.IsNullOrEmpty(label) ? path : label;
        }

        private static string CanonicalPath(string path)
        {
            string full = Path.GetFullPath(path);
            string root = Path.GetPathRoot(full);
            return full.Length > root.Length ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : full;
        }

        public static int AddPaths(AppSettings settings, IEnumerable<string> paths)
        {
            return AddPaths(settings, paths, string.IsNullOrWhiteSpace(settings.ActiveGroupId) ? settings.Group.Id : settings.ActiveGroupId);
        }

        public static int AddPaths(AppSettings settings, IEnumerable<string> paths, string groupId)
        {
            if (paths == null) return 0;
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DesktopItem item in settings.Items)
                try { known.Add(CanonicalPath(item.Path)); } catch { }
            int added = 0;
            foreach (string path in paths)
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    string full = CanonicalPath(path);
                    if (IsMetadata(full) || (!File.Exists(full) && !Directory.Exists(full)) || !known.Add(full)) continue;
                    DesktopItem item = new DesktopItem(full, 0, 0);
                    item.GroupId = groupId;
                    settings.Items.Add(item);
                    added++;
                }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
                catch (IOException) { }
                catch (System.Security.SecurityException) { }
                catch (UnauthorizedAccessException) { }
            }
            return added;
        }

        // Adds new paths to the group. A path already saved in another group moves
        // to the end of this group; one already in this group is only counted.
        public static EntryImportResult Import(AppSettings settings, IEnumerable<string> paths, string groupId)
        {
            var result = new EntryImportResult();
            if (settings == null || paths == null || string.IsNullOrWhiteSpace(groupId)) return result;
            var known = new Dictionary<string, DesktopItem>(StringComparer.OrdinalIgnoreCase);
            foreach (DesktopItem item in settings.Items)
            {
                try
                {
                    string key = CanonicalPath(item.Path);
                    if (!known.ContainsKey(key)) known.Add(key, item);
                }
                catch { }
            }
            var handled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths)
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    string full = CanonicalPath(path);
                    if (IsMetadata(full) || !handled.Add(full)) continue;
                    DesktopItem existing;
                    if (known.TryGetValue(full, out existing))
                    {
                        if (string.Equals(existing.GroupId, groupId, StringComparison.OrdinalIgnoreCase))
                        {
                            result.AlreadyInGroup++;
                            continue;
                        }
                        settings.Items.Remove(existing);
                        existing.GroupId = groupId;
                        settings.Items.Add(existing);
                        result.Moved++;
                        continue;
                    }
                    if (!File.Exists(full) && !Directory.Exists(full)) continue;
                    DesktopItem added = new DesktopItem(full, 0, 0);
                    added.GroupId = groupId;
                    settings.Items.Add(added);
                    known.Add(full, added);
                    result.Added++;
                }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
                catch (IOException) { }
                catch (System.Security.SecurityException) { }
                catch (UnauthorizedAccessException) { }
            }
            return result;
        }

        public static bool Remove(AppSettings settings, DesktopItem item)
        {
            // Remove the saved reference only. Never delete the target on disk.
            return item != null && settings.Items.Remove(item);
        }
    }
}
