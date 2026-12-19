using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Collections.Generic;
using LongShot;

class StitchSim
{
    const int W = 540, FH = 624, SRC_H = 5200, ROW = 72;
    static Bitmap src;
    static byte[] srcTight;
    static int failures = 0;

    static readonly string[] Names = new string[] {
        "Doubao 2.2 Pro", "DeepSeek V4.1", "Kimi K3 HighSpeed",
        "Qwen4 Max", "GLM 5.4", "MiniMax M4", "MiMo V2.6", "Step 5"
    };
    static readonly string[] Tags = new string[] { "0.05x", "1.44x", "0.95x", "0.47x", "0.80x", "0.38x" };
    static readonly Color[] Icons = new Color[] {
        Color.FromArgb(90,140,255), Color.FromArgb(120,200,160),
        Color.FromArgb(230,150,90), Color.FromArgb(170,120,230)
    };

    static void BuildSource()
    {
        src = new Bitmap(W, SRC_H, PixelFormat.Format24bppRgb);
        using (Graphics g = Graphics.FromImage(src))
        {
            g.Clear(Color.FromArgb(26, 29, 38));
            using (Font nameF = new Font("Segoe UI", 12.5f, FontStyle.Regular))
            using (Font tagF = new Font("Segoe UI", 9f, FontStyle.Regular))
            using (Pen sep = new Pen(Color.FromArgb(38, 42, 54)))
            {
                int rows = SRC_H / ROW + 2;
                for (int i = 0; i < rows; i++)
                {
                    int y = i * ROW;
                    Color ic = Icons[i % Icons.Length];
                    using (SolidBrush b = new SolidBrush(ic))
                        g.FillEllipse(b, 24, y + 22, 28, 28);
                    string nm = Names[i % Names.Length] + " #" + i;
                    // 名字循环重复：不同序号可能同名，仅倍率/图标周期变化，制造高相似
                    TextRenderer.DrawText(g, nm, nameF, new Point(68, y + 24), Color.FromArgb(228, 233, 244));
                    string tg = Tags[(i * 3 + 1) % Tags.Length];
                    Size ts = TextRenderer.MeasureText(tg, tagF);
                    int bx = W - 40 - ts.Width - 18;
                    using (SolidBrush bb = new SolidBrush(Color.FromArgb(45, 50, 64)))
                        g.FillRectangle(bb, bx, y + 24, ts.Width + 18, 26);
                    TextRenderer.DrawText(g, tg, tagF, new Rectangle(bx, y + 24, ts.Width + 18, 26),
                        Color.FromArgb(180, 190, 210),
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    g.DrawLine(sep, 68, y + ROW - 1, W - 24, y + ROW - 1);
                }
            }
        }
        srcTight = ImgUtil.Tight24(src);
    }

    static bool hoverMode = false;
    const int HOVER_Y = 210, HOVER_H = 84;   // 光标停在选区中部，此屏幕带内的条目带悬停高亮

    static Bitmap FrameAt(int pos)
    {
        if (pos < 0) pos = 0;
        if (pos + FH > SRC_H) pos = SRC_H - FH;
        Bitmap bmp = src.Clone(new Rectangle(0, pos, W, FH), PixelFormat.Format24bppRgb);
        if (hoverMode)
        {
            // 固定屏幕位置上的悬停高亮：滚动后落在带内的条目不同，像素自然不同
            using (Graphics g = Graphics.FromImage(bmp))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(22, 255, 255, 255)))
                g.FillRectangle(b, 0, HOVER_Y, W, HOVER_H);
        }
        return bmp;
    }

    // 比较长图前 h 行与源图，返回不一致行数
    static int BadRows(LongImage img, int h)
    {
        using (Bitmap outb = img.ToBitmap())
        {
            byte[] got = ImgUtil.Tight24(outb);
            int rb = W * 3;
            int bad = 0;
            for (int y = 0; y < h; y++)
            {
                bool rowBad = false;
                int baseI = y * rb;
                for (int p = 0; p < rb; p += 3)
                {
                    int d0 = got[baseI + p] - srcTight[baseI + p];
                    int d1 = got[baseI + p + 1] - srcTight[baseI + p + 1];
                    int d2 = got[baseI + p + 2] - srcTight[baseI + p + 2];
                    if (d0 < 0) d0 = -d0; if (d1 < 0) d1 = -d1; if (d2 < 0) d2 = -d2;
                    if (d0 + d1 + d2 > 24) { rowBad = true; break; }
                }
                if (rowBad) bad++;
            }
            return bad;
        }
    }

    static void Check(string name, bool ok, string detail)
    {
        Console.WriteLine((ok ? "[PASS] " : "[FAIL] ") + name + "  " + detail);
        if (!ok) failures++;
    }

    // 模拟引擎：首帧 + 若干滚动位置，返回 (img, 接受次数, 拒绝次数, 最后new)
    static LongImage RunSeq(List<int> positions, out int accepted, out int rejected, out int lastNew)
    {
        LongImage img = new LongImage(W, 160, 26000);
        accepted = 0; rejected = 0; lastNew = 0;
        int lastDelta = 0;
        for (int k = 0; k < positions.Count; k++)
        {
            int pos = positions[k];
            using (Bitmap f = FrameAt(pos))
            {
                if (k == 0)
                {
                    CaptureEngine.Append(img, f, 0);
                    continue;
                }
                StitchResult r = CaptureEngine.Append(img, f, lastDelta, true);
                Console.WriteLine("  pos=" + pos + " H=" + img.Height + " -> m=" + r.Matched
                    + " new=" + r.NewRows + " off=" + r.Offset + " sc=" + Math.Round(r.Score, 4)
                    + " amb=" + r.Ambiguous + " fast=" + r.TooFast);
                if (r.Matched && r.NewRows >= 2)
                {
                    accepted++;
                    lastDelta = r.Prepended ? 0 : r.NewRows;
                    lastNew = r.NewRows;
                }
                else if (r.Matched)
                {
                    // 回滚/无新增
                }
                else
                {
                    rejected++;
                }
            }
        }
        return img;
    }

    static List<int> SeqUniform(int step)
    {
        List<int> p = new List<int>();
        p.Add(0);
        int pos = 0;
        while (pos + FH < SRC_H)
        {
            pos = Math.Min(pos + step, SRC_H - FH);
            p.Add(pos);
            if (pos >= SRC_H - FH) break;
        }
        return p;
    }

    static void Main(string[] args)
    {
        BuildSource();

        if (args.Length > 0 && args[0] == "dump")
        {
            string od = AppDomain.CurrentDomain.BaseDirectory;
            FrameAt(0).Save(od + "sim_0.png");
            FrameAt(360).Save(od + "sim_360.png");
            FrameAt(560).Save(od + "sim_560.png");
            FrameAt(720).Save(od + "sim_720.png");
            FrameAt(480).Save(od + "sim_480.png");
            FrameAt(960).Save(od + "sim_960.png");
            hoverMode = true;
            FrameAt(0).Save(od + "hover_0.png");
            FrameAt(480).Save(od + "hover_480.png");
            FrameAt(120).Save(od + "hover_120.png");
            hoverMode = false;
            Console.WriteLine("dumped to " + od);
            return;
        }

        // A 匀速 360（与实测滚轮 3 格一致）
        int acc, rej, lastNew;
        LongImage a = RunSeq(SeqUniform(360), out acc, out rej, out lastNew);
        int badA = BadRows(a, a.Height);
        Check("A 匀速360 拼接高度=5200", a.Height == SRC_H, "h=" + a.Height + " accepted=" + acc + " rejected=" + rej);
        Check("A 匀速360 逐行一致", badA == 0, "badRows=" + badA);

        // B 抖动步长 140~420（固定种子），都保留足够重叠
        Random rnd = new Random(20261219);
        List<int> bpos = new List<int>(); bpos.Add(0);
        int bp = 0;
        while (bp + FH < SRC_H)
        {
            int step = 140 + rnd.Next(281);
            bp = Math.Min(bp + step, SRC_H - FH);
            bpos.Add(bp);
            if (bp >= SRC_H - FH) break;
        }
        LongImage b = RunSeq(bpos, out acc, out rej, out lastNew);
        int badB = BadRows(b, b.Height);
        Check("B 抖动步长 全部接受", rej == 0, "h=" + b.Height + " accepted=" + acc + " rejected=" + rej);
        Check("B 抖动步长 逐行一致", badB == 0 && b.Height == SRC_H, "h=" + b.Height + " badRows=" + badB);

        // C 快速大步连滚、重叠过小：按“宁停勿错”拒绝追加，且不得写入错误行
        List<int> cpos = new List<int> { 0, 480, 960 };
        LongImage c = RunSeq(cpos, out acc, out rej, out lastNew);
        int cbad = BadRows(c, c.Height);
        Check("C 大步快滚 宁停不追加", c.Height == FH && rej >= 1, "h=" + c.Height + " rejected=" + rej);
        Check("C 保留内容无坏行", cbad == 0, "badRows=" + cbad);

        // D 来回滚动：前进 0/360/720，回滚到 360，再前进 1080
        List<int> dpos = new List<int> { 0, 360, 720, 360, 720, 1080 };
        LongImage d = RunSeq(dpos, out acc, out rej, out lastNew);
        int badD = BadRows(d, d.Height);
        // 0,360,720 => 1344；360/720 不增高；1080 新增 360 => 1704
        Check("D 来回滚 不重复追加", d.Height == 1704, "h=" + d.Height + " accepted=" + acc + " rejected=" + rej);
        Check("D 来回滚 逐行一致", badD == 0, "badRows=" + badD);

        // E 光标停在选区中部产生悬停高亮带：正确对齐仍应全部接受
        hoverMode = true;
        LongImage e = RunSeq(SeqUniform(360), out acc, out rej, out lastNew);
        Check("E 悬停高亮带 仍全部接受", e.Height == SRC_H && rej == 0, "h=" + e.Height + " accepted=" + acc + " rejected=" + rej);
        // 快速大步在悬停场景下同样宁停勿错
        LongImage e2 = RunSeq(new List<int> { 0, 480, 960 }, out acc, out rej, out lastNew);
        Check("E 悬停+大步快滚 宁停不追加", e2.Height == FH && rej >= 1, "h=" + e2.Height + " rejected=" + rej);
        hoverMode = false;

        // F 向上滚（向页首回看）：首帧在 pos=1500，之后每步向上 300，靠“前置拼接”把上方内容接到前面
        List<int> fpos = new List<int> { 1500, 1200, 900, 600, 300, 0 };
        LongImage fimg = RunSeq(fpos, out acc, out rej, out lastNew);
        int badF = BadRows(fimg, fimg.Height);
        Check("F 向上滚 前置拼接 全部接受", rej == 0 && fimg.Height == 1500 + FH, "h=" + fimg.Height + " accepted=" + acc + " rejected=" + rej);
        Check("F 向上滚 逐行一致", badF == 0, "badRows=" + badF);

        // G 悬停高亮 + 小步滚动（120px）：重叠区同时出现“旧高亮残留位置”和“新屏幕高亮位置”两段动态带
        // （与真实豆包模型下拉列表 13:43 现场一致），应全部正常接受，不报“太快/未对齐”
        hoverMode = true;
        List<int> gpos = new List<int>(); gpos.Add(0);
        for (int gp = 120; gp <= SRC_H - FH; gp += 120) gpos.Add(gp);
        if (gpos[gpos.Count - 1] != SRC_H - FH) gpos.Add(SRC_H - FH);
        LongImage gimg = RunSeq(gpos, out acc, out rej, out lastNew);
        Check("G 悬停小步120 两段动态带 全部接受", rej == 0 && gimg.Height == SRC_H, "h=" + gimg.Height + " accepted=" + acc + " rejected=" + rej);
        hoverMode = false;

        Console.WriteLine(failures == 0 ? "ALL PASS" : (failures + " 项失败"));
        Environment.Exit(failures == 0 ? 0 : 1);
    }
}