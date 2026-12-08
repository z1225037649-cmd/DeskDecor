using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using DeskDecor;

internal static class ShellIconNativeRegression
{
    private const string Prefix = "DeskDecor-shell-icon-native-";
    private static string _root;
    private static int _caseNumber, _passed, _failed;

    private static void Expect(bool condition, string message)
    { if (!condition) throw new Exception(message); }

    private static void Run(string title, Action test)
    {
        try { test(); _passed++; Console.WriteLine("PASS: " + title); }
        catch (Exception error) { _failed++; Console.Error.WriteLine("FAIL: " + title + " :: " + error.Message); }
    }

    private static string FixtureFolder()
    {
        string folder = Path.Combine(_root, (++_caseNumber).ToString());
        Directory.CreateDirectory(folder);
        return folder;
    }

    // A real 32-bit ICO: solid colours make the native extraction result unambiguous.
    private static void WriteIcon(string path, Color color)
    {
        const int size = 32, pixels = size * size * 4, mask = size * 4;
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)1);
            writer.Write((byte)size); writer.Write((byte)size); writer.Write((byte)0); writer.Write((byte)0);
            writer.Write((ushort)1); writer.Write((ushort)32); writer.Write(40 + pixels + mask); writer.Write(22);
            writer.Write(40); writer.Write(size); writer.Write(size * 2); writer.Write((ushort)1); writer.Write((ushort)32);
            writer.Write(0); writer.Write(pixels + mask); writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0);
            for (int i = 0; i < size * size; i++)
            { writer.Write(color.B); writer.Write(color.G); writer.Write(color.R); writer.Write((byte)255); }
            writer.Write(new byte[mask]);
        }
    }

    private static void CreateShortcut(string path, string target, string icon)
    {
        object shell = null, shortcut = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            shortcut = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
            shortcut.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { target });
            if (icon != null)
                shortcut.GetType().InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { icon + ",0" });
            shortcut.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, new object[0]);
        }
        finally
        {
            if (shortcut != null) Marshal.FinalReleaseComObject(shortcut);
            if (shell != null) Marshal.FinalReleaseComObject(shell);
        }
    }

    private static void Replace(string source, string destination)
    {
        DateTime oldTime = File.GetLastWriteTimeUtc(destination);
        File.Copy(Path.Combine(_root, source), destination, true);
        File.SetLastWriteTimeUtc(destination, oldTime.AddSeconds(10));
    }

    private static void ExpectColor(Bitmap image, Color expected, string message)
    {
        // Sample the upper-right interior, away from Explorer's lower-left arrow.
        int x = image.Width * 3 / 4, y = image.Height / 4;
        Color actual = image.GetPixel(x, y);
        // Shell scaling and premultiplied-alpha conversion can round a channel by a few units.
        bool matches = Math.Abs(actual.A - expected.A) <= 5 && Math.Abs(actual.R - expected.R) <= 5 &&
            Math.Abs(actual.G - expected.G) <= 5 && Math.Abs(actual.B - expected.B) <= 5;
        Expect(matches, message + "; expected " + expected.ToArgb().ToString("X8") +
            ", actual " + actual.ToArgb().ToString("X8"));
    }

    private static void ExpectDisposed(Bitmap image, string message)
    {
        try { image.GetPixel(0, 0); }
        catch (ArgumentException) { return; }
        catch (ObjectDisposedException) { return; }
        throw new Exception(message);
    }

    private static void ResourceReplacement(string mode, bool hideArrows)
    {
        string folder = FixtureFolder();
        string path = Path.Combine(folder, "entry.lnk"), target = Path.Combine(folder, "target.exe");
        File.Copy(Path.Combine(_root, "red.exe"), target);
        string icon = null;
        if (mode == "custom ico")
        {
            icon = Path.Combine(folder, "external.ico");
            File.Copy(Path.Combine(_root, "red.ico"), icon);
        }
        else if (mode == "custom exe")
        {
            icon = Path.Combine(folder, "external.exe");
            File.Copy(Path.Combine(_root, "red.exe"), icon);
        }
        CreateShortcut(path, target, icon);
        DateTime linkTime = File.GetLastWriteTimeUtc(path);
        using (var cache = new ShellIconCache())
        {
            cache.HideShortcutArrows = hideArrows;
            Bitmap small = cache.GetScaled(path, 32), large = cache.GetScaled(path, 48);
            ExpectColor(small, Color.Red, "The native source must initially supply red pixels");
            ExpectColor(large, Color.Red, "Every requested size must use the native source");
            Expect(!cache.RefreshChanged(), "Unchanged native resources must remain cached");
            Replace(mode == "custom ico" ? "blue.ico" : "blue.exe", icon ?? target);
            Expect(cache.RefreshChanged(), "Replacing the external resource must invalidate the shortcut");
            ExpectDisposed(small, "The old small native bitmap must be disposed");
            ExpectDisposed(large, "The old large native bitmap must be disposed");
            ExpectColor(cache.GetScaled(path, 32), Color.Blue, "Reloading must display the replacement's actual pixels");
            ExpectColor(cache.GetScaled(path, 48), Color.Blue, "Every cached size must display the replacement");
            Expect(!cache.RefreshChanged(), "Native resource replacement must settle after one reload");
        }
        Expect(File.GetLastWriteTimeUtc(path) == linkTime, "External resource changes must leave the shortcut timestamp unchanged");
    }

    private static void CustomIconFallback(bool missing, bool hideArrows)
    {
        string folder = FixtureFolder();
        string path = Path.Combine(folder, "entry.lnk"), target = Path.Combine(folder, "target.exe");
        string icon = Path.Combine(folder, "external.ico");
        File.Copy(Path.Combine(_root, "red.exe"), target);
        if (!missing) File.WriteAllText(icon, "not an icon");
        CreateShortcut(path, target, icon);
        DateTime linkTime = File.GetLastWriteTimeUtc(path);
        using (var cache = new ShellIconCache())
        {
            cache.HideShortcutArrows = hideArrows;
            Bitmap original = cache.GetScaled(path, 32);
            ExpectColor(original, Color.Red, "An unusable custom icon must fall back to the target's native icon");
            Replace("blue.exe", target);
            Expect(cache.RefreshChanged(), "Replacing the fallback target must invalidate the shortcut");
            ExpectDisposed(original, "Replacing the fallback target must release the old bitmap");
            ExpectColor(cache.GetScaled(path, 32), Color.Blue, "The fallback must display the replacement target's pixels");
            // Restoring the icon, and then making it invalid again, exercises both sources.
            File.Copy(Path.Combine(_root, "red.ico"), icon, true);
            Expect(cache.RefreshChanged(), "A restored custom icon must invalidate the target fallback");
            ExpectColor(cache.GetScaled(path, 32), Color.Red, "A restored custom icon must take precedence over the target");
            if (missing)
            {
                Expect(Path.GetFullPath(icon) == Path.Combine(folder, "external.ico"), "Unexpected icon fixture deletion path");
                File.Delete(icon);
            }
            else File.WriteAllText(icon, "invalid again");
            Expect(cache.RefreshChanged(), "An unavailable custom icon must invalidate its native bitmap");
            ExpectColor(cache.GetScaled(path, 32), Color.Blue, "The target fallback must recover after the custom icon disappears");
            Expect(!cache.RefreshChanged(), "Custom-icon fallback transitions must settle after one reload");
        }
        Expect(File.GetLastWriteTimeUtc(path) == linkTime, "Fallback transitions must not modify the shortcut");
    }

    private static void DependencyReadRecovery(bool afterInvalidation, bool hideArrows)
    {
        string folder = FixtureFolder();
        string path = Path.Combine(folder, "entry.lnk"), target = Path.Combine(folder, "target.exe");
        string icon = Path.Combine(folder, "external.ico");
        File.Copy(Path.Combine(_root, "red.exe"), target);
        File.Copy(Path.Combine(_root, "red.ico"), icon);
        CreateShortcut(path, target, icon);
        DateTime linkTime = File.GetLastWriteTimeUtc(path);
        using (var cache = new ShellIconCache())
        {
            cache.HideShortcutArrows = hideArrows;
            if (afterInvalidation)
            {
                ExpectColor(cache.GetScaled(path, 32), Color.Red, "The pre-lock native image must be valid");
                File.SetLastWriteTimeUtc(icon, File.GetLastWriteTimeUtc(icon).AddSeconds(10));
                Expect(cache.RefreshChanged(), "The fixture must force a dependency rebuild before locking");
            }
            Bitmap provisional;
            using (FileStream locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                provisional = cache.GetScaled(path, 32);
                for (int i = 0; i < 3; i++)
                    Expect(!cache.RefreshChanged(), "A continuing COM read failure must not discard native fallback images");
                Expect(ReferenceEquals(provisional, cache.GetScaled(path, 32)), "The locked-link fallback must remain cached");
            }
            Expect(cache.RefreshChanged(), "Unlocking must recover dependencies without a shortcut metadata change");
            ExpectDisposed(provisional, "Recovering dependency metadata must release the provisional native image");
            ExpectColor(cache.GetScaled(path, 32), Color.Red, "Unlocking must display the real custom icon");
            Replace("blue.ico", icon);
            Expect(cache.RefreshChanged(), "An icon update after recovery must still invalidate the shortcut");
            ExpectColor(cache.GetScaled(path, 32), Color.Blue, "An icon update after recovery must display fresh native pixels");
            Expect(!cache.RefreshChanged(), "Recovered native icons must settle after one reload");
        }
        Expect(File.GetLastWriteTimeUtc(path) == linkTime, "Unlocking must not modify the shortcut");
    }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length < 1 || args.Length > 2) throw new ArgumentException("Expected a temporary fixture root and optional --prepare");
        _root = Path.GetFullPath(args[0]).TrimEnd(Path.DirectorySeparatorChar);
        string name = Path.GetFileName(_root);
        Guid instance;
        if (!string.Equals(Path.GetDirectoryName(_root), Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase) || !name.StartsWith(Prefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(name.Substring(Prefix.Length), "N", out instance))
            throw new ArgumentException("Unexpected native icon fixture root");
        if (args.Length == 2)
        {
            if (args[1] != "--prepare") throw new ArgumentException("Unknown native icon fixture mode");
            WriteIcon(Path.Combine(_root, "red.ico"), Color.Red);
            WriteIcon(Path.Combine(_root, "blue.ico"), Color.Blue);
            File.WriteAllText(Path.Combine(_root, "TargetStub.cs"), "internal static class TargetStub { public static void Main() {} }");
            return 0;
        }
        foreach (bool hideArrows in new[] { false, true })
        {
            bool hidden = hideArrows;
            foreach (string mode in new[] { "custom ico", "custom exe", "target exe" })
            {
                string current = mode;
                Run(current + " replacement displays native pixels; hide arrows=" + hidden,
                    delegate { ResourceReplacement(current, hidden); });
            }
            foreach (bool missing in new[] { false, true })
            {
                bool absent = missing;
                Run((absent ? "missing" : "invalid") + " custom icon falls back and recovers; hide arrows=" + hidden,
                    delegate { CustomIconFallback(absent, hidden); });
            }
            foreach (bool afterInvalidation in new[] { false, true })
            {
                bool rebuild = afterInvalidation;
                Run("locked shortcut recovers native pixels; rebuild=" + rebuild + "; hide arrows=" + hidden,
                    delegate { DependencyReadRecovery(rebuild, hidden); });
            }
        }
        Console.WriteLine("RESULT: " + _passed + "/" + (_passed + _failed) +
            " native icon checks passed; temporary files only, no Explorer notifications or desktop changes");
        return _failed == 0 ? 0 : 1;
    }
}
