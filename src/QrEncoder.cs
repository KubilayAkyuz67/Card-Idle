using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;

namespace SteamHayaletKart
{
    // Minimalist, harici bağımlılıksız saf C# QR Kod üreticisi (Byte Mode, Version 1..6, ECC Level L)
    // Steam QR URL'leri (~36-45 karakter) Version 3 veya 4'e rahatlıkla sığar.
    public static class SimpleQrEncoder
    {
        private static readonly int[] TotalCodewords = { 0, 26, 44, 70, 100, 134, 172 };
        private static readonly int[] EccCodewords   = { 0, 7, 10, 15, 20, 26, 36 }; // Level L (1 blok v1..v4, 1 blok v5..v6? v5=26, v6=2 blocks)
        // Not: Level L için Version 1..5 tek bloktur! (v1:19+7, v2:34+10, v3:55+15, v4:80+20, v5:108+26 -> max 106 byte!)
        // 106 byte Steam challenge_url (~38 byte) için fazlasıyla yeterlidir.

        public static Bitmap GenerateBitmap(string text, int pixelPerModule = 6, int quietZone = 3)
        {
            bool[,] matrix = EncodeMatrix(text);
            int n = matrix.GetLength(0);
            int imgSize = (n + quietZone * 2) * pixelPerModule;
            var bmp = new Bitmap(imgSize, imgSize);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                using (var black = new SolidBrush(Color.FromArgb(18, 22, 28)))
                {
                    for (int y = 0; y < n; y++)
                    {
                        for (int x = 0; x < n; x++)
                        {
                            if (matrix[y, x])
                            {
                                g.FillRectangle(black, (x + quietZone) * pixelPerModule, (y + quietZone) * pixelPerModule, pixelPerModule, pixelPerModule);
                            }
                        }
                    }
                }
            }
            return bmp;
        }

