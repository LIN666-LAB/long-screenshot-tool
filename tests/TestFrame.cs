using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using LongShot;

class TestFrame
{
    [STAThread]
    static int DiffPixels(byte[] a, byte[] b, out int maxD)
    {
        int cnt = 0; maxD = 0;
        for (int i = 0; i + 2 < a.Length; i += 3)
        {
            int d = Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]);
            if (d > 6) cnt++;
            if (d > maxD) maxD = d;
        }
        return cnt;
    }

    [STAThread]
    static void Main()
    {
        try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { try { Native.SetProcessDPIAware(); } catch { } }
        Rectangle area = new Rectangle(120, 120, 420, 260);
        int maxD;
        byte[] before, shown, warned;
        using (Bitmap b0 = ScreenCapture.Grab(area)) before = ImgUtil.Tight24(b0);
        using (SelectionFrameForm f = new SelectionFrameForm(area))
        {
            f.Show();
            for (int i = 0; i < 12; i++) { Application.DoEvents(); Thread.Sleep(40); }
            using (Bitmap b1 = ScreenCapture.Grab(area)) shown = ImgUtil.Tight24(b1);
            int c1 = DiffPixels(before, shown, out maxD);
            Console.WriteLine("取景框显示后 vs 显示前：捕获区内变化像素=" + c1 + " 最大通道差=" + maxD
                + "  帧窗口Bounds=" + f.Bounds);
            f.SetWarn(true);
            for (int i = 0; i < 8; i++) { Application.DoEvents(); Thread.Sleep(40); }
            using (Bitmap b2 = ScreenCapture.Grab(area)) warned = ImgUtil.Tight24(b2);
            int c2 = DiffPixels(shown, warned, out maxD);
            Console.WriteLine("警告态切换后 vs 正常态：捕获区内变化像素=" + c2 + " 最大通道差=" + maxD);
            f.Close();
            Console.WriteLine((c1 == 0 && c2 == 0) ? "PASS 取景框（含警告变色）完全在捕获区之外" : "FAIL 取景框仍侵入捕获区");
        }
    }
}