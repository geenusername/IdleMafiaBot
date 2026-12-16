using System;
using System.Collections.Generic;
using System.Text;

namespace IdleMafiaBot
{

    static class Qr
    {
        const int Size = 33, DataWords = 64, EcPerBlock = 18, Blocks = 2;

        public static bool[,] Make(string text)
        {
            byte[] data = Encoding.UTF8.GetBytes(text);
            if (data.Length > 62) return null;

            var bits = new List<bool>();
            Action<int, int> put = (v, n) => { for (int i = n - 1; i >= 0; i--) bits.Add(((v >> i) & 1) != 0); };
            put(4, 4);
            put(data.Length, 8);
            foreach (byte b in data) put(b, 8);
            int cap = DataWords * 8;
            put(0, Math.Min(4, cap - bits.Count));
            while (bits.Count % 8 != 0) bits.Add(false);
            for (int pad = 0xEC; bits.Count < cap; pad ^= 0xEC ^ 0x11) put(pad, 8);
            var words = new byte[DataWords];
            for (int i = 0; i < bits.Count; i++) if (bits[i]) words[i >> 3] |= (byte)(0x80 >> (i & 7));

            int per = DataWords / Blocks;
            byte[] div = Divisor(EcPerBlock);
            var blocks = new byte[Blocks][]; var ecs = new byte[Blocks][];
            for (int b = 0; b < Blocks; b++)
            {
                blocks[b] = new byte[per];
                Array.Copy(words, b * per, blocks[b], 0, per);
                ecs[b] = Remainder(blocks[b], div);
            }
            var all = new List<byte>();
            for (int i = 0; i < per; i++) for (int b = 0; b < Blocks; b++) all.Add(blocks[b][i]);
            for (int i = 0; i < EcPerBlock; i++) for (int b = 0; b < Blocks; b++) all.Add(ecs[b][i]);

            var m = new bool[Size, Size];
            var fixedAt = new bool[Size, Size];
            Functions(m, fixedAt);
            Place(m, fixedAt, all.ToArray());

            bool[,] best = null; int bestScore = int.MaxValue;
            for (int mask = 0; mask < 8; mask++)
            {
                var t = (bool[,])m.Clone();
                Mask(t, fixedAt, mask);
                Format(t, mask);
                int score = Penalty(t);
                if (score < bestScore) { bestScore = score; best = t; }
            }
            return best;
        }

        static void Set(bool[,] m, bool[,] f, int x, int y, bool dark) { m[y, x] = dark; f[y, x] = true; }

        static void Functions(bool[,] m, bool[,] f)
        {
            for (int i = 0; i < Size; i++) { Set(m, f, 6, i, i % 2 == 0); Set(m, f, i, 6, i % 2 == 0); }
            Finder(m, f, 3, 3); Finder(m, f, Size - 4, 3); Finder(m, f, 3, Size - 4);
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++) Set(m, f, 26 + dx, 26 + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            Format(m, 0);

            for (int i = 0; i <= 8; i++) { f[8, i] = true; f[i, 8] = true; }
            for (int i = 0; i < 8; i++) { f[8, Size - 1 - i] = true; f[Size - 1 - i, 8] = true; }
        }

        static void Finder(bool[,] m, bool[,] f, int cx, int cy)
        {
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int x = cx + dx, y = cy + dy;
                    if (x < 0 || y < 0 || x >= Size || y >= Size) continue;
                    int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    Set(m, f, x, y, d != 2 && d != 4);
                }
        }

        static void Format(bool[,] m, int mask)
        {
            int data = (0 << 3) | mask, rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = ((data << 10) | rem) ^ 0x5412;
            Func<int, bool> bit = i => ((bits >> i) & 1) != 0;
            for (int i = 0; i <= 5; i++) m[i, 8] = bit(i);
            m[7, 8] = bit(6); m[8, 8] = bit(7); m[8, 7] = bit(8);
            for (int i = 9; i < 15; i++) m[8, 14 - i] = bit(i);
            for (int i = 0; i < 8; i++) m[8, Size - 1 - i] = bit(i);
            for (int i = 8; i < 15; i++) m[Size - 15 + i, 8] = bit(i);
            m[Size - 8, 8] = true;
        }