        private static bool[,] EncodeMatrix(string text)
        {
            if (string.IsNullOrEmpty(text))
                throw new ArgumentException("QR metni boş olamaz.");
            byte[] dataBytes = Encoding.UTF8.GetBytes(text);
            int version = 1;
            int[] dataCaps = { 0, 17, 32, 53, 78, 106 }; // Byte mode usable chars for v1..v5 (1-block Level L)
            while (version <= 5 && dataBytes.Length > dataCaps[version])
                version++;
            if (version > 5)
                throw new ArgumentException("QR metni çok uzun (max 106 byte).");

            int totalCw = TotalCodewords[version];
            int eccCw = EccCodewords[version];
            int dataCw = totalCw - eccCw;

            var bits = new List<int>();
            AddBits(bits, 0x4, 4); // Byte mode indicator
            AddBits(bits, dataBytes.Length, 8);
            foreach (byte b in dataBytes)
                AddBits(bits, b, 8);

            int maxDataBits = dataCw * 8;
            int termLen = Math.Min(4, maxDataBits - bits.Count);
            AddBits(bits, 0, termLen);
            while (bits.Count % 8 != 0)
                bits.Add(0);

            int padIdx = 0;
            while (bits.Count < maxDataBits)
            {
                AddBits(bits, (padIdx % 2 == 0) ? 0xEC : 0x11, 8);
                padIdx++;
            }

            byte[] codewords = new byte[dataCw];
            for (int i = 0; i < dataCw; i++)
            {
                int val = 0;
                for (int b = 0; b < 8; b++)
                    val = (val << 1) | bits[i * 8 + b];
                codewords[i] = (byte)val;
            }

            byte[] ecc = ComputeReedSolomon(codewords, eccCw);
            byte[] fullCw = new byte[totalCw];
            Array.Copy(codewords, 0, fullCw, 0, dataCw);
            Array.Copy(ecc, 0, fullCw, dataCw, eccCw);

            int size = 17 + version * 4;
            var modules = new bool[size, size];
            var isFunction = new bool[size, size];

            DrawFinder(modules, isFunction, 0, 0);
            DrawFinder(modules, isFunction, size - 7, 0);
            DrawFinder(modules, isFunction, 0, size - 7);

            // Alignment pattern for v2..v5
            if (version >= 2)
            {
                int alignPos = size - 7;
                DrawAlignment(modules, isFunction, alignPos, alignPos);
            }

            // Timing patterns
            for (int i = 8; i < size - 8; i++)
            {
                bool dark = (i % 2 == 0);
                SetFunc(modules, isFunction, 6, i, dark);
                SetFunc(modules, isFunction, i, 6, dark);
            }

            // Dark module
            SetFunc(modules, isFunction, 8, 4 * version + 9, true);

            // Reserve format info areas
            for (int i = 0; i < 9; i++)
            {
                if (i != 6)
                {
                    isFunction[8, i] = true;
                    isFunction[i, 8] = true;
                }
            }
            for (int i = size - 8; i < size; i++)
            {
                isFunction[8, i] = true;
                isFunction[i, 8] = true;
            }

            // Place data bits (zig-zag upward/downward)
            int bitIdx = 0;
            int totalBits = fullCw.Length * 8;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < size; vert++)
                {
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? (size - 1 - vert) : vert;
                        if (!isFunction[y, x] && bitIdx < totalBits)
                        {
                            bool bit = ((fullCw[bitIdx >> 3] >> (7 - (bitIdx & 7))) & 1) != 0;
                            modules[y, x] = bit;
                            bitIdx++;
                        }
                    }
                }
            }

            // Use Mask 0: (x + y) % 2 == 0 and apply format bits for ECC L (01) + Mask 0 (000) -> BCH = 0x77C4 (111011111000100)
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    if (!isFunction[y, x] && ((x + y) % 2 == 0))
                        modules[y, x] = !modules[y, x];
                }
            }

            int formatBits = 0x77C4;
            for (int i = 0; i <= 5; i++)
                modules[8, i] = ((formatBits >> i) & 1) != 0;
            modules[8, 7] = ((formatBits >> 6) & 1) != 0;
            modules[8, 8] = ((formatBits >> 7) & 1) != 0;
            modules[7, 8] = ((formatBits >> 8) & 1) != 0;
            for (int i = 9; i < 15; i++)
                modules[14 - i, 8] = ((formatBits >> i) & 1) != 0;

            for (int i = 0; i < 8; i++)
                modules[8, size - 1 - i] = ((formatBits >> i) & 1) != 0;
            for (int i = 8; i < 15; i++)
                modules[size - 15 + i, 8] = ((formatBits >> i) & 1) != 0;

            return modules;
        }

        private static void SetFunc(bool[,] m, bool[,] f, int x, int y, bool dark)
        {
            m[y, x] = dark;
            f[y, x] = true;
        }

        private static void DrawFinder(bool[,] m, bool[,] f, int x0, int y0)
        {
            int size = m.GetLength(0);
            for (int dy = -1; dy <= 7; dy++)
            {
                for (int dx = -1; dx <= 7; dx++)
                {
                    int x = x0 + dx, y = y0 + dy;
                    if (x < 0 || x >= size || y < 0 || y >= size) continue;
                    int dist = Math.Max(Math.Abs(dx - 3), Math.Abs(dy - 3));
                    bool dark = (dist != 2 && dist <= 3);
                    SetFunc(m, f, x, y, dark);
                }
            }
        }

        private static void DrawAlignment(bool[,] m, bool[,] f, int cx, int cy)
        {
            for (int dy = -2; dy <= 2; dy++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    SetFunc(m, f, cx + dx, cy + dy, dist != 1);
                }
            }
        }

        private static void AddBits(List<int> list, int val, int len)
        {
            for (int i = len - 1; i >= 0; i--)
                list.Add((val >> i) & 1);
        }

        private static byte[] ComputeReedSolomon(byte[] data, int eccLen)
        {
            byte[] gen = new byte[eccLen];
            gen[eccLen - 1] = 1;
            int root = 1;
            for (int i = 0; i < eccLen; i++)
            {
                for (int j = 0; j < eccLen; j++)
                {
                    gen[j] = GfMul(gen[j], (byte)root);
                    if (j + 1 < eccLen)
                        gen[j] ^= gen[j + 1];
                }
                root = GfMul((byte)root, 0x02);
            }

            byte[] rem = new byte[eccLen];
            foreach (byte b in data)
            {
                byte factor = (byte)(b ^ rem[0]);
                Array.Copy(rem, 1, rem, 0, eccLen - 1);
                rem[eccLen - 1] = 0;
                for (int j = 0; j < eccLen; j++)
                    rem[j] ^= GfMul(gen[j], factor);
            }
            return rem;
        }

        private static byte GfMul(byte x, byte y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ (((z >> 7) & 1) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return (byte)z;
        }
    }
}
