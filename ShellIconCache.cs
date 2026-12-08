using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Microsoft.Win32;

namespace DeskDecor
{
    // Shell icons include real folder/file-type artwork. Cache one bitmap per
    // path and display size so hover and dragging only redraw pixels, without
    // repeatedly calling into the shell. Each size is extracted by the shell at
    // its exact pixel size: resampling the 40 px system icon made icons soft.
    internal sealed class ShellIconCache : IDisposable
    {
        private readonly Dictionary<string, Entry> _entries =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        // Shortcut arrow overlays by pixel size; null records a failed load.
        private readonly Dictionary<int, Bitmap> _arrows = new Dictionary<int, Bitmap>();
        private readonly Func<string, int, bool, Bitmap> _loadSized;
        private readonly Func<string, Bitmap> _loadSource;
        private bool _hideShortcutArrows;

        public ShellIconCache() { _loadSized = LoadShellImage; }

        // A size-independent loader: its image is fitted to each requested size.
        internal ShellIconCache(Func<string, Bitmap> loadImage)
        {
            if (loadImage == null) throw new ArgumentNullException("loadImage");
            _loadSource = loadImage;
        }

        // Receives the path, the exact pixel size and whether shortcut arrows are hidden.
        internal ShellIconCache(Func<string, int, bool, Bitmap> loadImage)
        {
            if (loadImage == null) throw new ArgumentNullException("loadImage");
            _loadSized = loadImage;
        }

        // Changing the value releases every cached bitmap; the next paint reloads.
        public bool HideShortcutArrows
        {
            get { return _hideShortcutArrows; }
            set
            {
                if (_hideShortcutArrows == value) return;
                _hideShortcutArrows = value;
                Clear();
            }
        }

        // Returns a cached bitmap of exactly size x size pixels. The cache owns it.
        public Bitmap GetScaled(string path, int size)
        {
            if (size <= 0) throw new ArgumentOutOfRangeException("size");
            if (path == null) throw new ArgumentNullException("path");
            Entry entry;
            Bitmap image;
            bool known = _entries.TryGetValue(path, out entry);
            if (known && entry.Sizes.TryGetValue(size, out image)) return image;
            // Record metadata before the first load: a replacement during
            // extraction must still be detected on the next refresh.
            IconStamp stamp = known ? entry.Stamp : ReadStamp(path);
            Dictionary<string, IconStamp> dependencies = known ? entry.Dependencies : ReadDependencies(path);
            image = Load(path, size);
            if (!known)
            {
                entry = new Entry(stamp, dependencies);
                _entries.Add(path, entry);
            }
            entry.Sizes.Add(size, image);
            return image;
        }

        public bool RefreshChanged()
        {
            var changed = new List<string>();
            foreach (KeyValuePair<string, Entry> entry in _entries)
            {
                bool stale = !entry.Value.Stamp.Equals(ReadStamp(entry.Key));
                if (!stale && entry.Value.Dependencies == null)
                {
                    // A transient shortcut read failure must not freeze a fallback
                    // forever. Retry metadata only; discard images once reading
                    // succeeds, since they may have been loaded while locked.
                    stale = ReadDependencies(entry.Key) != null;
                }
                else if (!stale)
                    foreach (KeyValuePair<string, IconStamp> dependency in entry.Value.Dependencies)
                        if (!dependency.Value.Equals(ReadStamp(dependency.Key))) { stale = true; break; }
                if (stale) changed.Add(entry.Key);
            }
            foreach (string path in changed) Remove(path);
            return changed.Count != 0;
        }

        public void RetainPaths(IEnumerable<string> paths)
        {
            var retained = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
            var removed = new List<string>();
            foreach (string path in _entries.Keys)
                if (!retained.Contains(path)) removed.Add(path);
            foreach (string path in removed) Remove(path);
        }

        public void Dispose()
        {
            Clear();
            foreach (Bitmap arrow in _arrows.Values)
                if (arrow != null) arrow.Dispose();
            _arrows.Clear();
        }

        private Bitmap Load(string path, int size)
        {
            Bitmap image = _loadSized != null ? _loadSized(path, size, _hideShortcutArrows) : _loadSource(path);
            return Fit(image ?? SystemIcons.Application.ToBitmap(), size);
        }

