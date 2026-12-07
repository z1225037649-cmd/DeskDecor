param([Parameter(Mandatory = $true)][string]$OutputPath)

$ErrorActionPreference = 'Stop'

# Writes DeskDecor.ico with 32bpp frames at 16, 20, 24, 32, 40, 48 and 64 px
# (BMP/DIB: straight BGRA plus a 1bpp AND mask) and a 256 px PNG frame.
# Each frame is drawn from the icon geometry on its own pixel grid; nothing is
# downsampled. Rendering uses integer arithmetic only and the PNG uses a built-in
# deflate encoder, so the bytes are identical on every run and do not depend on
# GDI+, the .NET version, or whether Windows PowerShell 5.1 or PowerShell 7 runs it.
$source = @'
using System;
using System.IO;

namespace DeskDecorBuild
{
    public static class AppIconWriter
    {
        // Largest first: System.Drawing.Icon keeps the earlier of two equally close
        // frames, so an in-between request such as 28 px gets the larger frame.
        private static readonly int[] FrameSizes = { 256, 64, 48, 40, 32, 24, 20, 16 };

        private const int SubPixels = 32;      // geometry unit: 1/32 px
        private const int SamplesPerAxis = 16; // 16 x 16 coverage samples per pixel

        // Paint index: 0 outside, 1 background, 2 tile, 3 folder, 4 folder tab.
        private static readonly int[] Red = { 0, 31, 75, 237, 255 };
        private static readonly int[] Green = { 0, 43, 112, 179, 211 };
        private static readonly int[] Blue = { 0, 51, 122, 84, 123 };

        // Whole-pixel geometry per frame:
        //  0      background inset (rounded square, corner radius = 20% of its side)
        //  1-3    tile column lefts, tile width
        //  4-6    tile row tops, tile height
        //  7-11   folder left, right, bottom, top under the tab, shoulder top
        //  12-13  chamfer from (12, top under the tab) to (13, shoulder top)
        //  14-17  tab left, right, top, bottom
        // 64 px is the master drawing and 256 px is the master scaled by 4. The
        // other frames scale the master and snap every edge to the pixel grid;
        // details that would be sub-pixel are dropped (the tab inset at 16-32 px,
        // the chamfer at 16-24 px).
        private static int[] Grid(int size)
        {
            switch (size)
            {
                case 16: return new int[] { 1, 3, 9, 4, 3, 8, 4, 3, 13, 13, 10, 11, 8, 8, 3, 8, 9, 10 };
                case 20: return new int[] { 1, 4, 11, 5, 4, 10, 4, 3, 17, 17, 11, 13, 10, 10, 3, 10, 11, 13 };
                case 24: return new int[] { 1, 5, 13, 6, 4, 11, 5, 4, 20, 20, 13, 15, 12, 12, 4, 12, 13, 15 };
                case 32: return new int[] { 1, 6, 18, 8, 6, 15, 7, 5, 27, 27, 19, 21, 14, 16, 5, 15, 18, 20 };
                case 40: return new int[] { 1, 8, 22, 9, 7, 19, 9, 7, 32, 34, 24, 27, 17, 20, 8, 19, 23, 26 };
                case 48: return new int[] { 1, 10, 26, 11, 9, 23, 10, 8, 39, 40, 29, 32, 20, 23, 9, 22, 27, 31 };
                case 64: return new int[] { 2, 13, 35, 15, 12, 31, 14, 11, 52, 54, 39, 43, 27, 31, 12, 30, 36, 41 };
                default: throw new ArgumentOutOfRangeException("size");
            }
        }

        private sealed class Shape
        {
            public int Low, High, Radius, TileWidth, TileHeight;
            public int[] TileX, TileY;
            public int FolderLeft, FolderRight, FolderBottom, FolderTop, ShoulderTop, ChamferStart, ChamferEnd;
            public int TabLeft, TabRight, TabTop, TabBottom;
        }

