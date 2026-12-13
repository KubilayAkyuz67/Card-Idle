using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;

namespace SteamHayaletKart
{
    // Harici bağımlılıksız, ISO/IEC 18004 uyumlu saf C# 5 QR Kod üreticisi (Byte Mode, Version 1..6, ECC Level M)
    // Steam QR URL'leri (~38-45 bayt) Version 3 Level M (%15 hata düzeltme) içine rahatlıkla sığar.
    public static class SimpleQrEncoder
    {
        // ECC Level M (indicator = 0x00) için Versiyon 1..6 parametreleri (tüm versiyonlarda bloklar eşit boyutludur)
        private static readonly int[] VersionBlocks  = { 0, 1,  1,  1,  2,  2,  4 };
        private static readonly int[] DataCwPerBlock = { 0, 16, 28, 44, 32, 43, 27 };
        private static readonly int[] EccCwPerBlock  = { 0, 10, 16, 26, 18, 24, 16 };
        private static readonly int[] ByteCaps       = { 0, 14, 26, 42, 62, 84, 106 };

        public static Bitmap GenerateBitmap(string text, int pixelPerModule = 7, int quietZone = 4)
        {
            if (pixelPerModule < 1) pixelPerModule = 1;
            if (quietZone < 4) quietZone = 4;

            bool[,] matrix = EncodeMatrix(text);
            int n = matrix.GetLength(0);
            int imgSize = (n + quietZone * 2) * pixelPerModule;
            var bmp = new Bitmap(imgSize, imgSize, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                using (var black = new SolidBrush(Color.Black))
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

        public static Bitmap GenerateFittedBitmap(string text, int maxBoxPixels, int quietZone = 4)
        {
            if (quietZone < 4) quietZone = 4;
            bool[,] matrix = EncodeMatrix(text);
            int n = matrix.GetLength(0);
            int totalModules = n + quietZone * 2;
            int ppm = Math.Max(2, maxBoxPixels / totalModules);
            int imgSize = totalModules * ppm;

            var bmp = new Bitmap(imgSize, imgSize, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                using (var black = new SolidBrush(Color.Black))
                {
                    for (int y = 0; y < n; y++)
                    {
                        for (int x = 0; x < n; x++)
                        {
                            if (matrix[y, x])
                            {
                                g.FillRectangle(black, (x + quietZone) * ppm, (y + quietZone) * ppm, ppm, ppm);
                            }
                        }
                    }
                }
            }
            return bmp;
        }

        public static bool[,] EncodeMatrix(string text)
        {
            if (string.IsNullOrEmpty(text))
                throw new ArgumentException("QR metni boş olamaz.");

            byte[] dataBytes = Encoding.UTF8.GetBytes(text);
            int version = 1;
            while (version <= 6 && dataBytes.Length > ByteCaps[version])
                version++;
            if (version > 6)
                throw new ArgumentException("QR metni çok uzun (max 106 byte).");

            int blocks = VersionBlocks[version];
            int dataPerBlock = DataCwPerBlock[version];
            int eccPerBlock = EccCwPerBlock[version];
            int totalDataCw = blocks * dataPerBlock;
            int totalCw = blocks * (dataPerBlock + eccPerBlock);

            var bits = new List<int>();
            AddBits(bits, 0x4, 4); // Byte mode indicator
            AddBits(bits, dataBytes.Length, 8);
            foreach (byte b in dataBytes)
                AddBits(bits, b, 8);

            int maxDataBits = totalDataCw * 8;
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

            byte[] allDataCw = new byte[totalDataCw];
            for (int i = 0; i < totalDataCw; i++)
            {
                int val = 0;
                for (int b = 0; b < 8; b++)
                    val = (val << 1) | bits[i * 8 + b];
                allDataCw[i] = (byte)val;
            }

            // Çok bloklu Reed-Solomon kodlama ve harmanlama (interleaving)
            byte[][] dataBlocks = new byte[blocks][];
            byte[][] eccBlocks = new byte[blocks][];
            for (int b = 0; b < blocks; b++)
            {
                dataBlocks[b] = new byte[dataPerBlock];
                Array.Copy(allDataCw, b * dataPerBlock, dataBlocks[b], 0, dataPerBlock);
                eccBlocks[b] = ComputeReedSolomon(dataBlocks[b], eccPerBlock);
            }

            byte[] fullCw = new byte[totalCw];
            int cwIdx = 0;
            for (int i = 0; i < dataPerBlock; i++)
            {
                for (int b = 0; b < blocks; b++)
                    fullCw[cwIdx++] = dataBlocks[b][i];
            }
            for (int i = 0; i < eccPerBlock; i++)
            {
                for (int b = 0; b < blocks; b++)
                    fullCw[cwIdx++] = eccBlocks[b][i];
            }

            int size = 17 + version * 4;
            var baseModules = new bool[size, size];
            var isFunction = new bool[size, size];

            DrawFinder(baseModules, isFunction, 0, 0);
            DrawFinder(baseModules, isFunction, size - 7, 0);
            DrawFinder(baseModules, isFunction, 0, size - 7);

            // Alignment pattern (v2..v6 için merkez (size - 7, size - 7))
            if (version >= 2)
            {
                int alignPos = size - 7;
                DrawAlignment(baseModules, isFunction, alignPos, alignPos);
            }

            // Timing patterns
            for (int i = 8; i < size - 8; i++)
            {
                bool dark = (i % 2 == 0);
                SetFunc(baseModules, isFunction, 6, i, dark);
                SetFunc(baseModules, isFunction, i, 6, dark);
            }

            // Dark module: (col=8, row=4*version+9)
            SetFunc(baseModules, isFunction, 8, 4 * version + 9, true);

            // Format bilgi alanlarını rezerve et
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

            // Veri bitlerini zig-zag yerleştir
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
                            baseModules[y, x] = bit;
                            bitIdx++;
                        }
                    }
                }
            }