        private void Remove(string path)
        {
            _entries[path].Release();
            _entries.Remove(path);
        }

        private void Clear()
        {
            foreach (Entry entry in _entries.Values) entry.Release();
            _entries.Clear();
        }

        private sealed class Entry
        {
            public readonly IconStamp Stamp;
            public readonly Dictionary<string, IconStamp> Dependencies;
            public readonly Dictionary<int, Bitmap> Sizes = new Dictionary<int, Bitmap>();

            public Entry(IconStamp stamp, Dictionary<string, IconStamp> dependencies)
            { Stamp = stamp; Dependencies = dependencies; }

            public void Release()
            {
                foreach (Bitmap image in Sizes.Values) image.Dispose();
                Sizes.Clear();
            }
        }

        private struct IconStamp : IEquatable<IconStamp>
        {
            public bool Exists, IsDirectory;
            public long LastWriteTicks, Length;

            public bool Equals(IconStamp other)
            {
                return Exists == other.Exists && IsDirectory == other.IsDirectory &&
                    LastWriteTicks == other.LastWriteTicks && Length == other.Length;
            }
        }

        // Resolve a shortcut's file dependencies once per readable cache entry.
        // Null means the read failed and should retry; an empty set is a valid
        // result. Successfully read links only check stamps on stable refreshes.
        private static Dictionary<string, IconStamp> ReadDependencies(string path)
        {
            var dependencies = new Dictionary<string, IconStamp>(StringComparer.OrdinalIgnoreCase);
            if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return dependencies;
            using (Shortcut link = Shortcut.Read(path))
            {
                if (link == null) return null;
                foreach (string dependency in new[] { link.IconFile, link.TargetFile })
                    if (!string.IsNullOrEmpty(dependency) && !string.Equals(path, dependency, StringComparison.OrdinalIgnoreCase))
                        dependencies[dependency] = ReadStamp(dependency);
            }
            return dependencies;
        }

        private static IconStamp ReadStamp(string path)
        {
            try
            {
                var file = new FileInfo(path);
                if (file.Exists) return new IconStamp { Exists = true,
                    LastWriteTicks = file.LastWriteTimeUtc.Ticks, Length = file.Length };
                var directory = new DirectoryInfo(path);
                if (directory.Exists) return new IconStamp { Exists = true, IsDirectory = true,
                    LastWriteTicks = directory.LastWriteTimeUtc.Ticks };
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            catch (System.Security.SecurityException) { }
            return new IconStamp();
        }

        // Returns an exact-size image as is; otherwise fits it and releases the original.
        private static Bitmap Fit(Bitmap image, int size)
        {
            if (image.Width == size && image.Height == size) return image;
            try { return Resample(image, size); }
            finally { image.Dispose(); }
        }

        private static Bitmap Resample(Image source, int size)
        {
            var result = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            try
            {
                using (Graphics g = Graphics.FromImage(result))
                {
                    // Keep the Shell artwork and alpha unchanged. Dilating a
                    // dark outline closes the gaps in monochrome app icons.
                    g.CompositingMode = CompositingMode.SourceCopy;
                    Rectangle target = new Rectangle(0, 0, size, size);
                    if (source.Width == size && source.Height == size)
                    {
                        // A 1:1 copy only converts the pixel format.
                        g.InterpolationMode = InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(source, target, target, GraphicsUnit.Pixel);
                    }
                    else
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(source, target);
                    }
                }
                return result;
            }
            catch { result.Dispose(); throw; }
        }

        private Bitmap LoadShellImage(string path, int size, bool hideShortcutArrow)
        {
            string source;
            return LoadShellImage(path, size, hideShortcutArrow, out source);
        }

        // Loads one icon at exactly size x size pixels and never throws. source
        // names the step that produced the image, for diagnostics.
        internal Bitmap LoadShellImage(string path, int size, bool hideShortcutArrow, out string source)
        {
            source = "shell item";
            Bitmap image = null;
            try { image = LoadItemImage(path, size, hideShortcutArrow, ref source); }
            catch (Exception) { image = null; }
            if (image != null) return image;
            source = "SHGetFileInfo fallback (" + source + " failed)";
            try { return Fit(LoadFileInfoImage(path), size); }
            catch (Exception) { return Fit(SystemIcons.Application.ToBitmap(), size); }
        }