        static void Place(bool[,] m, bool[,] f, byte[] data)
        {
            int i = 0;
            for (int right = Size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < Size; vert++)
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool up = ((right + 1) & 2) == 0;
                        int y = up ? Size - 1 - vert : vert;
                        if (f[y, x] || i >= data.Length * 8) continue;
                        m[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                        i++;
                    }
            }
        }

        static void Mask(bool[,] m, bool[,] f, int mask)
        {
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    if (f[y, x]) continue;
                    bool flip;
                    switch (mask)
                    {
                        case 0: flip = (x + y) % 2 == 0; break;
                        case 1: flip = y % 2 == 0; break;
                        case 2: flip = x % 3 == 0; break;
                        case 3: flip = (x + y) % 3 == 0; break;
                        case 4: flip = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: flip = x * y % 2 + x * y % 3 == 0; break;
                        case 6: flip = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: flip = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (flip) m[y, x] = !m[y, x];
                }
        }

        static int Penalty(bool[,] m)
        {
            int score = 0, dark = 0;
            for (int pass = 0; pass < 2; pass++)
                for (int a = 0; a < Size; a++)
                {
                    int run = 1;
                    var line = new bool[Size];
                    for (int b = 0; b < Size; b++) line[b] = pass == 0 ? m[a, b] : m[b, a];
                    for (int b = 1; b < Size; b++)
                    {
                        if (line[b] == line[b - 1]) { run++; if (run == 5) score += 3; else if (run > 5) score++; }
                        else run = 1;
                    }

                    for (int b = 0; b + 7 <= Size; b++)
                    {
                        if (!(line[b] && !line[b + 1] && line[b + 2] && line[b + 3] && line[b + 4] && !line[b + 5] && line[b + 6])) continue;
                        bool before = b >= 4 && !line[b - 1] && !line[b - 2] && !line[b - 3] && !line[b - 4];
                        bool after = b + 11 <= Size && !line[b + 7] && !line[b + 8] && !line[b + 9] && !line[b + 10];
                        if (before || after) score += 40;
                    }
                }
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    if (m[y, x]) dark++;
                    if (x + 1 < Size && y + 1 < Size && m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) score += 3;
                }
            int total = Size * Size;
            score += Math.Abs(dark * 20 - total * 10) / total * 10;
            return score;
        }

        static int Mul(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--) { z = (z << 1) ^ ((z >> 7) * 0x11D); z ^= ((y >> i) & 1) * x; }
            return z;
        }

        static byte[] Divisor(int degree)
        {
            var r = new byte[degree];
            r[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    r[j] = (byte)Mul(r[j], root);
                    if (j + 1 < degree) r[j] ^= r[j + 1];
                }
                root = Mul(root, 2);
            }
            return r;
        }

        static byte[] Remainder(byte[] data, byte[] div)
        {
            var r = new byte[div.Length];
            foreach (byte b in data)
            {
                int factor = b ^ r[0];
                Array.Copy(r, 1, r, 0, r.Length - 1);
                r[r.Length - 1] = 0;
                for (int i = 0; i < r.Length; i++) r[i] ^= (byte)Mul(div[i], factor);
            }
            return r;
        }

        public static string Svg(bool[,] m, int px)
        {
            int n = Size + 8;
            var sb = new StringBuilder();
            sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 " + n + " " + n + "\" width=\"" + px + "\" height=\"" + px + "\" shape-rendering=\"crispEdges\">");
            sb.Append("<rect width=\"" + n + "\" height=\"" + n + "\" fill=\"#fff\"/><path fill=\"#000\" d=\"");
            for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++) if (m[y, x]) sb.Append("M" + (x + 4) + "," + (y + 4) + "h1v1h-1z");
            sb.Append("\"/></svg>");
            return sb.ToString();
        }
    }
}