            // 8 ISO maske deseninden en düşük ceza puanlısını seç (ECC M = 0x00)
            bool[,] bestModules = null;
            int bestPenalty = int.MaxValue;
            for (int mask = 0; mask < 8; mask++)
            {
                var cand = (bool[,])baseModules.Clone();
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        if (!isFunction[y, x] && IsMasked(mask, y, x))
                            cand[y, x] = !cand[y, x];
                    }
                }
                int formatBits = ComputeFormatBits(0x00, mask); // 0x00 = ECC Level M
                ApplyFormatBits(cand, size, formatBits);
                int penalty = CalculatePenalty(cand, size);
                if (penalty < bestPenalty)
                {
                    bestPenalty = penalty;
                    bestModules = cand;
                }
            }

            return bestModules;
        }

        private static bool IsMasked(int mask, int y, int x)
        {
            switch (mask)
            {
                case 0: return ((y + x) % 2) == 0;
                case 1: return (y % 2) == 0;
                case 2: return (x % 3) == 0;
                case 3: return ((y + x) % 3) == 0;
                case 4: return (((y / 2) + (x / 3)) % 2) == 0;
                case 5: return (((y * x) % 2) + ((y * x) % 3)) == 0;
                case 6: return ((((y * x) % 2) + ((y * x) % 3)) % 2) == 0;
                case 7: return ((((y + x) % 2) + ((y * x) % 3)) % 2) == 0;
                default: return false;
            }
        }

        private static int ComputeFormatBits(int eccIndicator, int mask)
        {
            int data = (eccIndicator << 3) | (mask & 0x7);
            int rem = data << 10;
            for (int i = 14; i >= 10; i--)
            {
                if (((rem >> i) & 1) != 0)
                    rem ^= (0x537 << (i - 10));
            }
            return ((data << 10) | rem) ^ 0x5412;
        }

        private static void ApplyFormatBits(bool[,] modules, int size, int formatBits)
        {
            // Kopya 1 (Sol-Üst Finder çevresi): bit 14 -> (8,0) ... bit 0 -> (0,8)
            for (int i = 0; i <= 5; i++)
                modules[8, i] = ((formatBits >> (14 - i)) & 1) != 0;
            modules[8, 7] = ((formatBits >> 8) & 1) != 0;
            modules[8, 8] = ((formatBits >> 7) & 1) != 0;
            modules[7, 8] = ((formatBits >> 6) & 1) != 0;
            for (int i = 0; i <= 5; i++)
                modules[5 - i, 8] = ((formatBits >> (5 - i)) & 1) != 0;

            // Kopya 2 (Sol-Alt + Sağ-Üst):
            for (int i = 0; i < 7; i++)
                modules[size - 1 - i, 8] = ((formatBits >> (14 - i)) & 1) != 0;
            for (int i = 0; i < 8; i++)
                modules[8, size - 1 - i] = ((formatBits >> i) & 1) != 0;
        }

        private static int CalculatePenalty(bool[,] m, int size)
        {
            int penalty = 0;

            // N1: Aynı renkte >= 5 ardışık modül (yatay ve dikey)
            for (int y = 0; y < size; y++)
            {
                bool runColor = m[y, 0];
                int runLen = 1;
                for (int x = 1; x < size; x++)
                {
                    if (m[y, x] == runColor)
                    {
                        runLen++;
                    }
                    else
                    {
                        if (runLen >= 5) penalty += 3 + (runLen - 5);
                        runColor = m[y, x];
                        runLen = 1;
                    }
                }
                if (runLen >= 5) penalty += 3 + (runLen - 5);
            }
            for (int x = 0; x < size; x++)
            {
                bool runColor = m[0, x];
                int runLen = 1;
                for (int y = 1; y < size; y++)
                {
                    if (m[y, x] == runColor)
                    {
                        runLen++;
                    }
                    else
                    {
                        if (runLen >= 5) penalty += 3 + (runLen - 5);
                        runColor = m[y, x];
                        runLen = 1;
                    }
                }
                if (runLen >= 5) penalty += 3 + (runLen - 5);
            }

            // N2: 2x2 aynı renk bloklar
            for (int y = 0; y < size - 1; y++)
            {
                for (int x = 0; x < size - 1; x++)
                {
                    bool c = m[y, x];
                    if (m[y, x + 1] == c && m[y + 1, x] == c && m[y + 1, x + 1] == c)
                        penalty += 3;
                }
            }

            // N3: Finder benzeri 1:1:3:1:1 (+4 boşluk) desenleri
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x <= size - 11; x++)
                {
                    if ((m[y, x] && !m[y, x + 1] && m[y, x + 2] && m[y, x + 3] && m[y, x + 4] && !m[y, x + 5] && m[y, x + 6] &&
                         !m[y, x + 7] && !m[y, x + 8] && !m[y, x + 9] && !m[y, x + 10]) ||
                        (!m[y, x] && !m[y, x + 1] && !m[y, x + 2] && !m[y, x + 3] &&
                         m[y, x + 4] && !m[y, x + 5] && m[y, x + 6] && m[y, x + 7] && m[y, x + 8] && !m[y, x + 9] && m[y, x + 10]))
                    {
                        penalty += 40;
                    }
                }
            }
            for (int x = 0; x < size; x++)
            {
                for (int y = 0; y <= size - 11; y++)
                {
                    if ((m[y, x] && !m[y + 1, x] && m[y + 2, x] && m[y + 3, x] && m[y + 4, x] && !m[y + 5, x] && m[y + 6, x] &&
                         !m[y + 7, x] && !m[y + 8, x] && !m[y + 9, x] && !m[y + 10, x]) ||
                        (!m[y, x] && !m[y + 1, x] && !m[y + 2, x] && !m[y + 3, x] &&
                         m[y + 4, x] && !m[y + 5, x] && m[y + 6, x] && m[y + 7, x] && m[y + 8, x] && !m[y + 9, x] && m[y + 10, x]))
                    {
                        penalty += 40;
                    }
                }
            }

            // N4: Koyu modül oranı %50'den uzaklık cezası
            int darkCount = 0;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    if (m[y, x]) darkCount++;
                }
            }
            int totalModules = size * size;
            int prev5 = ((darkCount * 100) / totalModules / 5) * 5;
            int next5 = prev5 + 5;
            int dev1 = Math.Abs(prev5 - 50) / 5;
            int dev2 = Math.Abs(next5 - 50) / 5;
            penalty += Math.Min(dev1, dev2) * 10;

            return penalty;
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