        private Bitmap LoadItemImage(string path, int size, bool hideArrow, ref string source)
        {
            object item = null;
            Shortcut link = null;
            Bitmap image = null;
            try
            {
                if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref ShellItemId, out item) < 0 || item == null)
                {
                    source = "SHCreateItemFromParsingName";
                    return null;
                }
                uint attributes;
                if (((IShellItem)item).GetAttributes(SfgaoLink | SfgaoFileSystem, out attributes) < 0) attributes = 0;
                if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) link = Shortcut.Read(path);
                if (link != null)
                {
                    // Explorer's link icon is the custom icon location, or else
                    // the target's own icon; neither carries the arrow.
                    image = link.HasIcon ? ExtractIcon(link.IconFile, link.IconIndex, size) : link.VirtualTargetImage(size);
                    source = link.HasIcon ? "shortcut icon location" : "shortcut target";
                    if (image == null && link.HasIcon)
                    {
                        // The link handler can return a generic image when its
                        // custom icon is missing or invalid. Ask the target itself
                        // before falling back to the shortcut's cached shell image.
                        image = link.FileTargetImage(size) ?? link.VirtualTargetImage(size);
                        source = "shortcut target fallback";
                    }
                }
                if (image == null)
                {
                    // The icon handler extracts the designed frame closest to
                    // the size; GetImage scales the 40/48/256 px system icon.
                    image = HandlerIcon(item, size);
                    source = "icon handler";
                }
                if (image == null)
                {
                    // ICONONLY keeps image files on their type icon, not a thumbnail.
                    image = ItemImage(item, size, (attributes & SfgaoFileSystem) != 0 ? SiigbfIconOnly : SiigbfResizeToFit);
                    source = "IShellItemImageFactory";
                }
                if (image == null) return null;
                // Neither path draws overlays: add the arrow Explorer shows on
                // shortcuts (.lnk, .url and other IsShortcut types).
                if ((attributes & SfgaoLink) != 0 && !hideArrow)
                {
                    Bitmap arrow = Arrow(size);
                    if (arrow == null)
                    {
                        source = "shortcut arrow";
                        image.Dispose();
                        return null;
                    }
                    DrawOver(image, arrow);
                    source += " + arrow";
                }
                return image;
            }
            catch
            {
                if (image != null) image.Dispose();
                throw;
            }
            finally
            {
                if (link != null) link.Dispose();
                if (item != null) Marshal.ReleaseComObject(item);
            }
        }

        private Bitmap Arrow(int size)
        {
            Bitmap arrow;
            if (_arrows.TryGetValue(size, out arrow)) return arrow;
            string file;
            int index;
            arrow = TryGetArrowLocation(out file, out index) ? ExtractIcon(file, index, size) : null;
            _arrows.Add(size, arrow);
            return arrow;
        }

        // Explorer's shortcut arrow: the "Shell Icons" value 29 override when
        // present, otherwise the stock link overlay (imageres.dll,-163 today).
        private static bool TryGetArrowLocation(out string file, out int index)
        {
            try
            {
                string custom = Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons", "29", null) as string;
                if (custom != null && TryParseIconLocation(custom, out file, out index)) return true;
            }
            catch (System.Security.SecurityException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            var info = new SHSTOCKICONINFO();
            info.Size = Marshal.SizeOf(typeof(SHSTOCKICONINFO));
            if (SHGetStockIconInfo(SiidLink, 0 /* SHGSI_ICONLOCATION */, ref info) == 0 && !string.IsNullOrEmpty(info.Path))
            {
                file = info.Path;
                index = info.IconIndex;
                return true;
            }
            file = null;
            index = 0;
            return false;
        }

        // Parses "file,index" (the index is optional; negative values are resource IDs).
        private static bool TryParseIconLocation(string value, out string file, out int index)
        {
            string text = Environment.ExpandEnvironmentVariables(value).Trim();
            int comma = text.LastIndexOf(',');
            if (comma <= 0 || !int.TryParse(text.Substring(comma + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out index))
                index = 0;
            else text = text.Substring(0, comma);
            file = text.Trim().Trim('"');
            return file.Length != 0;
        }

        private static void DrawOver(Bitmap image, Bitmap overlay)
        {
            using (Graphics g = Graphics.FromImage(image))
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(overlay, new Rectangle(0, 0, image.Width, image.Height),
                    new Rectangle(0, 0, overlay.Width, overlay.Height), GraphicsUnit.Pixel);
            }
        }

        // Extracts an icon resource at the requested size (SHDefExtractIconW
        // picks the designed frame closest to it and scales at most once).
        private static Bitmap ExtractIcon(string file, int index, int size)
        {
            IntPtr icon = IntPtr.Zero;
            try
            {
                if (SHDefExtractIconW(file, index, 0, out icon, IntPtr.Zero, IconSizes(size)) != 0 || icon == IntPtr.Zero) return null;
                return IconBitmap(icon, size, false);
            }
            catch (Exception) { return null; }
            finally { if (icon != IntPtr.Zero) DestroyIcon(icon); }
        }

        // The item's own IExtractIconW at the exact size, as Explorer extracts
        // icons for non-standard sizes. Returns null when the handler only has
        // a system image list entry ("*"), fails, or ignores the size.
        private static Bitmap HandlerIcon(object item, int size)
        {
            IntPtr handler = IntPtr.Zero, buffer = IntPtr.Zero, icon = IntPtr.Zero;
            object extractor = null;
            try
            {
                if (((IShellItem)item).BindToHandler(IntPtr.Zero, ref SfuiObjectHandler, ref ExtractIconId, out handler) < 0 ||
                    handler == IntPtr.Zero) return null;
                extractor = Marshal.GetObjectForIUnknown(handler);
                var extract = extractor as IExtractIconW;
                if (extract == null) return null;
                buffer = Marshal.AllocCoTaskMem(IconPathCapacity * 2);
                Marshal.WriteInt16(buffer, 0);
                int index;
                uint flags;
                if (extract.GetIconLocation(GilForShell, buffer, IconPathCapacity, out index, out flags) < 0) return null;
                string location = Marshal.PtrToStringUni(buffer);
                if (string.IsNullOrEmpty(location) || location == "*" || (flags & GilSimulateDoc) != 0) return null;
                int result = extract.Extract(location, unchecked((uint)index), out icon, IntPtr.Zero, IconSizes(size));
                if (result == 1 /* S_FALSE: the caller extracts the location */)
                    return (flags & GilNotFilename) != 0 ? null : ExtractIcon(Environment.ExpandEnvironmentVariables(location), index, size);
                return result < 0 || icon == IntPtr.Zero ? null : IconBitmap(icon, size, true);
            }
            catch (Exception) { return null; }
            finally
            {
                if (icon != IntPtr.Zero) DestroyIcon(icon);
                if (buffer != IntPtr.Zero) Marshal.FreeCoTaskMem(buffer);
                if (extractor != null) Marshal.ReleaseComObject(extractor);
                if (handler != IntPtr.Zero) Marshal.Release(handler);
            }
        }

        // Large and small icon sizes packed as MAKELONG(size, size).
        private static uint IconSizes(int size) { return (uint)size | ((uint)size << 16); }

        // Copies an HICON (straight alpha) into a premultiplied bitmap; the caller destroys the icon.
        private static Bitmap IconBitmap(IntPtr icon, int size, bool exactOnly)
        {
            using (Icon wrapper = Icon.FromHandle(icon))
            {
                if (exactOnly && (wrapper.Width != size || wrapper.Height != size)) return null;
                using (Bitmap image = wrapper.ToBitmap()) return Resample(image, size);
            }
        }

        private static Bitmap ItemImage(object item, int size, int flags)
        {
            var factory = item as IShellItemImageFactory;
            if (factory == null) return null;
            IntPtr bitmap = IntPtr.Zero;
            try
            {
                NativeSize request;
                request.Width = size;
                request.Height = size;
                if (factory.GetImage(request, flags, out bitmap) < 0 || bitmap == IntPtr.Zero) return null;
                Bitmap image = FromDibSection(bitmap);
                return image == null ? null : Fit(image, size);
            }
            finally { if (bitmap != IntPtr.Zero) DeleteObject(bitmap); }
        }

        // IShellItemImageFactory returns a 32bpp BI_RGB DIB section with
        // straight (not premultiplied) alpha; it is bottom-up on Windows 11.
        private static Bitmap FromDibSection(IntPtr handle)
        {
            DIBSECTION dib;
            int expected = Marshal.SizeOf(typeof(DIBSECTION));
            if (GetObject(handle, expected, out dib) != expected) return null;
            int width = dib.Bitmap.Width, height = dib.Bitmap.Height;
            if (dib.Bitmap.BitsPixel != 32 || dib.Bitmap.Bits == IntPtr.Zero || dib.Header.Compression != 0 /* BI_RGB */ ||
                width <= 0 || height <= 0 || width > 1024 || height > 1024 || dib.Bitmap.WidthBytes < width * 4) return null;
            var pixels = new byte[width * height * 4];
            bool topDown = dib.Header.Height < 0;
            for (int y = 0; y < height; y++)
            {
                long row = topDown ? y : height - 1 - y;
                Marshal.Copy(new IntPtr(dib.Bitmap.Bits.ToInt64() + row * dib.Bitmap.WidthBytes), pixels, y * width * 4, width * 4);
            }
            bool alpha = false, color = false;
            for (int i = 0; i < pixels.Length && !alpha; i += 4)
            {
                alpha = pixels[i + 3] != 0;
                color |= (pixels[i] | pixels[i + 1] | pixels[i + 2]) != 0;
            }
            if (!alpha)
            {
                if (!color) return null;
                for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255; // no alpha channel: opaque
            }
            var image = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            try
            {
                // Writing through a non-premultiplied lock makes GDI+ premultiply.
                BitmapData data = image.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    for (int y = 0; y < height; y++)
                        Marshal.Copy(pixels, y * width * 4, new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), width * 4);
                }
                finally { image.UnlockBits(data); }
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        // Fallback: the system large icon (40 px at 125%). Missing paths get
        // the generic icon for their type through SHGFI_USEFILEATTRIBUTES.
        private static Bitmap LoadFileInfoImage(string path)
        {
            Bitmap image;
            SHFILEINFO info = new SHFILEINFO();
            uint flags = 0x100; // SHGFI_ICON | SHGFI_LARGEICON
            uint attributes = Directory.Exists(path) ? 0x10U : 0x80U;
            if (!Directory.Exists(path) && !File.Exists(path)) flags |= 0x10; // USEFILEATTRIBUTES
            try
            {
                SHGetFileInfo(path, attributes, ref info, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), flags);
                if (info.Icon != IntPtr.Zero)
                {
                    using (Icon icon = Icon.FromHandle(info.Icon)) image = icon.ToBitmap();
                }
                else image = (attributes == 0x10 ? SystemIcons.WinLogo : SystemIcons.Application).ToBitmap();
            }
            catch { image = SystemIcons.Application.ToBitmap(); }
            finally { if (info.Icon != IntPtr.Zero) DestroyIcon(info.Icon); }
            return image;
        }

        // Reads a .lnk without resolving or modifying it.
        private sealed class Shortcut : IDisposable
        {
            public string IconFile, TargetFile;
            public int IconIndex;
            private IntPtr _target; // absolute PIDL owned by the COM allocator

            public bool HasIcon { get { return !string.IsNullOrEmpty(IconFile); } }

            public static Shortcut Read(string path)
            {
                object link = null;
                IntPtr buffer = IntPtr.Zero;
                var shortcut = new Shortcut();
                try
                {
                    link = new ShellLinkObject();
                    ((IPersistFile)link).Load(path, 0 /* STGM_READ */);
                    var shellLink = (IShellLinkW)link;
                    buffer = Marshal.AllocCoTaskMem(IconPathCapacity * 2);
                    Marshal.WriteInt16(buffer, 0);
                    int index;
                    if (shellLink.GetIconLocation(buffer, IconPathCapacity, out index) >= 0)
                    {
                        string file = Marshal.PtrToStringUni(buffer);
                        if (!string.IsNullOrWhiteSpace(file))
                        {
                            shortcut.IconFile = Environment.ExpandEnvironmentVariables(file.Trim());
                            shortcut.IconIndex = index;
                        }
                    }
                    Marshal.WriteInt16(buffer, 0);
                    if (shellLink.GetPath(buffer, IconPathCapacity, IntPtr.Zero, 0) >= 0)
                    {
                        string target = Marshal.PtrToStringUni(buffer);
                        if (!string.IsNullOrWhiteSpace(target))
                            shortcut.TargetFile = Environment.ExpandEnvironmentVariables(target);
                    }
                    IntPtr pidl;
                    if (shellLink.GetIDList(out pidl) >= 0) shortcut._target = pidl;
                    return shortcut;
                }
                catch (Exception)
                {
                    shortcut.Dispose();
                    return null;
                }
                finally
                {
                    if (buffer != IntPtr.Zero) Marshal.FreeCoTaskMem(buffer);
                    if (link != null) Marshal.ReleaseComObject(link);
                }
            }

            // Read the file target without going through the shortcut handler,
            // which can keep returning a generic icon for an invalid IconLocation.
            public Bitmap FileTargetImage(int size)
            {
                if (string.IsNullOrEmpty(TargetFile)) return null;
                object item = null;
                try
                {
                    if (SHCreateItemFromParsingName(TargetFile, IntPtr.Zero, ref ShellItemId, out item) < 0 || item == null)
                        return null;
                    return HandlerIcon(item, size) ?? ItemImage(item, size, SiigbfIconOnly);
                }
                catch (Exception) { return null; }
                finally { if (item != null) Marshal.ReleaseComObject(item); }
            }

            // The image of a virtual target (Store app, special folder). File
            // targets return null: the link's own icon handler shows them.
            public Bitmap VirtualTargetImage(int size)
            {
                if (_target == IntPtr.Zero) return null;
                object item = null, current = null;
                try
                {
                    if (SHCreateItemFromIDList(_target, ref ShellItemId, out item) < 0 || item == null) return null;
                    uint attributes;
                    if (((IShellItem)item).GetAttributes(SfgaoFileSystem, out attributes) < 0 || (attributes & SfgaoFileSystem) != 0)
                        return null;
                    // A stored Store-app IDList carries a property snapshot with
                    // the package folder at link creation; after an update it is
                    // gone (ChatGPT then renders a blank page). Parsing the item
                    // again under its folder gives the current package.
                    current = Reparse((IShellItem)item);
                    // Store apps expose their logo only as an image; virtual
                    // items have no photo thumbnails, so no ICONONLY here.
                    return HandlerIcon(current ?? item, size) ?? ItemImage(current ?? item, size, SiigbfResizeToFit);
                }
                catch (Exception) { return null; }
                finally
                {
                    if (current != null) Marshal.ReleaseComObject(current);
                    if (item != null) Marshal.ReleaseComObject(item);
                }
            }

            private static object Reparse(IShellItem item)
            {
                IShellItem parent = null;
                IntPtr name = IntPtr.Zero;
                try
                {
                    if (item.GetParent(out parent) < 0 || parent == null) return null;
                    if (item.GetDisplayName(SigdnParentRelativeParsing, out name) < 0 || name == IntPtr.Zero) return null;
                    object current;
                    return SHCreateItemFromRelativeName(parent, Marshal.PtrToStringUni(name), IntPtr.Zero, ref ShellItemId, out current) < 0
                        ? null : current;
                }
                catch (Exception) { return null; }
                finally
                {
                    if (name != IntPtr.Zero) Marshal.FreeCoTaskMem(name);
                    if (parent != null) Marshal.ReleaseComObject(parent);
                }
            }

            public void Dispose()
            {
                if (_target != IntPtr.Zero) Marshal.FreeCoTaskMem(_target);
                _target = IntPtr.Zero;
            }
        }

        private const int IconPathCapacity = 1024;
        private const uint SfgaoLink = 0x00010000, SfgaoFileSystem = 0x40000000;
        private const uint SigdnParentRelativeParsing = 0x80018001;
        private const uint GilForShell = 0x2, GilSimulateDoc = 0x1, GilNotFilename = 0x8;
        private const int SiigbfResizeToFit = 0x0, SiigbfIconOnly = 0x4;
        private const uint SiidLink = 29;
        private static Guid ShellItemId = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
        private static Guid SfuiObjectHandler = new Guid("3981e225-f559-11d3-8e3a-00c04f6837d5"); // BHID_SFUIObject
        private static Guid ExtractIconId = new Guid("000214FA-0000-0000-C000-000000000046");

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            [PreserveSig] int BindToHandler(IntPtr bindContext, [In] ref Guid handler, [In] ref Guid riid, out IntPtr result);
            [PreserveSig] int GetParent(out IShellItem parent);
            [PreserveSig] int GetDisplayName(uint form, out IntPtr name);
            [PreserveSig] int GetAttributes(uint mask, out uint attributes);
            [PreserveSig] int Compare(IntPtr other, uint hint, out int order);
        }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(NativeSize size, int flags, out IntPtr bitmap);
        }

        [ComImport, Guid("000214FA-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IExtractIconW
        {
            [PreserveSig] int GetIconLocation(uint flags, IntPtr iconFile, int capacity, out int index, out uint resultFlags);
            [PreserveSig] int Extract([MarshalAs(UnmanagedType.LPWStr)] string file, uint index, out IntPtr largeIcon, IntPtr smallIcon, uint sizes);
        }

        // Only the methods up to GetIconLocation are declared; later slots are unused.
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkW
        {
            [PreserveSig] int GetPath(IntPtr file, int capacity, IntPtr findData, uint flags);
            [PreserveSig] int GetIDList(out IntPtr pidl);
            [PreserveSig] int SetIDList(IntPtr pidl);
            [PreserveSig] int GetDescription(IntPtr name, int capacity);
            [PreserveSig] int SetDescription(IntPtr name);
            [PreserveSig] int GetWorkingDirectory(IntPtr directory, int capacity);
            [PreserveSig] int SetWorkingDirectory(IntPtr directory);
            [PreserveSig] int GetArguments(IntPtr arguments, int capacity);
            [PreserveSig] int SetArguments(IntPtr arguments);
            [PreserveSig] int GetHotkey(out ushort hotkey);
            [PreserveSig] int SetHotkey(ushort hotkey);
            [PreserveSig] int GetShowCmd(out int command);
            [PreserveSig] int SetShowCmd(int command);
            [PreserveSig] int GetIconLocation(IntPtr iconPath, int capacity, out int iconIndex);
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLinkObject { }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeSize { public int Width, Height; }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAP
        {
            public int Type, Width, Height, WidthBytes;
            public ushort Planes, BitsPixel;
            public IntPtr Bits;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int Size, Width, Height;
            public ushort Planes, BitCount;
            public uint Compression, SizeImage;
            public int XPelsPerMeter, YPelsPerMeter;
            public uint ClrUsed, ClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DIBSECTION
        {
            public BITMAP Bitmap;
            public BITMAPINFOHEADER Header;
            public uint RedMask, GreenMask, BlueMask;
            public IntPtr Section;
            public uint Offset;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHSTOCKICONINFO
        {
            public int Size;
            public IntPtr Icon;
            public int SystemImageIndex, IconIndex;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Path;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFO
        {
            public IntPtr Icon;
            public int IconIndex;
            public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, [In] ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out object item);
        [DllImport("shell32.dll", ExactSpelling = true)]
        private static extern int SHCreateItemFromIDList(IntPtr pidl, [In] ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out object item);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHCreateItemFromRelativeName(IShellItem parent, string name, IntPtr bindContext, [In] ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out object item);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHDefExtractIconW(string iconFile, int index, uint flags, out IntPtr largeIcon, IntPtr smallIcon, uint size);
        [DllImport("shell32.dll", ExactSpelling = true)]
        private static extern int SHGetStockIconInfo(uint id, uint flags, ref SHSTOCKICONINFO info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);
        [DllImport("gdi32.dll", EntryPoint = "GetObjectW", ExactSpelling = true)]
        private static extern int GetObject(IntPtr handle, int size, out DIBSECTION section);
        [DllImport("gdi32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    }
}