        public static byte[] BuildIcon()
        {
            int count = FrameSizes.Length;
            byte[][] images = new byte[count][];
            int length = 6 + 16 * count;
            for (int i = 0; i < count; i++)
            {
                int size = FrameSizes[i];
                byte[] pixels = Render(size);
                images[i] = size == 256 ? EncodePng(pixels, size) : EncodeDib(pixels, size);
                length += images[i].Length;
            }

            byte[] icon = new byte[length];
            WriteUInt16(icon, 2, 1); // ICONDIR: reserved 0, type 1 (icon), image count
            WriteUInt16(icon, 4, count);
            int offset = 6 + 16 * count;
            for (int i = 0; i < count; i++)
            {
                int entry = 6 + 16 * i;
                icon[entry] = (byte)(FrameSizes[i] & 0xFF); // 256 is stored as 0
                icon[entry + 1] = (byte)(FrameSizes[i] & 0xFF);
                WriteUInt16(icon, entry + 4, 1);  // colour planes
                WriteUInt16(icon, entry + 6, 32); // bits per pixel
                WriteUInt32(icon, entry + 8, images[i].Length);
                WriteUInt32(icon, entry + 12, offset);
                Buffer.BlockCopy(images[i], 0, icon, offset, images[i].Length);
                offset += images[i].Length;
            }
            return icon;
        }

        private static Shape ShapeFor(int size)
        {
            int[] g = Grid(size == 256 ? 64 : size);
            int unit = SubPixels * (size == 256 ? 4 : 1);
            Shape s = new Shape();
            s.Low = g[0] * unit;
            s.High = size * SubPixels - s.Low;
            s.Radius = (s.High - s.Low + 2) / 5;
            s.TileX = new int[] { g[1] * unit, g[2] * unit };
            s.TileWidth = g[3] * unit;
            s.TileY = new int[] { g[4] * unit, g[5] * unit };
            s.TileHeight = g[6] * unit;
            s.FolderLeft = g[7] * unit;
            s.FolderRight = g[8] * unit;
            s.FolderBottom = g[9] * unit;
            s.FolderTop = g[10] * unit;
            s.ShoulderTop = g[11] * unit;
            s.ChamferStart = g[12] * unit;
            s.ChamferEnd = g[13] * unit;
            s.TabLeft = g[14] * unit;
            s.TabRight = g[15] * unit;
            s.TabTop = g[16] * unit;
            s.TabBottom = g[17] * unit;
            return s;
        }

        // Returns the topmost paint index at a sample point given in 1/32 px.
        private static int Classify(Shape s, int x, int y)
        {
            if (x < s.Low || x >= s.High || y < s.Low || y >= s.High) return 0;
            int r = s.Radius;
            long dx = x - Math.Min(Math.Max(x, s.Low + r), s.High - r);
            long dy = y - Math.Min(Math.Max(y, s.Low + r), s.High - r);
            if (dx * dx + dy * dy > (long)r * r) return 0;
            if (x >= s.TabLeft && x < s.TabRight && y >= s.TabTop && y < s.TabBottom) return 4;
            if (x >= s.FolderLeft && x < s.FolderRight && y < s.FolderBottom)
            {
                bool inFolder;
                if (x < s.ChamferStart) inFolder = y >= s.FolderTop;
                else if (x >= s.ChamferEnd) inFolder = y >= s.ShoulderTop;
                else inFolder = (long)(y - s.FolderTop) * (s.ChamferEnd - s.ChamferStart) >=
                    (long)(x - s.ChamferStart) * (s.ShoulderTop - s.FolderTop);
                if (inFolder) return 3;
            }
            for (int i = 0; i < 2; i++)
            {
                if (x < s.TileX[i] || x >= s.TileX[i] + s.TileWidth) continue;
                for (int j = 0; j < 2; j++)
                    if (y >= s.TileY[j] && y < s.TileY[j] + s.TileHeight) return 2;
            }
            return 1;
        }

