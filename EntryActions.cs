using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace DeskDecor
{
    // Shell actions shared by the desktop surface, the settings list and the tray.
    internal static class EntryActions
    {
        public const string AppName = "DeskDecor";

        public static void Open(DesktopItem item)
        {
            if (item == null) return;
            try
            {
                Process.Start(new ProcessStartInfo { FileName = item.Path, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Warn("无法打开入口：\r\n" + ex.Message);
            }
        }

        // Like Explorer's "打开文件所在的位置": a shortcut selects its target.
        public static void ShowInFolder(DesktopItem item)
        {
            if (item == null) return;
            try
            {
                string target = item.Path;
                if (string.Equals(Path.GetExtension(target), ".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    string resolved = ResolveShortcutTarget(target);
                    if (!string.IsNullOrEmpty(resolved) && (File.Exists(resolved) || Directory.Exists(resolved)))
                        target = resolved;
                }
                string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                if (File.Exists(target) || Directory.Exists(target))
                {
                    Process.Start(new ProcessStartInfo(explorer, "/select,\"" + target + "\"") { UseShellExecute = true });
                    return;
                }
                string folder = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                    Process.Start(new ProcessStartInfo(explorer, "\"" + folder + "\"") { UseShellExecute = true });
                else
                    Warn("找不到这个入口的位置：\r\n" + item.Path);
            }
            catch (Exception ex)
            {
                Warn("无法打开所在文件夹：\r\n" + ex.Message);
            }
        }

        public static void Warn(string message)
        {
            MessageBox.Show(message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // Returns the file-system target of a .lnk, or null for Store apps,
        // special folders and anything that cannot be read.
        internal static string ResolveShortcutTarget(string path)
        {
            object link = null;
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path) ||
                    !string.Equals(Path.GetExtension(path), ".lnk", StringComparison.OrdinalIgnoreCase)) return null;
                link = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
                ((IPersistFile)link).Load(path, 0);
                var buffer = new StringBuilder(1024);
                IntPtr data = IntPtr.Zero;
                if (((IShellLinkW)link).GetPath(buffer, buffer.Capacity, data, 0) != 0) return null;
                string target = Environment.ExpandEnvironmentVariables(buffer.ToString());
                return target.Length == 0 ? null : target;
            }
            catch { return null; }
            finally { if (link != null) Marshal.ReleaseComObject(link); }
        }

        [ComImport, Guid("0000010B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPersistFile
        {
            void GetClassID(out Guid classId);
            [PreserveSig] int IsDirty();
            void Load([MarshalAs(UnmanagedType.LPWStr)] string fileName, int mode);
            void Save([MarshalAs(UnmanagedType.LPWStr)] string fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);
            void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string fileName);
            void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string fileName);
        }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkW
        {
            [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr findData, uint flags);
            // Remaining methods are not called; GetPath is the first vtable slot after IUnknown.
        }
    }
}
