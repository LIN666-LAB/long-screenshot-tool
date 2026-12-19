using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using LongShot;
static class FlowTest
{
    static Form f;
    static RichTextBox box;
    static LongImage result;
    static Exception err;
    static bool done;
    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        f = new Form();
        f.StartPosition = FormStartPosition.Manual;
        f.Bounds = new Rectangle(150, 150, 560, 460);
        f.TopMost = true;
        f.Text = "FlowTest";
        box = new RichTextBox();
        box.Dock = DockStyle.Fill;
        box.Font = new Font("Consolas", 11f);
        box.BackColor = Color.White;
        box.ForeColor = Color.Black;
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        for (int i = 0; i < 300; i++) sb.AppendLine("Line " + i.ToString("0000") + "  The quick brown fox jumps over the lazy dog 0123456789");
        box.Text = sb.ToString();
        f.Controls.Add(box);
        f.Show();
        Application.DoEvents();
        Thread.Sleep(300);
        Rectangle area = f.ClientRectangle;
        area.Location = f.PointToScreen(Point.Empty);
        Point c = new Point(area.X + area.Width / 2, area.Y + area.Height / 2);
        Native.SetCursorPos(c.X, c.Y);
        Thread.Sleep(100);
        using (RightReleaseHook h = new RightReleaseHook(area))
        {
            Thread.Sleep(100);
            CaptureEngine.WheelHook = h;
            CaptureEngine.ManualBusy = true;
            Thread t = new Thread(delegate() {
                try { result = CaptureEngine.RunManual(area, 64, 400, 26000); }
                catch (Exception ex) { err = ex; }
                done = true;
            });
            t.Start();
            Thread inj = new Thread(delegate() {
                // 用户 320ms 内连滚 8 格，再等 320ms 松开右键（此时队列还没处理完）
                for (int i = 0; i < 8; i++) { Thread.Sleep(40); h.EnqueueWheelForTest(-120); }
                Thread.Sleep(320);
                h.Released = true;
            });
            inj.Start();
            DateTime until = DateTime.Now.AddSeconds(15);
            while (!done && DateTime.Now < until)
            {
                Application.DoEvents();
                Thread.Sleep(15);
            }
            if (!done) { Console.WriteLine("FLOW FAIL 超时 log=" + CaptureEngine.Log.Count); }
            else if (err != null) { Console.WriteLine("FLOW FAIL 异常 " + err); }
            else
            {
                int accepted = 0;
                foreach (string s in CaptureEngine.Log) if (s.StartsWith("notch")) accepted++;
                Console.WriteLine("结果 h=" + result.Height + " frames=" + CaptureEngine.ManualFrames + " notchLines=" + accepted + " Broken=" + CaptureEngine.Broken);
                foreach (string s in CaptureEngine.Log) Console.WriteLine("LOG: " + s);
                bool ok = result.Height >= 930 && accepted >= 2 && !CaptureEngine.Broken;
                Console.WriteLine(ok ? "FLOW PASS" : "FLOW FAIL");
            }
            CaptureEngine.WheelHook = null;
            CaptureEngine.ManualBusy = false;
        }
        try { Environment.Exit(0); } catch {}
        return 0;
    }
}
