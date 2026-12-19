using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using LongShot;
static class HookTest
{
    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();
        Form f = new Form();
        f.StartPosition = FormStartPosition.Manual;
        f.Bounds = new Rectangle(120, 120, 420, 320);
        f.TopMost = true;
        f.Text = "HookTest";
        f.Show();
        Application.DoEvents();
        Thread.Sleep(200);
        Rectangle area = f.Bounds;
        Point c = new Point(area.X + area.Width / 2, area.Y + area.Height / 2);
        Native.SetCursorPos(c.X, c.Y);
        Thread.Sleep(100);
        using (RightReleaseHook h = new RightReleaseHook(area))
        {
            Thread.Sleep(150);
            CaptureEngine.ManualBusy = true;
            CaptureEngine.ManualStop = false;
            RightReleaseHook.AcceptInjectedForTest = true;
            Native.mouse_event(Native.MOUSEEVENTF_WHEEL, 0, 0, -120, UIntPtr.Zero);
            Native.mouse_event(Native.MOUSEEVENTF_WHEEL, 0, 0, -120, UIntPtr.Zero);
            Thread.Sleep(250);
            int p = h.PendingWheel;
            int n1 = h.TakeWheelNotch();
            int n2 = h.TakeWheelNotch();
            int n3 = h.TakeWheelNotch();
            Console.WriteLine("拦截: pending=" + p + " notches=" + n1 + "," + n2 + "," + n3);
            bool ok1 = (p == -240 && n1 == -1 && n2 == -1 && n3 == 0);
            // 停止测试拦截 -> 注入事件应放行，不再累计
            RightReleaseHook.AcceptInjectedForTest = false;
            Native.mouse_event(Native.MOUSEEVENTF_WHEEL, 0, 0, -120, UIntPtr.Zero);
            Thread.Sleep(200);
            int p2 = h.PendingWheel;
            Console.WriteLine("放行注入: pending=" + p2);
            bool ok2 = (p2 == 0);
            // 松开右键（队列为空）应置 Released 且 ManualStop
            Native.mouse_event(0x0008, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(60);
            Native.mouse_event(0x0010, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(250);
            Console.WriteLine("松开右键: Released=" + h.Released + " ManualStop=" + CaptureEngine.ManualStop);
            bool ok3 = h.Released && CaptureEngine.ManualStop;
            Console.WriteLine((ok1 && ok2 && ok3) ? "HOOK PASS" : "HOOK FAIL");
            CaptureEngine.ManualBusy = false;
            f.Close();
            return (ok1 && ok2 && ok3) ? 0 : 1;
        }
    }
}
