using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace LongShot
{
    // 位图工具：紧凑 24bpp 拷贝 + 逐行灰度签名
    internal static class ImgUtil
    {
        internal static byte[] Tight24(Bitmap bmp)
        {
            int w = bmp.Width, h = bmp.Height;
            byte[] outp = new byte[w * h * 3];
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int stride = bd.Stride;
                byte[] buf = new byte[Math.Abs(stride) * h];
                Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
                int rowBytes = w * 3;
                for (int y = 0; y < h; y++)
                {
                    int src = stride > 0 ? y * stride : (h - 1 - y) * (-stride);
                    Buffer.BlockCopy(buf, src, outp, y * rowBytes, rowBytes);
                }
            }
            finally { bmp.UnlockBits(bd); }
            return outp;
        }

        // 每行取 samples 个采样点，转灰度存成签名，用于快速行匹配
        internal static byte[][] Signatures(byte[] tight, int w, int h, int samples)
        {
            byte[][] sig = new byte[h][];
            int[] xs = new int[samples];
            for (int i = 0; i < samples; i++)
            {
                xs[i] = (int)((i + 0.5) * w / samples);
                if (xs[i] >= w) xs[i] = w - 1;
                if (xs[i] < 0) xs[i] = 0;
            }
            int rowBytes = w * 3;
            for (int y = 0; y < h; y++)
            {
                byte[] row = new byte[samples];
                int baseI = y * rowBytes;
                for (int i = 0; i < samples; i++)
                {
                    int p = baseI + xs[i] * 3;
                    row[i] = (byte)((tight[p] * 29 + tight[p + 1] * 150 + tight[p + 2] * 77) >> 8);
                }
                sig[y] = row;
            }
            return sig;
        }
    }

    // 纵向不断追加的长图
    internal class LongImage
    {
        internal readonly int Width;
        internal readonly int Samples;
        internal readonly int MaxHeight;
        private MemoryStream pixels = new MemoryStream();
        private List<byte[]> sig = new List<byte[]>();

        internal LongImage(int width, int samples, int maxHeight)
        {
            Width = width;
            Samples = samples;
            MaxHeight = maxHeight;
        }

        internal int Height { get { return sig.Count; } }
        internal byte[][] SigRows { get { return sig.ToArray(); } }
        internal int RowBytes { get { return Width * 3; } }
        // MemoryStream 未关闭，GetBuffer 返回底层连续像素缓冲（按行紧密排列）
        internal byte[] PixelBuffer { get { return pixels.GetBuffer(); } }

        internal void AppendFrame(byte[] tight, byte[][] frameSig, int w, int h, int fromRow)
        {
            if (fromRow < 0) fromRow = 0;
            int rowBytes = w * 3;
            for (int y = fromRow; y < h; y++)
            {
                if (Height >= MaxHeight) break;
                pixels.Write(tight, y * rowBytes, rowBytes);
                sig.Add(frameSig[y]);
            }
        }

        // 在长图顶部前置 count 行（向上滚时，新出现的内容位于当前画面之上）
        internal void PrependFrame(byte[] tight, byte[][] frameSig, int w, int h, int count)
        {
            if (count <= 0) return;
            if (count > h) count = h;
            int curH = Height;
            if (curH + count > MaxHeight) count = MaxHeight - curH;
            if (count <= 0) return;
            int rowBytes = w * 3;
            MemoryStream ns = new MemoryStream((curH + count) * rowBytes);
            try
            {
                ns.Write(tight, 0, count * rowBytes);
                byte[] old = pixels.GetBuffer();
                ns.Write(old, 0, curH * rowBytes);
            }
            catch { ns.Dispose(); return; }
            MemoryStream prev = pixels;
            pixels = ns;
            try { prev.Dispose(); } catch { }
            List<byte[]> nlist = new List<byte[]>(curH + count);
            for (int y = 0; y < count; y++) nlist.Add(frameSig[y]);
            nlist.AddRange(sig);
            sig = nlist;
        }

        internal Bitmap ToBitmap()
        {
            int h = Height;
            if (h < 1) h = 1;
            byte[] data = pixels.ToArray();
            Bitmap bmp = new Bitmap(Width, h, PixelFormat.Format24bppRgb);
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, Width, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                int rb = Width * 3;
                long basePtr = bd.Scan0.ToInt64();
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(data, y * rb, new IntPtr(basePtr + y * (long)bd.Stride), rb);
                }
            }
            finally { bmp.UnlockBits(bd); }
            return bmp;
        }
    }

    internal class StitchResult
    {
        internal bool Matched;
        internal int NewRows;
        internal double Score;
        internal int Offset = -1;      // 新帧第 0 行在累加图中的全局行号
        internal bool Ambiguous;       // 有候选但互相矛盾 / 重叠不足，不可轻信
        internal bool TooFast;         // 能定位但重叠过小（一次滚动跳了太多），不宜安全追加
        internal bool Prepended;       // 本次是向上滚：新行已前置到长图顶部
    }

    internal static class Stitcher
    {
        // 对比两帧：整帧平均差
        internal static double FrameDistance(byte[][] a, byte[][] b, int h, int samples)
        {
            if (a == null || b == null) return 1e9;
            int n = Math.Min(h, Math.Min(a.Length, b.Length));
            if (n <= 0) return 1e9;
            long sum = 0; int cnt = 0;
            int step = Math.Max(1, n / 40);
            for (int y = 0; y < n; y += step)
            {
                byte[] ra = a[y]; byte[] rb = b[y];
                for (int i = 0; i < samples; i++)
                {
                    int d = ra[i] - rb[i];
                    if (d < 0) d = -d;
                    sum += d;
                }
                cnt += samples;
            }
            return cnt == 0 ? 1e9 : (double)sum / cnt;
        }

        private static double StripScore(byte[][] acc, int p, byte[][] frame, int s, int sh, int samples, out double mean)
        {
            int strong = 0, total = 0;
            long sum = 0;
            for (int k = 0; k < sh; k += 2)
            {
                byte[] ra = acc[p + k];
                byte[] rb = frame[s + k];
                for (int i = 0; i < samples; i++)
                {
                    int d = ra[i] - rb[i];
                    if (d < 0) d = -d;
                    sum += d;
                    total++;
                    if (d > 18) strong++;
                }
            }
            mean = total == 0 ? 255.0 : (double)sum / total;
            return total == 0 ? 1.0 : (double)strong / total;
        }

        // 条带是否含有足够的横向变化（文字/图标边缘）。
        // 纯背景条带在高度重复的列表里会到处“匹配”，不能作为证据。
        private static bool StripHasInfo(byte[][] frame, int s, int sh, int samples)
        {
            long energy = 0;
            int cnt = 0;
            int step = Math.Max(1, sh / 12);
            for (int y = s; y < s + sh; y += step)
            {
                byte[] row = frame[y];
                for (int i = 1; i < samples; i++)
                {
                    int d = row[i] - row[i - 1];
                    if (d < 0) d = -d;
                    energy += d;
                    cnt++;
                }
            }
            return cnt > 0 && (double)energy / cnt > 3.5;
        }

        // 比较两段任意起点、等长的区域，返回强差异像素占比。
        // 跳过区间两端一定比例，避开吸顶分组头和边缘半行。
        private static double RegionStrong(byte[][] acc, int ao, byte[][] frame, int fs, int len, int samples, double skipRatio)
        {
            if (len <= 0) return 1.0;
            int skip = (int)(len * skipRatio);
            int y0 = skip;
            int y1 = len - skip;
            if (y1 - y0 < 8) { y0 = 0; y1 = len; }
            int strong = 0, total = 0;
            int step = Math.Max(1, (y1 - y0) / 40);
            for (int y = y0; y < y1; y += step)
            {
                byte[] ra = acc[ao + y];
                byte[] rb = frame[fs + y];
                for (int i = 0; i < samples; i++)
                {
                    int d = ra[i] - rb[i];
                    if (d < 0) d = -d;
                    total++;
                    if (d > 18) strong++;
                }
            }
            return total == 0 ? 1.0 : (double)strong / total;
        }

        private static double OverlapStrong(byte[][] acc, int off, byte[][] frame, int overlap, int samples)
        {
            return RegionStrong(acc, off, frame, 0, overlap, samples, 0.12);
        }

        // 整行像素校验：逐行比较两段等长区域，返回“无法用动态带解释的差异行”占比。
        // 复杂界面里同一重叠段可能同时有：鼠标悬停高亮（整行大面积变化，换位置后出现两段）、
        // 滚动条滑块移动（右侧窄列变化）等。
        // 策略：1) 忽略右侧滚动条窄条；2) 统计每行强差异像素数；
        //       3) 把连续坏行聚成段，只有“大面积变化”或“平均变化密度够高”的段才视为动态带
        //          （最多 3 段、每段 ≤140 行、总吸收 ≤50%）；
        //       4) 其余行（含周期性错位造成的零星文字差异）必须几乎全部一致。
        private static double RegionRows(byte[] accPix, int rowBytes, int ao,
            byte[] framePix, int fs, int len, double skipRatio)
        {
            if (accPix == null || framePix == null || len <= 0 || rowBytes <= 0) return 1.0;
            int skip = (int)(len * skipRatio);
            int y0 = skip, y1 = len - skip;
            if (y1 - y0 < 8) { y0 = 0; y1 = len; }
            int width = rowBytes / 3;
            int n = y1 - y0;
            int rightCut = width >= 120 ? Math.Min(18, width / 8) : 0;
            int leftCut = width >= 120 ? Math.Min(12, width / 16) : 0;
            int xStart = leftCut;
            int xEnd = Math.Max(1, width - rightCut);
            int effW = xEnd - xStart;
            int majorNeed = Math.Max(3, (int)(effW * 0.45));
            int[] diffPx = new int[n];
            int[] rowMinX = new int[n];
            int[] rowMaxX = new int[n];
            bool[] bad = new bool[n];
            int badRows = 0;
            for (int y = y0; y < y1; y++)
            {
                if ((ao + y + 1) * rowBytes > accPix.Length || (fs + y + 1) * rowBytes > framePix.Length) break;
                int ai = (ao + y) * rowBytes + xStart * 3;
                int fi = (fs + y) * rowBytes + xStart * 3;
                int dc = 0, mn = effW, mx = -1;
                for (int x = 0; x < effW * 3; x += 3)
                {
                    int d0 = accPix[ai + x] - framePix[fi + x];
                    int d1 = accPix[ai + x + 1] - framePix[fi + x + 1];
                    int d2 = accPix[ai + x + 2] - framePix[fi + x + 2];
                    if (d0 < 0) d0 = -d0;
                    if (d1 < 0) d1 = -d1;
                    if (d2 < 0) d2 = -d2;
                    if (d0 + d1 + d2 > 36)
                    {
                        dc++;
                        int px = x / 3;
                        if (px < mn) mn = px;
                        if (px > mx) mx = px;
                    }
                }
                diffPx[y - y0] = dc;
                rowMinX[y - y0] = mn;
                rowMaxX[y - y0] = mx;
                if (dc >= 1) { bad[y - y0] = true; badRows++; }
            }
            if (badRows == 0) return 0.0;

            // 把连续坏行（间隔 ≤2 行的小缝合并）聚成段，并判断每段是否像“真实动态带”
            int maxBand = (int)(n * 0.35);
            if (maxBand > 140) maxBand = 140;
            if (maxBand < 24) maxBand = Math.Min(24, n);
            int cap = 64;
            int[] runLen = new int[cap];
            bool[] absorbable = new bool[cap];
            int runCnt = 0;
            int i = 0;
            while (i < n)
            {
                if (!bad[i]) { i++; continue; }
                int s = i, e = i, gap = 0;
                i++;
                while (i < n)
                {
                    if (bad[i]) { e = i; gap = 0; i++; }
                    else if (gap < 2) { gap++; i++; }
                    else break;
                }
                int L = e - s + 1;
                if (runCnt >= cap) continue;
                int majorRows = 0, sumDiff = 0;
                int mnX = effW, mxX = -1;
                for (int k = s; k <= e; k++)
                {
                    if (diffPx[k] >= majorNeed) majorRows++;
                    sumDiff += diffPx[k];
                    if (rowMinX[k] < mnX) mnX = rowMinX[k];
                    if (rowMaxX[k] > mxX) mxX = rowMaxX[k];
                }
                runLen[runCnt] = L;
                // 动态带特征 A：段内一半以上是“横跨近半屏宽”的大面积变化（悬停高亮、遮罩、卡片重绘等）。
                // 仅文字/数字变化（即使整串文字都变了，也只占约 10~30% 宽度）不算动态带，避免周期性错位误接受。
                bool wideBand = L <= maxBand && majorRows * 2 >= L;
                // 动态带特征 B：小而致密的悬浮控件块（如“回到底部”圆钮、小图标状态切换）：
                // 包围盒紧凑且填充密度高（实心/半透明块，≥62%），平均每行变化像素 ≥3% 宽度；
                // 错位导致的数字/文字差异是稀疏笔画（密度约 50~60%、每行 1~2.5% 宽度），不会混过去。
                bool denseBlob = false;
                if (L >= 4 && L <= 64 && mnX <= mxX)
                {
                    int bw = mxX - mnX + 1;
                    double density = (double)sumDiff / Math.Max(1, bw * L);
                    double avgPerRow = (double)sumDiff / L;
                    denseBlob = bw <= Math.Min(160, effW / 4) && density >= 0.62 && avgPerRow >= effW * 0.03;
                }
                absorbable[runCnt] = wideBand || denseBlob;
                runCnt++;
            }
            bool[] used = new bool[runCnt];
            int absorbed = 0;
            int maxAbsorbTotal = (int)(n * 0.50);
            for (int k = 0; k < 3; k++)
            {
                int bi = -1;
                for (int j = 0; j < runCnt; j++)
                {
                    if (used[j] || !absorbable[j]) continue;
                    if (absorbed + runLen[j] > maxAbsorbTotal) continue;
                    if (bi < 0 || runLen[j] > runLen[bi]) bi = j;
                }
                if (bi < 0) break;
                used[bi] = true;
                absorbed += runLen[bi];
            }
            int outside = n - absorbed;
            if (outside < n * 0.35) return 1.0;
            int remain = badRows - absorbed;
            return (double)remain / outside;
        }

        // 全图稀疏定位：判断一帧是否是累加图中已经存在的某一屏（用户回滚/停留）。
        // 返回帧顶在累加图中的行号；找不到可信位置返回 -1。
        internal static int Locate(byte[][] acc, int accH, byte[][] frame, int frameH, int samples,
            byte[] accPix = null, int rowBytes = 0, byte[] framePix = null)
        {
            if (accH < 40 || frameH < 24) return -1;
            int sh = Math.Min(96, Math.Max(24, frameH / 5));
            int s = frameH / 2 - sh / 2;
            if (s < 0) s = 0;
            if (s + sh > frameH) s = frameH - sh;
            if (!StripHasInfo(frame, s, sh, samples)) return -1;

            int bestP = -1;
            double best = 1e9, bestMean = 1e9;
            for (int p = 0; p <= accH - sh; p += 3)
            {
                double mean;
                double sc = StripScore(acc, p, frame, s, sh, samples, out mean);
                if (sc < best || (sc == best && mean < bestMean))
                {
                    best = sc; bestMean = mean; bestP = p;
                }
            }
            if (bestP < 0 || best > 0.08) return -1;

            for (int p = Math.Max(0, bestP - 3); p <= Math.Min(accH - sh, bestP + 3); p++)
            {
                double mean;
                double sc = StripScore(acc, p, frame, s, sh, samples, out mean);
                if (sc < best || (sc == best && mean < bestMean))
                {
                    best = sc; bestMean = mean; bestP = p;
                }
            }

            int offset = bestP - s;
            if (offset < 0) offset = 0;
            if (offset > accH - 8) return -1;

            int common = Math.Min(frameH, accH - offset);
            if (common < frameH / 2) return -1;

            // 回滚定位要求几乎是同一批像素（正确时差异行比例接近 0）；
            // 优先用整行像素校验，避免高度重复但每行略有差异的列表被误判。
            double whole;
            if (accPix != null && framePix != null)
            {
                int edge = Math.Min(24, Math.Max(8, frameH / 14));
                int fy0 = edge, fy1 = common - edge;
                if (fy1 - fy0 < 24) { fy0 = 0; fy1 = common; }
                whole = RegionRows(accPix, rowBytes, offset + fy0, framePix, fy0, fy1 - fy0, 0.04);
            }
            else whole = RegionStrong(acc, offset, frame, 0, common, samples, 0.10);
            if (whole > 0.02) return -1;
            return offset;
        }

        // 在累加图尾部寻找新帧的位置，返回可追加的新行数。
        // 多锚点一致性：多个不同高度的条带必须推出同一个纵向偏移；
        // 并要求足够的重叠比例，避免快速滚动、重复列表造成的误配。
        internal static StitchResult Match(byte[][] acc, int accH, byte[][] frame, int frameH, int samples, double threshold, int expectedNewRows,
            byte[] accPix = null, int rowBytes = 0, byte[] framePix = null)
        {
            StitchResult res = new StitchResult();
            res.Matched = false;
            res.NewRows = frameH;
            res.Score = 1e9;
            res.Offset = -1;
            res.Ambiguous = false;
            if (accH < 20 || frameH < 24) return res;

            int sh = Math.Min(80, Math.Max(16, frameH / 10));
            if (accH < sh + 2) return res;

            // safeOv：允许安全追加所需的最小重叠（约 20% 且不少于一个条带）。
            // searchMinOv：搜索阶段允许的极小重叠，用来识别“一次跳太远”的帧，而不是把它误配到相似位置。
            int safeOv = Math.Max((int)(frameH * 0.25), sh);
            int searchMinOv = 12;
            int maxOv = Math.Min(frameH, accH);
            if (maxOv < searchMinOv) { res.Ambiguous = true; return res; }

            int ovLo = searchMinOv;
            int ovHi = maxOv;
            if (expectedNewRows > 4 && expectedNewRows < frameH)
            {
                int expOv = frameH - expectedNewRows;
                int lo = expOv - Math.Max(48, expOv / 2);
                int hi = expOv * 2 + 80;
                if (lo < searchMinOv) lo = searchMinOv;
                if (hi > ovHi) hi = ovHi;
                if (hi > lo) { ovLo = lo; ovHi = hi; }
            }

            // offset = 帧第 0 行在累加图中的位置；overlap = accH - offset
            int offLo = accH - ovHi;
            int offHi = accH - ovLo;
            if (offLo < 0) offLo = 0;
            if (offHi > accH - sh) offHi = accH - sh;
            if (offHi < offLo) { res.Ambiguous = true; return res; }

            // 14 个较短锚点条带：即使画面中有大段悬停高亮/动态带（会污染一部分条带），
            // 也仍有足够多落在干净区域的内容条带投出正确偏移，再由整段 RegionRows 拍板。
            double[] anchors = new double[] { 0.02, 0.09, 0.16, 0.23, 0.30, 0.37, 0.44, 0.51, 0.58, 0.65, 0.72, 0.79, 0.86, 0.93 };
            List<int> offVotes = new List<int>();
            List<double> scoreVotes = new List<double>();

            for (int ai = 0; ai < anchors.Length; ai++)
            {
                int s = (int)(frameH * anchors[ai]);
                if (s + sh > frameH) s = frameH - sh;
                if (s < 0) continue;
                if (!StripHasInfo(frame, s, sh, samples)) continue;

                int pLo = offLo + s;
                int pHi = offHi + s;
                if (pLo < 0) pLo = 0;
                if (pHi > accH - sh) pHi = accH - sh;
                if (pHi < pLo) continue;

                int coarse = (pHi - pLo > 500) ? 3 : 1;
                double bestScore = 1e9, bestMean = 1e9;
                int bestP = -1;
                for (int p = pLo; p <= pHi; p += coarse)
                {
                    double mean;
                    double sc = StripScore(acc, p, frame, s, sh, samples, out mean);
                    if (sc < bestScore || (sc == bestScore && mean < bestMean))
                    {
                        bestScore = sc; bestMean = mean; bestP = p;
                    }
                }
                if (bestP >= 0)
                {
                    int lo2 = Math.Max(pLo, bestP - coarse - 1);
                    int hi2 = Math.Min(pHi, bestP + coarse + 1);
                    for (int p = lo2; p <= hi2; p++)
                    {
                        double mean;
                        double sc = StripScore(acc, p, frame, s, sh, samples, out mean);
                        if (sc < bestScore || (sc == bestScore && mean < bestMean))
                        {
                            bestScore = sc; bestMean = mean; bestP = p;
                        }
                    }
                }
                if (bestP < 0 || bestScore > threshold) continue;

                offVotes.Add(bestP - s);
                scoreVotes.Add(bestScore);
            }

            int votes = offVotes.Count;
            if (votes == 0)
            {
                // 没有任何条带能对上：可能滚太快跳走、撕裂帧，或确实到底
                res.Ambiguous = false;
                return res;
            }

            // 每个锚点推出的偏移作为候选（容差 4px 去重）。
            // 重复列表里不同条带可能各自落在相似行上，因此不要求所有锚点一致，
            // 而是用“整段重叠区强差异占比”对候选逐一拍板。
            List<int> cand = new List<int>();
            for (int j = 0; j < votes; j++)
            {
                bool near = false;
                for (int k = 0; k < cand.Count; k++)
                {
                    if (Math.Abs(cand[k] - offVotes[j]) <= 4) { near = true; break; }
                }
                if (!near) cand.Add(offVotes[j]);
            }

            int bestOffset = -1, bestOverlap = 0, support = 0;
            double bestWhole = 1e9;
            for (int ci = 0; ci < cand.Count; ci++)
            {
                int offset = cand[ci];
                if (offset < 0) offset = 0;
                if (offset > accH - searchMinOv) offset = accH - searchMinOv;
                int overlap = accH - offset;
                if (overlap > frameH) overlap = frameH;
                if (overlap < searchMinOv) continue;

                int sup = 0;
                for (int j = 0; j < votes; j++)
                {
                    if (Math.Abs(offVotes[j] - offset) <= 4) sup++;
                }

                double whole;
                if (accPix != null && framePix != null)
                {
                    // 忽略帧最上/最下约 20px 的屏幕边缘带（可容纳悬浮条、光标、装饰等固定叠加）
                    int edge = Math.Min(24, Math.Max(8, frameH / 14));
                    int fy0 = edge, fy1 = overlap - edge;
                    if (fy1 - fy0 < 24) { fy0 = 0; fy1 = overlap; }
                    whole = RegionRows(accPix, rowBytes, offset + fy0, framePix, fy0, fy1 - fy0, 0.04);
                }
                else whole = OverlapStrong(acc, offset, frame, overlap, samples);
                // 无损屏幕拷贝正确对齐时差异行比例为 0；超过 2% 基本意味着错位/不同行。
                double allow = 0.02;
                if (whole <= allow && whole < bestWhole)
                {
                    bestWhole = whole;
                    bestOffset = offset;
                    bestOverlap = overlap;
                    support = sup;
                }
            }

            if (bestOffset < 0)
            {
                res.Ambiguous = true;
                res.Score = bestWhole < 1e8 ? bestWhole : 1.0;
                return res;
            }

            // 定位是可信的，但重叠太小（用户一次滚了近一屏）：硬拼容易漏行/错位，
            // 按“太快”处理，由上层提示放慢，而不是追加一段没有把握的内容。
            if (bestOverlap < safeOv)
            {
                res.Matched = false;
                res.TooFast = true;
                res.Ambiguous = false;
                res.NewRows = 0;
                res.Offset = bestOffset;
                res.Score = bestWhole;
                return res;
            }

            int newRows = frameH - bestOverlap;
            if (newRows < 0) newRows = 0;
            if (newRows > frameH) newRows = frameH;

            res.Matched = true;
            res.Offset = bestOffset;
            res.NewRows = newRows;
            res.Score = bestWhole;
            return res;
        }

        // 向上滚：新帧的内容位于已拼长图之上，需要把顶部 d 行前置到长图最前面。
        // 判定方式：帧内信息条带在已拼图的前 frameH 行里找到对齐点 p，推出 d = s - p，
        // 再用整段像素校验确认 帧[d..] == 长图[0..]（同样忽略一段连续动态带）。
        // 返回 NewRows = d（要前置的行数），Offset = -d，Prepended = true。
        internal static StitchResult MatchPrepend(byte[][] acc, int accH, byte[][] frame, int frameH, int samples, double threshold,
            byte[] accPix, int rowBytes, byte[] framePix)
        {
            StitchResult res = new StitchResult();
            res.Matched = false;
            res.NewRows = 0;
            res.Score = 1e9;
            res.Offset = -1;
            if (accH < 20 || frameH < 24) return res;

            int sh = Math.Min(80, Math.Max(16, frameH / 10));
            int safeOv = Math.Max((int)(frameH * 0.20), sh);
            if (accH < safeOv) return res;
            if (accH < sh + 2) return res;

            double[] anchors = new double[] { 0.02, 0.09, 0.16, 0.23, 0.30, 0.37, 0.44, 0.51, 0.58, 0.65, 0.72, 0.79, 0.86, 0.93 };
            List<int> ds = new List<int>();
            for (int ai = 0; ai < anchors.Length; ai++)
            {
                int s = (int)(frameH * anchors[ai]);
                if (s + sh > frameH) s = frameH - sh;
                if (s < 1) continue;
                if (!StripHasInfo(frame, s, sh, samples)) continue;

                // 对齐点 p = s - d，必须 p < s（d≥1 才有前置含义），且重叠足够
                int pLo = safeOv - (frameH - s);
                if (pLo < 0) pLo = 0;
                int pHi = Math.Min(accH - sh, s - 1);
                if (pHi < pLo) continue;

                double bestScore = 1e9, bestMean = 1e9;
                int bestP = -1;
                for (int p = pLo; p <= pHi; p++)
                {
                    double mean;
                    double sc = StripScore(acc, p, frame, s, sh, samples, out mean);
                    if (sc < bestScore || (sc == bestScore && mean < bestMean))
                    {
                        bestScore = sc; bestMean = mean; bestP = p;
                    }
                }
                if (bestP < 0 || bestScore > threshold) continue;
                int d = s - bestP;
                if (d < 1) continue;
                bool near = false;
                for (int k = 0; k < ds.Count; k++) { if (Math.Abs(ds[k] - d) <= 4) { near = true; break; } }
                if (!near) ds.Add(d);
            }
            if (ds.Count == 0) return res;

            int bestD = -1;
            double bestWhole = 1e9;
            for (int i = 0; i < ds.Count; i++)
            {
                int d = ds[i];
                int overlap = frameH - d;
                if (overlap > accH) overlap = accH;
                if (overlap < safeOv) continue;
                double whole;
                if (accPix != null && framePix != null)
                {
                    int edge = Math.Min(24, Math.Max(8, frameH / 14));
                    int fy0 = Math.Max(d, edge);
                    int fy1 = Math.Min(d + overlap, frameH - edge);
                    if (fy1 - fy0 < 24) { fy0 = d; fy1 = d + overlap; }
                    whole = RegionRows(accPix, rowBytes, fy0 - d, framePix, fy0, fy1 - fy0, 0.04);
                }
                else whole = RegionStrong(acc, 0, frame, d, overlap, samples, 0.12);
                if (whole <= 0.02 && whole < bestWhole)
                {
                    bestWhole = whole;
                    bestD = d;
                }
            }
            if (bestD < 0)
            {
                res.Ambiguous = true;
                res.Score = 1.0;
                return res;
            }
            res.Matched = true;
            res.Prepended = true;
            res.NewRows = bestD;
            res.Offset = -bestD;
            res.Score = bestWhole;
            return res;
        }
    }
}