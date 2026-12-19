using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace LongShot
{

    internal static class UI
    {
        internal static float Scale = 1f;

        internal static void Init(Form f)
        {
            try
            {
                using (Graphics g = f.CreateGraphics()) Scale = g.DpiX / 96f;
            }
            catch { Scale = 1f; }
            if (Scale < 1f) Scale = 1f;
        }

        internal static int S(double v) { return (int)Math.Round(v * Scale); }

        internal static Font F(float size) { return new Font("Microsoft YaHei UI", size); }
        internal static Font F(float size, FontStyle st) { return new Font("Microsoft YaHei UI", size, st); }

        internal static Color Lighten(Color c, double amt)
        {
            int r = (int)Math.Min(255, c.R + 255 * amt);
            int g = (int)Math.Min(255, c.G + 255 * amt);
            int b = (int)Math.Min(255, c.B + 255 * amt);
            return Color.FromArgb(c.A, r, g, b);
        }

        internal static void Round(Form f, int radius)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                int r = S(radius);
                Rectangle b = new Rectangle(0, 0, f.Width, f.Height);
                if (r * 2 > b.Width) r = b.Width / 2;
                if (r * 2 > b.Height) r = b.Height / 2;
                p.AddArc(b.X, b.Y, r, r, 180, 90);
                p.AddArc(b.Right - r, b.Y, r, r, 270, 90);
                p.AddArc(b.Right - r, b.Bottom - r, r, r, 0, 90);
                p.AddArc(b.X, b.Bottom - r, r, r, 90, 90);
                p.CloseFigure();
                f.Region = new Region(p);
            }
        }
    }

    internal class AppConfig
    {
        internal string OutDir;
        internal int Notches;
        internal int Delay;

        internal AppConfig()
        {
            OutDir = Path.Combine(DefaultRoot(), "截图");
            Notches = 3;
            Delay = 380;
        }

        internal static string DefaultRoot()
        {
            string d = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(d) || !Path.IsPathRooted(d))
                d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Desktop");
            if (string.IsNullOrEmpty(d) || !Path.IsPathRooted(d))
                d = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(d) || !Path.IsPathRooted(d))
                d = AppDomain.CurrentDomain.BaseDirectory;
            return d;
        }

        private static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "LongShotTool", "config.ini");
            }
        }

        internal static AppConfig Load()
        {
            AppConfig c = new AppConfig();
            try
            {
                if (File.Exists(FilePath))
                {
                    string[] lines = File.ReadAllLines(FilePath);
                    foreach (string line in lines)
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = line.Substring(0, eq).Trim();
                        string v = line.Substring(eq + 1).Trim();
                        if (k == "dir" && v.Length > 0) c.OutDir = v;
                        else if (k == "notches") { int n; if (int.TryParse(v, out n)) c.Notches = n; }
                        else if (k == "delay") { int n; if (int.TryParse(v, out n)) c.Delay = n; }
                    }
                }
            }
            catch { }

            // 旧默认目录（图片\截图）在本机不稳定：系统受控文件夹访问会间歇拦截。
            // 若配置仍是这个旧默认，一次性迁到 桌面\截图，用户自己改过的目录不动。
            try
            {
                DirectoryInfo di = new DirectoryInfo(c.OutDir);
                if (string.Equals(di.Name, "截图", StringComparison.OrdinalIgnoreCase)
                    && di.Parent != null
                    && string.Equals(di.Parent.Name, "Pictures", StringComparison.OrdinalIgnoreCase))
                {
                    c.OutDir = Path.Combine(DefaultRoot(), "截图");
                    c.Save();
                }
            }
            catch { }

            return c;
        }

        internal void Save()
        {
            try
            {
                string d = Path.GetDirectoryName(FilePath);
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                File.WriteAllLines(FilePath, new string[] {
                    "dir=" + OutDir,
                    "notches=" + Notches,
                    "delay=" + Delay
                });
            }
            catch { }
        }
    }

    internal class Toast : Form
    {
        private static Toast current;
        private System.Windows.Forms.Timer timer;

        private Toast(string text, int ms)
        {
            UI.Init(this);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(26, 32, 44);

            Font fnt = UI.F(10f);
            Size sz = TextRenderer.MeasureText(text, fnt);
            int w = Math.Max(UI.S(200), Math.Min(UI.S(520), sz.Width + UI.S(52)));
            int h = Math.Max(UI.S(70), sz.Height + UI.S(36));

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Bounds = new Rectangle(wa.Right - w - UI.S(24), wa.Bottom - h - UI.S(24), w, h);
            UI.Round(this, 10);

            Label lbl = new Label();
            lbl.Text = text;
            lbl.Font = fnt;
            lbl.ForeColor = Color.FromArgb(232, 238, 248);
            lbl.TextAlign = ContentAlignment.MiddleCenter;
            lbl.Dock = DockStyle.Fill;
            lbl.BackColor = Color.Transparent;
            Controls.Add(lbl);

            timer = new System.Windows.Forms.Timer();
            timer.Interval = ms;
            timer.Tick += delegate { timer.Stop(); Close(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        internal static void ShowText(string text) { ShowText(text, 2200); }

        internal static void ShowText(string text, int ms)
        {
            try
            {
                if (current != null) { current.Close(); current = null; }
                Toast t = new Toast(text, ms);
                current = t;
                t.Show();
                t.timer.Start();
            }
            catch { }
        }
    }

    internal class CountdownForm : Form
    {
        private Label lbl;

        internal CountdownForm()
        {
            UI.Init(this);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(22, 27, 38);
            Size = new Size(UI.S(150), UI.S(150));
            UI.Round(this, 16);

            lbl = new Label();
            lbl.Dock = DockStyle.Fill;
            lbl.TextAlign = ContentAlignment.MiddleCenter;
            lbl.ForeColor = Color.White;
            lbl.Font = new Font("Segoe UI", 46f, FontStyle.Bold);
            lbl.BackColor = Color.Transparent;
            lbl.Text = "3";
            Controls.Add(lbl);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        internal void SetText(string s)
        {
            lbl.Text = s;
            Refresh();
        }
    }

    // 手动滚动时套在选区外的取景框：鼠标穿透、不抢焦点，描边完全在截取区域外侧，不会被截进图里。
    internal class SelectionFrameForm : Form
    {
        private Rectangle hole;
        private int pad;
        private bool warn;

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00080000;   // WS_EX_LAYERED
                cp.ExStyle |= 0x00000020;   // WS_EX_TRANSPARENT（鼠标/滚轮穿透）
                cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        internal SelectionFrameForm(Rectangle screenArea)
        {
            UI.Init(this);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.Magenta;
            TransparencyKey = Color.Magenta;
            // 留足外扩边距，描边与提手一律画在窗口最外缘，离捕获孔 ≥ ~20px，
            // 避免任何 DPI 取整/绘制误差把装饰线画进选区而被截进长图。
            pad = UI.S(34);
            Bounds = Rectangle.Inflate(screenArea, pad, pad);
            hole = new Rectangle(pad, pad, screenArea.Width, screenArea.Height);
            DoubleBuffered = true;
        }

        internal void SetWarn(bool w)
        {
            if (warn != w) { warn = w; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // 中间区域是 TransparencyKey 透明色，不画任何像素；描边只画在窗口最外缘（远离捕获孔）。
            int w = ClientSize.Width, h = ClientSize.Height;
            int inset = Math.Max(1, UI.S(1));
            Rectangle rr = new Rectangle(inset, inset, w - inset * 2 - 1, h - inset * 2 - 1);
            Color c = warn ? Color.FromArgb(255, 159, 67) : Color.FromArgb(70, 145, 255);
            using (Pen pen = new Pen(c, UI.S(3)))
                e.Graphics.DrawRectangle(pen, rr);

            // 四角小提手，强化“取景框”观感（紧贴外缘，绝对不进入捕获孔）
            int arm = UI.S(14), thick = UI.S(4);
            using (SolidBrush b = new SolidBrush(c))
            {
                int x0 = inset, y0 = inset, x1 = w - inset - arm, y1 = h - inset - arm;
                Rectangle[] corners = new Rectangle[] {
                    new Rectangle(x0, y0, arm, thick),
                    new Rectangle(x0, y0, thick, arm),
                    new Rectangle(x1, y0, arm, thick),
                    new Rectangle(x1 + arm - thick, y0, thick, arm),
                    new Rectangle(x0, y1 + arm - thick, arm, thick),
                    new Rectangle(x0, y1, thick, arm),
                    new Rectangle(x1, y1 + arm - thick, arm, thick),
                    new Rectangle(x1 + arm - thick, y1, thick, arm)
                };
                foreach (Rectangle rc in corners) e.Graphics.FillRectangle(b, rc);
            }
        }
    }

    // 手动滚动模式的悬浮控制条：显示进度 + 完成/跳过按钮，不抢焦点
    internal class ManualHud : Form
    {
        private Label lblInfo;
        private Label tip;
        private Button btnDone;
        private Button btnSkip;
        private SelectionFrameForm frame;
        private System.Windows.Forms.Timer timer;

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            CaptureEngine.Diag("HUD shown at " + Location.X + "," + Location.Y + " " + Width + "x" + Height
                + " btn=" + btnDone.RectangleToScreen(btnDone.ClientRectangle));
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        private static Point PlaceFor(Rectangle area, Size sz)
        {
            Rectangle scr = Screen.FromRectangle(area).WorkingArea;
            int x = area.X + (area.Width - sz.Width) / 2;
            int y = area.Bottom + UI.S(12);
            if (y + sz.Height > scr.Bottom) y = area.Top - sz.Height - UI.S(12);
            if (y < scr.Top)
            {
                y = scr.Bottom - sz.Height - UI.S(16);
                x = scr.Right - sz.Width - UI.S(24);
            }
            if (x < scr.Left) x = scr.Left + UI.S(8);
            if (x + sz.Width > scr.Right) x = scr.Right - sz.Width - UI.S(8);
            Rectangle me = new Rectangle(x, y, sz.Width, sz.Height);
            if (me.IntersectsWith(area))
            {
                y = area.Top - sz.Height - UI.S(12);
                if (y < scr.Top) y = scr.Bottom - sz.Height - UI.S(16);
            }
            return new Point(x, y);
        }

        internal ManualHud(Rectangle area, SelectionFrameForm f)
        {
            frame = f;
            UI.Init(this);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(30, 36, 48);
            DoubleBuffered = true;

            int w = UI.S(336), h = UI.S(120);
            Size = new Size(w, h);
            Location = PlaceFor(area, Size);
            UI.Round(this, 10);

            Label t = new Label();
            t.Text = "手动滚动 · 自动拼接";
            t.Font = UI.F(9.5f, FontStyle.Bold);
            t.ForeColor = Color.FromArgb(126, 210, 170);
            t.AutoSize = false;
            t.Bounds = new Rectangle(UI.S(14), UI.S(10), UI.S(180), UI.S(22));
            Controls.Add(t);

            lblInfo = new Label();
            lblInfo.Text = "已拼 0 px · 0 段";
            lblInfo.Font = UI.F(9f);
            lblInfo.ForeColor = Color.FromArgb(200, 210, 226);
            lblInfo.AutoSize = false;
            lblInfo.Bounds = new Rectangle(UI.S(14), UI.S(34), UI.S(190), UI.S(22));
            Controls.Add(lblInfo);

            btnSkip = new Button();
            btnSkip.Text = "跳过断层";
            btnSkip.FlatStyle = FlatStyle.Flat;
            btnSkip.FlatAppearance.BorderSize = 0;
            btnSkip.BackColor = Color.FromArgb(58, 66, 82);
            btnSkip.ForeColor = Color.FromArgb(214, 222, 236);
            btnSkip.Font = UI.F(9f);
            btnSkip.Cursor = Cursors.Hand;
            btnSkip.UseVisualStyleBackColor = false;
            btnSkip.Bounds = new Rectangle(w - UI.S(188), UI.S(12), UI.S(84), UI.S(36));
            btnSkip.Click += delegate { CaptureEngine.ManualSkip = true; };
            Controls.Add(btnSkip);

            btnDone = new Button();
            btnDone.Text = "完成";
            btnDone.FlatStyle = FlatStyle.Flat;
            btnDone.FlatAppearance.BorderSize = 0;
            btnDone.BackColor = Color.FromArgb(61, 123, 255);
            btnDone.ForeColor = Color.White;
            btnDone.Font = UI.F(9.5f, FontStyle.Bold);
            btnDone.Cursor = Cursors.Hand;
            btnDone.UseVisualStyleBackColor = false;
            btnDone.Bounds = new Rectangle(w - UI.S(96), UI.S(12), UI.S(82), UI.S(36));
            btnDone.Click += delegate { CaptureEngine.ManualStop = true; };
            Controls.Add(btnDone);

            tip = new Label();
            tip.Text = "框内直接滚轮（快滚自动逐格拼接），松开右键或按 Esc 结束";
            tip.Font = UI.F(8.5f);
            tip.ForeColor = Color.FromArgb(120, 132, 152);
            tip.AutoSize = false;
            tip.Bounds = new Rectangle(UI.S(14), UI.S(62), w - UI.S(28), UI.S(48));
            Controls.Add(tip);

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 120;
            timer.Tick += delegate
            {
                lblInfo.Text = "已拼 " + CaptureEngine.ManualRows + " px · " + CaptureEngine.ManualFrames + " 段";
                string warn = CaptureEngine.ManualWarn;
                bool isWarn = !string.IsNullOrEmpty(warn);
                if (isWarn)
                {
                    tip.Text = "⚠ " + warn;
                    tip.ForeColor = Color.FromArgb(255, 176, 92);
                    if (frame != null) frame.SetWarn(true);
                }
                else
                {
                    tip.Text = "框内直接滚轮（快滚自动逐格拼接），松开右键或按 Esc 结束";
                    tip.ForeColor = Color.FromArgb(120, 132, 152);
                    if (frame != null) frame.SetWarn(false);
                }
                if (!CaptureEngine.ManualBusy)
                {
                    timer.Stop();
                    Close();
                }
            };
            timer.Start();
        }

        // 在独立线程上跑，避免阻塞截图主流程；同线程管理取景框与悬浮条
        internal static void Launch(Rectangle area)
        {
            Thread th = new Thread(delegate()
            {
                SelectionFrameForm frame = null;
                try
                {
                    frame = new SelectionFrameForm(area);
                    frame.Show();
                    ManualHud h = new ManualHud(area, frame);
                    h.Show();
                    Application.Run(h);
                }
                catch { }
                finally
                {
                    if (frame != null)
                    {
                        try { frame.Close(); frame.Dispose(); } catch { }
                    }
                }
            });
            th.SetApartmentState(ApartmentState.STA);
            th.IsBackground = true;
            th.Start();
        }
    }

    internal class OverlayForm : Form
    {
        private Bitmap snap;
        private Rectangle virt;
        private Point p0;
        private Point p1;
        private bool dragging;
        private bool hasSel;
        private readonly bool rightDrag;
        internal Rectangle Selection = Rectangle.Empty;
        // A 手势：按住右键直接滚轮时，在关闭框选窗前装好的右键释放钩子
        internal RightReleaseHook ReleaseHook;

        internal OverlayForm(bool rightDrag = false)
        {
            this.rightDrag = rightDrag;
            UI.Init(this);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Cursor = Cursors.Cross;
            DoubleBuffered = true;
            BackColor = Color.Black;
            virt = SystemInformation.VirtualScreen;
            Bounds = virt;
            snap = ScreenCapture.Grab(virt);
            KeyPreview = true;
        }

        private Rectangle SelClient()
        {
            if (!hasSel) return Rectangle.Empty;
            int x = Math.Min(p0.X, p1.X);
            int y = Math.Min(p0.Y, p1.Y);
            int w = Math.Abs(p0.X - p1.X);
            int h = Math.Abs(p0.Y - p1.Y);
            return new Rectangle(x, y, w, h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (snap != null) g.DrawImageUnscaled(snap, 0, 0);

            Rectangle sel = SelClient();
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddRectangle(new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
                if (sel.Width > 0 && sel.Height > 0) path.AddRectangle(sel);
                path.FillMode = FillMode.Alternate;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(125, 8, 12, 20)))
                    g.FillPath(b, path);
            }

            if (sel.Width > 2 && sel.Height > 2)
            {
                using (Pen pen = new Pen(Color.FromArgb(70, 145, 255), 2))
                    g.DrawRectangle(pen, sel.X, sel.Y, sel.Width, sel.Height);

                string size = sel.Width + " × " + sel.Height;
                Font f = UI.F(9.5f);
                Size ts = TextRenderer.MeasureText(size, f);
                int bw = ts.Width + UI.S(16);
                int bh = ts.Height + UI.S(8);
                int bx = sel.X;
                int by = sel.Y - bh - UI.S(6);
                if (by < UI.S(4)) by = sel.Y + UI.S(6);
                using (SolidBrush bb = new SolidBrush(Color.FromArgb(220, 30, 38, 54)))
                    g.FillRectangle(bb, bx, by, bw, bh);
                TextRenderer.DrawText(g, size, f, new Rectangle(bx, by, bw, bh),
                    Color.FromArgb(232, 238, 248), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            string hint = rightDrag
                ? "按住右键框选，不松手直接在框内滚轮，松开右键完成    Esc 取消"
                : "拖动鼠标框选区域    Esc 取消    （右键也可取消）";
            Font hf = UI.F(10.5f);
            Size hs = TextRenderer.MeasureText(hint, hf);
            int hw = hs.Width + UI.S(40);
            int hh = hs.Height + UI.S(22);
            Rectangle hb = new Rectangle((ClientSize.Width - hw) / 2, UI.S(28), hw, hh);
            using (GraphicsPath hp = new GraphicsPath())
            {
                int rr = UI.S(8);
                hp.AddArc(hb.X, hb.Y, rr, rr, 180, 90);
                hp.AddArc(hb.Right - rr, hb.Y, rr, rr, 270, 90);
                hp.AddArc(hb.Right - rr, hb.Bottom - rr, rr, rr, 0, 90);
                hp.AddArc(hb.X, hb.Bottom - rr, rr, rr, 90, 90);
                hp.CloseFigure();
                using (SolidBrush hbb = new SolidBrush(Color.FromArgb(225, 22, 27, 38)))
                    g.FillPath(hbb, hp);
            }
            TextRenderer.DrawText(g, hint, hf, hb, Color.FromArgb(226, 233, 244),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                if (!rightDrag)
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                    return;
                }
                // 手动 A 手势：右键用于拖框（松开右键的结束语义由录制期钩子处理）
                BeginDrag(e);
                return;
            }
            if (e.Button == MouseButtons.Left)
            {
                BeginDrag(e);
            }
            base.OnMouseDown(e);
        }

        private void BeginDrag(MouseEventArgs e)
        {
            dragging = true;
            hasSel = true;
            p0 = new Point(e.X, e.Y);
            p1 = p0;
            Capture = true;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging)
            {
                p1 = new Point(Math.Max(0, Math.Min(ClientSize.Width - 1, e.X)),
                               Math.Max(0, Math.Min(ClientSize.Height - 1, e.Y)));
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragging)
            {
                dragging = false;
                Capture = false;
                Rectangle sel = SelClient();
                if (sel.Width >= 6 && sel.Height >= 6)
                {
                    Selection = new Rectangle(virt.X + sel.X, virt.Y + sel.Y, sel.Width, sel.Height);
                    DialogResult = DialogResult.OK;
                    Close();
                }
                else
                {
                    hasSel = false;
                    Invalidate();
                }
            }
            base.OnMouseUp(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void WndProc(ref Message m)
        {
            // A 手势：右键按住拖框期间直接滚轮 -> 锁定选区并进入录制。
            // 必须在关闭遮罩前装好右键释放钩子，避免切换瞬间松开右键穿透到目标。
            if (rightDrag && (uint)m.Msg == Native.WM_MOUSEWHEEL)
            {
                Rectangle sel = SelClient();
                if (sel.Width >= 6 && sel.Height >= 6)
                {
                    Rectangle screen = new Rectangle(virt.X + sel.X, virt.Y + sel.Y, sel.Width, sel.Height);
                    Selection = screen;
                    if (ReleaseHook == null)
                    {
                        try { ReleaseHook = new RightReleaseHook(screen); }
                        catch (Exception ex) { CaptureEngine.Diag("释放钩子安装失败: " + ex.Message); }
                    }
                    DialogResult = DialogResult.OK;
                    BeginInvoke((MethodInvoker)delegate { try { Close(); } catch { } });
                    return;
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            Focus();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && snap != null) { snap.Dispose(); snap = null; }
            base.Dispose(disposing);
        }
    }

    internal class ResultForm : Form
    {
        private Bitmap full;
        private string outDir;
        private Label lblInfo;
        private Label lblSaved;

        internal ResultForm(Bitmap image, string dir, string savedPath, bool incomplete = false)
        {
            full = image;
            outDir = dir;
            UI.Init(this);
            Text = "长截图预览";
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(24, 28, 38);
            ForeColor = Color.FromArgb(226, 233, 244);
            Font = UI.F(9.5f);
            MinimizeBox = false;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;

            int maxW = UI.S(880);
            int maxH = UI.S(6000);
            double k = 1.0;
            if (image.Width > maxW) k = (double)maxW / image.Width;
            int pw = Math.Max(1, (int)(image.Width * k));
            int ph = Math.Max(1, (int)(image.Height * k));
            if (ph > maxH) { double k2 = (double)maxH / ph; pw = Math.Max(1, (int)(pw * k2)); ph = maxH; }

            Bitmap preview = new Bitmap(pw, ph, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(preview))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(image, new Rectangle(0, 0, pw, ph));
            }

            int winW = Math.Min(UI.S(1180), Math.Max(UI.S(560), pw + UI.S(64)));
            int winH = UI.S(760);
            ClientSize = new Size(winW, winH);

            Panel top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = UI.S(52);
            top.BackColor = Color.FromArgb(31, 37, 50);
            Controls.Add(top);

            Label lblTitle = new Label();
            lblTitle.Text = incomplete ? "拼 接 中 止" : "拼 接 完 成";
            lblTitle.Font = UI.F(11.5f, FontStyle.Bold);
            lblTitle.ForeColor = incomplete ? Color.FromArgb(240, 170, 80) : Color.FromArgb(126, 210, 170);
            lblTitle.AutoSize = false;
            lblTitle.Bounds = new Rectangle(UI.S(18), 0, UI.S(140), UI.S(52));
            lblTitle.TextAlign = ContentAlignment.MiddleLeft;
            top.Controls.Add(lblTitle);

            lblInfo = new Label();
            lblInfo.Text = incomplete
                ? ("原图 " + image.Width + " × " + image.Height + " px · 页面疑似卡住，建议重试")
                : ("原图 " + image.Width + " × " + image.Height + " px");
            lblInfo.ForeColor = Color.FromArgb(140, 154, 176);
            lblInfo.AutoSize = false;
            lblInfo.Bounds = new Rectangle(UI.S(160), 0, UI.S(400), UI.S(52));
            lblInfo.TextAlign = ContentAlignment.MiddleLeft;
            top.Controls.Add(lblInfo);

            Panel body = new Panel();
            body.AutoScroll = true;
            body.BackColor = Color.FromArgb(16, 19, 26);
            body.Padding = new Padding(UI.S(12));
            body.Bounds = new Rectangle(0, UI.S(52), winW, winH - UI.S(52) - UI.S(104));
            Controls.Add(body);

            PictureBox pic = new PictureBox();
            pic.Image = preview;
            pic.SizeMode = PictureBoxSizeMode.AutoSize;
            pic.Location = new Point(UI.S(12), UI.S(12));
            pic.BackColor = Color.White;
            body.Controls.Add(pic);

            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = UI.S(104);
            bottom.BackColor = Color.FromArgb(31, 37, 50);
            Controls.Add(bottom);

            lblSaved = new Label();
            lblSaved.Text = savedPath.Length > 0 ? ("已自动保存：" + savedPath) : "";
            lblSaved.ForeColor = Color.FromArgb(126, 210, 170);
            lblSaved.AutoSize = false;
            lblSaved.AutoEllipsis = true;
            lblSaved.Bounds = new Rectangle(UI.S(18), UI.S(10), winW - UI.S(36), UI.S(26));
            lblSaved.TextAlign = ContentAlignment.MiddleLeft;
            bottom.Controls.Add(lblSaved);

            int by = UI.S(46);
            int bh = UI.S(40);

            Label lblTip = new Label();
            lblTip.Text = "上下滚动查看";
            lblTip.ForeColor = Color.FromArgb(120, 132, 152);
            lblTip.AutoSize = false;
            lblTip.Bounds = new Rectangle(UI.S(18), by, Math.Max(UI.S(130), winW - UI.S(470)), bh);
            lblTip.TextAlign = ContentAlignment.MiddleLeft;
            bottom.Controls.Add(lblTip);

            Button btnSave = MakeSmall("另存为…", Color.FromArgb(61, 123, 255));
            btnSave.Bounds = new Rectangle(winW - UI.S(400), by, UI.S(110), bh);
            btnSave.Click += delegate { SaveAs(); };
            bottom.Controls.Add(btnSave);

            Button btnCopy = MakeSmall("复制到剪贴板", Color.FromArgb(44, 52, 68));
            btnCopy.Bounds = new Rectangle(winW - UI.S(282), by, UI.S(140), bh);
            btnCopy.Click += delegate
            {
                if (CopyToClipboard(full)) lblInfo.Text = "已复制到剪贴板";
                else lblInfo.Text = "复制失败";
            };
            bottom.Controls.Add(btnCopy);

            Button btnFolder = MakeSmall("打开文件夹", Color.FromArgb(44, 52, 68));
            btnFolder.Bounds = new Rectangle(winW - UI.S(134), by, UI.S(116), bh);
            btnFolder.Click += delegate { OpenFolder(outDir); };
            bottom.Controls.Add(btnFolder);
        }

        private Button MakeSmall(string text, Color back)
        {
            Button b = new Button();
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = back;
            b.ForeColor = Color.White;
            b.Font = UI.F(9.5f);
            b.Cursor = Cursors.Hand;
            Color hover = UI.Lighten(back, 0.10);
            b.MouseEnter += delegate { b.BackColor = hover; };
            b.MouseLeave += delegate { b.BackColor = back; };
            return b;
        }

        private void SaveAs()
        {
            SaveFileDialog sd = new SaveFileDialog();
            sd.Title = "保存长截图";
            sd.Filter = "PNG 图片|*.png|JPEG 图片|*.jpg";
            sd.FileName = "长截图_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png";
            if (Directory.Exists(outDir)) sd.InitialDirectory = outDir;
            if (sd.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                if (sd.FileName.ToLower().EndsWith(".jpg") || sd.FileName.ToLower().EndsWith(".jpeg"))
                    full.Save(sd.FileName, ImageFormat.Jpeg);
                else
                    full.Save(sd.FileName, ImageFormat.Png);
                lblSaved.Text = "已保存：" + sd.FileName;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "保存失败：" + ex.Message, "出错了", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        internal static bool CopyToClipboard(Bitmap bmp)
        {
            for (int i = 0; i < 6; i++)
            {
                try
                {
                    Clipboard.SetImage(bmp);
                    return true;
                }
                catch { Thread.Sleep(80); }
            }
            return false;
        }

        internal static void OpenFolder(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch { }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
        }
    }

    internal class MainForm : Form
    {
        private const int HOT_REGION = 0x1001;
        private const int HOT_LONG = 0x1002;
        private const int HOT_MANUAL = 0x1003;

        private AppConfig cfg;
        private TextBox txtDir;
        private NumericUpDown numNotches;
        private NumericUpDown numDelay;
        private Label lblStatus;
        private Label lblHot;
        private Button btnRegion;
        private Button btnLong;
        private Button btnManual;
        private Button btnFull;
        private Button btnOpen;
        private Button btnBrowse;
        private bool busy;
        private string hotRegionText = "";
        private string hotLongText = "";
        private string hotManualText = "";

        internal MainForm()
        {
            cfg = AppConfig.Load();
            UI.Init(this);
            Text = "长截图工具";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(24, 28, 38);
            ForeColor = Color.FromArgb(226, 233, 244);
            Font = UI.F(9.5f);
            ClientSize = new Size(UI.S(440), UI.S(594));
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;

            BuildUI();
            RegisterHotkeys();
        }

        private Button MakeButton(string text, Color back, float size)
        {
            Button b = new Button();
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = back;
            b.ForeColor = Color.White;
            b.Font = UI.F(size, FontStyle.Bold);
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            Color hover = UI.Lighten(back, 0.12);
            b.MouseEnter += delegate { if (b.Enabled) b.BackColor = hover; };
            b.MouseLeave += delegate { b.BackColor = back; };
            return b;
        }

        private void BuildUI()
        {
            Panel header = new Panel();
            header.Bounds = new Rectangle(0, 0, ClientSize.Width, UI.S(88));
            header.BackColor = Color.FromArgb(31, 37, 50);
            Controls.Add(header);

            Label t = new Label();
            t.Text = "长截图工具";
            t.Font = UI.F(18f, FontStyle.Bold);
            t.ForeColor = Color.White;
            t.AutoSize = true;
            t.Location = new Point(UI.S(22), UI.S(16));
            header.Controls.Add(t);

            Label st = new Label();
            st.Text = "区域截图 · 自动滚动 · 手动滚轮 · 全屏";
            st.Font = UI.F(9.5f);
            st.ForeColor = Color.FromArgb(140, 154, 176);
            st.AutoSize = true;
            st.Location = new Point(UI.S(24), UI.S(52));
            header.Controls.Add(st);

            Panel line = new Panel();
            line.Bounds = new Rectangle(0, UI.S(86), ClientSize.Width, UI.S(2));
            line.BackColor = Color.FromArgb(61, 123, 255);
            Controls.Add(line);

            btnRegion = MakeButton("区域截图     Ctrl+Alt+A", Color.FromArgb(61, 123, 255), 11.5f);
            btnRegion.Bounds = new Rectangle(UI.S(24), UI.S(106), UI.S(392), UI.S(54));
            btnRegion.Click += delegate { DoRegionShot(); };
            Controls.Add(btnRegion);

            btnLong = MakeButton("自动滚动长截图   Ctrl+Alt+S", Color.FromArgb(34, 160, 120), 11f);
            btnLong.Bounds = new Rectangle(UI.S(24), UI.S(168), UI.S(392), UI.S(54));
            btnLong.Click += delegate { DoLongShot(); };
            Controls.Add(btnLong);

            btnManual = MakeButton("手动滚轮长截图   Ctrl+Alt+M", Color.FromArgb(26, 104, 88), 10f);
            btnManual.Bounds = new Rectangle(UI.S(24), UI.S(230), UI.S(392), UI.S(40));
            btnManual.Click += delegate { DoManualShot(); };
            Controls.Add(btnManual);

            btnFull = MakeButton("全屏截图", Color.FromArgb(44, 52, 68), 10f);
            btnFull.Bounds = new Rectangle(UI.S(24), UI.S(284), UI.S(190), UI.S(44));
            btnFull.Click += delegate { DoFullShot(); };
            Controls.Add(btnFull);

            btnOpen = MakeButton("打开截图文件夹", Color.FromArgb(44, 52, 68), 10f);
            btnOpen.Bounds = new Rectangle(UI.S(226), UI.S(284), UI.S(190), UI.S(44));
            btnOpen.Click += delegate { ResultForm.OpenFolder(cfg.OutDir); };
            Controls.Add(btnOpen);

            Label l1 = new Label();
            l1.Text = "保存目录";
            l1.ForeColor = Color.FromArgb(140, 154, 176);
            l1.AutoSize = true;
            l1.Location = new Point(UI.S(26), UI.S(344));
            Controls.Add(l1);

            txtDir = new TextBox();
            txtDir.Text = cfg.OutDir;
            txtDir.Bounds = new Rectangle(UI.S(24), UI.S(366), UI.S(300), UI.S(30));
            txtDir.BackColor = Color.FromArgb(33, 40, 54);
            txtDir.ForeColor = Color.FromArgb(220, 227, 238);
            txtDir.BorderStyle = BorderStyle.FixedSingle;
            txtDir.Font = UI.F(9f);
            txtDir.TextChanged += delegate { cfg.OutDir = txtDir.Text; cfg.Save(); };
            Controls.Add(txtDir);

            btnBrowse = MakeButton("浏览", Color.FromArgb(44, 52, 68), 9.5f);
            btnBrowse.Bounds = new Rectangle(UI.S(332), UI.S(366), UI.S(84), UI.S(30));
            btnBrowse.Click += delegate
            {
                FolderBrowserDialog fd = new FolderBrowserDialog();
                fd.Description = "选择截图保存目录";
                if (Directory.Exists(cfg.OutDir)) fd.SelectedPath = cfg.OutDir;
                if (fd.ShowDialog(this) == DialogResult.OK)
                {
                    txtDir.Text = fd.SelectedPath;
                }
            };
            Controls.Add(btnBrowse);

            Label l2 = new Label();
            l2.Text = "滚轮格数";
            l2.ForeColor = Color.FromArgb(140, 154, 176);
            l2.AutoSize = true;
            l2.Location = new Point(UI.S(26), UI.S(420));
            Controls.Add(l2);

            numNotches = new NumericUpDown();
            numNotches.Minimum = 1;
            numNotches.Maximum = 6;
            numNotches.Value = Math.Max(1, Math.Min(6, cfg.Notches));
            numNotches.Bounds = new Rectangle(UI.S(104), UI.S(414), UI.S(56), UI.S(28));
            numNotches.BackColor = Color.FromArgb(33, 40, 54);
            numNotches.ForeColor = Color.FromArgb(220, 227, 238);
            numNotches.BorderStyle = BorderStyle.FixedSingle;
            numNotches.ValueChanged += delegate { cfg.Notches = (int)numNotches.Value; cfg.Save(); };
            Controls.Add(numNotches);

            Label l3 = new Label();
            l3.Text = "间隔(毫秒)";
            l3.ForeColor = Color.FromArgb(140, 154, 176);
            l3.AutoSize = true;
            l3.Location = new Point(UI.S(182), UI.S(420));
            Controls.Add(l3);

            numDelay = new NumericUpDown();
            numDelay.Minimum = 120;
            numDelay.Maximum = 2000;
            numDelay.Increment = 20;
            numDelay.Value = Math.Max(120, Math.Min(2000, cfg.Delay));
            numDelay.Bounds = new Rectangle(UI.S(272), UI.S(414), UI.S(76), UI.S(28));
            numDelay.BackColor = Color.FromArgb(33, 40, 54);
            numDelay.ForeColor = Color.FromArgb(220, 227, 238);
            numDelay.BorderStyle = BorderStyle.FixedSingle;
            numDelay.ValueChanged += delegate { cfg.Delay = (int)numDelay.Value; cfg.Save(); };
            Controls.Add(numDelay);

            Label l4 = new Label();
            l4.Text = "自动滚动：先滚到起始位置再框选内容区（避开滚动条）。\r\n手动滚动：框选后自己用滚轮滚，滚完按 Esc 或点「完成」。";
            l4.ForeColor = Color.FromArgb(120, 132, 152);
            l4.Font = UI.F(8.5f);
            l4.Bounds = new Rectangle(UI.S(26), UI.S(450), UI.S(392), UI.S(46));
            Controls.Add(l4);

            lblStatus = new Label();
            bool dirSw;
            string realDir = ResolveOutDir(cfg.OutDir, out dirSw);
            if (dirSw)
            {
                lblStatus.Text = "⚠ 系统「受控文件夹访问」拦截了原保存目录\r\n截图将自动存到 " + realDir;
                lblStatus.ForeColor = Color.FromArgb(240, 176, 88);
            }
            else
            {
                lblStatus.Text = "就绪";
                lblStatus.ForeColor = Color.FromArgb(126, 210, 170);
            }
            lblStatus.Font = UI.F(9f);
            lblStatus.Bounds = new Rectangle(UI.S(26), UI.S(500), UI.S(392), UI.S(40));
            Controls.Add(lblStatus);

            lblHot = new Label();
            lblHot.Text = "快捷键注册中…";
            lblHot.ForeColor = Color.FromArgb(100, 112, 132);
            lblHot.Font = UI.F(8f);
            lblHot.Bounds = new Rectangle(UI.S(26), UI.S(550), UI.S(392), UI.S(24));
            Controls.Add(lblHot);
        }

        private void RegisterHotkeys()
        {
            int[] mods = new int[] { 3, 6, 5 };
            string[] texts = new string[] { "Ctrl+Alt+A", "Ctrl+Shift+A", "Alt+Shift+A" };
            for (int i = 0; i < texts.Length; i++)
            {
                if (Native.RegisterHotKey(Handle, HOT_REGION, (uint)mods[i], 0x41))
                {
                    hotRegionText = texts[i];
                    break;
                }
            }
            int[] mods2 = new int[] { 3, 6, 5 };
            string[] texts2 = new string[] { "Ctrl+Alt+S", "Ctrl+Shift+S", "Alt+Shift+S" };
            for (int i = 0; i < texts2.Length; i++)
            {
                if (Native.RegisterHotKey(Handle, HOT_LONG, (uint)mods2[i], 0x53))
                {
                    hotLongText = texts2[i];
                    break;
                }
            }
            int[] mods3 = new int[] { 3, 6, 5 };
            string[] texts3 = new string[] { "Ctrl+Alt+M", "Ctrl+Shift+M", "Alt+Shift+M" };
            for (int i = 0; i < texts3.Length; i++)
            {
                if (Native.RegisterHotKey(Handle, HOT_MANUAL, (uint)mods3[i], 0x4D))
                {
                    hotManualText = texts3[i];
                    break;
                }
            }
            string r = hotRegionText.Length > 0 ? hotRegionText + " 区域截图" : "区域截图快捷键被占用";
            string l = hotLongText.Length > 0 ? hotLongText + " 自动滚动" : "自动滚动快捷键被占用";
            string m = hotManualText.Length > 0 ? hotManualText + " 手动滚动" : "手动滚动快捷键被占用";
            lblHot.Text = "快捷键：" + r + " · " + l + " · " + m;
            btnRegion.Text = hotRegionText.Length > 0
                ? "区域截图     " + hotRegionText : "区域截图";
            btnLong.Text = hotLongText.Length > 0
                ? "自动滚动长截图   " + hotLongText : "自动滚动长截图";
            btnManual.Text = hotManualText.Length > 0
                ? "手动滚轮长截图   " + hotManualText : "手动滚轮长截图";
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312)
            {
                int id = m.WParam.ToInt32();
                if (id == HOT_REGION) { DoRegionShot(); return; }
                if (id == HOT_LONG) { DoLongShot(); return; }
                if (id == HOT_MANUAL) { DoManualShot(); return; }
            }
            base.WndProc(ref m);
        }

        private void SetStatus(string s)
        {
            lblStatus.Text = s;
        }

        private bool PickRegion(out Rectangle rect)
        {
            RightReleaseHook hook;
            return PickRegion(out rect, out hook, false);
        }

        private bool PickRegion(out Rectangle rect, out RightReleaseHook releaseHook, bool rightDrag)
        {
            rect = Rectangle.Empty;
            releaseHook = null;
            using (OverlayForm of = new OverlayForm(rightDrag))
            {
                if (of.ShowDialog() == DialogResult.OK)
                {
                    rect = of.Selection;
                    releaseHook = of.ReleaseHook;
                    return rect.Width > 4 && rect.Height > 4;
                }
                // 取消时若已建钩子（理论上不会），确保释放
                if (of.ReleaseHook != null)
                {
                    try { of.ReleaseHook.Dispose(); } catch { }
                }
            }
            return false;
        }

        private void HideForShot()
        {
            Hide();
            Application.DoEvents();
            Thread.Sleep(160);
        }

        private void RestoreAfterShot()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        private void DoRegionShot()
        {
            if (busy) return;
            busy = true;
            HideForShot();
            try
            {
                Rectangle r;
                if (!PickRegion(out r)) return;
                Thread.Sleep(90);
                using (Bitmap bmp = ScreenCapture.Grab(r))
                {
                    string path = SaveShot(bmp);
                    bool copied = ResultForm.CopyToClipboard(bmp);
                    Toast.ShowText(copied ? "已截图并复制到剪贴板\n" + Path.GetFileName(path)
                                          : "已保存截图\n" + Path.GetFileName(path));
                    SetStatus("上次截图：" + Path.GetFileName(path));
                }
            }
            catch (Exception ex)
            {
                SetStatus("截图失败：" + ex.Message);
            }
            finally
            {
                RestoreAfterShot();
                busy = false;
            }
        }

        private void DoFullShot()
        {
            if (busy) return;
            busy = true;
            HideForShot();
            try
            {
                Rectangle r = Screen.PrimaryScreen.Bounds;
                using (Bitmap bmp = ScreenCapture.Grab(r))
                {
                    string path = SaveShot(bmp);
                    bool copied = ResultForm.CopyToClipboard(bmp);
                    Toast.ShowText(copied ? "已全屏截图并复制\n" + Path.GetFileName(path)
                                          : "已保存全屏截图\n" + Path.GetFileName(path));
                    SetStatus("上次截图：" + Path.GetFileName(path));
                }
            }
            catch (Exception ex)
            {
                SetStatus("截图失败：" + ex.Message);
            }
            finally
            {
                RestoreAfterShot();
                busy = false;
            }
        }

        private void DoLongShot()
        {
            if (busy) return;
            busy = true;
            HideForShot();
            ResultForm rf = null;
            Bitmap result = null;
            try
            {
                Rectangle r;
                if (!PickRegion(out r)) return;

                CountdownForm cd = new CountdownForm();
                cd.Show();
                for (int i = 3; i >= 1; i--)
                {
                    cd.SetText(i.ToString());
                    Application.DoEvents();
                    Thread.Sleep(880);
                }
                cd.Close();
                cd.Dispose();
                Thread.Sleep(220);

                LongImage img = RunScrollCapture(r);
                if (img.Height < 4)
                {
                    Toast.ShowText("没有抓到内容，请重试");
                    return;
                }
                result = img.ToBitmap();
                string usedDir = cfg.OutDir;
                bool sw = false;
                string saved = "";
                try { saved = SaveLongShot(result, out usedDir, out sw); }
                catch { saved = ""; }

                busy = false;
                RestoreAfterShot();
                if (sw) NoteFallback(usedDir);
                rf = new ResultForm(result, usedDir, saved, CaptureEngine.Broken);
                rf.ShowDialog(this);
                SetStatus("长截图完成：" + result.Width + " × " + result.Height + " px");
            }
            catch (Exception ex)
            {
                SetStatus("长截图失败：" + ex.Message);
                Toast.ShowText("长截图失败：" + ex.Message);
            }
            finally
            {
                busy = false;
                if (rf != null) rf.Dispose();
                if (result != null) result.Dispose();
                if (!Visible) RestoreAfterShot();
            }
        }

        private string SaveShot(Bitmap bmp)
        {
            bool switched;
            string dir = ResolveOutDir(cfg.OutDir, out switched);
            string name = "截图_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png";
            string path = Path.Combine(dir, name);
            try
            {
                bmp.Save(path, ImageFormat.Png);
            }
            catch
            {
                dir = FallbackDir();
                path = Path.Combine(dir, name);
                bmp.Save(path, ImageFormat.Png);
                switched = true;
            }
            if (switched) NoteFallback(dir);
            return path;
        }

        // 目录能否真正写入（受控文件夹访问拦截时这里会失败）
        internal static bool CanWriteDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".ls_probe_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                using (FileStream fs = new FileStream(probe, FileMode.CreateNew, FileAccess.Write))
                {
                    fs.WriteByte(0);
                }
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        private static string FallbackDir()
        {
            try
            {
                string t = Path.Combine(Path.GetTempPath(), "LongShot");
                Directory.CreateDirectory(t);
                return t;
            }
            catch { return Path.GetTempPath(); }
        }

        // 优先用期望目录；被系统拦截时依次退到 桌面\截图 → 下载\截图 → 本地AppData\截图
        internal static string ResolveOutDir(string prefer, out bool switched)
        {
            switched = false;
            if (!string.IsNullOrEmpty(prefer) && Path.IsPathRooted(prefer) && CanWriteDir(prefer)) return prefer;

            string[] alts = new string[] {
                Path.Combine(AppConfig.DefaultRoot(), "截图"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "截图"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LongShotTool", "截图")
            };
            for (int i = 0; i < alts.Length; i++)
            {
                if (CanWriteDir(alts[i])) { switched = true; return alts[i]; }
            }
            switched = true;
            return FallbackDir();
        }

        private void NoteFallback(string dir)
        {
            SetStatus("⚠ 原目录被系统限制写入，本次已改存到 " + dir);
            Toast.ShowText("原保存目录被系统「受控文件夹访问」拦截\n本次已改存到：" + dir);
        }

        // 保存长截图，返回实际路径
        private string SaveLongShot(Bitmap bmp, out string usedDir, out bool switched)
        {
            usedDir = ResolveOutDir(cfg.OutDir, out switched);
            string name = "长截图_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png";
            string path = Path.Combine(usedDir, name);
            try
            {
                bmp.Save(path, ImageFormat.Png);
            }
            catch
            {
                usedDir = FallbackDir();
                path = Path.Combine(usedDir, name);
                bmp.Save(path, ImageFormat.Png);
                switched = true;
            }
            return path;
        }

        private LongImage RunScrollCapture(Rectangle rect)
        {
            return CaptureEngine.Run(rect, (int)numNotches.Value, (int)numDelay.Value, 48, 90, 26000);
        }

        // 手动滚动长截图：用户自己滚滚轮，工具只做抓帧与拼接
        private void DoManualShot()
        {
            if (busy) return;
            busy = true;
            HideForShot();
            ResultForm rf = null;
            Bitmap result = null;
            RightReleaseHook releaseHook = null;
            try
            {
                Rectangle r;
                if (!PickRegion(out r, out releaseHook, true)) return;

                // 框选一结束就立刻装好钩子并开始截获滚轮：用户如果手快，在遮罩关闭/窗口激活的
                // 约 0.4 秒过渡期内就连续滚轮，这些滚轮也会进入队列，等首帧基线抓好后逐格补滚，
                // 不会漏掉起始画面顶部内容。
                if (releaseHook == null)
                {
                    try { releaseHook = new RightReleaseHook(r); }
                    catch (Exception hx) { CaptureEngine.Diag("释放钩子安装失败: " + hx.Message); }
                }
                CaptureEngine.WheelHook = releaseHook;
                CaptureEngine.ManualBusy = true;

                // 等框选遮罩关闭、目标画面恢复；把光标放进选区并激活目标窗口，
                // 这样后续受控滚轮注入作用于目标页面。
                Thread.Sleep(260);
                Point center = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
                try
                {
                    Native.SetCursorPos(center.X, center.Y);
                    Native.ActivateUnder(center);
                }
                catch { }
                Thread.Sleep(180);

                CaptureEngine.ManualRows = 0;
                CaptureEngine.ManualFrames = 0;
                CaptureEngine.ManualWarn = "";
                CaptureEngine.ManualSkip = false;
                ManualHud.Launch(r);

                LongImage img = CaptureEngine.RunManual(r, 160, 400, 26000);
                CaptureEngine.Diag("RunManual 返回 h=" + img.Height);

                if (img.Height < 4)
                {
                    Toast.ShowText("没有抓到内容，请重试");
                    return;
                }
                result = img.ToBitmap();
                CaptureEngine.Diag("ToBitmap ok " + result.Width + "x" + result.Height);
                string usedDir = cfg.OutDir;
                bool sw = false;
                string saved = "";
                try
                {
                    saved = SaveLongShot(result, out usedDir, out sw);
                    CaptureEngine.Diag("saved ok " + saved);
                }
                catch (Exception sx)
                {
                    saved = "";
                    CaptureEngine.Diag("保存失败: " + sx.ToString());
                }

                busy = false;
                RestoreAfterShot();
                if (sw) NoteFallback(usedDir);
                CaptureEngine.Diag("准备打开结果窗");
                rf = new ResultForm(result, usedDir, saved, CaptureEngine.Broken);
                rf.ShowDialog(this);
                SetStatus("手动长截图完成：" + result.Width + " × " + result.Height + " px");
            }
            catch (Exception ex)
            {
                CaptureEngine.ManualBusy = false;
                CaptureEngine.Diag("DoManualShot 异常: " + ex.ToString());
                SetStatus("手动长截图失败：" + ex.Message);
                Toast.ShowText("手动长截图失败：" + ex.Message);
            }
            finally
            {
                CaptureEngine.WheelHook = null;
                if (releaseHook != null)
                {
                    try { releaseHook.Dispose(); } catch { }
                    releaseHook = null;
                }
                CaptureEngine.ManualStop = false;
                CaptureEngine.ManualBusy = false;
                busy = false;
                if (rf != null) rf.Dispose();
                if (result != null) result.Dispose();
                if (!Visible) RestoreAfterShot();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            try
            {
                Native.UnregisterHotKey(Handle, HOT_REGION);
                Native.UnregisterHotKey(Handle, HOT_LONG);
                Native.UnregisterHotKey(Handle, HOT_MANUAL);
            }
            catch { }
            base.OnFormClosing(e);
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            try
            {
                if (!Native.SetProcessDpiAwarenessContext(new IntPtr(-4)))
                {
                    Native.SetProcessDPIAware();
                }
            }
            catch
            {
                try { Native.SetProcessDPIAware(); } catch { }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                MessageBox.Show("程序发生异常：" + e.Exception.Message, "长截图工具");
            };
            Application.Run(new MainForm());
        }
    }
}
