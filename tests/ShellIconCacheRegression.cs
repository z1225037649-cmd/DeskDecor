using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using DeskDecor;

internal static class ShellIconCacheRegression
{
    private static string _root;
    private static int _caseNumber;
    private static int _passed;
    private static int _failed;

    private static void Expect(bool condition, string message)
    { if (!condition) throw new Exception(message); }

    private static string FixturePath(string name)
    {
        string folder = Path.Combine(_root, (++_caseNumber).ToString());
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, name);
    }

    private static Bitmap Solid(Color color, int size)
    {
        var image = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics graphics = Graphics.FromImage(image)) graphics.Clear(color);
        return image;
    }

    private static Color FixtureColor(string path)
    {
        if (Directory.Exists(path)) return Color.Orange;
        if (!File.Exists(path)) return Color.Gray;
        string value = File.ReadAllText(path);
        if (value.StartsWith("a", StringComparison.Ordinal)) return Color.Red;
        if (value.StartsWith("g", StringComparison.Ordinal)) return Color.Green;
        return Color.Blue;
    }

    private sealed class Loader
    {
        private readonly Dictionary<string, Dictionary<int, int>> _calls =
            new Dictionary<string, Dictionary<int, int>>(StringComparer.OrdinalIgnoreCase);

        public Bitmap Load(string path, int size, bool hideShortcutArrows)
        {
            Dictionary<int, int> sizes;
            if (!_calls.TryGetValue(path, out sizes))
            {
                sizes = new Dictionary<int, int>();
                _calls.Add(path, sizes);
            }
            int calls;
            sizes.TryGetValue(size, out calls);
            sizes[size] = calls + 1;
            return Solid(FixtureColor(path), size);
        }

        public int Calls(string path, int size)
        {
            Dictionary<int, int> sizes;
            int calls;
            return _calls.TryGetValue(path, out sizes) && sizes.TryGetValue(size, out calls) ? calls : 0;
        }

        public int Calls(string path)
        {
            Dictionary<int, int> sizes;
            if (!_calls.TryGetValue(path, out sizes)) return 0;
            int total = 0;
            foreach (int calls in sizes.Values) total += calls;
            return total;
        }
    }

    private static void ExpectColor(Bitmap image, Color expected, string message)
    { Expect(image.GetPixel(image.Width / 2, image.Height / 2).ToArgb() == expected.ToArgb(), message); }

    private static void ExpectDisposed(Bitmap image, string message)
    {
        bool disposed = false;
        try { image.GetPixel(0, 0); }
        catch (ArgumentException) { disposed = true; }
        catch (ObjectDisposedException) { disposed = true; }
        Expect(disposed, message);
    }

    private static void Run(string title, Action test)
    {
        try { test(); _passed++; Console.WriteLine("PASS: " + title); }
        catch (Exception error) { _failed++; Console.Error.WriteLine("FAIL: " + title + " :: " + error.Message); }
    }

    private static void NativePixels()
    {
        string path = FixturePath("icon.lnk");
        File.WriteAllText(path, "a");
        using (var cache = new ShellIconCache(delegate(string ignored)
        {
            var image = new Bitmap(4, 4, PixelFormat.Format32bppArgb);
            image.SetPixel(1, 1, Color.FromArgb(255, 35, 97, 151));
            image.SetPixel(2, 1, Color.FromArgb(96, 0, 0, 0));
            return image;
        }))
        {
            Bitmap rendered = cache.GetScaled(path, 4);
            Expect(rendered.Width == 4 && rendered.Height == 4, "Display icons must have exactly the requested dimensions, without outline padding");
            Expect(rendered.GetPixel(1, 1).ToArgb() == Color.FromArgb(255, 35, 97, 151).ToArgb(), "Native opaque colours must remain unchanged");
            Expect(rendered.GetPixel(2, 1).A == 96, "Native partial transparency must remain unchanged");
            for (int y = 0; y < 4; y++)
                for (int x = 0; x < 4; x++)
                    if (!(y == 1 && (x == 1 || x == 2)))
                        Expect(rendered.GetPixel(x, y).A == 0, "Transparent pixels must not acquire a dark outline or shadow");
            Bitmap larger = cache.GetScaled(path, 8);
            Expect(larger.Width == 8 && larger.Height == 8, "Scaled variants must also retain the requested dimensions");
        }
    }

    private static void CacheReuse()
    {
        string path = FixturePath("cached.lnk");
        File.WriteAllText(path, "a");
        var loader = new Loader();
        using (var cache = new ShellIconCache(loader.Load))
        {
            Bitmap small = cache.GetScaled(path, 4);
            Bitmap large = cache.GetScaled(path, 8);
            Expect(ReferenceEquals(small, cache.GetScaled(path.ToUpperInvariant(), 4)), "Icon cache keys must ignore path case");
            Expect(ReferenceEquals(large, cache.GetScaled(path, 8)), "Repeated paints must reuse the same size variant");
            Expect(small.Size == new Size(4, 4) && large.Size == new Size(8, 8), "The loader must receive each exact requested size");
            Expect(!ReferenceEquals(small, large) && loader.Calls(path, 4) == 1 && loader.Calls(path, 8) == 1,
                "Each path and size pair must load exactly once");
            Expect(!cache.RefreshChanged() && !cache.RefreshChanged(), "Stable files must not trigger redraw invalidation");
            Expect(loader.Calls(path) == 2, "Polling stable metadata must not re-extract either size");
        }
    }

    private static void TimestampInvalidation()
    {
        string path = FixturePath("changed.lnk");
        string other = Path.Combine(Path.GetDirectoryName(path), "changed.lnk.other");
        File.WriteAllText(path, "a");
        File.WriteAllText(other, "g");
        DateTime oldTime = File.GetLastWriteTimeUtc(path);
        var loader = new Loader();
        using (var cache = new ShellIconCache(loader.Load))
        {
            Bitmap small = cache.GetScaled(path, 4);
            Bitmap large = cache.GetScaled(path, 8);
            Bitmap unrelated = cache.GetScaled(other, 4);
            File.WriteAllText(path, "b");
            File.SetLastWriteTimeUtc(path, oldTime.AddSeconds(10));
            Expect(cache.RefreshChanged(), "A same-length shortcut edit must invalidate its cached icon by timestamp");
            ExpectDisposed(small, "The invalidated small variant must be released");
            ExpectDisposed(large, "Every invalidated size variant must be released");
            Expect(ReferenceEquals(unrelated, cache.GetScaled(other, 4)), "Invalidating one exact path must preserve an unrelated path with the same prefix");
            Bitmap replacement = cache.GetScaled(path, 4);
            ExpectColor(replacement, Color.Blue, "The next paint must use the changed shortcut's new source pixels");
            Expect(!ReferenceEquals(small, replacement) && !ReferenceEquals(large, cache.GetScaled(path, 8)), "Changed shortcuts must not reuse any stale scaled variant");
            Expect(loader.Calls(path, 4) == 2 && loader.Calls(path, 8) == 2 && loader.Calls(other) == 1,
                "Only the changed path must reload, once for each requested size");
            Expect(!cache.RefreshChanged(), "A newly loaded, unchanged shortcut must settle without repeated invalidations");
        }
    }

    private static void LengthInvalidation()
    {
        string path = FixturePath("length.lnk");
        File.WriteAllText(path, "a");
        DateTime oldTime = File.GetLastWriteTimeUtc(path);
        var loader = new Loader();
        using (var cache = new ShellIconCache(loader.Load))
        {
            cache.GetScaled(path, 4);
            File.WriteAllText(path, "gggg");
            File.SetLastWriteTimeUtc(path, oldTime);
            Expect(cache.RefreshChanged(), "A file length change must invalidate an icon even when its timestamp is retained");
            ExpectColor(cache.GetScaled(path, 4), Color.Green, "A length-only change must load the new icon pixels");
            Expect(loader.Calls(path) == 2, "A changed file must reload once");
        }
    }

    private static void MissingPaths()
    {
        string path = FixturePath("appears.lnk");
        var loader = new Loader();
        using (var cache = new ShellIconCache(loader.Load))
        {
            Bitmap missing = cache.GetScaled(path, 4);
            ExpectColor(missing, Color.Gray, "A missing fixture must use the fake placeholder");
            Expect(!cache.RefreshChanged(), "A still-missing file must not invalidate repeatedly");
            File.WriteAllText(path, "b");
            Expect(cache.RefreshChanged(), "A formerly missing shortcut must invalidate the cached placeholder when created");
            ExpectDisposed(missing, "Replacing a placeholder must release its scaled bitmap");
            Bitmap present = cache.GetScaled(path, 4);
            ExpectColor(present, Color.Blue, "A created shortcut must show its actual icon instead of the stale placeholder");
            File.Delete(path);
            Expect(cache.RefreshChanged(), "Deleting a cached shortcut must invalidate its former image");
            ExpectDisposed(present, "A disappeared shortcut's old bitmap must be released");
            ExpectColor(cache.GetScaled(path, 4), Color.Gray, "A disappeared shortcut must no longer display its old source pixels");
            Expect(!cache.RefreshChanged() && loader.Calls(path) == 3, "Missing/create/delete transitions must settle without repeated reloads");
        }
    }

    private static void FileDirectoryTransitions()
    {
        string path = FixturePath("kind");
        File.WriteAllText(path, string.Empty);
        DateTime oldTime = File.GetLastWriteTimeUtc(path);
        var loader = new Loader();
        using (var cache = new ShellIconCache(loader.Load))
        {
            ExpectColor(cache.GetScaled(path, 4), Color.Blue, "The initial zero-length file must load as a file");
            File.Delete(path);
            Directory.CreateDirectory(path);
            Directory.SetLastWriteTimeUtc(path, oldTime);
            Expect(cache.RefreshChanged(), "Changing a zero-length file into a same-timestamp directory must invalidate its icon");
            ExpectColor(cache.GetScaled(path, 4), Color.Orange, "The directory transition must display directory pixels");
            Directory.Delete(path);
            File.WriteAllText(path, string.Empty);
            File.SetLastWriteTimeUtc(path, oldTime);
            Expect(cache.RefreshChanged(), "Changing a directory back into a same-timestamp zero-length file must invalidate its icon");
            ExpectColor(cache.GetScaled(path, 4), Color.Blue, "The file transition must not retain the directory pixels");
            Expect(loader.Calls(path) == 3 && !cache.RefreshChanged(), "Type transitions must reload once per changed state");
        }
    }

    private static void Disposal()
    {
        string path = FixturePath("disposed.lnk");
        File.WriteAllText(path, "a");
        var cache = new ShellIconCache(new Loader().Load);
        Bitmap small = cache.GetScaled(path, 4);
        Bitmap large = cache.GetScaled(path, 8);
        cache.Dispose();
        ExpectDisposed(small, "Disposing the cache must release its small image");
        ExpectDisposed(large, "Disposing the cache must release its large image");
    }

    private static void RemovedEntries()
    {
        string removedPath = FixturePath("removed.lnk");
        string keptPath = FixturePath("kept.lnk");
        File.WriteAllText(removedPath, "a");
        File.WriteAllText(keptPath, "g");
        var loader = new Loader();
        using (var cache = new ShellIconCache(loader.Load))
        {
            Bitmap removedSmall = cache.GetScaled(removedPath, 4);
            Bitmap removedLarge = cache.GetScaled(removedPath, 8);
            Bitmap kept = cache.GetScaled(keptPath, 4);
            cache.RetainPaths(new[] { keptPath.ToUpperInvariant(), keptPath });
            ExpectDisposed(removedSmall, "Removing an entry must release its small icon");
            ExpectDisposed(removedLarge, "Removing an entry must release its large icon");
            File.WriteAllText(removedPath, "changed after removal");
            Expect(!cache.RefreshChanged(), "An unreferenced path must no longer participate in periodic icon refresh");
            Expect(object.ReferenceEquals(kept, cache.GetScaled(keptPath, 4)) && loader.Calls(keptPath) == 1,
                "Retained shared/case-insensitive paths must keep their cached images");
            ExpectColor(cache.GetScaled(removedPath, 4), Color.Blue, "Adding a removed path again must load fresh content");
            Expect(loader.Calls(removedPath, 4) == 2 && loader.Calls(removedPath, 8) == 1,
                "Re-adding an entry must reload only the requested size");
            cache.RetainPaths(new string[0]);
            ExpectDisposed(kept, "Clearing all entries must release all cached images");
            Expect(!cache.RefreshChanged(), "An empty cache must perform no stale-path refresh");
        }
    }

    private static void ShortcutArrowPreference()
    {
        string path = FixturePath("arrows.lnk");
        string other = Path.Combine(Path.GetDirectoryName(path), "other.lnk");
        File.WriteAllText(path, "a");
        File.WriteAllText(other, "g");
        int loads = 0;
        using (var cache = new ShellIconCache(delegate(string ignored, int size, bool hideArrows)
        {
            loads++;
            return Solid(hideArrows ? Color.Green : Color.Blue, size);
        }))
        {
            Expect(!cache.HideShortcutArrows, "Shortcut arrows must be shown by default");
            Bitmap small = cache.GetScaled(path, 4);
            Bitmap large = cache.GetScaled(path, 8);
            Bitmap unrelated = cache.GetScaled(other, 4);
            ExpectColor(small, Color.Blue, "The loader must receive the default arrow preference");
            cache.HideShortcutArrows = false;
            Expect(ReferenceEquals(small, cache.GetScaled(path, 4)) && loads == 3,
                "Assigning the current preference must preserve cached images");

            cache.HideShortcutArrows = true;
            Expect(loads == 3, "Changing the arrow preference must defer extraction until the next request");
            ExpectDisposed(small, "Changing the arrow preference must release the small variant");
            ExpectDisposed(large, "Changing the arrow preference must release every size variant");
            ExpectDisposed(unrelated, "Changing the arrow preference must invalidate every cached path");
            Bitmap hiddenSmall = cache.GetScaled(path, 4);
            Bitmap hiddenLarge = cache.GetScaled(path, 8);
            Bitmap hiddenOther = cache.GetScaled(other, 4);
            ExpectColor(hiddenSmall, Color.Green, "Reloads must receive the hidden-arrow preference");
            ExpectColor(hiddenLarge, Color.Green, "Every size must receive the hidden-arrow preference");
            ExpectColor(hiddenOther, Color.Green, "Every path must receive the hidden-arrow preference");
            cache.HideShortcutArrows = true;
            Expect(ReferenceEquals(hiddenSmall, cache.GetScaled(path.ToUpperInvariant(), 4)) && loads == 6,
                "Reassigning the hidden-arrow preference must preserve the new cache");

            cache.HideShortcutArrows = false;
            ExpectDisposed(hiddenSmall, "Showing arrows again must release the hidden-arrow variant");
            ExpectDisposed(hiddenLarge, "Showing arrows again must release all hidden-arrow sizes");
            ExpectDisposed(hiddenOther, "Showing arrows again must release all hidden-arrow paths");
            ExpectColor(cache.GetScaled(path, 4), Color.Blue, "The next request must receive the restored arrow preference");
            Expect(loads == 7 && !cache.RefreshChanged(), "Restoring arrows must reload only requested images and settle");
        }
    }

    private static void ResizedSourceOwnership()
    {
        string path = FixturePath("resized.lnk");
        File.WriteAllText(path, "a");
        Bitmap source = null;
        Bitmap fitted;
        using (var cache = new ShellIconCache(delegate(string ignored)
        {
            source = Solid(Color.Red, 6);
            return source;
        }))
        {
            fitted = cache.GetScaled(path, 4);
            Expect(fitted.Size == new Size(4, 4), "A size-independent source must be fitted to the requested dimensions");
            ExpectColor(fitted, Color.Red, "Fitting must retain the source colours");
            ExpectDisposed(source, "Fitting a source must release the original bitmap after copying it");
            Expect(ReferenceEquals(fitted, cache.GetScaled(path, 4)), "The fitted image must be reused on repeated paints");
        }
        ExpectDisposed(fitted, "Disposing the cache must release its fitted bitmap");
    }

    [STAThread]
    public static int Main()
    {
        string parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
        _root = Path.Combine(parent, "DeskDecor-shell-icons-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        try
        {
            Run("native icon colours and transparency remain unoutlined at the requested size", NativePixels);
            Run("case-insensitive per-size caches extract each requested size once", CacheReuse);
            Run("shortcut timestamp changes release all old sizes and retain unrelated icon caches", TimestampInvalidation);
            Run("same-timestamp file length changes reload the native icon", LengthInvalidation);
            Run("missing, created and removed shortcuts never retain stale placeholder or source images", MissingPaths);
            Run("same-timestamp file and directory transitions refresh the displayed icon", FileDirectoryTransitions);
            Run("disposing the icon cache releases every per-size bitmap", Disposal);
            Run("removed entries release all icon sizes and stop participating in refresh", RemovedEntries);
            Run("shortcut-arrow preference changes release all cached sizes and reload lazily", ShortcutArrowPreference);
            Run("fitting size-independent sources transfers and releases bitmap ownership", ResizedSourceOwnership);
            Console.WriteLine("RESULT: " + _passed + "/" + (_passed + _failed) + " icon-cache checks passed; fake image loader and temporary files only");
            return _failed == 0 ? 0 : 1;
        }
        finally
        {
            string resolved = Path.GetFullPath(_root);
            if (!string.Equals(Path.GetDirectoryName(resolved), parent, StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(resolved).StartsWith("DeskDecor-shell-icons-", StringComparison.Ordinal))
                throw new InvalidOperationException("Unexpected icon-test cleanup path");
            Directory.Delete(resolved, true);
        }
    }
}
