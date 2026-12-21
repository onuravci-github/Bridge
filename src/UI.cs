using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Bridge
{
    public static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(16, 18, 23);
        public static readonly Color Card = Color.FromArgb(27, 30, 38);
        public static readonly Color Input = Color.FromArgb(38, 42, 53);
        public static readonly Color Accent = Color.FromArgb(79, 140, 255);
        public static readonly Color Green = Color.FromArgb(61, 220, 132);
        public static readonly Color Red = Color.FromArgb(255, 99, 99);
        public static readonly Color Text = Color.FromArgb(234, 236, 242);
        public static readonly Color Muted = Color.FromArgb(140, 146, 164);
        public static float Scale = 1f;
        public static Icon AppIcon;

        public static void Init()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96f;
            AppIcon = LoadIcon(0);
            if (AppIcon == null) try { AppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        }

        /// <summary>The app icon embedded in the exe (all sizes; size 0 = let Windows pick), or null.</summary>
        public static Icon LoadIcon(int size)
        {
            try
            {
                using (var s = typeof(Theme).Assembly.GetManifestResourceStream("Bridge.app.ico"))
                    return s == null ? null : size > 0 ? new Icon(s, size, size) : new Icon(s);
            }
            catch { return null; }
        }

        /// <summary>The icon as a bitmap of exactly px x px, from the nearest frame (for drawing).</summary>
        public static Bitmap IconBitmap(int px)
        {
            using (var ico = LoadIcon(px))
                return ico == null ? null : new Bitmap(ico.ToBitmap(), px, px);
        }

        /// <summary>The tray icon with a green dot: someone is connected to this PC.</summary>
        public static Icon DotIcon(int px)
        {
            try
            {
                using (var b = IconBitmap(px))
                {
                    if (b == null) return null;
                    using (var g = Graphics.FromImage(b))
                    {
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        float d = px * 0.56f;
                        var r = new RectangleF(px - d, px - d, d - 0.5f, d - 0.5f);
                        using (var edge = new SolidBrush(Bg)) g.FillEllipse(edge, r);
                        r.Inflate(-px * 0.07f, -px * 0.07f);
                        using (var dot = new SolidBrush(Green)) g.FillEllipse(dot, r);
                    }
                    return Icon.FromHandle(b.GetHicon());   // made once, lives as long as Bridge
                }
            }
            catch { return null; }
        }

        public static int P(int v) { return (int)Math.Round(v * Scale); }

        /// <summary>Rounded window corners (Windows 11; nothing happens on Windows 10).</summary>
        public static void RoundCorners(IntPtr hwnd)
        {
            int round = 2;   // DWMWCP_ROUND
            try { DwmSetWindowAttribute(hwnd, 33 /*DWMWA_WINDOW_CORNER_PREFERENCE*/, ref round, 4); } catch { }
        }

        /// <summary>Dark tooltip with a thin border, matching the rest of Bridge (Windows' own is a yellow-white box).</summary>
        public static ToolTip Tip()
        {
            var t = new ToolTip { OwnerDraw = true, InitialDelay = 250, AutoPopDelay = 15000, BackColor = Card, ForeColor = Text };
            var font = F(9);
            var flags = TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.VerticalCenter;
            t.Popup += (s, e) =>
            {
                var text = t.GetToolTip(e.AssociatedControl) ?? "";
                var size = TextRenderer.MeasureText(text, font, new Size(P(340), 0), flags);
                e.ToolTipSize = new Size(size.Width + P(20), size.Height + P(12));
            };
            t.Draw += (s, e) =>
            {
                using (var b = new SolidBrush(Card)) e.Graphics.FillRectangle(b, e.Bounds);
                using (var p = new Pen(Color.FromArgb(52, 58, 72))) e.Graphics.DrawRectangle(p, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
                TextRenderer.DrawText(e.Graphics, e.ToolTipText, font, Rectangle.Inflate(e.Bounds, -P(10), -P(6)), Text, flags);
            };
            return t;
        }
        public static Font F(float size, FontStyle st = FontStyle.Regular) { return new Font("Segoe UI", size, st); }

        public static void Style(Form f, string title, int w, int h)
        {
            f.Text = title;
            f.AutoScaleMode = AutoScaleMode.None;
            f.BackColor = Bg;
            f.ForeColor = Text;
            f.Font = F(10);
            f.StartPosition = FormStartPosition.CenterScreen;
            f.ClientSize = new Size(P(w), P(h));
            if (AppIcon != null) f.Icon = AppIcon;
            f.HandleCreated += delegate
            {
                int on = 1;
                try { DwmSetWindowAttribute(f.Handle, 20, ref on, 4); } catch { } // dark title bar
            };
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        /// <summary>Labels for Sys.Profiles, in the same order, worded for this screen ("2K 60 FPS").</summary>
        public static string[] QualityItems()
        {
            int w, h, hz;
            Sys.NativeMode(out w, out h, out hz);
            string res = h >= 2160 ? "4K" : h >= 1440 ? "2K" : h >= 1080 ? "1080p" : h + "p";
            return new[]
            {
                Loc.F("q.auto", res),
                Loc.F("q.hq", res),
                hz > 60 ? Loc.F("q.fps.comp", res, hz) : Loc.F("q.fps", res, hz),
                Loc.F("q.fps30", res),
                Loc.T("q.smooth"),
            };
        }

        /// <summary>Short labels for the panel button, same order as Sys.Profiles.</summary>
        public static string[] QualityShort()
        {
            int w, h, hz;
            Sys.NativeMode(out w, out h, out hz);
            string res = h >= 2160 ? "4K" : h >= 1440 ? "2K" : h >= 1080 ? "1080p" : h + "p";
            return new[] { res + " 60", res + " 60 HQ", res + " " + hz, res + " 30 HQ", "1080p" };
        }

        public static ComboBox Combo()
        {
            var c = new DarkCombo
            {
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                BackColor = Input, ForeColor = Text, Font = F(10.5f),
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = P(26)
            };
            c.DrawItem += (s, e) =>
            {
                if (e.Index < 0) return;
                bool sel = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
                using (var b = new SolidBrush(sel ? Color.FromArgb(46, 58, 84) : Input)) e.Graphics.FillRectangle(b, e.Bounds);
                TextRenderer.DrawText(e.Graphics, c.Items[e.Index].ToString(), c.Font,
                    new Rectangle(e.Bounds.X + P(6), e.Bounds.Y, e.Bounds.Width - P(6), e.Bounds.Height), Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            };
            return c;
        }

        public static void Dialog(Form f)
        {
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MaximizeBox = false;
            f.MinimizeBox = false;
        }

        public static Label Lbl(string t, float size, Color c, FontStyle st = FontStyle.Regular)
        {
            return new Label { Text = t, Font = F(size, st), ForeColor = c, AutoSize = true, BackColor = Color.Transparent };
        }

        public static Label Wrap(string t, float size, Color c, int width)
        {
            var l = Lbl(t, size, c);
            l.MaximumSize = new Size(width, 0);
            return l;
        }

        public static Button Btn(string t, bool primary = true)
        {
            var b = new FlatButton
            {
                Text = t, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
                BackColor = primary ? Accent : Input, ForeColor = Color.White,
                Font = F(10, FontStyle.Bold), Cursor = Cursors.Hand, Height = P(38)
            };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = primary ? ControlPaint.Light(Accent, 0.15f) : ControlPaint.Light(Input, 0.25f);
            return b;
        }

        public static TextBox Txt(bool password)
        {
            return new TextBox
            {
                BorderStyle = BorderStyle.FixedSingle, BackColor = Input, ForeColor = Text,
                Font = F(12), UseSystemPasswordChar = password
            };
        }

        public static LinkLabel Link(string t)
        {
            var l = new LinkLabel
            {
                Text = t, AutoSize = true, Font = F(9.5f), BackColor = Color.Transparent,
                LinkColor = Accent, ActiveLinkColor = Color.White, LinkBehavior = LinkBehavior.HoverUnderline
            };
            return l;
        }

        public static void Ui(Control c, Action a)
        {
            if (c.IsDisposed) return;
            try { if (c.InvokeRequired) c.BeginInvoke(a); else a(); } catch (ObjectDisposedException) { } catch (InvalidOperationException) { }
        }
    }

    /// <summary>
    /// Bridge's own menus (card "•••", tray icon, stream panel): dark card colour, thin border, rounded highlight on the
    /// row under the mouse, blue check marks, rounded window corners on Windows 11 - instead of Windows' plain white menu.
    /// </summary>
    public class ModernMenu : ContextMenuStrip
    {
        public ModernMenu()
        {
            ShowImageMargin = false;
            Font = Theme.F(10);
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            Padding = new Padding(Theme.P(4));
            Renderer = new ModernMenuRenderer();
            ItemAdded += (s, e) => Style(e.Item);
            Opened += delegate { Theme.RoundCorners(Handle); };
        }

        static void Style(ToolStripItem it)
        {
            if (it is ToolStripSeparator) { it.Margin = new Padding(0, Theme.P(3), 0, Theme.P(3)); return; }
            it.Padding = new Padding(Theme.P(10), Theme.P(5), Theme.P(14), Theme.P(5));
            it.ForeColor = it.Enabled ? Theme.Text : Theme.Muted;
        }
    }

    public class ModernMenuRenderer : ToolStripRenderer
    {
        static readonly Color Hot = Color.FromArgb(46, 58, 84);

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(Theme.Card)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var p = new Pen(Color.FromArgb(52, 58, 72))) e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            var g = e.Graphics;
            var old = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var path = NoteArt.Round(new RectangleF(Theme.P(4), 1, e.Item.Width - Theme.P(8), e.Item.Height - 2), Theme.P(6)))
            using (var b = new SolidBrush(Hot)) g.FillPath(b, path);
            g.SmoothingMode = old;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Muted;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (var p = new Pen(Color.FromArgb(52, 58, 72))) e.Graphics.DrawLine(p, Theme.P(10), y, e.Item.Width - Theme.P(10), y);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            var r = e.ImageRectangle;
            var old = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float s = Math.Min(r.Width, r.Height);
            float x = r.X + (r.Width - s) / 2f, y = r.Y + (r.Height - s) / 2f;
            using (var pen = new Pen(Theme.Accent, Math.Max(1.6f, s * 0.14f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round })
                g.DrawLines(pen, new[] { new PointF(x + s * 0.18f, y + s * 0.52f), new PointF(x + s * 0.42f, y + s * 0.74f), new PointF(x + s * 0.84f, y + s * 0.28f) });
            g.SmoothingMode = old;
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.Muted;
            base.OnRenderArrow(e);
        }
    }

    /// <summary>
    /// A drop-down list in Bridge's dark style: Windows draws a light frame and a grey arrow box around a flat ComboBox,
    /// so both are painted over: a thin dark frame (blue while hovered or focused) and a plain chevron.
    /// </summary>
    public class DarkCombo : ComboBox
    {
        static readonly Color Frame = Color.FromArgb(56, 62, 78);
        bool hot;

        public DarkCombo()
        {
            MouseEnter += delegate { hot = true; Invalidate(); };
            MouseLeave += delegate { hot = false; Invalidate(); };
            GotFocus += delegate { Invalidate(); };
            LostFocus += delegate { Invalidate(); };
            DropDownClosed += delegate { Invalidate(); };
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x000F /*WM_PAINT*/)
                using (var g = Graphics.FromHwnd(Handle)) Chrome(g);
            else if ((m.Msg == 0x0317 /*WM_PRINT*/ || m.Msg == 0x0318 /*WM_PRINTCLIENT*/) && m.WParam != IntPtr.Zero)
                using (var g = Graphics.FromHdc(m.WParam)) Chrome(g);
        }

        void Chrome(Graphics g)
        {
            int w = Width, h = Height, btn = Theme.P(28);
            using (var bg = new SolidBrush(Theme.Input))
            {
                g.FillRectangle(bg, w - btn, 1, btn - 1, h - 2);      // the arrow box
                using (var inner = new Pen(Theme.Input, 2)) g.DrawRectangle(inner, 1, 1, w - 3, h - 3);   // Windows' light inner frame
            }
            using (var frame = new Pen(hot || Focused || DroppedDown ? Theme.Accent : Frame)) g.DrawRectangle(frame, 0, 0, w - 1, h - 1);
            float cx = w - btn / 2f, cy = h / 2f, a = Theme.P(4);
            var old = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var pen = new Pen(hot || DroppedDown ? Theme.Text : Theme.Muted, Math.Max(1.4f, Theme.Scale * 1.4f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                g.DrawLines(pen, new[] { new PointF(cx - a, cy - a / 2), new PointF(cx, cy + a / 2), new PointF(cx + a, cy - a / 2) });
            g.SmoothingMode = old;
        }
    }

    /// <summary>Check box in Bridge's dark style: a rounded dark box, blue with a white tick when on.</summary>
    public class DarkCheck : CheckBox
    {
        bool hot;
        public DarkCheck()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Cursor = Cursors.Hand;
            MouseEnter += delegate { hot = true; Invalidate(); };
            MouseLeave += delegate { hot = false; Invalidate(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int s = Theme.P(18);
            var box = new RectangleF(1.5f, (Height - s) / 2f, s, s);
            using (var path = NoteArt.Round(box, Theme.P(5)))
            {
                using (var fill = new SolidBrush(Checked ? Theme.Accent : Theme.Input)) g.FillPath(fill, path);
                using (var pen = new Pen(Checked ? Theme.Accent : hot ? Color.FromArgb(110, 120, 145) : Color.FromArgb(70, 77, 95), Math.Max(1f, Theme.Scale))) g.DrawPath(pen, path);
            }
            if (Checked)
                using (var tick = new Pen(Color.White, Math.Max(1.6f, s * 0.12f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round })
                    g.DrawLines(tick, new[] { new PointF(box.X + s * 0.24f, box.Y + s * 0.52f), new PointF(box.X + s * 0.43f, box.Y + s * 0.70f), new PointF(box.X + s * 0.77f, box.Y + s * 0.32f) });
            TextRenderer.DrawText(g, Text, Font, new Rectangle((int)box.Right + Theme.P(10), 0, Width - (int)box.Right - Theme.P(10), Height), Enabled ? ForeColor : Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
    }

    public class FlatButton : Button
    {
        protected override bool ShowFocusCues { get { return false; } }
        // A flat button that is the form's current "default" button (it has the focus, or is the AcceptButton) gets a
        // white frame from WinForms. The dark theme shows no such frame: Enter still works through AcceptButton.
        public override void NotifyDefault(bool value) { base.NotifyDefault(false); }
    }

    /// <summary>Places controls top-to-bottom.</summary>
    class Stack
    {
        readonly Control parent; int y; readonly int x, w;
        public Stack(Control parent, int x, int y, int w) { this.parent = parent; this.x = Theme.P(x); this.y = Theme.P(y); this.w = Theme.P(w); }
        public T Add<T>(T c, int gap = 10, bool stretch = true) where T : Control
        {
            c.Left = x; c.Top = y;
            if (stretch && !(c is Label)) c.Width = w;
            parent.Controls.Add(c);
            y += c.Height + Theme.P(gap);
            return c;
        }
        public int Y { get { return y; } }
    }

    // ---------------------------------------------------------------- first run
    public class SetupForm : Form
    {
        public AppConfig Result;
        public string Password;
        readonly TextBox pw1, pw2;
        readonly Label err;
        readonly Button go;

        public SetupForm()
        {
            Theme.Style(this, Loc.T("setup.title"), 440, 430);
            Theme.Dialog(this);
            var s = new Stack(this, 28, 24, 384);
            s.Add(Theme.Lbl(Loc.T("setup.welcome"), 17, Theme.Text, FontStyle.Bold), 6);
            s.Add(Theme.Wrap(Loc.T("setup.intro"), 10, Theme.Muted, Theme.P(384)), 18);
            s.Add(Theme.Lbl(Loc.T("setup.pw"), 9.5f, Theme.Muted), 4);
            pw1 = s.Add(Theme.Txt(true), 12);
            s.Add(Theme.Lbl(Loc.T("setup.pw2"), 9.5f, Theme.Muted), 4);
            pw2 = s.Add(Theme.Txt(true), 10);
            err = s.Add(Theme.Wrap("", 9.5f, Theme.Red, Theme.P(384)), 8);
            s.Add(Theme.Wrap(Loc.T("setup.uac"), 9, Theme.Muted, Theme.P(384)), 14);
            go = s.Add(Theme.Btn(Loc.T("setup.go")));
            go.Click += Go;
            AcceptButton = go;
        }

        void Go(object sender, EventArgs e)
        {
            err.Text = "";
            var v = AppConfig.ValidatePassword(pw1.Text);
            if (v != null) { err.Text = v; return; }
            if (pw1.Text != pw2.Text) { err.Text = Loc.T("setup.mismatch"); return; }
            var pw = pw1.Text;
            go.Enabled = false; pw1.Enabled = pw2.Enabled = false;
            go.Text = Loc.T("setup.busy");
            Task.Factory.StartNew(() => Elevated.Launch(Elevated.Setup, pw)).ContinueWith(t => Theme.Ui(this, () =>
            {
                int code = t.Result;
                if (code == 0)
                {
                    var c = new AppConfig();
                    c.SetupLevel = Sys.SetupLevelNeeded;
                    c.SetPassword(pw);
                    c.Save();
                    Result = c; Password = pw;
                    DialogResult = DialogResult.OK;
                    return;
                }
                err.Text = code == -2 ? Loc.T("setup.uacno") : Loc.T("setup.fail");
                go.Enabled = true; pw1.Enabled = pw2.Enabled = true; go.Text = Loc.T("setup.go");
            }));
        }
    }

    // ---------------------------------------------------------------- lock
    public class LockForm : Form
    {
        public string Password;
        readonly AppConfig cfg;
        readonly TextBox pw;
        readonly Label err;
        int fails;

        public LockForm(AppConfig cfg)
        {
            this.cfg = cfg;
            Theme.Style(this, "Bridge", 380, 250);
            Theme.Dialog(this);
            var s = new Stack(this, 28, 26, 324);
            s.Add(Theme.Lbl("Bridge", 18, Theme.Text, FontStyle.Bold), 2);
            s.Add(Theme.Lbl(Loc.T("lock.prompt"), 10, Theme.Muted), 16);
            pw = s.Add(Theme.Txt(true), 8);
            err = s.Add(Theme.Lbl("", 9.5f, Theme.Red), 8);
            var b = s.Add(Theme.Btn(Loc.T("lock.open")));
            b.Click += Try;
            AcceptButton = b;
        }

        void Try(object sender, EventArgs e)
        {
            if (cfg.CheckPassword(pw.Text)) { Password = pw.Text; DialogResult = DialogResult.OK; return; }
            fails++;
            err.Text = Loc.T("pw.wrong");
            pw.SelectAll();
            if (fails >= 3) { Enabled = false; Thread.Sleep(Math.Min(fails, 10) * 400); Enabled = true; pw.Focus(); }
        }
    }

    // ---------------------------------------------------------------- progress (elevated)
    public class ProgressForm : Form
    {
        readonly Label status;
        public ProgressForm()
        {
            Theme.Style(this, "Bridge", 420, 140);
            Theme.Dialog(this);
            ControlBox = false;
            TopMost = true;
            var s = new Stack(this, 26, 24, 368);
            s.Add(Theme.Lbl(Loc.T("progress.title"), 13, Theme.Text, FontStyle.Bold), 6);
            status = s.Add(Theme.Lbl(Loc.T("progress.start"), 10, Theme.Muted), 14);
            var bar = s.Add(new ProgressBar { Style = ProgressBarStyle.Marquee, Height = Theme.P(6), MarqueeAnimationSpeed = 25 });
        }
        public void SetStatus(string s) { Theme.Ui(this, () => status.Text = s); }
    }

    // ---------------------------------------------------------------- add computer
    public class AddForm : Form
    {
        public Computer Result;
        readonly ListBox found;
        readonly TextBox addr, pw;
        readonly Label status;
        readonly Button go;
        string scannedName;

        public AddForm(string presetAddress, string presetName)
        {
            Theme.Style(this, Loc.T("main.add"), 460, 540);
            Theme.Dialog(this);
            var s = new Stack(this, 28, 22, 404);
            s.Add(Theme.Lbl(Loc.T("main.add"), 16, Theme.Text, FontStyle.Bold), 4);
            s.Add(Theme.Wrap(Loc.T("add.intro"), 9.5f, Theme.Muted, Theme.P(404)), 14);
            s.Add(Theme.Lbl(Loc.T("add.found"), 9.5f, Theme.Muted), 4);
            found = s.Add(new ListBox
            {
                Height = Theme.P(130), BackColor = Theme.Input, ForeColor = Theme.Text,
                BorderStyle = BorderStyle.None, Font = Theme.F(10.5f), IntegralHeight = false
            }, 14);
            found.Items.Add(Loc.T("add.searching"));
            found.SelectedIndexChanged += delegate
            {
                var f = found.SelectedItem as Found;
                if (f != null) { addr.Text = f.Address; scannedName = f.Name; pw.Focus(); }
            };
            s.Add(Theme.Lbl(Loc.T("add.address"), 9.5f, Theme.Muted), 4);
            addr = s.Add(Theme.Txt(false), 12);
            addr.TextChanged += delegate { var f = found.SelectedItem as Found; if (f == null || f.Address != addr.Text) scannedName = null; };
            s.Add(Theme.Lbl(Loc.T("add.pw"), 9.5f, Theme.Muted), 4);
            pw = s.Add(Theme.Txt(true), 10);
            status = s.Add(Theme.Wrap("", 9.5f, Theme.Muted, Theme.P(404)), 10);
            go = s.Add(Theme.Btn(Loc.T("add.go")));
            go.Click += Go;
            AcceptButton = go;

            if (presetAddress != null) { addr.Text = presetAddress; scannedName = presetName; }
            Shown += delegate { if (presetAddress != null) pw.Focus(); };
            Task.Factory.StartNew(() => Sys.Scan()).ContinueWith(t => Theme.Ui(this, () =>
            {
                found.Items.Clear();
                if (t.Exception != null || t.Result.Count == 0) { found.Items.Add(Loc.T("add.none")); return; }
                foreach (var f in t.Result) found.Items.Add(f);
            }));
        }

        void SetStatus(string s, bool error)
        {
            Theme.Ui(this, () => { status.Text = s; status.ForeColor = error ? Theme.Red : Theme.Muted; });
        }

        void Go(object sender, EventArgs e)
        {
            var host = addr.Text.Trim();
            var pass = pw.Text;
            if (host.Length == 0) { SetStatus(Loc.T("add.needaddr"), true); return; }
            if (pass.Length == 0) { SetStatus(Loc.T("add.needpw"), true); return; }
            go.Enabled = addr.Enabled = pw.Enabled = found.Enabled = false;
            var known = scannedName;
            Task.Factory.StartNew(() =>
            {
                var error = Sys.Pair(host, pass, m => SetStatus(m, false));
                string name = known;
                if (error == null && (name == null || name == host)) name = Sys.ServerName(host) ?? host;
                return Tuple.Create(error, name);
            }).ContinueWith(t => Theme.Ui(this, () =>
            {
                if (t.Exception != null) { SetStatus(Loc.F("add.error", t.Exception.GetBaseException().Message), true); }
                else if (t.Result.Item1 == null)
                {
                    Result = new Computer { Address = host, Name = t.Result.Item2 };
                    DialogResult = DialogResult.OK;
                    return;
                }
                else SetStatus(t.Result.Item1, true);
                go.Enabled = addr.Enabled = pw.Enabled = found.Enabled = true;
            }));
        }
    }

    // ---------------------------------------------------------------- settings
    /// <summary>
    /// Settings, short like the other Creaps apps: the four main choices and three switches; everything else in
    /// "Advanced" (closed by default). Every change is saved at once, so there is no Save button.
    /// </summary>
    public class SettingsForm : Form
    {
        static readonly string[] Languages = { "en", "tr" };
        /// <summary>The language was changed and the user wants Bridge restarted now.</summary>
        public bool RestartWanted;
        public bool AdvancedOpen { get { return advanced.Visible; } }

        readonly AppConfig cfg;
        readonly ToolTip tip = Theme.Tip();
        readonly Panel advanced;
        readonly LinkLabel advLink;
        readonly Control footer;
        readonly int labelW = Theme.P(118), rowW = Theme.P(404), left = Theme.P(26);

        public SettingsForm(AppConfig cfg, MainForm main)
        {
            this.cfg = cfg;
            Theme.Style(this, Loc.T("main.settings"), 456, 400);
            Theme.Dialog(this);
            int y = Theme.P(18);
            var title = Theme.Lbl(Loc.T("main.settings"), 15, Theme.Text, FontStyle.Bold);
            title.Location = new Point(left - Theme.P(2), y);
            Controls.Add(title);
            y += Theme.P(44);

            // ---- main choices: label left, list right
            var language = Row(this, ref y, "Language / Dil", null, new[] { "English", "T\u00fcrk\u00e7e" }, Math.Max(0, Array.IndexOf(Languages, Loc.Lang)));
            language.SelectedIndexChanged += delegate
            {
                var lang = Languages[Math.Max(0, language.SelectedIndex)];
                if (lang == Loc.Lang) return;
                cfg.Language = lang; cfg.Save();
                var t = Loc.Load(lang);   // asked in the language just picked
                string ask;
                if (!t.TryGetValue("lang.restart", out ask)) ask = Loc.T("lang.restart");
                RestartWanted = MessageBox.Show(this, ask, "Bridge", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
                if (RestartWanted) Close();
            };
            int qi = Array.IndexOf(Sys.Profiles, cfg.Quality);
            var quality = Row(this, ref y, Loc.T("set.picture"), Loc.F("set.picture.hint", Hotkeys.Format(Hotkeys.Get(cfg, "panel"))), Theme.QualityItems(), qi < 0 ? 0 : qi);
            quality.SelectedIndexChanged += delegate { cfg.Quality = Sys.Profiles[Math.Max(0, quality.SelectedIndex)]; cfg.Save(); };
            var display = Row(this, ref y, Loc.T("set.mode"), Loc.F("set.mode.hint", Hotkeys.Format(Hotkeys.Get(cfg, "fullscreen"))),
                new[] { Loc.T("set.mode.full"), Loc.T("set.mode.window") }, cfg.DisplayMode == "windowed" ? 1 : 0);
            display.SelectedIndexChanged += delegate { cfg.DisplayMode = display.SelectedIndex == 1 ? "windowed" : "fullscreen"; cfg.Save(); };
            var audio = Row(this, ref y, Loc.T("set.audio"), null, new[] { Loc.T("set.audio.here"), Loc.T("set.audio.both") }, cfg.AudioOnHost ? 1 : 0);
            audio.SelectedIndexChanged += delegate { cfg.AudioOnHost = audio.SelectedIndex == 1; cfg.Save(); };

            // ---- the three switches most people want
            y += Theme.P(4);
            Check(this, ref y, Loc.T("set.autostart"), Sys.AutoStart, v => Sys.AutoStart = v);
            Check(this, ref y, Loc.T("set.clip"), cfg.ClipShare, v => { cfg.ClipShare = v; cfg.Save(); });
            Check(this, ref y, Loc.T("set.notify"), !cfg.MuteNotifications, v => { cfg.MuteNotifications = !v; cfg.Save(); });
            Check(this, ref y, Loc.T("set.hostbadge"), !cfg.HostBadgeOff, v => { cfg.HostBadgeOff = !v; cfg.Save(); main.HostBadgeChanged(); });

            // ---- Advanced (closed)
            y += Theme.P(8);
            advLink = Theme.Link("");
            advLink.Location = new Point(left, y);
            advLink.LinkClicked += delegate { ShowAdvanced(!advanced.Visible); };
            Controls.Add(advLink);
            y += Theme.P(26);

            advanced = new Panel { Location = new Point(0, y), Width = Theme.P(456), BackColor = Theme.Bg, Visible = false };
            int ay = Theme.P(2);
            var keys = Row(advanced, ref ay, Loc.T("set.keys"), Loc.F("set.keys.hint", Hotkeys.Format(Hotkeys.Get(cfg, "mouse"))),
                AppConfig.SystemKeyNames, Math.Max(0, Array.IndexOf(AppConfig.SystemKeyModes, cfg.SystemKeys)), true);
            keys.SelectedIndexChanged += delegate { cfg.SystemKeys = AppConfig.SystemKeyModes[Math.Max(0, keys.SelectedIndex)]; cfg.Save(); };
            Check(advanced, ref ay, Loc.T("set.gamemouse"), cfg.GameMouse, v => { cfg.GameMouse = v; cfg.Save(); });
            Check(advanced, ref ay, Loc.T("set.tray"), cfg.KeepInTray, v => { cfg.KeepInTray = v; cfg.Save(); });
            if (Updater.App != null)   // a dev build has no update check at all
                Check(advanced, ref ay, Loc.T("upd.auto"), !cfg.UpdateCheckOff, v => { cfg.UpdateCheckOff = !v; cfg.Save(); });
            ay += Theme.P(6);
            LinkRow(advanced, ref ay, Loc.T("set.speaker"), delegate { Close(); main.ChooseSpeaker(); });
            LinkRow(advanced, ref ay, Loc.T("set.hotkeys"), delegate { using (var f = new HotkeyForm(cfg)) if (f.ShowDialog(this) == DialogResult.OK) main.HotkeysChanged(); });
            LinkRow(advanced, ref ay, Loc.T("host.repair"), delegate { Close(); main.Repair(); });
            advanced.Height = ay + Theme.P(4);
            Controls.Add(advanced);

            // ---- footer: version · check for updates · change password
            var foot = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = Padding.Empty, Padding = Padding.Empty };
            var line = new Panel { Height = 1, BackColor = Theme.Input, Width = rowW, Left = left };
            var ver = Theme.Lbl(Loc.F("app.version", Sys.Version), 8.5f, Theme.Muted);
            ver.Margin = new Padding(0, Theme.P(3), 0, 0);
            foot.Controls.Add(ver);
            var status = Theme.Lbl("", 8.5f, Theme.Muted);
            if (Updater.App != null)
            {
                foot.Controls.Add(Dot());
                var upd = FootLink(Loc.T("upd.check"));
                upd.LinkClicked += delegate
                {
                    upd.Enabled = false;
                    status.Text = Loc.T("upd.checking");
                    main.CheckForUpdatesNow(msg => Theme.Ui(this, () => { upd.Enabled = true; status.Text = msg; }));
                };
                foot.Controls.Add(upd);
            }
            foot.Controls.Add(Dot());
            var pw = FootLink(Loc.T("pwc.title"));
            pw.LinkClicked += delegate { using (var f = new PasswordForm(cfg)) if (f.ShowDialog(this) == DialogResult.OK) main.Password = f.NewPassword; };
            foot.Controls.Add(pw);
            // ---- Creaps: Creaps Hub · Send feedback, and on the right the coffee button (hidden until it is switched on)
            var creaps = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = Padding.Empty, Padding = Padding.Empty };
            var hub = FootLink(CreapsExtras.HubText());
            hub.Enabled = !CreapsExtras.HubBusy;
            tip.SetToolTip(hub, Loc.T("creaps.hub.tip"));
            hub.LinkClicked += delegate
            {
                hub.Enabled = false;
                CreapsExtras.HubClicked(this, msg => { status.Text = msg; }, error =>
                {
                    hub.Text = CreapsExtras.HubText();
                    hub.Enabled = !CreapsExtras.HubBusy;
                    status.Text = error ?? "";
                });
            };
            creaps.Controls.Add(hub);
            creaps.Controls.Add(Dot());
            var feedback = FootLink(Loc.T("creaps.feedback"));
            tip.SetToolTip(feedback, Loc.T("creaps.feedback.tip"));
            feedback.LinkClicked += delegate { CreapsExtras.SendFeedback(); };
            creaps.Controls.Add(feedback);
            var coffee = new CoffeeButton(Loc.T("creaps.coffee")) { Visible = CreapsExtras.CoffeeVisible };
            tip.SetToolTip(coffee, Loc.T("creaps.coffee.tip"));
            coffee.Click += delegate { CreapsExtras.OpenCoffee(); };

            var footBox = new Panel { Width = Theme.P(456), BackColor = Theme.Bg };
            line.Top = 0; foot.Location = new Point(left, Theme.P(12));
            creaps.Location = new Point(left, Theme.P(38));
            int fy = Theme.P(64);
            // the coffee button sits at the right end of the Creaps row; on its own line below if the texts are too long
            if (creaps.PreferredSize.Width + Theme.P(16) + coffee.Width <= rowW)
                coffee.Location = new Point(left + rowW - coffee.Width, Theme.P(38) + (creaps.PreferredSize.Height - coffee.Height) / 2);
            else if (coffee.Visible) { coffee.Location = new Point(left - Theme.P(1), fy - Theme.P(2)); fy += coffee.Height + Theme.P(6); }
            status.Location = new Point(left, fy);
            footBox.Controls.AddRange(new Control[] { line, foot, creaps, coffee, status });
            footBox.Height = fy + Theme.P(22);
            Controls.Add(footBox);
            footer = footBox;
            ShowAdvanced(false);
        }

        public void ShowAdvanced(bool open)
        {
            advanced.Visible = open;
            advLink.Text = Loc.T("set.advanced") + (open ? "  \u25BE" : "  \u25B8");
            footer.Top = (open ? advanced.Bottom : advanced.Top) + Theme.P(8);
            ClientSize = new Size(ClientSize.Width, Math.Min(footer.Bottom + Theme.P(4), Screen.PrimaryScreen.WorkingArea.Height - Theme.P(60)));
        }

        /// <summary>A label and its list on one line; with stacked, the label above a full-width list (long choices).</summary>
        ComboBox Row(Control parent, ref int y, string label, string hint, string[] items, int selected, bool stacked = false)
        {
            var l = Theme.Lbl(label + (hint != null ? "  \u24D8" : ""), 9.5f, Theme.Muted);
            l.AutoSize = false; l.AutoEllipsis = true;
            l.SetBounds(left, y + (stacked ? 0 : Theme.P(5)), stacked ? rowW : labelW, Theme.P(22));
            if (hint != null) { tip.SetToolTip(l, hint); l.Cursor = Cursors.Help; }
            if (stacked) y += Theme.P(24);
            var c = Theme.Combo();
            if (stacked) c.SetBounds(left, y, rowW, c.Height);
            else c.SetBounds(left + labelW, y, rowW - labelW, c.Height);
            foreach (var it in items) c.Items.Add(it);
            c.SelectedIndex = Math.Min(selected, items.Length - 1);
            int widest = 0;
            using (var g = c.CreateGraphics()) foreach (var it in items) widest = Math.Max(widest, TextRenderer.MeasureText(g, it, c.Font).Width);
            c.DropDownWidth = Math.Max(c.Width, widest + Theme.P(24));
            if (hint != null) tip.SetToolTip(c, hint);
            parent.Controls.Add(l); parent.Controls.Add(c);
            y += c.Height + Theme.P(10);
            return c;
        }

        void Check(Control parent, ref int y, string text, bool on, Action<bool> changed)
        {
            var b = new DarkCheck { Text = text, Checked = on, ForeColor = Theme.Text, AutoSize = false, Height = Theme.P(26), Width = rowW, Left = left, Top = y };
            b.CheckedChanged += delegate { changed(b.Checked); };
            parent.Controls.Add(b);
            y += Theme.P(28);
        }

        void LinkRow(Control parent, ref int y, string text, LinkLabelLinkClickedEventHandler click)
        {
            var l = Theme.Link(text);
            l.Location = new Point(left, y);
            l.LinkClicked += click;
            parent.Controls.Add(l);
            y += Theme.P(26);
        }

        LinkLabel FootLink(string text)
        {
            var l = Theme.Link(text);
            l.Font = Theme.F(8.5f);
            l.Margin = new Padding(0, Theme.P(3), 0, 0);
            return l;
        }

        Label Dot()
        {
            var d = Theme.Lbl("\u00B7", 8.5f, Theme.Muted);
            d.Margin = new Padding(Theme.P(4), Theme.P(3), Theme.P(4), 0);
            return d;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tip.Dispose();
            base.Dispose(disposing);
        }
    }
    // ---------------------------------------------------------------- virtual speaker picker
    public class SpeakerForm : Form
    {
        public string Chosen;  // "" = automatic

        public SpeakerForm()
        {
            Theme.Style(this, Loc.T("speaker.title"), 460, 520);
            Theme.Dialog(this);
            var s = new Stack(this, 28, 22, 404);
            s.Add(Theme.Lbl(Loc.T("speaker.title"), 16, Theme.Text, FontStyle.Bold), 4);
            s.Add(Theme.Wrap(Loc.T("speaker.intro"), 9.5f, Theme.Muted, Theme.P(404)), 12);
            s.Add(Theme.Lbl(Loc.T("speaker.list"), 9.5f, Theme.Muted), 4);
            var list = s.Add(new ListBox
            {
                Height = Theme.P(170), BackColor = Theme.Input, ForeColor = Theme.Text,
                BorderStyle = BorderStyle.None, Font = Theme.F(10.5f), IntegralHeight = false
            }, 8);
            var devices = Sys.AudioEndpoints();
            var current = Sys.ConfiguredSpeaker();
            var guess = current ?? Sys.GuessVirtual(devices);
            list.Items.Add(Loc.T("speaker.auto"));
            foreach (var d in devices) list.Items.Add(d);
            int gi = current == null ? -1 : devices.IndexOf(current);
            list.SelectedIndex = gi + 1;
            s.Add(Theme.Wrap(Loc.F("speaker.hint", current ?? guess ?? Loc.T("speaker.active")), 8.5f, Theme.Muted, Theme.P(404)), 10);
            var err = s.Add(Theme.Wrap("", 9.5f, Theme.Red, Theme.P(404)), 6);
            var use = s.Add(Theme.Btn(Loc.T("btn.save")), 8);
            use.Click += delegate
            {
                if (list.SelectedIndex < 0) { err.Text = Loc.T("speaker.pick"); return; }
                Chosen = list.SelectedIndex == 0 ? "" : devices[list.SelectedIndex - 1];
                DialogResult = DialogResult.OK;
            };
            ClientSize = new Size(ClientSize.Width, use.Bottom + Theme.P(22));
        }
    }

    public class PasswordForm : Form
    {
        public string NewPassword;
        public PasswordForm(AppConfig cfg)
        {
            Theme.Style(this, Loc.T("pwc.title"), 400, 380);
            Theme.Dialog(this);
            var s = new Stack(this, 28, 22, 344);
            s.Add(Theme.Lbl(Loc.T("pwc.current"), 9.5f, Theme.Muted), 4);
            var cur = s.Add(Theme.Txt(true), 12);
            s.Add(Theme.Lbl(Loc.T("pwc.new"), 9.5f, Theme.Muted), 4);
            var n1 = s.Add(Theme.Txt(true), 12);
            s.Add(Theme.Lbl(Loc.T("pwc.new2"), 9.5f, Theme.Muted), 4);
            var n2 = s.Add(Theme.Txt(true), 10);
            var err = s.Add(Theme.Wrap("", 9.5f, Theme.Red, Theme.P(344)), 10);
            var go = s.Add(Theme.Btn(Loc.T("pwc.go")));
            AcceptButton = go;
            go.Click += delegate
            {
                if (!cfg.CheckPassword(cur.Text)) { err.Text = Loc.T("pwc.wrong"); return; }
                var v = AppConfig.ValidatePassword(n1.Text);
                if (v != null) { err.Text = v; return; }
                if (n1.Text != n2.Text) { err.Text = Loc.T("pwc.mismatch"); return; }
                var pw = n1.Text;
                go.Enabled = false; err.Text = "";
                Task.Factory.StartNew(() => Elevated.Launch(Elevated.Setup, pw)).ContinueWith(t => Theme.Ui(this, () =>
                {
                    if (t.Result == 0) { cfg.SetPassword(pw); cfg.SetupLevel = Sys.SetupLevelNeeded; cfg.Save(); NewPassword = pw; DialogResult = DialogResult.OK; return; }
                    err.Text = t.Result == -2 ? Loc.T("uac.declined") : Loc.T("pwc.fail");
                    go.Enabled = true;
                }));
            };
        }
    }
}
