using System;
using System.Drawing;
using LongShot;

// 用真实现场帧回放 Append：acc + frame -> 校验向下追加或向上前置拼接
class Replay
{
    static bool RowEq(byte[] x, int xr, byte[] y, int yr, int rb)
    {
        int xi = xr * rb, yi = yr * rb;
        for (int i = 0; i < rb; i++) if (x[xi + i] != y[yi + i]) return false;
        return true;
    }

    static void Main(string[] args)
    {
        if (args.Length < 2) { Console.WriteLine("用法: replay.exe <acc.png> <frame.png>"); return; }
        using (Bitmap acc = new Bitmap(args[0]))
        using (Bitmap fr = new Bitmap(args[1]))
        {
            LongImage img = new LongImage(acc.Width, 160, 26000);
            CaptureEngine.Append(img, acc, 0);
            Console.WriteLine("首帧 h=" + img.Height);
            StitchResult r = CaptureEngine.Append(img, fr, 0, true);
            Console.WriteLine("结果: matched=" + r.Matched + " prepended=" + r.Prepended
                + " new=" + r.NewRows + " off=" + r.Offset + " score=" + Math.Round(r.Score, 4)
                + " amb=" + r.Ambiguous + " fast=" + r.TooFast + " h=" + img.Height);

            if (!r.Matched)
            {
                Console.WriteLine("FAIL 未拼接（会报警）");
                Environment.Exit(1);
            }
            if (r.NewRows < 2)
            {
                Console.WriteLine("PASS 画面未产生新增内容（如仅悬停态变化），不报警");
                return;
            }
            int d = r.NewRows;
            int rb = acc.Width * 3;
            byte[] a = ImgUtil.Tight24(acc), f = ImgUtil.Tight24(fr);
            using (Bitmap outp = img.ToBitmap())
            {
                byte[] got = ImgUtil.Tight24(outp);
                int bad = 0; int expectH;
                if (r.Prepended)
                {
                    expectH = acc.Height + d;
                    for (int y = 0; y < d; y++) if (!RowEq(got, y, f, y, rb)) bad++;
                    for (int y = 0; y < acc.Height; y++) if (!RowEq(got, d + y, a, y, rb)) bad++;
                }
                else
                {
                    expectH = acc.Height + d;
                    for (int y = 0; y < acc.Height; y++) if (!RowEq(got, y, a, y, rb)) bad++;
                    for (int y = 0; y < d; y++) if (!RowEq(got, acc.Height + y, f, fr.Height - d + y, rb)) bad++;
                }
                bool ok = bad == 0 && outp.Height == expectH;
                Console.WriteLine("校验: 坏行=" + bad + " 输出高度=" + outp.Height + " 期望=" + expectH + " 方向=" + (r.Prepended ? "向上前置" : "向下追加"));
                Console.WriteLine(ok ? "PASS 拼接逐像素一致" : "FAIL 拼接内容不一致");
                Environment.Exit(ok ? 0 : 1);
            }
        }
    }
}