using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace EXray.Core
{
    /// <summary>QR codes: an encoder (byte mode, level M, falling back to L) and a decoder for codes shown on screen.</summary>
    public static class Qr
    {
        // error correction codewords per block and number of blocks, indexed by [level][version]
        static readonly int[][] EccLen =
        {
            new[] { 0, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
            new[] { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28 },
            new[] { 0, 13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
            new[] { 0, 17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 }
        };
        static readonly int[][] Blocks =
        {
            new[] { 0, 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25 },
            new[] { 0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49 },
            new[] { 0, 1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68 },
            new[] { 0, 1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81 }
        };
        static readonly int[] LevelBits = { 1, 0, 3, 2 }; // L M Q H as stored in the symbol

        // ---------- GF(256) ----------
        static readonly int[] Exp = new int[512], Log = new int[256];
        static Qr()
        {
            int x = 1; for (int i = 0; i < 255; i++) { Exp[i] = x; Log[x] = i; x <<= 1; if (x > 255) x ^= 0x11d; }
            for (int i = 255; i < 512; i++) Exp[i] = Exp[i - 255];
        }
        static int Mul(int a, int b) { return a == 0 || b == 0 ? 0 : Exp[Log[a] + Log[b]]; }
        static int Inv(int a) { return Exp[255 - Log[a]]; }

        // ---------- geometry ----------
        static int RawModules(int v)
        {
            int r = (16 * v + 128) * v + 64;
            if (v >= 2) { int a = v / 7 + 2; r -= (25 * a - 10) * a - 55; if (v >= 7) r -= 36; }
            return r;
        }
        static int DataLen(int v, int l) { return RawModules(v) / 8 - EccLen[l][v] * Blocks[l][v]; }
        static int[] Align(int v)
        {
            if (v == 1) return new int[0]; int n = v / 7 + 2, step = v == 32 ? 26 : (v * 4 + n * 2 + 1) / (n * 2 - 2) * 2; var r = new int[n]; r[0] = 6;
            for (int i = n - 1, p = v * 4 + 10; i >= 1; i--, p -= step) r[i] = p;
            return r;
        }
        static bool[,] FunctionMap(int v)
        {
            int n = v * 4 + 17; var f = new bool[n, n]; Action<int, int, int, int> box = (y, x, h, w) => { for (int i = y; i < y + h; i++) for (int j = x; j < x + w; j++) f[i, j] = true; };
            box(0, 0, 9, 9); box(0, n - 8, 9, 8); box(n - 8, 0, 8, 9); box(6, 0, 1, n); box(0, 6, n, 1);
            int[] a = Align(v); int k = a.Length;
            for (int i = 0; i < k; i++) for (int j = 0; j < k; j++) if (!((i == 0 && j == 0) || (i == 0 && j == k - 1) || (i == k - 1 && j == 0))) box(a[i] - 2, a[j] - 2, 5, 5);
            if (v >= 7) { box(0, n - 11, 6, 3); box(n - 11, 0, 3, 6); }
            return f;
        }
        static bool Mask(int m, int y, int x)
        {
            switch (m)
            {
                case 0: return (x + y) % 2 == 0; case 1: return y % 2 == 0; case 2: return x % 3 == 0; case 3: return (x + y) % 3 == 0;
                case 4: return (x / 3 + y / 2) % 2 == 0; case 5: return x * y % 2 + x * y % 3 == 0; case 6: return (x * y % 2 + x * y % 3) % 2 == 0; default: return ((x + y) % 2 + x * y % 3) % 2 == 0;
            }
        }
        static IEnumerable<int[]> Path(int n, bool[,] f)
        {
            bool up = true;
            for (int r = n - 1; r >= 1; r -= 2)
            {
                if (r == 6) r = 5;
                for (int i = 0; i < n; i++) { int y = up ? n - 1 - i : i; for (int j = 0; j < 2; j++) if (!f[y, r - j]) yield return new[] { y, r - j }; }
                up = !up;
            }
        }
        static int Format(int level, int mask) { int d = LevelBits[level] << 3 | mask, r = d; for (int i = 0; i < 10; i++) r = r << 1 ^ (r >> 9) * 0x537; return (d << 10 | r) ^ 0x5412; }
        static int Version(int v) { int r = v; for (int i = 0; i < 12; i++) r = r << 1 ^ (r >> 11) * 0x1f25; return v << 12 | r; }

        // ---------- encoding ----------
        static byte[] EccOf(byte[] d, int len)
        {
            var g = new int[len]; g[len - 1] = 1; int root = 1;
            for (int i = 0; i < len; i++) { for (int j = 0; j < len; j++) { g[j] = Mul(g[j], root); if (j + 1 < len) g[j] ^= g[j + 1]; } root = Mul(root, 2); }
            var r = new byte[len];
            foreach (byte b in d) { int k = b ^ r[0]; Array.Copy(r, 1, r, 0, len - 1); r[len - 1] = 0; for (int i = 0; i < len; i++) r[i] ^= (byte)Mul(g[i], k); }
            return r;
        }

        public static bool[,] Encode(string text)
        {
            byte[] data = Encoding.UTF8.GetBytes(text); int v = 0, l = 1;
            foreach (int level in new[] { 1, 0 }) { for (int i = 1; i <= 40; i++) if (4 + (i < 10 ? 8 : 16) + data.Length * 8 <= DataLen(i, level) * 8) { v = i; l = level; break; } if (v > 0) break; }
            if (v == 0) throw new FormatException("This text is too long for a QR code");
            var bits = new List<bool>(); Action<int, int> put = (val, n2) => { for (int i = n2 - 1; i >= 0; i--) bits.Add((val >> i & 1) != 0); };
            put(4, 4); put(data.Length, v < 10 ? 8 : 16); foreach (byte b in data) put(b, 8);
            int cap = DataLen(v, l) * 8; put(0, Math.Min(4, cap - bits.Count)); while (bits.Count % 8 != 0) bits.Add(false);
            for (int pad = 0xec; bits.Count < cap; pad ^= 0xec ^ 0x11) put(pad, 8);
            var cw = new byte[cap / 8]; for (int i = 0; i < bits.Count; i++) if (bits[i]) cw[i >> 3] |= (byte)(128 >> (i & 7));

            int nb = Blocks[l][v], el = EccLen[l][v], raw = RawModules(v) / 8, shorts = nb - raw % nb, sl = raw / nb - el; var bd = new List<byte[]>(); var be = new List<byte[]>();
            for (int i = 0, k = 0; i < nb; i++) { int len = sl + (i < shorts ? 0 : 1); byte[] d = cw.Skip(k).Take(len).ToArray(); k += len; bd.Add(d); be.Add(EccOf(d, el)); }
            var all = new List<byte>(); for (int i = 0; i <= sl; i++) foreach (byte[] d in bd) if (i < d.Length) all.Add(d[i]); for (int i = 0; i < el; i++) foreach (byte[] e in be) all.Add(e[i]);

            int n = v * 4 + 17; bool[,] f = FunctionMap(v), best = null; long bestScore = long.MaxValue; var basis = new bool[n, n];
            for (int i = 0; i < n; i++) basis[6, i] = basis[i, 6] = i % 2 == 0;
            foreach (var c in new[] { new[] { 3, 3 }, new[] { 3, n - 4 }, new[] { n - 4, 3 } })
                for (int y = -4; y <= 4; y++) for (int x = -4; x <= 4; x++) { int yy = c[0] + y, xx = c[1] + x, d = Math.Max(Math.Abs(y), Math.Abs(x)); if (yy >= 0 && yy < n && xx >= 0 && xx < n) basis[yy, xx] = d != 2 && d != 4; }
            int[] al = Align(v); int an = al.Length;
            for (int i = 0; i < an; i++) for (int j = 0; j < an; j++) if (!((i == 0 && j == 0) || (i == 0 && j == an - 1) || (i == an - 1 && j == 0))) for (int y = -2; y <= 2; y++) for (int x = -2; x <= 2; x++) basis[al[i] + y, al[j] + x] = Math.Max(Math.Abs(y), Math.Abs(x)) != 1;
            if (v >= 7) { int vb = Version(v); for (int i = 0; i < 18; i++) { bool on = (vb >> i & 1) != 0; basis[i / 3, n - 11 + i % 3] = on; basis[n - 11 + i % 3, i / 3] = on; } }
            int q = 0; var order = Path(n, f).ToList(); foreach (int[] p in order) { if (q < all.Count * 8) basis[p[0], p[1]] = (all[q >> 3] >> (7 - (q & 7)) & 1) != 0; q++; }
            for (int m = 0; m < 8; m++)
            {
                var t = (bool[,])basis.Clone(); foreach (int[] p in order) t[p[0], p[1]] ^= Mask(m, p[0], p[1]);
                int fb = Format(l, m); for (int i = 0; i < 15; i++) { bool on = (fb >> i & 1) != 0; int[] a = FormatPos1(i), b = FormatPos2(i, n); t[a[0], a[1]] = on; t[b[0], b[1]] = on; }
                t[n - 8, 8] = true;
                long s = Score(t, n); if (s < bestScore) { bestScore = s; best = t; }
            }
            return best;
        }
        // (row, column) of format bit i, bit 0 being the least significant
        static int[] FormatPos1(int i) { return i < 6 ? new[] { i, 8 } : i == 6 ? new[] { 7, 8 } : i == 7 ? new[] { 8, 8 } : i == 8 ? new[] { 8, 7 } : new[] { 8, 14 - i }; }
        static int[] FormatPos2(int i, int n) { return i < 8 ? new[] { 8, n - 1 - i } : new[] { n - 15 + i, 8 }; }
        static long Score(bool[,] t, int n)
        {
            long s = 0; int dark = 0;
            for (int dir = 0; dir < 2; dir++) for (int i = 0; i < n; i++)
                {
                    int run = 0; bool last = false; int hist = 0;
                    for (int j = 0; j < n; j++)
                    {
                        bool c = dir == 0 ? t[i, j] : t[j, i]; if (dir == 0 && c) dark++;
                        if (j > 0 && c == last) run++; else run = 1; last = c; if (run == 5) s += 3; else if (run > 5) s++;
                        hist = (hist << 1 | (c ? 1 : 0)) & 0x7ff; if (j >= 10 && (hist == 0x5d0 || hist == 0x05d)) s += 40;
                    }
                }
            for (int y = 0; y < n - 1; y++) for (int x = 0; x < n - 1; x++) if (t[y, x] == t[y, x + 1] && t[y, x] == t[y + 1, x] && t[y, x] == t[y + 1, x + 1]) s += 3;
            return s + Math.Abs(dark * 20 - n * n * 10) / (n * n) * 10;
        }

        // ---------- decoding ----------
        struct Pt { public double X, Y, M; }

        /// <summary>Finds and reads one QR code in an 8-bit grey image. Returns null when there is none.</summary>
        public static string Decode(byte[] grey, int w, int h)
        {
            bool[] b = Threshold(grey, w, h); string r = DecodeBits(b, w, h); if (r != null) return r;
            for (int i = 0; i < b.Length; i++) b[i] = !b[i]; // light code on a dark page
            return DecodeBits(b, w, h);
        }

        static bool[] Threshold(byte[] g, int w, int h)
        {
            // mean of a window around each pixel, so dark and light themes on one screen both work
            var sum = new long[(w + 1) * (h + 1)]; for (int y = 0; y < h; y++) { long row = 0; for (int x = 0; x < w; x++) { row += g[y * w + x]; sum[(y + 1) * (w + 1) + x + 1] = sum[y * (w + 1) + x + 1] + row; } }
            var r = new bool[w * h]; int k = Math.Max(20, Math.Min(w, h) / 16);
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                {
                    int x0 = Math.Max(0, x - k), x1 = Math.Min(w, x + k + 1), y0 = Math.Max(0, y - k), y1 = Math.Min(h, y + k + 1);
                    long s = sum[y1 * (w + 1) + x1] - sum[y0 * (w + 1) + x1] - sum[y1 * (w + 1) + x0] + sum[y0 * (w + 1) + x0]; r[y * w + x] = (g[y * w + x] + 12L) * (x1 - x0) * (y1 - y0) < s;
                }
            return r;
        }

        static string DecodeBits(bool[] b, int w, int h)
        {
            List<Pt> f = Finders(b, w, h); int n = Math.Min(f.Count, 24);
            for (int i = 0; i < n; i++) for (int j = i + 1; j < n; j++) for (int k = j + 1; k < n; k++)
                    {
                        Pt[] p = { f[i], f[j], f[k] }; double mod = (p[0].M + p[1].M + p[2].M) / 3; if (p.Any(q => Math.Abs(q.M - mod) > mod * 0.35)) continue;
                        // the corner is the point opposite the longest side
                        for (int c = 0; c < 3; c++)
                        {
                            Pt a = p[c], u = p[(c + 1) % 3], v = p[(c + 2) % 3]; double du = Dist(a, u), dv = Dist(a, v), hyp = Dist(u, v);
                            if (Math.Abs(du - dv) > 0.12 * Math.Max(du, dv) || Math.Abs(hyp - Math.Sqrt(du * du + dv * dv)) > 0.12 * hyp) continue;
                            if ((u.X - a.X) * (v.Y - a.Y) - (u.Y - a.Y) * (v.X - a.X) < 0) { Pt t = u; u = v; v = t; }
                            int guess = (int)Math.Round(((du + dv) / 2 / mod + 7 - 17) / 4);
                            foreach (int d in new[] { 0, 1, -1, 2, -2 }) { string s = Read(b, w, h, a, u, v, guess + d); if (s != null) return s; }
                        }
                    }
            return null;
        }
        static double Dist(Pt a, Pt b) { return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)); }

        static bool Ratio(int[] r, out double m)
        {
            int t = r[0] + r[1] + r[2] + r[3] + r[4]; m = t / 7.0; if (t < 7) return false; double e = Math.Max(m * 0.5, 0.9);
            return Math.Abs(r[0] - m) < e && Math.Abs(r[1] - m) < e && Math.Abs(r[2] - 3 * m) < 3 * Math.Max(m * 0.5, 0.6) && Math.Abs(r[3] - m) < e && Math.Abs(r[4] - m) < e;
        }
        static List<Pt> Finders(bool[] b, int w, int h)
        {
            var found = new List<Pt>(); var hits = new List<int>(); var r = new int[5];
            for (int y = 0; y < h; y++)
            {
                Array.Clear(r, 0, 5); bool cur = false;
                for (int x = 0; x <= w; x++)
                {
                    bool d = x < w && b[y * w + x]; if (x < w && d == cur) { r[4]++; continue; }
                    double m; if (cur && Ratio(r, out m))
                    {
                        double cx = x - r[4] - r[3] - r[2] / 2.0, cy, my, mx2, cx2;
                        if (Cross(b, w, h, (int)cx, y, true, m, out cy, out my) && Cross(b, w, h, (int)cx, (int)cy, false, m, out cx2, out mx2))
                        {
                            double mm = (my + mx2) / 2; int q = found.FindIndex(z => Math.Abs(z.X - cx2) < mm * 2.5 && Math.Abs(z.Y - cy) < mm * 2.5);
                            if (q < 0) { found.Add(new Pt { X = cx2, Y = cy, M = mm }); hits.Add(1); } else { Pt z = found[q]; int c = hits[q]; found[q] = new Pt { X = (z.X * c + cx2) / (c + 1), Y = (z.Y * c + cy) / (c + 1), M = (z.M * c + mm) / (c + 1) }; hits[q]++; }
                        }
                    }
                    Array.Copy(r, 1, r, 0, 4); r[4] = 1; cur = d;
                }
            }
            return found.Select((p, i) => new { p, c = hits[i] }).OrderByDescending(x => x.c).Select(x => x.p).ToList();
        }
        static bool Cross(bool[] b, int w, int h, int x, int y, bool vertical, double m, out double center, out double mod)
        {
            center = mod = 0; int lim = vertical ? h : w, p = vertical ? y : x, max = (int)(m * 6) + 4; Func<int, bool> g = i => vertical ? b[i * w + x] : b[y * w + i];
            if (p < 0 || p >= lim || !g(p)) return false; var r = new int[5]; int i1 = p, i2 = p + 1;
            while (i1 >= 0 && g(i1) && r[2] < max) { r[2]++; i1--; } while (i1 >= 0 && !g(i1) && r[1] < max) { r[1]++; i1--; } while (i1 >= 0 && g(i1) && r[0] < max) { r[0]++; i1--; }
            while (i2 < lim && g(i2) && r[2] < max) { r[2]++; i2++; } int end = i2; while (i2 < lim && !g(i2) && r[3] < max) { r[3]++; i2++; } while (i2 < lim && g(i2) && r[4] < max) { r[4]++; i2++; }
            if (!Ratio(r, out mod)) return false; center = end - r[2] / 2.0; return true;
        }

        static string Read(bool[] b, int w, int h, Pt tl, Pt tr, Pt bl, int v)
        {
            if (v < 1 || v > 40) return null; int n = v * 4 + 17; double s = n - 7, ax = (tr.X - tl.X) / s, ay = (tr.Y - tl.Y) / s, bx = (bl.X - tl.X) / s, by = (bl.Y - tl.Y) / s; var t = new bool[n, n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    int px = (int)Math.Floor(tl.X + (x - 3) * ax + (y - 3) * bx), py = (int)Math.Floor(tl.Y + (x - 3) * ay + (y - 3) * by); if (px < 0 || py < 0 || px >= w || py >= h) return null; t[y, x] = b[py * w + px];
                }
            int wrong = 0; for (int i = 8; i < n - 8; i++) { if (t[6, i] != (i % 2 == 0)) wrong++; if (t[i, 6] != (i % 2 == 0)) wrong++; }
            if (wrong > (n - 16) / 3) return null;
            int f1 = 0, f2 = 0; for (int i = 0; i < 15; i++) { int[] a = FormatPos1(i), c = FormatPos2(i, n); if (t[a[0], a[1]]) f1 |= 1 << i; if (t[c[0], c[1]]) f2 |= 1 << i; }
            int bl2 = -1, bm = 0, bd = 4; for (int l = 0; l < 4; l++) for (int m = 0; m < 8; m++) { int f = Format(l, m), d = Math.Min(Pop(f ^ f1), Pop(f ^ f2)); if (d < bd) { bd = d; bl2 = l; bm = m; } }
            if (bl2 < 0) return null;
            int raw = RawModules(v) / 8; var all = new byte[raw]; int q = 0; foreach (int[] p in Path(n, FunctionMap(v))) { if (q >= raw * 8) break; if (t[p[0], p[1]] ^ Mask(bm, p[0], p[1])) all[q >> 3] |= (byte)(128 >> (q & 7)); q++; }
            int nb = Blocks[bl2][v], el = EccLen[bl2][v], shorts = nb - raw % nb, sl = raw / nb - el; var blk = new byte[nb][]; for (int i = 0; i < nb; i++) blk[i] = new byte[sl + (i < shorts ? 0 : 1) + el];
            q = 0; for (int i = 0; i <= sl; i++) for (int j = 0; j < nb; j++) if (i < blk[j].Length - el) blk[j][i] = all[q++]; for (int i = 0; i < el; i++) for (int j = 0; j < nb; j++) blk[j][blk[j].Length - el + i] = all[q++];
            var data = new List<byte>(); foreach (byte[] k in blk) { if (!Correct(k, el)) return null; data.AddRange(k.Take(k.Length - el)); }
            return Segments(data.ToArray(), v);
        }
        static int Pop(int x) { int c = 0; while (x != 0) { x &= x - 1; c++; } return c; }

        /// <summary>Reed-Solomon correction (Berlekamp-Massey, Chien search, Forney).</summary>
        static bool Correct(byte[] m, int el)
        {
            var syn = new int[el]; bool ok = true; for (int i = 0; i < el; i++) { int s = 0; foreach (byte c in m) s = Mul(s, Exp[i]) ^ c; syn[i] = s; if (s != 0) ok = false; }
            if (ok) return true;
            var sigma = new int[el + 1]; var old = new int[el + 1]; sigma[0] = old[0] = 1; int L = 0, sh = 1, bb = 1;
            for (int i = 0; i < el; i++)
            {
                int d = syn[i]; for (int j = 1; j <= L; j++) d ^= Mul(sigma[j], syn[i - j]);
                if (d == 0) { sh++; continue; }
                var t = (int[])sigma.Clone(); int k = Mul(d, Inv(bb)); for (int j = 0; j + sh <= el; j++) sigma[j + sh] ^= Mul(k, old[j]);
                if (2 * L <= i) { L = i + 1 - L; old = t; bb = d; sh = 1; } else sh++;
            }
            if (L == 0 || L > el / 2) return false;
            var om = new int[el]; for (int i = 0; i < el; i++) for (int j = 0; j <= Math.Min(i, L); j++) om[i] ^= Mul(sigma[j], syn[i - j]);
            int hit = 0;
            for (int pos = 0; pos < m.Length; pos++)
            {
                int deg = m.Length - 1 - pos, xi = Exp[(255 - deg % 255) % 255], v = 0; for (int j = L; j >= 0; j--) v = Mul(v, xi) ^ sigma[j];
                if (v != 0) continue; hit++;
                int o = 0; for (int j = el - 1; j >= 0; j--) o = Mul(o, xi) ^ om[j];
                int der = 0; for (int j = 1; j <= L; j += 2) { int p = 1; for (int e = 0; e < j - 1; e++) p = Mul(p, xi); der ^= Mul(sigma[j], p); }
                if (der == 0) return false; m[pos] ^= (byte)Mul(Exp[deg % 255], Mul(o, Inv(der)));
            }
            if (hit != L) return false;
            for (int i = 0; i < el; i++) { int s = 0; foreach (byte c in m) s = Mul(s, Exp[i]) ^ c; if (s != 0) return false; }
            return true;
        }

        static string Segments(byte[] d, int v)
        {
            int p = 0, total = d.Length * 8; var o = new List<byte>(); bool bad = false;
            Func<int, int> get = n => { if (p + n > total) { bad = true; p = total; return 0; } int r = 0; for (int i = 0; i < n; i++, p++) r = r << 1 | (d[p >> 3] >> (7 - (p & 7)) & 1); return r; };
            const string AN = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:"; int g = v < 10 ? 0 : v < 27 ? 1 : 2;
            while (!bad && total - p >= 4)
            {
                int m = get(4); if (m == 0) break;
                if (m == 4) { int n = get(g == 0 ? 8 : 16); for (int i = 0; i < n && !bad; i++) o.Add((byte)get(8)); }
                else if (m == 2) { int n = get(9 + g * 2); for (; n >= 2 && !bad; n -= 2) { int c = get(11); if (c >= 45 * 45) return null; o.Add((byte)AN[c / 45]); o.Add((byte)AN[c % 45]); } if (n == 1 && !bad) { int c = get(6); if (c >= 45) return null; o.Add((byte)AN[c]); } }
                else if (m == 1) { int n = get(10 + g * 2); for (; n >= 3 && !bad; n -= 3) o.AddRange(Encoding.ASCII.GetBytes(get(10).ToString("000"))); if (n == 2 && !bad) o.AddRange(Encoding.ASCII.GetBytes(get(7).ToString("00"))); else if (n == 1 && !bad) o.AddRange(Encoding.ASCII.GetBytes(get(4).ToString())); }
                else if (m == 7) { int e = get(8); if ((e & 0xc0) == 0x80) get(8); else if ((e & 0xe0) == 0xc0) get(16); }
                else return null;
            }
            return bad || o.Count == 0 ? null : Encoding.UTF8.GetString(o.ToArray());
        }
    }
}