        // Top-down BGRA with straight (non-premultiplied) alpha.
        private static byte[] Render(int size)
        {
            Shape s = ShapeFor(size);
            const int Total = SamplesPerAxis * SamplesPerAxis;
            const int Step = SubPixels / SamplesPerAxis;
            byte[] pixels = new byte[size * size * 4];
            int[] counts = new int[Red.Length];
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    Array.Clear(counts, 0, counts.Length);
                    for (int sy = 0; sy < SamplesPerAxis; sy++)
                    {
                        int y = py * SubPixels + sy * Step + Step / 2;
                        for (int sx = 0; sx < SamplesPerAxis; sx++)
                            counts[Classify(s, px * SubPixels + sx * Step + Step / 2, y)]++;
                    }
                    int covered = Total - counts[0];
                    if (covered == 0) continue;
                    int red = 0, green = 0, blue = 0;
                    for (int k = 1; k < counts.Length; k++)
                    {
                        red += counts[k] * Red[k];
                        green += counts[k] * Green[k];
                        blue += counts[k] * Blue[k];
                    }
                    int o = (py * size + px) * 4;
                    pixels[o] = (byte)((blue + covered / 2) / covered);
                    pixels[o + 1] = (byte)((green + covered / 2) / covered);
                    pixels[o + 2] = (byte)((red + covered / 2) / covered);
                    pixels[o + 3] = (byte)((covered * 255 + Total / 2) / Total);
                }
            }
            return pixels;
        }

        // BITMAPINFOHEADER (height doubled for the mask), bottom-up BGRA rows, then
        // a bottom-up 1bpp AND mask with rows padded to 32 bits; 1 = transparent.
        private static byte[] EncodeDib(byte[] pixels, int size)
        {
            int rowBytes = size * 4;
            int maskStride = (size + 31) / 32 * 4;
            int colorBytes = rowBytes * size;
            int maskBytes = maskStride * size;
            byte[] dib = new byte[40 + colorBytes + maskBytes];
            WriteUInt32(dib, 0, 40);
            WriteUInt32(dib, 4, size);
            WriteUInt32(dib, 8, size * 2);
            WriteUInt16(dib, 12, 1);
            WriteUInt16(dib, 14, 32);
            WriteUInt32(dib, 20, colorBytes + maskBytes); // BI_RGB; resolution and palette fields stay 0
            for (int row = 0; row < size; row++)
            {
                int source = (size - 1 - row) * rowBytes;
                Buffer.BlockCopy(pixels, source, dib, 40 + row * rowBytes, rowBytes);
                int mask = 40 + colorBytes + row * maskStride;
                for (int x = 0; x < size; x++)
                    if (pixels[source + x * 4 + 3] == 0) dib[mask + (x >> 3)] |= (byte)(0x80 >> (x & 7));
            }
            return dib;
        }

        private static byte[] EncodePng(byte[] pixels, int size)
        {
            int stride = size * 4;
            byte[] filteredImage = new byte[(stride + 1) * size];
            byte[] previous = new byte[stride];
            byte[] current = new byte[stride];
            byte[][] candidates = new byte[5][];
            for (int f = 0; f < 5; f++) candidates[f] = new byte[stride];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int i = y * stride + x * 4;
                    current[x * 4] = pixels[i + 2];
                    current[x * 4 + 1] = pixels[i + 1];
                    current[x * 4 + 2] = pixels[i];
                    current[x * 4 + 3] = pixels[i + 3];
                }
                // Standard heuristic: the filter with the smallest sum of signed residuals.
                int best = 0;
                long bestScore = long.MaxValue;
                for (int f = 0; f < 5; f++)
                {
                    byte[] row = candidates[f];
                    long score = 0;
                    for (int i = 0; i < stride; i++)
                    {
                        int a = i >= 4 ? current[i - 4] : 0;
                        int b = previous[i];
                        int c = i >= 4 ? previous[i - 4] : 0;
                        int predictor;
                        switch (f)
                        {
                            case 1: predictor = a; break;
                            case 2: predictor = b; break;
                            case 3: predictor = (a + b) >> 1; break;
                            case 4: predictor = Paeth(a, b, c); break;
                            default: predictor = 0; break;
                        }
                        int value = (current[i] - predictor) & 0xFF;
                        row[i] = (byte)value;
                        score += value < 128 ? value : 256 - value;
                    }
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = f;
                    }
                }
                filteredImage[y * (stride + 1)] = (byte)best;
                Buffer.BlockCopy(candidates[best], 0, filteredImage, y * (stride + 1) + 1, stride);
                byte[] swap = previous;
                previous = current;
                current = swap;
            }

            byte[] header = new byte[13];
            WriteUInt32BigEndian(header, 0, (uint)size);
            WriteUInt32BigEndian(header, 4, (uint)size);
            header[8] = 8; // bit depth
            header[9] = 6; // RGBA; compression, filter and interlace methods stay 0
            using (MemoryStream png = new MemoryStream())
            {
                png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
                WriteChunk(png, "IHDR", header);
                WriteChunk(png, "IDAT", Zlib(filteredImage));
                WriteChunk(png, "IEND", new byte[0]);
                return png.ToArray();
            }
        }

        private static int Paeth(int a, int b, int c)
        {
            int p = a + b - c;
            int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            if (pa <= pb && pa <= pc) return a;
            return pb <= pc ? b : c;
        }

        private static void WriteChunk(MemoryStream png, string type, byte[] data)
        {
            byte[] typeAndData = new byte[4 + data.Length];
            for (int i = 0; i < 4; i++) typeAndData[i] = (byte)type[i];
            Buffer.BlockCopy(data, 0, typeAndData, 4, data.Length);
            byte[] word = new byte[4];
            WriteUInt32BigEndian(word, 0, (uint)data.Length);
            png.Write(word, 0, 4);
            png.Write(typeAndData, 0, typeAndData.Length);
            WriteUInt32BigEndian(word, 0, Crc32(typeAndData));
            png.Write(word, 0, 4);
        }

        private static readonly uint[] CrcTable = BuildCrcTable();

        private static uint[] BuildCrcTable()
        {
            uint[] table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                table[n] = c;
            }
            return table;
        }

        private static uint Crc32(byte[] data)
        {
            uint c = 0xFFFFFFFFu;
            for (int i = 0; i < data.Length; i++) c = CrcTable[(c ^ data[i]) & 0xFF] ^ (c >> 8);
            return c ^ 0xFFFFFFFFu;
        }

        // zlib stream (RFC 1950) holding one fixed-Huffman deflate block (RFC 1951).
        private static byte[] Zlib(byte[] data)
        {
            using (MemoryStream output = new MemoryStream())
            {
                output.WriteByte(0x78);
                output.WriteByte(0x9C);
                BitWriter bits = new BitWriter(output);
                Deflate(data, bits);
                bits.Flush();
                uint a = 1, b = 0;
                for (int i = 0; i < data.Length; i++)
                {
                    a = (a + data[i]) % 65521;
                    b = (b + a) % 65521;
                }
                uint adler = (b << 16) | a;
                output.WriteByte((byte)(adler >> 24));
                output.WriteByte((byte)(adler >> 16));
                output.WriteByte((byte)(adler >> 8));
                output.WriteByte((byte)adler);
                return output.ToArray();
            }
        }

        private static readonly int[] LengthBase = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258 };
        private static readonly int[] LengthExtra = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0 };
        private static readonly int[] DistanceBase = { 1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577 };
        private static readonly int[] DistanceExtra = { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13 };

        // Greedy LZ77 over a 32 KiB window with hash chains, coded with the fixed
        // Huffman tables. Deterministic by construction.
        private static void Deflate(byte[] data, BitWriter bits)
        {
            const int Window = 32768, HashSize = 32768, MaxChain = 128, MinMatch = 3, MaxMatch = 258;
            int[] head = new int[HashSize];
            for (int i = 0; i < HashSize; i++) head[i] = -1;
            int[] chain = new int[Window];
            bits.Write(1, 1); // BFINAL
            bits.Write(1, 2); // BTYPE 01: fixed Huffman codes
            int n = data.Length, pos = 0;
            while (pos < n)
            {
                int bestLength = 0, bestDistance = 0;
                if (pos + MinMatch <= n)
                {
                    int limit = Math.Min(MaxMatch, n - pos);
                    int candidate = head[Hash(data, pos)];
                    for (int tries = 0; candidate >= 0 && pos - candidate <= Window && tries < MaxChain; tries++)
                    {
                        int length = 0;
                        while (length < limit && data[candidate + length] == data[pos + length]) length++;
                        if (length > bestLength)
                        {
                            bestLength = length;
                            bestDistance = pos - candidate;
                            if (length == limit) break;
                        }
                        int next = chain[candidate & (Window - 1)];
                        if (next >= candidate) break; // slot reused by a newer position
                        candidate = next;
                    }
                }
                if (bestLength >= MinMatch)
                {
                    WriteLength(bits, bestLength);
                    WriteDistance(bits, bestDistance);
                    for (int i = 0; i < bestLength; i++) Insert(data, pos + i, head, chain);
                    pos += bestLength;
                }
                else
                {
                    WriteSymbol(bits, data[pos]);
                    Insert(data, pos, head, chain);
                    pos++;
                }
            }
            WriteSymbol(bits, 256); // end of block
        }

        private static int Hash(byte[] data, int p)
        {
            return ((data[p] << 10) ^ (data[p + 1] << 5) ^ data[p + 2]) & 0x7FFF;
        }

        private static void Insert(byte[] data, int p, int[] head, int[] chain)
        {
            if (p + 2 >= data.Length) return;
            int h = Hash(data, p);
            chain[p & 0x7FFF] = head[h];
            head[h] = p;
        }

        private static void WriteSymbol(BitWriter bits, int symbol)
        {
            if (symbol < 144) bits.WriteCode(0x30 + symbol, 8);
            else if (symbol < 256) bits.WriteCode(0x190 + symbol - 144, 9);
            else if (symbol < 280) bits.WriteCode(symbol - 256, 7);
            else bits.WriteCode(0xC0 + symbol - 280, 8);
        }

        private static void WriteLength(BitWriter bits, int length)
        {
            int i = LengthBase.Length - 1;
            while (LengthBase[i] > length) i--;
            WriteSymbol(bits, 257 + i);
            if (LengthExtra[i] > 0) bits.Write(length - LengthBase[i], LengthExtra[i]);
        }

        private static void WriteDistance(BitWriter bits, int distance)
        {
            int i = DistanceBase.Length - 1;
            while (DistanceBase[i] > distance) i--;
            bits.WriteCode(i, 5);
            if (DistanceExtra[i] > 0) bits.Write(distance - DistanceBase[i], DistanceExtra[i]);
        }

        private sealed class BitWriter
        {
            private readonly Stream _stream;
            private int _buffer, _count;

            public BitWriter(Stream stream) { _stream = stream; }

            // Deflate packs data elements starting with the least significant bit.
            public void Write(int value, int count)
            {
                _buffer |= value << _count;
                _count += count;
                while (_count >= 8)
                {
                    _stream.WriteByte((byte)_buffer);
                    _buffer >>= 8;
                    _count -= 8;
                }
            }

            // Huffman codes are packed starting with their most significant bit.
            public void WriteCode(int code, int length)
            {
                int reversed = 0;
                for (int i = 0; i < length; i++) reversed |= ((code >> i) & 1) << (length - 1 - i);
                Write(reversed, length);
            }

            public void Flush()
            {
                if (_count > 0) _stream.WriteByte((byte)_buffer);
                _buffer = 0;
                _count = 0;
            }
        }

        private static void WriteUInt16(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
        }

        private static void WriteUInt32(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
            buffer[offset + 2] = (byte)(value >> 16);
            buffer[offset + 3] = (byte)(value >> 24);
        }

        private static void WriteUInt32BigEndian(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)(value >> 24);
            buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8);
            buffer[offset + 3] = (byte)value;
        }
    }
}
'@

Add-Type -TypeDefinition $source
$fullPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
[System.IO.File]::WriteAllBytes($fullPath, [DeskDecorBuild.AppIconWriter]::BuildIcon())
