using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace DeskDecor
{
    // Compile DesktopFeatures.cs against this fake boundary. Tests never modify Explorer.
    internal static class TaskbarRegression
    {
        private static void Expect(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        public static void Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--measure") { MeasureRefreshWork(); return; }
            Native.Reset(false);
            using (DesktopFeatures features = new DesktopFeatures())
            {
                features.SetTaskbarTransparent(false);
                Expect(Native.AccentWrites == 0, "Starting disabled must not touch the taskbar");
                features.SetTaskbarTransparent(true);
                Expect(features.TaskbarTransparent && Native.AccentWrites == 1, "Enable once");
                for (int i = 0; i < 50; i++)
                {
                    features.Refresh();
                    features.SetTaskbarTransparent(true);
                }
                Expect(Native.AccentWrites == 1, "Refresh and duplicate enable must not reapply accent");
                Expect(Native.PositionWrites == 0, "Taskbar effects must not force frame changes");
                features.SetTaskbarTransparent(false);
                features.SetTaskbarTransparent(false);
                Expect(Native.AccentWrites == 2, "Disable must restore exactly once");
                Expect(Native.LastPolicy.AccentState == 3 && Native.LastPolicy.GradientColor == 123,
                    "Disable must preserve the original policy");
            }
            Expect(Native.AccentWrites == 2, "Disposal after disable must not reset again");
            Console.WriteLine("PASS: enable/refresh/disable produces no repeated accent or frame writes");

            Native.Reset(true);
            XamlTaskbarEngine.EnableCalls = XamlTaskbarEngine.RestoreCalls = 0;
            using (DesktopFeatures features = new DesktopFeatures())
            {
                features.SetTaskbarTransparent(true);
                for (int i = 0; i < 50; i++)
                {
                    features.Refresh();
                    features.SetTaskbarTransparent(true);
                }
                Expect(features.TaskbarTransparent, "XAML must route through the dedicated engine");
                Expect(XamlTaskbarEngine.EnableCalls == 1, "XAML engine must not be called by periodic refresh");
                Expect(Native.AccentWrites == 0 && Native.PositionWrites == 0,
                    "XAML must not use the legacy accent or frame APIs");
                features.TaskbarRecreated();
                Expect(XamlTaskbarEngine.EnableCalls == 2, "Explorer recreation must reconnect XAML once");
                features.SetTaskbarTransparent(false);
                Expect(XamlTaskbarEngine.RestoreCalls == 1, "Disabling XAML restores the saved fills once");
            }
            Expect(Native.AccentWrites == 0, "XAML never falls back to unsupported accent requests");
            Console.WriteLine("PASS: XAML uses the dedicated engine once and restores when disabled");

            Native.Reset(false);
            Rectangle screen = new Rectangle(0, 0, 1920, 1080);
            Expect(DesktopFeatures.FindDesktopParent() == Native.Progman,
                "Hidden WorkerW windows must not be selected as the desktop host");
            for (int i = 0; i < 50; i++)
                DesktopFeatures.AttachOverlayToDesktop(Native.Overlay, screen);
            Expect(Native.WorkerMessages == 0, "Desktop overlay must not create wallpaper workers");
            Expect(Native.PositionWrites == 0, "Stable desktop attachment must not move/show/reset frames");
            Native.OverlayStyle = Native.WS_CHILD;
            Native.OverlayOwner = IntPtr.Zero;
            Native.DesktopPrevious = Native.Tray;
            DesktopFeatures.AttachOverlayToDesktop(Native.Overlay, screen);
            Expect((Native.OverlayStyle & Native.WS_CHILD) == 0 &&
                (Native.OverlayStyle & Native.WS_POPUP) != 0, "Surface must be a layered popup, not a child");
            Expect(Native.OverlayOwner == Native.Progman && Native.LastAfter == Native.Tray,
                "Popup must be owned by desktop and inserted below ordinary apps");
            for (int i = 0; i < 50; i++)
                DesktopFeatures.AttachOverlayToDesktop(Native.Overlay, screen);
            Expect(Native.PositionWrites == 1, "Repaired surface must not churn the z-order");
            Native.DesktopRaised = true;
            Native.DesktopPrevious = Native.Overlay;
            DesktopFeatures.AttachOverlayToDesktop(Native.Overlay, screen);
            Expect(!Native.DesktopRaised && Native.DesktopLowerings == 1,
                "A desktop owner raised by title editing must be lowered beneath ordinary apps");
            for (int i = 0; i < 50; i++) DesktopFeatures.AttachOverlayToDesktop(Native.Overlay, screen);
            Expect(Native.DesktopLowerings == 1 && Native.PositionWrites == 3,
                "Repairing activation must settle without repeated desktop or overlay movement");
            Expect((Native.LastFlags & Native.SWP_NOOWNERZORDER) != 0,
                "Placing the overlay must not raise its owner chain");
            Native.OverlayExtendedStyle = 8;
            DesktopFeatures.AttachOverlayToDesktop(Native.Overlay, screen);
            Expect(Native.OverlayExtendedStyle == 0 && Native.TopmostRemovals == 1,
                "A stale TopMost flag must be explicitly removed, even when bounds and owner look correct");
            Console.WriteLine("PASS: stable desktop refresh avoids WorkerW and window-position churn");
            CachedDesktopHost();
            DesktopIconRefresh();
            PartialTaskbarRestore();
            DesktopIconCaptureTiming();
        }

        private static void PartialTaskbarRestore()
        {
            Native.Reset(false);
            Native.SecondaryPresent = Native.FailSecondaryAccent = true;
            var features = new DesktopFeatures();
            features.SetTaskbarTransparent(true);
            Expect(!features.TaskbarTransparent && Native.AccentWrites == 2,
                "A rejected secondary taskbar must report partial failure");
            Expect(Native.PrimaryPolicy.AccentState == Native.ACCENT_ENABLE_TRANSPARENTGRADIENT,
                "The primary taskbar must have changed before the secondary failure");
            features.Dispose();
            Expect(Native.PrimaryPolicy.AccentState == 3 && Native.PrimaryPolicy.GradientColor == 123,
                "Exit must restore a changed primary taskbar even when the overall request failed");
            Expect(Native.AccentWrites == 4, "Exit must attempt restoration for both captured taskbars");
            features.Dispose();
            Expect(Native.AccentWrites == 4, "Repeated disposal must not repeat completed restoration");
            Console.WriteLine("PASS: partial taskbar failure still restores every captured policy on exit");
        }

        private static void DesktopIconCaptureTiming()
        {
            foreach (bool initiallyVisible in new[] { true, false })
            {
                Native.Reset(false);
                Native.IconsVisible = initiallyVisible;
                var features = new DesktopFeatures();
                features.SetDesktopIconsHidden(false);
                Native.IconsVisible = !initiallyVisible; // Explorer changes while our feature is inactive.
                features.SetDesktopIconsHidden(false);
                Expect(Native.IconsVisible == !initiallyVisible && Native.IconVisibilityWrites == 0,
                    "An inactive feature must not capture or overwrite Explorer visibility");
                features.SetDesktopIconsHidden(true);
                Expect(!Native.IconsVisible, "Enabling hiding must hide the current icon view");
                features.SetDesktopIconsHidden(false);
                Expect(Native.IconsVisible == !initiallyVisible,
                    "Disabling must restore the state immediately before enabling, not the startup state");
                Native.IconsVisible = initiallyVisible;
                features.SetDesktopIconsHidden(true);
                features.Dispose();
                Expect(Native.IconsVisible == initiallyVisible,
                    "Every hide cycle must capture a fresh state and restore it on exit");
            }
            Console.WriteLine("PASS: desktop icon state is captured only while enabling, including repeated hide cycles");
        }

        private static void MeasureRefreshWork()
        {
            Native.Reset(false);
            DesktopFeatures.FindDesktopParent();
            Native.WindowEnumerations = 0;
            for (int i = 0; i < 50; i++)
                DesktopFeatures.AttachOverlayToDesktop(Native.Overlay, new Rectangle(0, 0, 1920, 1080));
            Console.WriteLine("MEASURE desktop_refreshes=50 full_window_enumerations=" + Native.WindowEnumerations);
            using (var features = new DesktopFeatures())
            {
                features.SetDesktopIconsHidden(true);
                Native.IconVisibilityWrites = 0;
                for (int i = 0; i < 50; i++) features.Refresh();
                Console.WriteLine("MEASURE hidden_icon_refreshes=50 visibility_writes=" + Native.IconVisibilityWrites);
            }
        }

        private static void CachedDesktopHost()
        {
            Native.Reset(false);
            using (var features = new DesktopFeatures())
            {
                features.TaskbarRecreated();
                Expect(DesktopFeatures.FindDesktopParent() == Native.Progman, "The initial visible desktop host must be found");
                Native.WindowEnumerations = 0;
                for (int i = 0; i < 50; i++)
                    DesktopFeatures.AttachOverlayToDesktop(Native.Overlay, new Rectangle(0, 0, 1920, 1080));
                Expect(Native.WindowEnumerations == 50,
                    "Stable refresh must retain z-order checks without rediscovering the desktop host");
                Native.DefViewHost = Native.Worker;
                Native.WorkerVisible = true;
                Expect(DesktopFeatures.FindDesktopParent() == Native.Worker,
                    "Moving the desktop view must invalidate a still-live previous host");
                Native.WorkerVisible = false;
                Native.DefViewHost = Native.Progman;
                Expect(DesktopFeatures.FindDesktopParent() == Native.Progman,
                    "A cached host becoming hidden must be replaced by the visible desktop host");
                Native.WindowEnumerations = 0;
                features.TaskbarRecreated();
                DesktopFeatures.FindDesktopParent();
                Expect(Native.WindowEnumerations == 1,
                    "Explorer recreation must rediscover the host even with taskbar transparency disabled");
            }
            Console.WriteLine("PASS: desktop-host reuse halves steady attachment enumerations and recovers after host changes");
        }

        private static void DesktopIconRefresh()
        {
            Native.Reset(false);
            using (var features = new DesktopFeatures())
            {
                features.SetDesktopIconsHidden(true);
                Expect(!Native.IconsVisible && Native.IconVisibilityWrites == 1, "Enabling must hide visible desktop icons");
                for (int i = 0; i < 50; i++) features.Refresh();
                Expect(Native.IconVisibilityWrites == 1, "Stable hidden icons must not receive repeated visibility writes");
                Native.IconsVisible = true;
                features.Refresh();
                Expect(!Native.IconsVisible && Native.IconVisibilityWrites == 2, "Externally restored icons must be hidden again");
                Native.DefViewHost = Native.Worker;
                Native.WorkerVisible = true;
                Native.IconsVisible = true;
                features.TaskbarRecreated();
                features.Refresh();
                Expect(!Native.IconsVisible && Native.IconVisibilityWrites == 3, "A replacement desktop host must receive the requested icon state");
                features.SetDesktopIconsHidden(false);
                Expect(Native.IconsVisible, "Disabling must restore originally visible icons");
            }
            Native.Reset(false);
            Native.IconsVisible = false;
            using (var features = new DesktopFeatures())
            {
                features.SetDesktopIconsHidden(true);
                features.Refresh();
                features.SetDesktopIconsHidden(false);
                Expect(!Native.IconsVisible && Native.IconVisibilityWrites == 0, "Originally hidden icons must stay hidden without redundant writes");
            }
            Console.WriteLine("PASS: desktop-icon refresh writes only changed visibility and preserves the original state");
        }
    }

    internal sealed class XamlTaskbarEngine : IDisposable
    {
        public static int EnableCalls, RestoreCalls;
        private readonly Action<bool, string> _changed;
        public XamlTaskbarEngine(Action<bool, string> changed) { _changed = changed; }
        public void Apply(bool enabled, System.Collections.Generic.List<IntPtr> taskbars)
        {
            if (enabled) EnableCalls++; else RestoreCalls++;
            _changed(enabled, enabled ? "XAML test connected" : "disabled");
        }
        public void Dispose() { }
        public void ResetConnection() { }
    }

    internal static class Native
    {
        public static readonly IntPtr Tray = new IntPtr(1), Xaml = new IntPtr(2),
            Progman = new IntPtr(3), DefView = new IntPtr(4), Worker = new IntPtr(5), Overlay = new IntPtr(6), App = new IntPtr(7), IconView = new IntPtr(8), SecondaryTray = new IntPtr(9);
        public static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
        public const int ACCENT_DISABLED = 0, ACCENT_ENABLE_TRANSPARENTGRADIENT = 2, WCA_ACCENT_POLICY = 19;
        public const int GWL_STYLE = -16, WS_CHILD = 0x40000000, WS_POPUP = unchecked((int)0x80000000);
        public const int GWLP_HWNDPARENT = -8;
        public const uint GW_HWNDPREV = 3, GW_OWNER = 4;
        public static int OverlayStyle;
        public static int OverlayExtendedStyle, TopmostRemovals;
        public static IntPtr OverlayOwner, DesktopPrevious, LastAfter;
        public static bool DesktopRaised;
        public static int DesktopLowerings;
        public static uint LastFlags;
        public const uint SW_HIDE = 0, SW_SHOW = 5, SMTO_ABORTIFHUNG = 2,
            SWP_NOACTIVATE = 16, SWP_FRAMECHANGED = 32, SWP_SHOWWINDOW = 64, GW_HWNDNEXT = 2;
        public const uint SWP_NOMOVE = 2, SWP_NOSIZE = 1, SWP_NOOWNERZORDER = 512;
        public static int AccentWrites, PositionWrites, WorkerMessages;
        public static int WindowEnumerations, IconVisibilityWrites;
        public static IntPtr DefViewHost;
        public static bool WorkerVisible, IconsVisible;
        private static bool _xaml;
        public static ACCENTPOLICY LastPolicy, PrimaryPolicy;
        public static bool SecondaryPresent, FailSecondaryAccent;
        public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr ignored);
        [StructLayout(LayoutKind.Sequential)]
        public struct ACCENTPOLICY { public int AccentState, AccentFlags, GradientColor, AnimationId; }
        public struct WINDOWCOMPOSITIONATTRIBDATA { public int Attribute; public IntPtr Data; public int SizeOfData; }
        public struct POINT { public int x, y; public POINT(int px, int py) { x = px; y = py; } }
        public struct RECT { public int left, top, right, bottom; }
        public static void Reset(bool xaml)
        {
            _xaml = xaml; AccentWrites = PositionWrites = WorkerMessages = 0;
            OverlayStyle = WS_POPUP; OverlayOwner = Progman; DesktopPrevious = Overlay;
            DesktopRaised = false; DesktopLowerings = 0;
            OverlayExtendedStyle = TopmostRemovals = 0;
            WindowEnumerations = IconVisibilityWrites = 0;
            DefViewHost = Progman; WorkerVisible = false; IconsVisible = true;
            SecondaryPresent = FailSecondaryAccent = false;
            PrimaryPolicy = new ACCENTPOLICY { AccentState = 3, GradientColor = 123 };
        }
        public static IntPtr FindWindow(string name, string title)
        {
            return name == "Shell_TrayWnd" ? Tray : name == "Shell_SecondaryTrayWnd" && SecondaryPresent ? SecondaryTray :
                name == "Progman" ? Progman : IntPtr.Zero;
        }
        public static IntPtr FindWindowEx(IntPtr parent, IntPtr after, string name, string title)
        {
            if (parent == DefViewHost && name == "SHELLDLL_DefView") return DefView;
            if (parent == DefView && name == "SysListView32") return IconView;
            if (parent == IntPtr.Zero && after == Progman && name == "WorkerW") return Worker;
            return IntPtr.Zero;
        }
        public static bool EnumWindows(EnumWindowsProc action, IntPtr ignored)
        {
            WindowEnumerations++;
            foreach (IntPtr handle in DesktopRaised ? new [] { Worker, Tray, Overlay, Progman, App } : new [] { Worker, Tray, App, Overlay, Progman })
                if (!action(handle, ignored)) break;
            return true;
        }
        public static bool EnumChildWindows(IntPtr parent, EnumWindowsProc action, IntPtr ignored)
        {
            if (_xaml && parent == Tray) action(Xaml, ignored);
            return true;
        }
        public static bool EnumThreadWindows(uint thread, EnumWindowsProc action, IntPtr ignored) { return true; }
        public static int GetClassName(IntPtr hwnd, StringBuilder name, int capacity)
        {
            name.Append(hwnd == Tray ? "Shell_TrayWnd" : hwnd == SecondaryTray ? "Shell_SecondaryTrayWnd" : hwnd == Xaml
                ? "Windows.UI.Composition.DesktopWindowContentBridge" : hwnd == Progman ? "Progman" : hwnd == App ? "Chrome_WidgetWin_1" : "WorkerW");
            return name.Length;
        }
        public static bool GetWindowCompositionAttribute(IntPtr hwnd, ref WINDOWCOMPOSITIONATTRIBDATA data)
        {
            Marshal.StructureToPtr(hwnd == Tray ? PrimaryPolicy :
                new ACCENTPOLICY { AccentState = 3, GradientColor = 123 }, data.Data, false);
            return true;
        }
        public static bool SetWindowCompositionAttribute(IntPtr hwnd, ref WINDOWCOMPOSITIONATTRIBDATA data)
        {
            if (hwnd != Tray && hwnd != SecondaryTray) throw new Exception("Taskbar children must not be modified");
            AccentWrites++;
            if (hwnd == SecondaryTray && FailSecondaryAccent) return false;
            LastPolicy = (ACCENTPOLICY)Marshal.PtrToStructure(data.Data, typeof(ACCENTPOLICY));
            if (hwnd == Tray) PrimaryPolicy = LastPolicy;
            return true;
        }
        public static bool IsWindow(IntPtr hwnd) { return true; }
        public static bool IsWindowVisible(IntPtr hwnd)
        { return hwnd == Worker ? WorkerVisible : hwnd == IconView ? IconsVisible : true; }
        public static bool ShowWindow(IntPtr hwnd, uint state)
        {
            if (hwnd == IconView) { IconVisibilityWrites++; IconsVisible = state != SW_HIDE; }
            return true;
        }
        public static IntPtr GetShellWindow() { return Progman; }
        public static IntPtr GetDesktopWindow() { return new IntPtr(99); }
        public static IntPtr GetWindow(IntPtr hwnd, uint command)
        {
            if (hwnd == Overlay && command == GW_OWNER) return OverlayOwner;
            if (hwnd == Progman && command == GW_HWNDPREV) return DesktopPrevious;
            return IntPtr.Zero;
        }
        public static IntPtr GetParent(IntPtr hwnd) { return hwnd == Overlay ? Progman : IntPtr.Zero; }
        public static int GetWindowLongStyle(IntPtr hwnd, int index)
        { return hwnd == Overlay ? (index == GWL_STYLE ? OverlayStyle : OverlayExtendedStyle) : 0; }
        public static int SetWindowLongStyle(IntPtr hwnd, int index, int style)
        { if (index == GWL_STYLE) OverlayStyle = style; return 0; }
        public static IntPtr SetWindowLongPointer(IntPtr hwnd, int index, IntPtr owner)
        { OverlayOwner = owner; return IntPtr.Zero; }
        public static IntPtr SetParent(IntPtr hwnd, IntPtr parent) { return IntPtr.Zero; }
        public static bool ScreenToClient(IntPtr hwnd, ref POINT point) { return true; }
        public static bool GetWindowRect(IntPtr hwnd, out RECT rect)
        {
            rect = new RECT { left = 0, top = 0, right = 1920, bottom = 1080 }; return true;
        }
        public static bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags)
        {
            PositionWrites++;
            if (hwnd == Overlay && after == new IntPtr(-2))
            { TopmostRemovals++; OverlayExtendedStyle &= ~8; return true; }
            if (hwnd == Progman) { DesktopLowerings++; DesktopRaised = false; DesktopPrevious = App; return true; }
            LastAfter = after; LastFlags = flags; DesktopPrevious = Overlay; return true;
        }
        public static IntPtr SendMessageTimeoutPtr(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp, uint flags,
            uint timeout, out IntPtr result)
        {
            WorkerMessages++; result = IntPtr.Zero; return new IntPtr(1);
        }
    }
}
