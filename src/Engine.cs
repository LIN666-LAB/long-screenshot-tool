using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace LongShot
{
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct POINT { internal int X; internal int Y; }

        [DllImport("user32.dll")]
        internal static extern void mouse_event(uint dwFlags, uint dx, uint dy, int dwData, UIntPtr dwExtraInfo);
        [DllImport("user32.dll")]
        internal static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")]
        internal static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")]
        internal static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")]
        internal static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")]
        internal static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")]
        internal static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")]
        internal static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")]
        internal static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")]
        internal static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        internal const uint WM_MOUSEWHEEL = 0x020A;
        internal const uint MOUSEEVENTF_WHEEL = 0x0800;
        internal const int VK_ESCAPE = 0x1B;
        internal const uint GA_ROOT = 2;

        // 把光标下最顶层窗口提到前台
        internal static void ActivateUnder(Point p)
        {
            try
            {
                POINT pt = new POINT();
                pt.X = p.X;
                pt.Y = p.Y;
                IntPtr h = WindowFromPoint(pt);
                if (h == IntPtr.Zero) return;
                IntPtr root = GetAncestor(h, GA_ROOT);
                if (root == IntPtr.Zero) root = h;
                SetForegroundWindow(root);
            }
            catch { }
        }

        // 直接把滚轮消息投递给光标下最深的子窗口
        internal static void SendWheel(Point p, int delta)
        {
            try
            {
                POINT pt = new POINT();
                pt.X = p.X;
                pt.Y = p.Y;
                IntPtr h = WindowFromPoint(pt);
                if (h == IntPtr.Zero) return;
                IntPtr wp = new IntPtr((delta & 0xFFFF) << 16);
                IntPtr lp = new IntPtr(((p.Y & 0xFFFF) << 16) | (p.X & 0xFFFF));
                SendMessage(h, WM_MOUSEWHEEL, wp, lp);
            }
            catch { }
        }
    }

    // 手动长截图的“右键松开结束”钩子。
    // 仅在录制期间存活：拦截落在选区内的右键按下/抬起，避免把右键传给目标程序
    // （弹出菜单或进入右键拖拽）；收到右键抬起时通知引擎结束。选区外的右键一律放行。
    internal sealed class RightReleaseHook : IDisposable
    {
        private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { internal int X; internal int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            internal POINT pt;
            internal uint mouseData;
            internal uint flags;
            internal uint time;
            internal IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            internal IntPtr hWnd;
            internal uint message;
            internal IntPtr wParam;
            internal IntPtr lParam;
            internal uint time;
            internal POINT pt;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        private const int WH_MOUSE_LL = 14;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_RBUTTONUP = 0x0205;
        private const int WM_MOUSEWHEEL = 0x020A;
        private const uint WM_QUIT = 0x0012;
        private const uint LLMHF_INJECTED = 0x01;
        internal static volatile bool AcceptInjectedForTest = false; // 仅自动化测试用

        private readonly Rectangle area;
        private Thread thread;
        private uint threadId;
        private IntPtr hook = IntPtr.Zero;
        private HookProc proc;
        private volatile bool stopping;
        internal volatile bool Released;

        // 录制期间累计被截获的滚轮增量（标准一格=120）。由 RunManual 逐格取走并受控注入。
        private int pendingWheel;

        internal int PendingWheel
        {
            get { return Thread.VolatileRead(ref pendingWheel); }
        }

        internal void EnqueueWheelForTest(int delta)
        {
            Interlocked.Add(ref pendingWheel, delta);
        }

        // 原子取走同一方向最多 maxCount 格的真实滚轮（返回带符号格数，如 -2 表示向下两格）。
        // 受控逐格拼接时按“每格实测位移”自适应合批：保证单批位移不超过半屏，重叠区始终充足。
        internal int TakeWheelNotches(int maxCount)
        {
            if (maxCount < 1) maxCount = 1;
            while (true)
            {
                int cur = Thread.VolatileRead(ref pendingWheel);
                int sign = cur >= 120 ? 1 : (cur <= -120 ? -1 : 0);
                if (sign == 0) return 0;
                int units = Math.Abs(cur) / 120;
                int take = units < maxCount ? units : maxCount;
                int next = cur - sign * 120 * take;
                if (Interlocked.CompareExchange(ref pendingWheel, next, cur) == cur) return sign * take;
            }
        }

        // 原子取走一格（±120）；不足一格时保留累计值，等待下一次滚轮事件补齐。
        internal int TakeWheelNotch()
        {
            while (true)
            {
                int cur = Thread.VolatileRead(ref pendingWheel);
                if (cur >= 120)
                {
                    if (Interlocked.CompareExchange(ref pendingWheel, cur - 120, cur) == cur) return 1;
                }
                else if (cur <= -120)
                {
                    if (Interlocked.CompareExchange(ref pendingWheel, cur + 120, cur) == cur) return -1;
                }
                else return 0;
            }
        }

        internal RightReleaseHook(Rectangle r)
        {
            area = r;
            thread = new Thread(Run);
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
        }

        private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && !stopping)
            {
                int msg = wParam.ToInt32();
                if (msg == WM_RBUTTONDOWN || msg == WM_RBUTTONUP)
                {
                    MSLLHOOKSTRUCT data = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                    if (area.Contains(data.pt.X, data.pt.Y))
                    {
                        if (msg == WM_RBUTTONUP)
                        {
                            Released = true;
                            // 录制中松开右键结束；若还有排队未执行的滚轮格数，由引擎先补完再结束。
                            if (!CaptureEngine.ManualBusy || Thread.VolatileRead(ref pendingWheel) == 0)
                                CaptureEngine.ManualStop = true;
                        }
                        // 吞掉选区内的右键，不传给目标窗口
                        return new IntPtr(1);
                    }
                }
                else if (msg == WM_MOUSEWHEEL && CaptureEngine.ManualBusy)
                {
                    // 录制期间截获选区内所有真实滚轮：不让目标程序按用户手速一次性滚走，
                    // 而是累计起来交给 RunManual 一格一格受控滚动、每格抓帧拼接，
                    // 这样再快的连续滚轮也不会跳帧丢重叠区。
                    MSLLHOOKSTRUCT data = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                    if (area.Contains(data.pt.X, data.pt.Y) && ((data.flags & LLMHF_INJECTED) == 0 || AcceptInjectedForTest))
                    {
                        int delta = (short)((data.mouseData >> 16) & 0xFFFF);
                        if (delta != 0)
                        {
                            Interlocked.Add(ref pendingWheel, delta);
                            return new IntPtr(1); // 吞掉原始滚轮事件
                        }
                    }
                }
            }
            return CallNextHookEx(hook, code, wParam, lParam);
        }

        private void Run()
        {
            threadId = GetCurrentThreadId();
            proc = new HookProc(Callback);
            IntPtr mod = Marshal.GetHINSTANCE(typeof(RightReleaseHook).Module);
            hook = SetWindowsHookEx(WH_MOUSE_LL, proc, mod, 0);
            MSG m;
            while (!stopping && GetMessage(out m, IntPtr.Zero, 0, 0))
            {
            }
            if (hook != IntPtr.Zero)
            {
                try { UnhookWindowsHookEx(hook); } catch { }
                hook = IntPtr.Zero;
            }
        }

        public void Dispose()
        {
            stopping = true;
            try
            {
                if (threadId != 0) PostThreadMessage(threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            }
            catch { }
            try
            {
                if (thread != null) thread.Join(800);
            }
            catch { }
        }
    }

    internal static class ScreenCapture
    {
        internal static Bitmap Grab(Rectangle r)
        {
            int w = Math.Max(1, r.Width);
            int h = Math.Max(1, r.Height);
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(r.X, r.Y, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }
    }

    internal static class CaptureEngine
    {
        internal static System.Collections.Generic.List<string> Log = new System.Collections.Generic.List<string>();
        internal static int FailCount = 0;
        internal static bool Broken = false;

        // 手动滚动模式（用户自己滚滚轮）用到的共享状态
        internal static volatile bool ManualStop = false;   // 请求结束
        internal static volatile bool ManualBusy = false;   // 还在录制中
        internal static volatile int ManualRows = 0;        // 当前已拼高度，供 HUD 显示
        internal static volatile int ManualFrames = 0;      // 已拼接次数
        internal static volatile string ManualWarn = "";    // 非空表示当前未对齐/过快，HUD 与边框变警示色
        internal static volatile bool ManualSkip = false;   // 用户选择跳过无法对齐的断层，强制续接
        internal static volatile RightReleaseHook WheelHook = null; // 录制期的右键/滚轮钩子（受控逐格滚动用）

        internal static bool EscPressed()
        {
            return (Native.GetAsyncKeyState(Native.VK_ESCAPE) & 0x8000) != 0;
        }

        private static byte[][] Sig(Bitmap bmp)
        {
            return ImgUtil.Signatures(ImgUtil.Tight24(bmp), bmp.Width, bmp.Height, 48);
        }

        // 快速稳定检测：间隔 35ms 连续两帧逐像素完全一致即认为画面停稳（最长约 0.6s）。
        // 用于受控逐格滚动：每注入一格滚轮后等画面落定再抓图，帧间位移恒定为一格。
        internal static Bitmap CaptureSettled(Rectangle rect, int samples)
        {
            Bitmap prev = ScreenCapture.Grab(rect);
            byte[] prevRaw = ImgUtil.Tight24(prev);
            for (int k = 0; k < 18; k++)
            {
                Thread.Sleep(35);
                Bitmap cur = ScreenCapture.Grab(rect);
                byte[] curRaw = ImgUtil.Tight24(cur);
                if (RawEqual(prevRaw, curRaw))
                {
                    cur.Dispose();
                    return prev;
                }
                prev.Dispose();
                prev = cur;
                prevRaw = curRaw;
            }
            return prev;
        }

        // 连续抓取直到画面真正静止：连续两帧逐像素完全一致才算稳定。
        // （平均灰度差对 1px 文字位移不敏感，平滑滚动动画中途会被误判为“稳定”。）
        internal static Bitmap CaptureStable(Rectangle rect, int delay, int samples)
        {
            Thread.Sleep(delay);
            Bitmap prev = ScreenCapture.Grab(rect);
            byte[] prevRaw = ImgUtil.Tight24(prev);
            for (int k = 0; k < 16; k++)
            {
                Thread.Sleep(90);
                Bitmap cur = ScreenCapture.Grab(rect);
                byte[] curRaw = ImgUtil.Tight24(cur);
                if (RawEqual(prevRaw, curRaw))
                {
                    cur.Dispose();
                    return prev;
                }
                prev.Dispose();
                prev = cur;
                prevRaw = curRaw;
            }
            return prev;
        }

        internal static bool RawEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        // 滚动后抓帧：先确认画面确实变化（避免抓到未重绘的旧画面），再等它稳定
        internal static string lastGrab = "";

        internal static Bitmap CaptureChanged(Rectangle rect, Bitmap baseline, int delay, int samples)
        {
            byte[][] baseSig = ImplSig(baseline, samples);
            Thread.Sleep(delay);

            Bitmap cur = ScreenCapture.Grab(rect);
            byte[][] curSig = ImplSig(cur, samples);

            int guard = 0;
            while (Stitcher.FrameDistance(baseSig, curSig, rect.Height, samples) < 0.5 && guard < 10)
            {
                cur.Dispose();
                Thread.Sleep(80);
                cur = ScreenCapture.Grab(rect);
                curSig = ImplSig(cur, samples);
                guard++;
            }

            int settled = 0;
            for (int k = 0; k < 5; k++)
            {
                Thread.Sleep(80);
                Bitmap nxt = ScreenCapture.Grab(rect);
                byte[][] nxtSig = ImplSig(nxt, samples);
                if (Stitcher.FrameDistance(curSig, nxtSig, rect.Height, samples) < 0.4)
                {
                    nxt.Dispose();
                    settled = k + 1;
                    lastGrab = "guard=" + guard + (guard >= 10 ? "(未变化!)" : "") + " settled=" + settled;
                    return cur;
                }
                cur.Dispose();
                cur = nxt;
                curSig = nxtSig;
            }
            lastGrab = "guard=" + guard + " 未稳定";
            return cur;
        }

        private static byte[][] ImplSig(Bitmap bmp, int samples)
        {
            return ImgUtil.Signatures(ImgUtil.Tight24(bmp), bmp.Width, bmp.Height, samples);
        }

        // 诊断信息追加到 diag.log（用于排查保存/UI 阶段的问题）
        internal static void Diag(string msg)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LongShotTool");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "diag.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg + Environment.NewLine,
                    System.Text.Encoding.UTF8);
            }
            catch { }
        }

        internal static void DumpLog(Rectangle rect, int h)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LongShotTool");
                Directory.CreateDirectory(dir);
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.AppendLine("time = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("rect = " + rect);
                sb.AppendLine("result height = " + h);
                foreach (string s in Log) sb.AppendLine(s);
                File.WriteAllText(Path.Combine(dir, "last_run.log"), sb.ToString(), System.Text.Encoding.UTF8);
            }
            catch { }
        }

        internal static StitchResult Append(LongImage img, Bitmap frame, int expectedNewRows, bool detectInside = false)
        {
            int w = frame.Width, h = frame.Height;
            byte[] tight = ImgUtil.Tight24(frame);
            byte[][] sig = ImgUtil.Signatures(tight, w, h, img.Samples);
            byte[] pix = img.PixelBuffer;
            int rb = img.RowBytes;
            StitchResult res = new StitchResult();
            res.Matched = true;
            res.NewRows = h;
            res.Score = 0;
            if (img.Height == 0)
            {
                img.AppendFrame(tight, sig, w, h, 0);
                return res;
            }

            // 手动回滚/回看保护（仅手动模式启用，避免自动模式每帧全图搜索）：
            // 若整帧都能在已拼长图中定位到（帧底不超过长图底），说明用户在向上回滚
            // 或原地查看，没有任何新内容，绝不追加。正常向下滚动时帧底一定超过长图底。
            if (detectInside)
            {
                int inside = Stitcher.Locate(img.SigRows, img.Height, sig, h, img.Samples, pix, rb, tight);
                if (inside >= 0 && inside + h <= img.Height + 8)
                {
                    res.Matched = true;
                    res.NewRows = 0;
                    res.Offset = inside;
                    res.Score = 0;
                    res.Ambiguous = false;
                    res.TooFast = false;
                    return res;
                }
            }

            res = Stitcher.Match(img.SigRows, img.Height, sig, h, img.Samples, 0.06, expectedNewRows, pix, rb, tight);
            if (!res.Matched)
            {
                // 可能是向上滚（往聊天记录上方翻）：新内容在当前长图顶部之上，尝试前置拼接
                StitchResult pr = Stitcher.MatchPrepend(img.SigRows, img.Height, sig, h, img.Samples, 0.06, pix, rb, tight);
                if (pr.Matched && pr.NewRows >= 2)
                {
                    img.PrependFrame(tight, sig, w, h, pr.NewRows);
                    return pr;
                }
                // 滚太快、重叠过小：直接交由上层提示，不做全图回退（避免误定位到相似旧行）
                if (res.TooFast) { res.NewRows = 0; return res; }
                // 尾部对不上：可能是用户回滚到了长图更靠前的位置。全图定位一次，
                // 若整帧本就在已拼内容中，则按“无新增”安静处理，不重复追加、不报警。
                int loc = Stitcher.Locate(img.SigRows, img.Height, sig, h, img.Samples, pix, rb, tight);
                if (loc >= 0)
                {
                    res.Matched = true;
                    res.NewRows = 0;
                    res.Offset = loc;
                    res.Score = 0;
                    res.Ambiguous = false;
                    return res;
                }
                // 真的找不到重叠（滚太快跳走/撕裂）：NewRows=0，交由上层决定等待或提示
                res.NewRows = 0;
                return res;
            }
            if (res.NewRows >= 2)
            {
                img.AppendFrame(tight, sig, w, h, h - res.NewRows);
            }
            else
            {
                // 只有 0~1 行“新内容”通常是边缘抖动或回滚，不写入，避免重复细线
                res.NewRows = 0;
            }
            return res;
        }

        // 只做全图定位，返回帧顶在长图中的行号；失败 -1
        internal static int LocateFrame(LongImage img, Bitmap frame, int samples)
        {
            try
            {
                byte[] tight = ImgUtil.Tight24(frame);
                byte[][] sig = ImgUtil.Signatures(tight, frame.Width, frame.Height, samples);
                return Stitcher.Locate(img.SigRows, img.Height, sig, frame.Height, samples);
            }
            catch { return -1; }
        }

        // 手动模式处理一帧：先识别“整屏都在已拼范围内”的回滚/浏览（不追加），
        // 否则走正常尾部匹配。这样来回滚动时不会把旧内容重复接成长图。
        internal static StitchResult ProcessManualFrame(LongImage img, Bitmap frame, int samples, int expectedNewRows)
        {
            int loc = LocateFrame(img, frame, samples);
            if (loc >= 0 && loc + frame.Height <= img.Height + 4)
            {
                StitchResult roll = new StitchResult();
                roll.Matched = true;
                roll.NewRows = 0;
                roll.Offset = loc;
                roll.Score = 0;
                Log.Add("manual 回滚/浏览已拼区 off=" + loc);
                return roll;
            }
            return Append(img, frame, expectedNewRows);
        }

        // 手动模式抓帧：在 timeoutMs 内等画面变化，真变了再等它稳定；一直没变返回 null
        internal static Bitmap TryGrabChanged(Rectangle rect, Bitmap baseline, int timeoutMs, int samples)
        {
            byte[][] baseSig = ImplSig(baseline, samples);
            Bitmap cur = null;
            byte[][] curSig = null;
            int waited = 0;
            bool changed = false;
            while (waited < timeoutMs)
            {
                if (ManualStop || EscPressed()) break;
                if (cur != null) cur.Dispose();
                cur = ScreenCapture.Grab(rect);
                curSig = ImplSig(cur, samples);
                if (Stitcher.FrameDistance(baseSig, curSig, rect.Height, samples) >= 0.5) { changed = true; break; }
                Thread.Sleep(55);
                waited += 55;
            }
            if (!changed)
            {
                if (cur != null) cur.Dispose();
                return null;
            }
            // 短暂等待（最多约 120ms）让画面停一下；高速连滚时平滑滚动动画可能一直不停，
            // 不能在这里死等 0.8s（期间用户可能已滚出画面高度、丢失重叠区）。
            // 动画中途的清晰帧同样会被整段像素校验验证，不通过则走静默追帧重试。
            byte[] curRaw = ImgUtil.Tight24(cur);
            for (int k = 0; k < 4; k++)
            {
                Thread.Sleep(30);
                Bitmap nxt = ScreenCapture.Grab(rect);
                byte[] nxtRaw = ImgUtil.Tight24(nxt);
                if (RawEqual(curRaw, nxtRaw))
                {
                    nxt.Dispose();
                    break;
                }
                cur.Dispose();
                cur = nxt;
                curRaw = nxtRaw;
            }
            return cur;
        }

        // 被拒绝帧的现场保存（%APPDATA%\LongShotTool\debug），用于事后对照
        internal static int dbgSeq = 0;
        internal static void DumpReject(LongImage img, Bitmap frame, string tag)
        {
            try
            {
                if (dbgSeq >= 12) return;
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LongShotTool", "debug");
                Directory.CreateDirectory(dir);
                dbgSeq++;
                string stem = Path.Combine(dir, tag + "_" + dbgSeq.ToString("00"));
                using (Bitmap acc = img.ToBitmap())
                {
                    acc.Save(stem + "_acc.png", ImageFormat.Png);
                }
                frame.Save(stem + "_frame.png", ImageFormat.Png);
                Diag("reject dump " + stem + " accH=" + img.Height + " frame=" + frame.Width + "x" + frame.Height);
            }
            catch { }
        }

        // 手动滚动模式：不注入任何滚轮事件，用户自己滚，工具只负责对齐拼接。
        // 对不齐（滚太快/跳屏/来回滚）时不硬拼、不重复追加，进入短暂追帧等待，
        // 由 HUD/取景框提示用户放慢或回滚；也可由用户选择跳过断层强制续接。
        internal static LongImage RunManual(Rectangle rect, int samples, int maxFrames, int maxHeight)
        {
            LongImage img = new LongImage(rect.Width, samples, maxHeight);
            Log.Clear();
            FailCount = 0;
            Broken = false;
            ManualStop = false;
            ManualBusy = true;
            ManualRows = 0;
            ManualFrames = 0;
            ManualWarn = "";
            ManualSkip = false;
            dbgSeq = 0;
            try
            {
                string dd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LongShotTool", "debug");
                if (Directory.Exists(dd)) Directory.Delete(dd, true);
            }
            catch { }

            Bitmap baseline = null;
            int lastDelta = 0;
            int stale = 0;
            int approxDelta = 0; // 实测“每一格滚轮”对应的像素位移，用于决定一次合批注入几格
            try
            {
                baseline = CaptureStable(rect, 220, samples);
                Append(img, baseline, 0);
                ManualRows = img.Height;
                Log.Add("手动模式 首帧 h=" + img.Height);

                RightReleaseHook wh = WheelHook;
                DateTime releaseDeadline = DateTime.MinValue;
                for (int i = 0; i < maxFrames; i++)
                {
                    if (EscPressed()) { Log.Add("手动结束（Esc）"); break; }
                    if (ManualStop) { Log.Add("手动结束（用户请求）"); break; }
                    if (wh != null && wh.Released)
                    {
                        // 松开右键后若还有来不及执行的排队滚轮格数，短暂补完再结束，
                        // 保证“滚了多少格就截到多少格”；不会无限等。
                        int pend = wh.PendingWheel;
                        if (pend > -120 && pend < 120)
                        {
                            Log.Add("手动结束（松开右键）");
                            break;
                        }
                        if (releaseDeadline == DateTime.MinValue) releaseDeadline = DateTime.Now.AddMilliseconds(5000);
                        if (DateTime.Now > releaseDeadline) { Log.Add("松开右键后补滚超时，结束"); break; }
                    }
                    if (img.Height >= img.MaxHeight - 10) { Log.Add("达到最大高度，结束"); break; }

                    // 受控逐格滚动：钩子把用户选区内的高速连滚全部吞下并排成队列，
                    // 这里每次只取一格（±120）注入给目标窗口，等画面停稳、拼接成功后再取下一格。
                    // 因此无论用户滚得多快，相邻抓帧的位移始终只有一格，重叠区充足、绝不跳帧。
                    int notch = 0;
                    if (wh != null)
                    {
                        int maxN = 1;
                        if (approxDelta > 0)
                        {
                            int maxShift = Math.Max(120, (int)(rect.Height * 0.5));
                            maxN = maxShift / approxDelta;
                            if (maxN < 1) maxN = 1;
                            if (maxN > 4) maxN = 4;
                        }
                        notch = wh.TakeWheelNotches(maxN);
                    }
                    if (notch != 0)
                    {
                        DateTime nt0 = DateTime.Now;
                        Native.mouse_event(Native.MOUSEEVENTF_WHEEL, 0, 0, 120 * notch, UIntPtr.Zero);
                        Bitmap g = CaptureSettled(rect, samples);
                        DateTime nt1 = DateTime.Now;
                        StitchResult rg = Append(img, g, lastDelta, true);
                        int ntCapture = (int)(nt1 - nt0).TotalMilliseconds;
                        int ntMatch = (int)(DateTime.Now - nt1).TotalMilliseconds;
                        int tries = 0;
                        while (!rg.Matched && tries < 4 && !EscPressed())
                        {
                            DumpReject(img, g, "notch");
                            g.Dispose();
                            Thread.Sleep(70);
                            g = CaptureSettled(rect, samples);
                            rg = Append(img, g, lastDelta, true);
                            tries++;
                        }
                        if (rg.Matched)
                        {
                            if (rg.NewRows >= 2)
                            {
                                int kAbs = Math.Abs(notch);
                                if (kAbs > 0) approxDelta = Math.Max(16, rg.NewRows / kAbs);
                                lastDelta = rg.Prepended ? 0 : rg.NewRows;
                                ManualFrames++;
                                ManualRows = img.Height;
                                Log.Add("notch" + (kAbs > 1 ? " x" + kAbs : "") + " new=" + rg.NewRows + " score=" + Math.Round(rg.Score, 3)
                                    + " off=" + rg.Offset + (rg.Prepended ? " prepend" : "") + " h=" + img.Height
                                    + " capture=" + ntCapture + "ms match=" + ntMatch + "ms");
                            }
                            else
                            {
                                Log.Add("notch 无新内容 off=" + rg.Offset + " capture=" + ntCapture + "ms match=" + ntMatch + "ms");
                            }
                            stale = 0;
                            ManualWarn = "";
                            if (baseline != null) baseline.Dispose();
                            baseline = g;
                            continue;
                        }
                        // 单格仍对不上（极少数：页面自身重排/动画未停）：静默多等几次，绝不立即报警
                        DumpReject(img, g, "notch");
                        g.Dispose();
                        bool rec = false;
                        DateTime rUntil = DateTime.Now.AddMilliseconds(1400);
                        while (DateTime.Now < rUntil && !EscPressed() && !ManualStop)
                        {
                            Thread.Sleep(70);
                            Bitmap g2 = CaptureSettled(rect, samples);
                            StitchResult r2 = Append(img, g2, lastDelta, true);
                            if (r2.Matched)
                            {
                                if (r2.NewRows >= 2)
                                {
                                    lastDelta = r2.Prepended ? 0 : r2.NewRows;
                                    ManualFrames++;
                                    ManualRows = img.Height;
                                    Log.Add("notch 追帧恢复 new=" + r2.NewRows + " h=" + img.Height);
                                }
                                stale = 0;
                                ManualWarn = "";
                                if (baseline != null) baseline.Dispose();
                                baseline = g2;
                                rec = true;
                                break;
                            }
                            DumpReject(img, g2, "retry");
                            g2.Dispose();
                        }
                        if (rec) continue;
                        // 极端情况仍失败：记录警告但继续处理队列，避免卡死
                        ManualWarn = "已自动重试仍对不齐，请松开右键结束或按 Esc";
                        continue;
                    }

                    if (wh != null)
                    {
                        // 钩子可用时滚轮都走队列；短暂轮询队列，屏幕没被受控滚动就几乎零开销。
                        Thread.Sleep(35);
                        // 兼容触控板/非标准注入直接引起画面变化的情况，走通用变化检测兜底。
                    }
                    int waitMs = wh != null ? 75 : 350;
                    Bitmap f = TryGrabChanged(rect, baseline, waitMs, samples);
                    if (f == null)
                    {
                        // 画面没变化。若正处于失配警告，趁静止用当前画面再对齐一次。
                        if (ManualWarn.Length > 0)
                        {
                            Bitmap g = CaptureStable(rect, 90, samples);
                            StitchResult rg = Append(img, g, lastDelta, true);
                            if (rg.Matched)
                            {
                                if (rg.NewRows >= 2)
                                {
                                    lastDelta = rg.Prepended ? 0 : rg.NewRows;
                                    ManualFrames++;
                                    ManualRows = img.Height;
                                    Log.Add("manual 静止恢复 new=" + rg.NewRows + " h=" + img.Height);
                                }
                                else
                                {
                                    Log.Add("manual 回到已知位置，解除警告");
                                }
                                stale = 0;
                                ManualWarn = "";
                                if (baseline != null) baseline.Dispose();
                                baseline = g;
                            }
                            else g.Dispose();
                        }
                        continue;
                    }

                    StitchResult r = Append(img, f, lastDelta, true);
                    Log.Add("manual new=" + r.NewRows + " score=" + Math.Round(r.Score, 3)
                        + " off=" + r.Offset + (r.Ambiguous ? " ambiguous" : "")
                        + (r.TooFast ? " toofast" : "") + (r.Prepended ? " prepend" : "") + " h=" + img.Height);

                    if (r.Matched && r.NewRows >= 2)
                    {
                        lastDelta = r.Prepended ? 0 : r.NewRows;
                        ManualFrames++;
                        ManualRows = img.Height;
                        stale = 0;
                        ManualWarn = "";
                        if (baseline != null) baseline.Dispose();
                        baseline = f;
                        continue;
                    }

                    if (r.Matched)
                    {
                        // 可信但没有新内容：回滚、到底或边缘抖动，不追加
                        stale++;
                        ManualWarn = "";
                        if (baseline != null) baseline.Dispose();
                        baseline = f;
                        if (stale > 60) { Log.Add("长时间没有新内容，自动结束"); break; }
                        continue;
                    }

                    // 不可信：可能是快速连滚/平滑滚动动画的中途帧、跳屏或重复列表歧义。
                    // 丢弃该帧后先“静默追帧”约 0.5 秒：快速滚动时下一帧往往很快就稳定下来，
                    // 能对上就直接续接、不闪警告；超过宽限期仍对不上才提示放慢/回滚，并继续追帧 2.6 秒。
                    DumpReject(img, f, "main");
                    f.Dispose();
                    stale++;
                    DateTime warnAt = DateTime.Now.AddMilliseconds(480);
                    string warnMsg = "滚动太快或未对齐：请放慢滚轮，或稍微回滚一点";
                    bool recovered = false;
                    DateTime deadline = DateTime.Now.AddMilliseconds(2600);
                    while (DateTime.Now < deadline)
                    {
                        if (ManualStop || EscPressed() || ManualSkip) break;
                        Thread.Sleep(80);
                        Bitmap g = CaptureStable(rect, 70, samples);
                        StitchResult rg = Append(img, g, lastDelta, true);
                        if (rg.Matched)
                        {
                            if (rg.NewRows >= 2)
                            {
                                lastDelta = rg.Prepended ? 0 : rg.NewRows;
                                ManualFrames++;
                                ManualRows = img.Height;
                                Log.Add("manual 追帧恢复 new=" + rg.NewRows + (rg.Prepended ? " prepend" : "") + " h=" + img.Height);
                            }
                            else
                            {
                                Log.Add("manual 追帧回到已知位置");
                            }
                            stale = 0;
                            ManualWarn = "";
                            if (baseline != null) baseline.Dispose();
                            baseline = g;
                            recovered = true;
                            break;
                        }
                        DumpReject(img, g, "retry");
                        g.Dispose();
                        if (ManualWarn.Length == 0 && DateTime.Now >= warnAt) ManualWarn = warnMsg;
                    }

                    if (recovered) continue;
                    if (ManualStop || EscPressed()) break;
                    if (ManualWarn.Length == 0) ManualWarn = warnMsg;

                    if (ManualSkip)
                    {
                        // 用户显式要求跳过对不齐的断层：把当前稳定屏作为新段强制接上。
                        ManualSkip = false;
                        Bitmap g = CaptureStable(rect, 120, samples);
                        byte[] tight = ImgUtil.Tight24(g);
                        byte[][] sg = ImgUtil.Signatures(tight, g.Width, g.Height, samples);
                        img.AppendFrame(tight, sg, g.Width, g.Height, 0);
                        if (baseline != null) baseline.Dispose();
                        baseline = g;
                        Broken = true;
                        ManualWarn = "";
                        stale = 0;
                        ManualRows = img.Height;
                        ManualFrames++;
                        Log.Add("用户跳过断层，强制续接 h=" + img.Height);
                        continue;
                    }

                    // 仍未恢复：更新变化基线并保持警告，继续等用户减速/回滚
                    Thread.Sleep(80);
                    Bitmap cur = CaptureStable(rect, 80, samples);
                    if (baseline != null) baseline.Dispose();
                    baseline = cur;
                    if (stale > 120) { Log.Add("长时间无法对齐，结束"); break; }
                }
            }
            finally
            {
                if (baseline != null) baseline.Dispose();
                ManualWarn = "";
                ManualBusy = false;
                DumpLog(rect, img.Height);
            }
            return img;
        }

        private static void Scroll(int mode, Point c, int notches)
        {
            Native.SetCursorPos(c.X, c.Y);
            Thread.Sleep(25);
            if (mode == 0)
            {
                Native.mouse_event(Native.MOUSEEVENTF_WHEEL, 0, 0, -120 * notches, UIntPtr.Zero);
            }
            else
            {
                Native.SendWheel(c, -120 * notches);
            }
        }

        internal static LongImage Run(Rectangle rect, int notches, int delay, int samples, int maxFrames, int maxHeight)
        {
            LongImage img = new LongImage(rect.Width, samples, maxHeight);
            Log.Clear();
            FailCount = 0;

            Bitmap baseline = CaptureStable(rect, delay, samples);
            int lastDelta = 0;
            Append(img, baseline, 0);
            Log.Add("首帧 h=" + img.Height);

            Point c = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
            Native.SetCursorPos(c.X, c.Y);
            Thread.Sleep(50);
            Native.ActivateUnder(c);
            Thread.Sleep(160);

            int mode = -1;      // -1 = 尚未确定滚轮注入方式
            int noNew = 0;
            try
            {
                for (int i = 0; i < maxFrames; i++)
                {
                    if (EscPressed()) break;
                    if (img.Height >= img.MaxHeight - 10) break;

                    if (mode < 0)
                    {
                        bool moved = false;
                        for (int m = 0; m < 2 && !moved; m++)
                        {
                            Scroll(m, c, notches);
                            Bitmap f = CaptureChanged(rect, baseline, delay, samples);
                            StitchResult r = Append(img, f, lastDelta);
                            Log.Add("probe m=" + m + " new=" + r.NewRows + " score=" + Math.Round(r.Score, 3) + " h=" + img.Height + " " + lastGrab);
                            if (r.NewRows > 1)
                            {
                                moved = true;
                                mode = m;
                                lastDelta = r.NewRows;
                                baseline.Dispose();
                                baseline = f;
                            }
                            else
                            {
                                f.Dispose();
                            }
                        }
                        if (!moved) { Log.Add("两种滚轮注入都无效，停止"); break; }
                        continue;
                    }

                    Scroll(mode, c, notches);
                    Bitmap f2 = CaptureChanged(rect, baseline, delay, samples);
                    StitchResult r2 = Append(img, f2, lastDelta);
                    if (!r2.Matched)
                    {
                        // 可能是抓到了重绘中的撕裂帧，重新抓一张再试
                        Log.Add("重抓: " + lastGrab);
                        f2.Dispose();
                        Thread.Sleep(120);
                        f2 = CaptureStable(rect, 200, samples);
                        r2 = Append(img, f2, lastDelta);
                    }
                    Log.Add("m=" + mode + " new=" + r2.NewRows + " score=" + Math.Round(r2.Score, 3) + " h=" + img.Height + " " + lastGrab);
                    if (r2.NewRows > 1)
                    {
                        noNew = 0;
                        FailCount = 0;
                        lastDelta = r2.NewRows;
                        baseline.Dispose();
                        baseline = f2;
                    }
                    else
                    {
                        if (r2.Score >= 1.0 && r2.NewRows == 0) FailCount++;
                        else FailCount = 0;
                        noNew++;
                        f2.Dispose();
                    }
                    if (FailCount >= 3)
                    {
                        Broken = true;
                        Log.Add("连续 3 帧无法匹配重叠区，中止");
                        break;
                    }
                    if (noNew >= 2) break;
                }
            }
            finally
            {
                if (baseline != null) baseline.Dispose();
                DumpLog(rect, img.Height);
            }
            return img;
        }
    }
}