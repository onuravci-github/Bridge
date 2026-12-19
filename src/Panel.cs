using System;
using System.Drawing;
using System.Windows.Forms;

namespace Bridge
{
    /// <summary>Thin icon strip in the top-left corner during a stream (Ctrl+Shift+X by default).</summary>
    public class StreamPanel : Form
    {
        readonly ToolTip tip = new ToolTip { InitialDelay = 250 };
        readonly Font icons = new Font("Segoe MDL2 Assets", 13f);
        readonly Font small = new Font("Segoe MDL2 Assets", 7f);
        bool menuOpen;

        public StreamPanel(MainForm main, AppConfig cfg, IntPtr streamWindow)
        {
            Theme.Style(this, "Bridge", 10, 10);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            BackColor = Theme.Card;
            StartPosition = FormStartPosition.Manual;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var bar = new FlowLayoutPanel
            {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
                Padding = new Padding(Theme.P(5)), BackColor = Theme.Card, Location = Point.Empty
            };
            Controls.Add(bar);

            bool win = main.CurrentModeIsWindow;
            bar.Controls.Add(IconBtn(win ? "" : "", win ? Loc.T("panel.tofull") : Loc.T("panel.towindow"), delegate { Close(); main.ToggleWindow(); }));
            bar.Controls.Add(IconBtn("", Loc.T("hk.mouse"), delegate { main.PanelKey('Z'); }));
            bar.Controls.Add(IconBtn("", Loc.T("panel.stats"), delegate { Close(); main.ToggleStats(); }));
            bar.Controls.Add(IconBtn("", Loc.T("panel.send"), delegate { Close(); main.SendFilesDialog(null, false); }));
            bar.Controls.Add(IconBtn("", Loc.T("panel.receive"), delegate { Close(); main.ReceiveFiles(); }));
            bar.Controls.Add(Separator());

            // picture quality: short label, full choices in a menu
            int qi = Math.Max(0, Array.IndexOf(Sys.Profiles, cfg.Quality));
            var quality = TextBtn(Theme.QualityShort()[qi], Loc.T("panel.quality"));
            var qMenu = DarkMenu();
            var items = Theme.QualityItems();
            for (int i = 0; i < items.Length; i++)
            {
                int idx = i;
                var it = new ToolStripMenuItem(items[i]) { Checked = i == qi, ForeColor = Theme.Text };
                it.Click += delegate { cfg.Quality = Sys.Profiles[idx]; cfg.Save(); main.ClearCap(); Close(); main.Reconnect(); };
                qMenu.Items.Add(it);
            }
            if (main.HasDropCap)
            {
                qMenu.Items.Add(new ToolStripSeparator());
                var lift = new ToolStripMenuItem(Loc.T("panel.liftcap")) { ForeColor = Theme.Text };
                lift.Click += delegate { main.ClearCap(); Close(); main.Reconnect(); };
                qMenu.Items.Add(lift);
            }
            quality.Click += delegate { qMenu.Show(quality, 0, quality.Height); };
            bar.Controls.Add(quality);

            // monitors of the other PC: the picked one becomes its main monitor for the stream, no reconnect
            var scr = IconBtn("", Loc.T("panel.screen"), null);
            var sMenu = DarkMenu();
            scr.Click += delegate
            {
                sMenu.Items.Clear();
                var list = main.PeerIp == null ? null : ClipSync.GetScreens(main.PeerIp);
                if (list == null)
                    sMenu.Items.Add(new ToolStripMenuItem(Loc.T("panel.screen.old")) { Enabled = false, ForeColor = Theme.Muted });
                else
                    foreach (var mon in list)
                    {
                        int num = mon[0];
                        var it = new ToolStripMenuItem(Loc.F("panel.screen.item", num, mon[1], mon[2])) { Checked = mon[3] == 1, ForeColor = Theme.Text };
                        it.Click += delegate
                        {
                            Close();
                            var ip = main.PeerIp;
                            System.Threading.Tasks.Task.Factory.StartNew(() => ClipSync.SetScreen(ip, num));
                            main.FocusStream();
                        };
                        sMenu.Items.Add(it);
                    }
                sMenu.Show(scr, 0, scr.Height);
            };
            bar.Controls.Add(scr);

            // audio: where the sound plays
            var audio = IconBtn(cfg.AudioOnHost ? "" : "", cfg.AudioOnHost ? Loc.T("panel.audio.both") : Loc.T("panel.audio.here"), null);
            var aMenu = DarkMenu();
            var here = new ToolStripMenuItem(Loc.T("panel.audio.menu.here")) { Checked = !cfg.AudioOnHost, ForeColor = Theme.Text };
            var both = new ToolStripMenuItem(Loc.T("panel.audio.menu.both")) { Checked = cfg.AudioOnHost, ForeColor = Theme.Text };
            here.Click += delegate { if (cfg.AudioOnHost) { cfg.AudioOnHost = false; cfg.Save(); Close(); main.Reconnect(); } };
            both.Click += delegate { if (!cfg.AudioOnHost) { cfg.AudioOnHost = true; cfg.Save(); Close(); main.Reconnect(); } };
            aMenu.Items.Add(here); aMenu.Items.Add(both);
            audio.Click += delegate { aMenu.Show(audio, 0, audio.Height); };
            bar.Controls.Add(audio);

            // where Alt+Tab and the Windows key go: Moonlight's own setting, so changing it reopens the stream
            var keysBtn = IconBtn("\uE765", Loc.T("set.keys"), null);
            var kMenu = DarkMenu();
            for (int i = 0; i < AppConfig.SystemKeyModes.Length; i++)
            {
                var id = AppConfig.SystemKeyModes[i];
                var it = new ToolStripMenuItem(AppConfig.SystemKeyNames[i]) { Checked = cfg.SystemKeys == id, ForeColor = Theme.Text };
                it.Click += delegate
                {
                    if (cfg.SystemKeys == id) { Close(); main.FocusStream(); return; }
                    cfg.SystemKeys = id; cfg.Save();
                    Close(); main.Reconnect();
                };
                kMenu.Items.Add(it);
            }
            keysBtn.Click += delegate { kMenu.Show(keysBtn, 0, keysBtn.Height); };
            bar.Controls.Add(keysBtn);
            bar.Controls.Add(Separator());

            var quit = IconBtn("", Loc.T("panel.quit"), delegate { main.PanelKey('Q'); });
            quit.FlatAppearance.MouseOverBackColor = Color.FromArgb(196, 43, 28);
            bar.Controls.Add(quit);

            KeyDown += (o, e) => { if (e.KeyCode == Keys.Escape) { Close(); main.FocusStream(); } };
            Deactivate += delegate { if (!menuOpen) BeginInvoke((Action)Close); };

            var screen = streamWindow != IntPtr.Zero ? Screen.FromHandle(streamWindow) : Screen.PrimaryScreen;
            Location = new Point(screen.Bounds.Left + Theme.P(16), screen.Bounds.Top + Theme.P(16));
        }

