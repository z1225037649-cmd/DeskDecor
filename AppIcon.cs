using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DeskDecor
{
    // Loads the application icon that build.ps1 embeds both as the Win32 icon and
    // as the managed resource below, so callers can pick an exact frame (16, 20,
    // 24, 32, 40, 48 or 64 px) instead of letting Windows resize the 32 px icon.
    internal static class AppIcon
    {
        private const string ResourceName = "DeskDecor.AppIcon.ico";

        // Returns a new icon whose handle is the embedded frame closest to size,
        // for example SystemInformation.SmallIconSize for the tray. The caller owns
        // and disposes it. Never throws; returns null only if not even a copy of
        // the stock application icon can be created.
        public static Icon Load(Size size)
        {
            try
            {
                using (Stream stream = OpenResource())
                {
                    if (stream != null) return new Icon(stream, size);
                }
            }
            catch (Exception)
            {
                // A missing or unreadable resource falls back to the file icon below.
            }
            return Fallback();
        }

        // Returns a new icon that keeps every embedded frame, for Form.Icon, where
        // WinForms picks the title bar and taskbar sizes itself. The caller owns and
        // disposes it. Never throws; null only as described for Load.
        public static Icon LoadAll()
        {
            try
            {
                using (Stream stream = OpenResource())
                {
                    if (stream != null) return new Icon(stream);
                }
            }
            catch (Exception)
            {
                // A missing or unreadable resource falls back to the file icon below.
            }
            return Fallback();
        }

        // Test executables compile the root sources without resources, so the
        // stream is null there.
        private static Stream OpenResource()
        {
            return typeof(AppIcon).Assembly.GetManifestResourceStream(ResourceName);
        }

        private static Icon Fallback()
        {
            try
            {
                Icon associated = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (associated != null) return associated;
            }
            catch (Exception)
            {
            }
            try
            {
                // A clone owns its own handle, so disposing it leaves the shared
                // SystemIcons instance intact.
                return (Icon)SystemIcons.Application.Clone();
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