        Button IconBtn(string glyph, string hint, EventHandler click)
        {
            var b = new FlatButton
            {
                Text = glyph, Font = icons, Size = new Size(Theme.P(40), Theme.P(36)),
                FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false, BackColor = Theme.Card, ForeColor = Theme.Text,
                Margin = new Padding(Theme.P(1)), Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = Theme.Input;
            tip.SetToolTip(b, hint);
            if (click != null) b.Click += click;
            return b;
        }

        Button TextBtn(string label, string hint)
        {
            var b = IconBtn("", hint, null);
            b.Font = Theme.F(8.5f, FontStyle.Bold);
            var ts = TextRenderer.MeasureText(label, b.Font);
            var asz = TextRenderer.MeasureText("", small);
            b.Width = ts.Width + asz.Width + Theme.P(18);
            b.Paint += (o, e) =>
            {
                int x = (b.Width - ts.Width - asz.Width) / 2;
                TextRenderer.DrawText(e.Graphics, label, b.Font, new Point(x, (b.Height - ts.Height) / 2), Theme.Text);
                TextRenderer.DrawText(e.Graphics, "", small, new Point(x + ts.Width, (b.Height - asz.Height) / 2 + Theme.P(1)), Theme.Muted);
            };
            return b;
        }
        Control Separator()
        {
            return new Panel { Width = 1, Height = Theme.P(22), BackColor = Theme.Input, Margin = new Padding(Theme.P(5), Theme.P(8), Theme.P(5), 0) };
        }

        ContextMenuStrip DarkMenu()
        {
            var m = new ContextMenuStrip
            {
                ShowImageMargin = false, ShowCheckMargin = true, Font = Theme.F(9.5f),
                BackColor = Theme.Card, ForeColor = Theme.Text, Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors())
            };
            m.Opening += delegate { menuOpen = true; };
            m.Closed += delegate
            {
                menuOpen = false;
                if (!ContainsFocus) BeginInvoke((Action)(() => { if (!IsDisposed && !ContainsFocus && !menuOpen) Close(); }));
            };
            return m;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Theme.Input, 2)) e.Graphics.DrawRectangle(p, 1, 1, ClientSize.Width - 2, ClientSize.Height - 2);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { tip.Dispose(); icons.Dispose(); small.Dispose(); }
            base.Dispose(disposing);
        }

        class DarkMenuColors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Theme.Card; } }
            public override Color MenuBorder { get { return Theme.Input; } }
            public override Color MenuItemBorder { get { return Theme.Input; } }
            public override Color MenuItemSelected { get { return Theme.Input; } }
            public override Color ImageMarginGradientBegin { get { return Theme.Card; } }
            public override Color ImageMarginGradientMiddle { get { return Theme.Card; } }
            public override Color ImageMarginGradientEnd { get { return Theme.Card; } }
            public override Color CheckBackground { get { return Theme.Accent; } }
            public override Color CheckSelectedBackground { get { return Theme.Accent; } }
            public override Color CheckPressedBackground { get { return Theme.Accent; } }
        }
    }

    /// <summary>
    /// Bridge's own, simple stream info (top-right): one coloured line for how the connection is, then delay, data coming in,
    /// picture and route. Moonlight's detailed overlay stays on Ctrl+Alt+Shift+S.
    /// </summary>
    public class StatsForm : Form
    {
        readonly string host;
        readonly Label head, delay, data, picture, route;
        readonly System.Windows.Forms.Timer timer;
        readonly System.Threading.Timer pinger;
        readonly System.Net.NetworkInformation.NetworkInterface nic;
        long lastBytes = -1; DateTime lastAt;
        volatile int pingMs = -1;
        double mbps;
        string routeText = "…";
        volatile bool relayed;

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; }  // no activate, no Alt+Tab entry
        }

        public StatsForm(string host, string pictureText, IntPtr streamWindow)
        {
            this.host = host;
            Theme.Style(this, "Bridge", 230, 150);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Theme.Card;
            Opacity = 0.92;
            StartPosition = FormStartPosition.Manual;
            var screen = streamWindow != IntPtr.Zero ? Screen.FromHandle(streamWindow) : Screen.PrimaryScreen;
            Location = new Point(screen.Bounds.Right - Width - Theme.P(16), screen.Bounds.Top + Theme.P(16));

            head = Row(10, 11f, FontStyle.Bold);
            delay = Row(42, 9.5f, FontStyle.Regular);
            data = Row(68, 9.5f, FontStyle.Regular);
            picture = Row(94, 9.5f, FontStyle.Regular);
            route = Row(120, 9.5f, FontStyle.Regular);
            picture.Text = Loc.F("stats.picture", pictureText);
            picture.ForeColor = Theme.Text;
            head.Text = "● " + Loc.T("stats.measuring");
            head.ForeColor = Theme.Muted;
            foreach (Control c in Controls) c.Click += delegate { Close(); };

            if (Sys.Offline) { pingMs = 18; routeText = Loc.T("route.home"); }   // sample values for screenshots, no network
            else
            {
                nic = PickNic(host);
                pinger = new System.Threading.Timer(_ => pingMs = Ping(), null, 0, 2000);
                System.Threading.Tasks.Task.Factory.StartNew(() => routeText = Route(host));
            }
            timer = new System.Windows.Forms.Timer { Interval = 1000 };
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        Label Row(int y, float size, FontStyle st)
        {
            var l = Theme.Lbl("", size, Theme.Text, st);
            l.Location = new Point(Theme.P(14), Theme.P(y));
            Controls.Add(l);
            return l;
        }

        void Tick()
        {
            if (nic != null)
            {
                long b = 0;
                try { b = nic.GetIPStatistics().BytesReceived; } catch { }
                var now = DateTime.Now;
                if (lastBytes >= 0) mbps = (b - lastBytes) * 8 / 1e6 / Math.Max(0.2, (now - lastAt).TotalSeconds);
                lastBytes = b; lastAt = now;
            }
            int p = pingMs;
            Color pc = p < 0 ? Theme.Muted : p <= 40 ? Theme.Green : p <= 90 ? Color.FromArgb(255, 196, 61) : Theme.Red;
            delay.Text = Loc.F("stats.delay", p < 0 ? "—" : p + " ms");
            delay.ForeColor = pc;
            data.Text = Loc.F("stats.data", nic == null ? "—" : mbps.ToString("0.0", Loc.Culture) + " Mbps");
            route.Text = Loc.F("stats.route", routeText);
            route.ForeColor = relayed ? Color.FromArgb(255, 196, 61) : Theme.Text;
            if (p < 0) { head.Text = "● " + Loc.T("stats.measuring"); head.ForeColor = Theme.Muted; }
            else if (p <= 40) { head.Text = "● " + Loc.T("stats.good"); head.ForeColor = Theme.Green; }
            else if (p <= 90) { head.Text = "● " + Loc.T("stats.ok"); head.ForeColor = Color.FromArgb(255, 196, 61); }
            else { head.Text = "● " + Loc.T("stats.slow"); head.ForeColor = Theme.Red; }
        }

        /// <summary>Round trip, measured as a TCP connect to Sunshine's port (about one round trip).</summary>
        int Ping()
        {
            try
            {
                using (var c = new System.Net.Sockets.TcpClient())
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var ar = c.BeginConnect(host, 47989, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(1500) || !c.Connected) return 999;
                    c.EndConnect(ar);
                    return (int)sw.ElapsedMilliseconds;
                }
            }
            catch { return 999; }
        }

        /// <summary>The network card the stream arrives on: the one holding the local address used to reach the host.</summary>
        static System.Net.NetworkInformation.NetworkInterface PickNic(string host)
        {
            try
            {
                string local;
                using (var u = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram, System.Net.Sockets.ProtocolType.Udp))
                {
                    u.Connect(host, 47998);
                    local = ((System.Net.IPEndPoint)u.LocalEndPoint).Address.ToString();
                }
                foreach (var n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                    foreach (var a in n.GetIPProperties().UnicastAddresses)
                        if (a.Address.ToString() == local) return n;
            }
            catch { }
            return null;
        }

        string Route(string host)
        {
            if (!Sys.IsTailscale(host)) return Loc.T("route.home");
            try
            {
                var ts = Sys.FindTailscale();
                if (ts == null) return Loc.T("route.internet");
                var json = Sys.RunCapture(ts, "status --json", 6000);
                var root = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<System.Collections.Generic.Dictionary<string, object>>(json);
                var peers = root["Peer"] as System.Collections.Generic.Dictionary<string, object>;
                foreach (var o in peers.Values)
                {
                    var p = o as System.Collections.Generic.Dictionary<string, object>;
                    var ips = p["TailscaleIPs"] as System.Collections.ArrayList;
                    if (ips == null || !ips.Contains(host)) continue;
                    var cur = p.ContainsKey("CurAddr") ? p["CurAddr"] as string : null;
                    relayed = string.IsNullOrEmpty(cur);
                    return relayed ? Loc.T("route.relay") : Loc.T("route.direct");
                }
            }
            catch { }
            return Loc.T("route.internet");
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Stop(); timer.Dispose(); if (pinger != null) pinger.Dispose();
            base.OnFormClosed(e);
        }
    }
}