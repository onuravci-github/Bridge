using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Bridge
{
    public class MainForm : Form
    {
        readonly AppConfig cfg;
        public string Password;
        bool locked, exiting;
        readonly Label hostDot, hostText, addrText, empty, hint;
        readonly LinkLabel hostToggle, copyAddr;
        readonly FlowLayoutPanel list;
        readonly Panel header, remote;     // remote: "install Tailscale" / "sign in", hidden once it works
        readonly Label remoteText;
        readonly Button remoteBtn;
        readonly Dictionary<Computer, Label> dots = new Dictionary<Computer, Label>();
        readonly System.Windows.Forms.Timer timer;
        readonly NotifyIcon tray;
        readonly HotkeyEngine hotkeys;
        bool? hostState;
        bool setupTried;
        // the stream in progress, for the mini panel
        Computer current;
        string currentMode;
        Process streamProc;
        bool reconnecting;
        WindowModeTracker windowMode;   // what the Moonlight window really is now (whoever switched it)
        System.Windows.Forms.Timer modeWatch;
        StreamPanel panel;
        StatsForm stats;
        int streamKbps;
        bool busy;
        readonly StreamPolicy policy = new StreamPolicy();   // measured speeds, limits after drops
        readonly ClipSync clip;
        readonly System.Windows.Forms.Timer hostPoll, updateTimer;
        bool hostActive;          // someone streams this PC right now (from Sunshine's log)
        DateTime hostSince;
        string clipIp;       // Tailscale address of the PC being streamed, for the shared clipboard
        readonly System.Windows.Forms.Timer streamTimer;   // once a second: shared clipboard, speed coming back
        DateTime lastInStream;    // last key press or mouse move in the stream
        DateTime streamStarted; bool brokenOff;   // the line broke and Moonlight was closed for it
        // a stream that runs below the wanted speed: the line is measured again now and then
        int wantedKbps;
        DateTime nextProbe, speedBackAt;
        bool probing, speedBack;
        HostBadge badge;
        Icon plainIcon, busyIcon;

        public MainForm(AppConfig cfg, string password, bool startLocked)
        {
            this.cfg = cfg; Password = password; locked = startLocked;
            Theme.Style(this, "Bridge " + Sys.Version, 560, 640);
            MinimumSize = new Size(Theme.P(460), Theme.P(480));

            // ---- header
            header = new Panel { Dock = DockStyle.Top, Height = Theme.P(128), BackColor = Theme.Bg };
            var title = Theme.Lbl("Bridge", 21, Theme.Text, FontStyle.Bold);
            title.Location = new Point(Theme.P(22), Theme.P(14));
            hostDot = Theme.Lbl("●", 11, Theme.Muted);
            hostDot.Location = new Point(Theme.P(23), Theme.P(66));
            hostText = Theme.Lbl(Loc.T("main.checking"), 10.5f, Theme.Text);
            hostText.Location = new Point(Theme.P(42), Theme.P(66));
            hostToggle = Theme.Link("");
            hostToggle.LinkClicked += delegate { ToggleHost(); };
            addrText = Theme.Lbl("", 9.5f, Theme.Muted);
            addrText.Location = new Point(Theme.P(42), Theme.P(94));
            copyAddr = Theme.Link(Loc.T("main.copy"));
            copyAddr.Visible = false;
            copyAddr.LinkClicked += delegate
            {
                var ips = Sys.LocalIPv4();
                if (ips.Count > 0) { Clipboard.SetText(ips[0]); copyAddr.Text = Loc.T("main.copied"); LayoutHeader(); }
            };
            header.Controls.AddRange(new Control[] { title, hostDot, hostText, hostToggle, addrText, copyAddr });
            header.Resize += delegate { LayoutHeader(); };

            // ---- bottom
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = Theme.P(96), BackColor = Theme.Bg };
            var add = Theme.Btn("+  " + Loc.T("main.add"));
            var settings = Theme.Btn(Loc.T("main.settings"), false);
            var lockBtn = Theme.Btn(Loc.T("main.lock"), false);
            hint = Theme.Lbl("", 8.5f, Theme.Muted);
            bottom.Controls.AddRange(new Control[] { add, settings, lockBtn, hint });
            bottom.Resize += delegate
            {
                int pad = Theme.P(22), gap = Theme.P(10), w = bottom.ClientSize.Width - pad * 2;
                int small = Theme.P(110);
                add.SetBounds(pad, Theme.P(8), w - small * 2 - gap * 2, Theme.P(40));
                settings.SetBounds(add.Right + gap, Theme.P(8), small, Theme.P(40));
                lockBtn.SetBounds(settings.Right + gap, Theme.P(8), small, Theme.P(40));
                hint.Location = new Point(pad, Theme.P(60));
            };
            add.Click += delegate { AddComputer(null, null); };
            settings.Click += delegate
            {
                bool restart;
                using (var f = new SettingsForm(cfg, this)) { f.ShowDialog(this); restart = f.RestartWanted; }
                if (restart) { Restart(); return; }
                RebuildList();
            };
            lockBtn.Click += delegate { Lock(); };

            // ---- list
            var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.P(22), 0, Theme.P(12), 0) };
            var listTitle = Theme.Lbl(Loc.T("main.mycomputers"), 9.5f, Theme.Muted, FontStyle.Bold);
            listTitle.AutoSize = false; listTitle.Dock = DockStyle.Top; listTitle.Height = Theme.P(30);
            list = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
                AutoScroll = true, BackColor = Theme.Bg
            };
            list.Resize += delegate { FitCards(); };
            empty = Theme.Wrap(Loc.T("main.empty"), 10, Theme.Muted, Theme.P(440));
            middle.Controls.Add(list);
            middle.Controls.Add(listTitle);

            // ---- connecting from outside home needs Tailscale: said here until it is installed and signed in
            remote = new Panel { Dock = DockStyle.Top, Height = Theme.P(76), BackColor = Theme.Bg, Visible = false };
            var card = new Panel { BackColor = Theme.Card };
            var stripe = new Panel { BackColor = Color.FromArgb(245, 166, 35), Dock = DockStyle.Left, Width = Theme.P(4) };
            remoteText = Theme.Lbl("", 9.5f, Theme.Text);
            remoteText.AutoSize = false;
            remoteText.TextAlign = ContentAlignment.MiddleLeft;
            remoteBtn = Theme.Btn("");
            remoteBtn.Click += delegate { SetupTailscale(); };
            card.Controls.AddRange(new Control[] { remoteText, remoteBtn, stripe });
            remote.Controls.Add(card);
            remote.Resize += delegate
            {
                card.SetBounds(Theme.P(22), 0, remote.ClientSize.Width - Theme.P(44), Theme.P(62));
                remoteBtn.SetBounds(card.Width - Theme.P(118), Theme.P(13), Theme.P(104), Theme.P(36));
                remoteText.SetBounds(Theme.P(18), 0, remoteBtn.Left - Theme.P(28), card.Height);
            };

            Controls.Add(middle);
            Controls.Add(bottom);
            Controls.Add(remote);
            Controls.Add(header);

            // ---- tray
            tray = new NotifyIcon { Icon = Theme.LoadIcon(SystemInformation.SmallIconSize.Width) ?? Theme.AppIcon ?? SystemIcons.Application, Text = "Bridge", Visible = !Sys.Offline, ContextMenuStrip = new ModernMenu() };
            tray.ContextMenuStrip.Opening += delegate { BuildTrayMenu(); };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowFromTray(); };

            hotkeys = new HotkeyEngine(cfg, this, OnOwnKey);
            CreateHandle();
            clip = new ClipSync(this);
            clip.PickRequested = (ip, from) =>
            {
                // the PC streaming this one pressed "Receive files": pick here (it sees this screen) and send back
                var target = cfg.Computers.FirstOrDefault(x => string.Equals(x.Name, from, StringComparison.OrdinalIgnoreCase))
                             ?? new Computer { Name = from, Address = ip };
                PickAndSend(target, ip);
            };
            clip.FilesArrived = (from, names) => Notifier.Show(Notes.Received(from, names, Files.Downloads()));
            clip.PeerSilent = () => Notifier.Show(Notes.ClipSilent(current != null ? current.Name : Loc.T("recv.otherpc")));
            clip.Pulled = len => Notifier.Show(Notes.Clipboard(current != null ? current.Name : Loc.T("recv.otherpc")));
            // nothing pops up over a stream picture: not while Moonlight is in front here, not while this PC is streamed
            Notifier.Muted = () => cfg.MuteNotifications;
            Notifier.StreamOnScreen = () => hostActive || HotkeyEngine.MoonlightInFront();
            updateTimer = new System.Windows.Forms.Timer { Interval = 8000 };
            updateTimer.Tick += delegate { updateTimer.Interval = 3600000; AutoUpdateCheck(); };
            if (!Sys.Offline) updateTimer.Start();
            hostPoll = new System.Windows.Forms.Timer { Interval = 3000 };
            hostPoll.Tick += delegate { PollHost(); };
            if (!Sys.Offline) hostPoll.Start();
            streamTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            streamTimer.Tick += delegate { StreamTick(); };
            if (!Sys.Offline) { streamTimer.Start(); AddClipboardFormatListener(Handle); }
            UpdateHint();
            RebuildList();
            timer = new System.Windows.Forms.Timer { Interval = 5000 };
            timer.Tick += delegate { Refresh2(); };
            VisibleChanged += delegate { if (Visible) { Refresh2(); timer.Start(); BeginInvoke((Action)CompleteSetupOnce); } else timer.Stop(); };
            Resize += delegate { if (WindowState == FormWindowState.Minimized && cfg.KeepInTray) HideToTray(); };
        }

        void LayoutHeader()
        {
            // a long "X is connected..." line is cut with "..." so the link after it stays in the window
            hostText.AutoEllipsis = true;
            hostText.MaximumSize = new Size(Math.Max(Theme.P(120), header.Width - hostText.Left - hostToggle.Width - Theme.P(24)), Theme.P(24));
            hostToggle.Location = new Point(hostText.Right + Theme.P(8), hostText.Top + Theme.P(1));
            copyAddr.Location = new Point(addrText.Right + Theme.P(6), addrText.Top);
        }

        public enum TailscaleState { Ready, Missing, NotConnected }

        public void ShowTailscaleState(TailscaleState s)
        {
            if (s != TailscaleState.Ready)
            {
                remoteText.Text = Loc.T(s == TailscaleState.Missing ? "main.ts.missing" : "main.ts.off");
                remoteBtn.Text = Loc.T(s == TailscaleState.Missing ? "main.ts.install" : "main.ts.open");
            }
            if (remote.Visible != (s != TailscaleState.Ready)) remote.Visible = s != TailscaleState.Ready;
        }

        void UpdateHint()
        {
            hint.Text = Loc.F("main.hint", Hotkeys.Format(Hotkeys.Get(cfg, "quit")),
                        Hotkeys.Format(Hotkeys.Get(cfg, "fullscreen")), Hotkeys.Format(Hotkeys.Get(cfg, "mouse")));
        }

        public void HotkeysChanged()
        {
            hotkeys.Reload();
            UpdateHint();
        }

        // ---------------- tray
        void BuildTrayMenu()
        {
            var m = tray.ContextMenuStrip;
            m.Items.Clear();
            if (hostActive)
            {
                m.Items.Add("\u25CF " + HostLine(), null, delegate { ShowFromTray(); }).ForeColor = Theme.Green;
                m.Items.Add(new ToolStripSeparator());
            }
            if (!locked)
            {
                foreach (var c in Ordered().Take(6))
                {
                    var pc = c;
                    m.Items.Add((c.Favorite ? "★ " : "") + Loc.F("tray.connect", c.Name), null, delegate { Connect(pc); });
                }
                if (cfg.Computers.Count > 0) m.Items.Add(new ToolStripSeparator());
            }
            m.Items.Add(Loc.T("tray.open"), null, delegate { ShowFromTray(); });
            if (!locked) m.Items.Add(Loc.T("main.lock"), null, delegate { Lock(); });
            m.Items.Add(new ToolStripSeparator());
            var hub = m.Items.Add(CreapsExtras.HubText(), null, delegate
            {
                CreapsExtras.HubClicked(this, null, error =>
                {
                    if (error != null) Notifier.Show(new Note { Kind = NoteKind.Warning, Title = "Creaps Hub", Text = error });
                });
            });
            hub.Enabled = !CreapsExtras.HubBusy;
            hub.ForeColor = hub.Enabled ? Theme.Text : Theme.Muted;
            m.Items.Add(Loc.T("tray.exit"), null, delegate { ExitApp(); });
        }

        LockForm asking;

        /// <summary>
        /// Opened by hand (or by the Hub after an update): asks for the password with everything behind it already running, so
        /// the shared clipboard answers the other PC even if nobody is here to type it.
        /// </summary>
        public void FirstUnlock()
        {
            ShowFromTray();
            if (locked && !exiting && !cfg.KeepInTray) ExitApp();
        }

        public void ShowFromTray()
        {
            if (locked)
            {
                if (asking != null) { asking.Activate(); return; }
                using (var l = new LockForm(cfg))
                {
                    asking = l;
                    l.ShowInTaskbar = true;
                    l.TopMost = true;
                    l.Shown += delegate { l.Activate(); };
                    try { if (l.ShowDialog() != DialogResult.OK) return; }
                    finally { asking = null; }
                    Password = l.Password;
                    locked = false;
                }
            }
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        void HideToTray()
        {
            Hide();
            if (!cfg.TrayHintShown)
            {
                cfg.TrayHintShown = true; cfg.Save();
                Notifier.Show(Notes.InTray(ShowFromTray));
            }
        }

        /// <summary>The installer asked Bridge to close (an update): exit cleanly, tray icon included.</summary>
        public void QuitForUpdate()
        {
            Log.Write("closing for an update");
            ExitApp();
        }

        // ---------------- updates
        bool updateBusy;

        /// <summary>Daily background check (installed copies only, if not switched off). Runs a few seconds after start, then hourly re-asks "is it due?".</summary>
        void AutoUpdateCheck()
        {
            if (Updater.App == null || updateBusy || !Creaps.Updates.UpdateCheck.ShouldCheckAutomatically(Updater.LastCheck(cfg), !cfg.UpdateCheckOff)) return;
            RunUpdateCheck(false, null);
        }

        /// <summary>Settings > "Check for updates": always checks; report gets a short text for the settings window.</summary>
        public void CheckForUpdatesNow(Action<string> report)
        {
            if (Updater.App == null || updateBusy) return;
            RunUpdateCheck(true, report);
        }

        void RunUpdateCheck(bool manual, Action<string> report)
        {
            updateBusy = true;
            var app = Updater.App;
            Task.Factory.StartNew(() => Creaps.Updates.UpdateCheck.CheckLatest(app)).ContinueWith(t => Theme.Ui(this, () =>
            {
                updateBusy = false;
                var info = t.Exception == null ? t.Result : null;
                if (info == null) { if (report != null) report(Loc.T("upd.failed")); return; }
                Log.Write("update check (" + (manual ? "manual" : "auto") + "): " + info.Status + " - " + info.Message);
                if (!manual) { cfg.LastUpdateCheck = DateTime.UtcNow.ToString("o"); cfg.Save(); }
                switch (Updater.Decide(info, manual, cfg.SkippedVersion))
                {
                    case Updater.Outcome.Notify:
                        if (report != null) report("");
                        var version = info.Version;
                        Notifier.Show(Updater.Notice(info, () => StartUpdate(version), () => { cfg.SkippedVersion = version; cfg.Save(); }));
                        break;
                    case Updater.Outcome.UpToDate: if (report != null) report(Loc.F("upd.uptodate", Sys.Version)); break;
                    case Updater.Outcome.Failed: if (report != null) report(Loc.T("upd.failed")); break;
                }
            }));
        }

        void StartUpdate(string version)
        {
            Log.Write("starting update to " + version);
            if (!Creaps.Updates.UpdateCheck.LaunchUpdate(Updater.App, version, true))
                MessageBox.Show(Loc.T("upd.launchfail"), "Bridge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        /// <summary>Set once Bridge is closing for good (the self-test's idle mode watches it).</summary>
        public static bool Quitting;

        void ExitApp()
        {
            exiting = true;
            Quitting = true;
            tray.Visible = false;
            tray.Dispose();
            hotkeys.Dispose();
            clip.Dispose();
            Application.Exit();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { tray.Visible = false; tray.Dispose(); } catch { }
                try { hotkeys.Dispose(); } catch { }
                try { clip.Dispose(); } catch { }
                try { timer.Dispose(); } catch { }
                try { hostPoll.Dispose(); } catch { }
                try { streamTimer.Dispose(); } catch { }
                try { if (badge != null) badge.Dispose(); } catch { }
                try { updateTimer.Dispose(); } catch { }
                try { if (modeWatch != null) modeWatch.Dispose(); } catch { }
                NoteWindow.DismissAll();
            }
            base.Dispose(disposing);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                if (cfg.KeepInTray) HideToTray(); else ExitApp();
                return;
            }
            base.OnFormClosing(e);
        }

        /// <summary>Watches whether this PC is being streamed: shows who is connected, keeps notifications off its screen, says when it ended.</summary>
        void PollHost()
        {
            if (hostBusy) return;
            hostBusy = true;
            DateTime since = DateTime.Now;
            Task.Factory.StartNew(() => Sys.HostRunning() == true && Sys.HostSession(out since)).ContinueWith(t => Theme.Ui(this, () =>
            {
                hostBusy = false;
                bool active = t.Exception == null && t.Result;
                bool changed = active != hostActive;
                hostActive = active;
                if (active) hostSince = since;
                if (active || changed) ShowHostSession();
                if (!changed) return;
                if (active) { Log.Write("host session started"); return; }
                Log.Write("host session ended");
                Notifier.Show(Notes.HostEnded(DateTime.Now - hostSince));
                Notifier.Flush();
            }));
        }
        bool hostBusy;

        /// <summary>"HOOK is connected to this PC · 12 min · no activity for 5 min".</summary>
        string HostLine()
        {
            string name; int idle;
            HostViewer(out name, out idle);
            return Notes.HostLine(name, DateTime.Now - hostSince, idle);
        }

        void HostViewer(out string name, out int idle)
        {
            name = null; idle = -1;
            var v = clip.Viewer;
            if (v != null && v.Seen >= hostSince.AddMinutes(-1))
            {
                var known = cfg.Computers.FirstOrDefault(x => x.Address == v.Ip);
                name = v.Name ?? (known != null ? known.Name : null);
                // reports come every second; without a fresh one the idle time is unknown
                if ((DateTime.Now - v.Seen).TotalSeconds < 15) idle = v.IdleSeconds;
            }
        }

        /// <summary>Someone is connected to this PC: a large card on the screen, a green dot on the tray icon, the main window's first line.</summary>
        void ShowHostSession()
        {
            if (exiting) return;
            if (plainIcon == null) { plainIcon = tray.Icon; busyIcon = Theme.DotIcon(SystemInformation.SmallIconSize.Width) ?? plainIcon; }
            tray.Icon = hostActive ? busyIcon : plainIcon;
            var line = hostActive ? HostLine() : null;
            var tipText = line ?? "Bridge";
            tray.Text = tipText.Length > 63 ? tipText.Substring(0, 62) + "\u2026" : tipText;
            UpdateHostText();
            if (line != null && !cfg.HostBadgeOff)
            {
                if (badge == null) badge = new HostBadge();
                string name; int idle;
                HostViewer(out name, out idle);
                badge.Say(Notes.HostTitle(name), Notes.HostDetail(DateTime.Now - hostSince, idle));
            }
            else if (badge != null) badge.Away();
        }

        public void HostBadgeChanged() { ShowHostSession(); }

        void UpdateHostText()
        {
            if (hostActive && hostState == true) { hostText.Text = HostLine(); LayoutHeader(); }
            else if (hostState == true) { hostText.Text = Loc.F("host.on", Sys.MachineName); LayoutHeader(); }
        }

        // ---------------- once a second during a stream
        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize, dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
        [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hWnd);
        const int WM_CLIPBOARDUPDATE = 0x031D;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // copied here during a stream: over it goes, before the user is back in the stream pressing Ctrl+V
            if (m.Msg == WM_CLIPBOARDUPDATE && clip != null && Streaming && cfg.ClipShare) clip.Push(clipIp);
        }

        static double InputIdleSeconds()
        {
            var i = new LASTINPUTINFO { cbSize = 8 };
            return GetLastInputInfo(ref i) ? unchecked((uint)Environment.TickCount - i.dwTime) / 1000.0 : 0;
        }

        void StreamTick()
        {
            if (!Streaming) return;
            double idle = InputIdleSeconds();
            if (idle < 2 && HotkeyEngine.MoonlightInFront()) lastInStream = DateTime.Now;
            clip.Poll(clipIp, InStreamIdle, cfg.ClipShare, false);
            if (!reconnecting && !brokenOff && Sys.BrokenOff(streamStarted))
            {
                // the connection is gone, there is nothing left to close properly; its end (Exited) then reopens the picture
                brokenOff = true;
                Log.Write("the line broke: closing Moonlight's message");
                try { streamProc.Kill(); } catch (Exception ex) { Log.Write("close Moonlight: " + ex.Message); }
                return;
            }
            WatchSpeed(idle);
        }

        int InStreamIdle { get { return (int)Math.Max(0, (DateTime.Now - lastInStream).TotalSeconds); } }

        /// <summary>
        /// A stream that had to start slow stays slow, because Moonlight fixes the speed at the start. So the line is
        /// measured again every few minutes; once it is fast again the stream is reopened at full speed, in a moment when
        /// nobody types or moves the mouse.
        /// </summary>
        void WatchSpeed(double idle)
        {
            if (current == null || reconnecting || probing || clipIp == null || streamKbps >= wantedKbps * 0.9) return;
            if (speedBack)
            {
                if ((DateTime.Now - speedBackAt).TotalMinutes > 10) { speedBack = false; return; }   // measured too long ago
                if (idle < 8) return;
                speedBack = false;
                Log.Write("speed is back: reopening at full speed (was " + streamKbps + " kbps)");
                current.KbpsCap = 0; current.KbpsCapAt = null; cfg.Save();
                Reconnect(true);
                return;
            }
            if (DateTime.Now < nextProbe) return;
            probing = true;
            var c = current; var ip = clipIp; int used = streamKbps, wanted = wantedKbps;
            Task.Factory.StartNew(() => ClipSync.MeasureKbps(ip)).ContinueWith(t => Theme.Ui(this, () =>
            {
                probing = false;
                nextProbe = DateTime.Now.AddMinutes(policy.ProbeMinutes);
                int speed = t.Exception == null ? t.Result : 0;
                if (current != c || !Streaming || speed <= 0) return;
                Log.Write("line speed during the slow stream: " + speed + " kbps");
                if (!Sys.SpeedIsBack(used, wanted, speed)) return;
                policy.Measured(c, speed);
                speedBack = true; speedBackAt = DateTime.Now;
            }));
        }

        // ---------------- list
        IEnumerable<Computer> Ordered()
        {
            return cfg.Computers
                .OrderByDescending(c => c.Favorite)
                .ThenByDescending(c => c.LastUsedTime ?? DateTime.MinValue)
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase);
        }

        void RebuildList()
        {
            list.SuspendLayout();
            list.Controls.Clear();
            dots.Clear();
            if (cfg.Computers.Count == 0) list.Controls.Add(empty);
            foreach (var c in Ordered()) list.Controls.Add(MakeCard(c));
            FitCards();
            list.ResumeLayout();
        }

        void FitCards()
        {
            int w = list.ClientSize.Width - Theme.P(10);
            foreach (Control c in list.Controls) if (c is Panel) c.Width = w;
        }

        static string Friendly(DateTime d)
        {
            var local = d.ToLocalTime();
            if (local.Date == DateTime.Today) return Loc.F("date.today", local.ToString("HH:mm"));
            if (local.Date == DateTime.Today.AddDays(-1)) return Loc.F("date.yesterday", local.ToString("HH:mm"));
            return local.ToString(Loc.T("date.format"), Loc.Culture);
        }

        Panel MakeCard(Computer c)
        {
            var card = new Panel { Height = Theme.P(70), BackColor = Theme.Card, Margin = new Padding(0, 0, 0, Theme.P(10)) };
            var dot = Theme.Lbl("●", 12, Theme.Muted);
            dot.Location = new Point(Theme.P(14), Theme.P(22));
            var name = Theme.Lbl((c.Favorite ? "★ " : "") + c.Name, 12, Theme.Text, FontStyle.Bold);
            name.Location = new Point(Theme.P(40), Theme.P(12));
            name.AutoEllipsis = true;
            var last = c.LastUsedTime;
            var addr = Theme.Lbl(c.Address + (last.HasValue ? "   ·   " + Loc.F("card.last", Friendly(last.Value)) : ""), 9, Theme.Muted);
            addr.Location = new Point(Theme.P(41), Theme.P(40));
            var go = Theme.Btn(Loc.T("card.connect"));
            go.Width = Theme.P(104);
            var more = Theme.Btn("•••", false);
            more.Width = Theme.P(46);
            var menu = new ModernMenu();
            menu.Items.Add(c.Favorite ? Loc.T("card.unfav") : "★ " + Loc.T("card.fav"), null, delegate { c.Favorite = !c.Favorite; cfg.Save(); RebuildList(); Refresh2(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Loc.T("card.full"), null, delegate { Connect(c, "fullscreen"); });
            menu.Items.Add(Loc.T("card.window"), null, delegate { Connect(c, "windowed"); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Loc.T("card.sendfiles"), null, delegate { SendFilesDialog(c, false); });
            menu.Items.Add(Loc.T("card.sendfolder"), null, delegate { SendFilesDialog(c, true); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Loc.T("card.pairagain"), null, delegate { AddComputer(c.Address, c.Name, c); });
            menu.Items.Add(Loc.T("card.remove"), null, delegate
            {
                if (MessageBox.Show(this, Loc.F("card.remove.ask", c.Name), "Bridge", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                cfg.Computers.Remove(c); cfg.Save(); RebuildList();
            });
            more.Click += delegate { menu.Show(more, new Point(0, more.Height)); };
            go.Click += delegate { Connect(c); };
            card.Controls.AddRange(new Control[] { dot, name, addr, more, go });
            card.Resize += delegate
            {
                int top = (card.Height - go.Height) / 2;
                go.Location = new Point(card.Width - go.Width - Theme.P(14), top);
                more.Location = new Point(go.Left - more.Width - Theme.P(8), top);
                name.AutoSize = false;
                name.Size = new Size(Math.Max(Theme.P(60), more.Left - name.Left - Theme.P(8)), Theme.P(28));
                addr.AutoSize = false;
                addr.AutoEllipsis = true;
                addr.Size = new Size(Math.Max(Theme.P(60), more.Left - addr.Left - Theme.P(8)), Theme.P(20));
            };
            card.DoubleClick += delegate { Connect(c); };
            // drop files or folders on the card to send them to that PC
            DragEventHandler enter = (o, e) =>
            {
                e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                if (e.Effect == DragDropEffects.Copy) card.BackColor = Theme.Input;
            };
            EventHandler leave = (o, e) => card.BackColor = Theme.Card;
            DragEventHandler drop = (o, e) =>
            {
                card.BackColor = Theme.Card;
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null && paths.Length > 0) SendFiles(c, paths);
            };
            foreach (Control ctl in new Control[] { card, dot, name, addr })
            {
                ctl.AllowDrop = true;
                ctl.DragEnter += enter; ctl.DragLeave += leave; ctl.DragDrop += drop;
            }
            dots[c] = dot;
            return card;
        }

        // ---------------- files
        /// <summary>"Receive files" in the panel: the other PC opens its file picker, the user picks in the stream, files come here.</summary>
        public void ReceiveFiles()
        {
            if (!Streaming) return;
            var ip = clipIp;
            FocusStream();
            Task.Factory.StartNew(() => ip != null && ClipSync.RequestPick(ip)).ContinueWith(t => Theme.Ui(this, () =>
            {
                if (!t.Result)
                    Notifier.Show(Notes.ReceiveFailed(current != null ? current.Name : Loc.T("recv.otherpc")));
            }));
        }

        void PickAndSend(Computer target, string notifyIp)
        {
            using (var owner = new Form { TopMost = true, ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, Size = new Size(1, 1), StartPosition = FormStartPosition.CenterScreen, Opacity = 0 })
            {
                owner.Show();
                owner.Activate();
                using (var d = new OpenFileDialog { Multiselect = true, Title = Loc.F("send.pickfiles", target.Name) })
                    if (d.ShowDialog(owner) == DialogResult.OK) SendFiles(target, d.FileNames, notifyIp);
            }
        }

        public void SendFilesDialog(Computer c, bool folder)
        {
            c = c ?? current;
            if (c == null || locked) return;
            using (var owner = new Form { TopMost = true, ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, Size = new Size(1, 1), StartPosition = FormStartPosition.CenterScreen, Opacity = 0 })
            {
                owner.Show();
                owner.Activate();
                string[] paths = null;
                if (folder)
                {
                    using (var d = new FolderBrowserDialog { Description = Loc.F("send.pickfolder", c.Name) })
                        if (d.ShowDialog(owner) == DialogResult.OK) paths = new[] { d.SelectedPath };
                }
                else
                {
                    using (var d = new OpenFileDialog { Multiselect = true, Title = Loc.F("send.pickfiles", c.Name) })
                        if (d.ShowDialog(owner) == DialogResult.OK) paths = d.FileNames;
                }
                if (paths != null) SendFiles(c, paths);
            }
            if (Streaming && current == c) FocusStream();
        }

        void SendFiles(Computer c, string[] paths, string notifyIp = null)
        {
            var box = new TransferForm(c.Name);
            var cts = new CancellationTokenSource();
            box.Cancelled += cts.Cancel;
            box.Show();
            var names = paths.Select(p => Directory.Exists(p) ? new DirectoryInfo(p).Name + ".zip" : Path.GetFileName(p)).ToArray();
            Task.Factory.StartNew(() => Files.Send(c, paths, box.Report, cts.Token))
                .ContinueWith(t =>
                {
                    var err = t.Exception != null ? t.Exception.InnerException.Message : t.Result;
                    box.Finish(err);
                    if (err == null && notifyIp != null) ClipSync.TellArrived(notifyIp, names);
                });
        }
        // ---------------- status polling
        void Refresh2()
        {
            if (busy || !Visible) return;
            busy = true;
            var comps = cfg.Computers.ToList();
            Task.Factory.StartNew(() =>
            {
                var host = Sys.HostRunning();
                var ips = Sys.LocalIPv4();
                var online = comps.AsParallel().ToDictionary(c => c, c => Sys.TcpOpen(c.Address, Sys.StreamPort, 900));
                var ts = ips.Any(Sys.IsTailscale) ? TailscaleState.Ready : Sys.FindTailscale() == null ? TailscaleState.Missing : TailscaleState.NotConnected;
                return Tuple.Create(host, ips, online, ts);
            }).ContinueWith(t => Theme.Ui(this, () =>
            {
                busy = false;
                if (t.Exception != null) return;
                ShowTailscaleState(t.Result.Item4);
                hostState = t.Result.Item1;
                var name = Sys.MachineName;
                if (hostState == null)
                {
                    hostDot.ForeColor = Theme.Red;
                    hostText.Text = Loc.F("host.missing", name);
                    hostToggle.Text = Loc.T("host.repair");
                }
                else if (hostState == true)
                {
                    hostDot.ForeColor = Theme.Green;
                    hostText.Text = hostActive ? HostLine() : Loc.F("host.on", name);
                    hostToggle.Text = Loc.T("host.turnoff");
                }
                else
                {
                    hostDot.ForeColor = Theme.Muted;
                    hostText.Text = Loc.F("host.off", name);
                    hostToggle.Text = Loc.T("host.turnon");
                }
                var ips = t.Result.Item2;
                addrText.Text = ips.Count == 0 ? Loc.T("host.nonet")
                    : Loc.F("host.address", string.Join("  ·  ", ips.Select(ip => Sys.IsTailscale(ip) ? Loc.F("host.remoteip", ip) : ip)));
                copyAddr.Visible = ips.Count > 0;
                if (copyAddr.Text != Loc.T("main.copy") && DateTime.Now.Second % 10 < 5) copyAddr.Text = Loc.T("main.copy");
                LayoutHeader();
                foreach (var kv in t.Result.Item3)
                {
                    Label d;
                    if (dots.TryGetValue(kv.Key, out d)) d.ForeColor = kv.Value ? Theme.Green : Theme.Muted;
                }
            }));
        }

        // ---------------- actions
        NoteWindow connectingNote;
        System.Windows.Forms.Timer connectingWatch;

        /// <summary>A "Connecting to X..." note from the click until the stream window shows (or it fails).</summary>
        void ShowConnecting(Computer c)
        {
            HideConnecting();
            try { connectingNote = NoteWindow.Open(new Note { Kind = NoteKind.Info, Title = Loc.F("connect.busy", c.Name), Text = Loc.T("connect.busy.text"), Seconds = 40 }); }
            catch (Exception ex) { Log.Write("connecting note: " + ex.Message); }
        }

        void HideConnecting()
        {
            if (connectingWatch != null) { connectingWatch.Stop(); connectingWatch.Dispose(); connectingWatch = null; }
            if (connectingNote != null) { try { connectingNote.Dismiss(); } catch { } connectingNote = null; }
        }

        /// <summary>Keeps the note until Moonlight's window is up (or it quit / 40 s passed).</summary>
        void HideConnectingWhenShown(Process p)
        {
            if (p == null) { HideConnecting(); return; }
            var since = DateTime.Now;
            connectingWatch = new System.Windows.Forms.Timer { Interval = 300 };
            connectingWatch.Tick += delegate
            {
                bool gone; try { gone = p.HasExited; } catch { gone = true; }
                if (gone || MoonlightWindow() != IntPtr.Zero || (DateTime.Now - since).TotalSeconds > 40) HideConnecting();
            };
            connectingWatch.Start();
        }

        void Connect(Computer c, string displayMode = null)
        {
            if (locked) { ShowFromTray(); return; }
            Cursor = Cursors.WaitCursor;
            ShowConnecting(c);
            bool again = reconnecting;  // it was just streaming
            int screen = again ? wantedScreen : 0;   // reopened to show this monitor
            wantedScreen = 0;
            bool remote = !Sys.IsLocalAddress(c.Address);
            int wanted = Sys.WantedKbps(cfg.Quality, remote);
            int cachedSpeed = policy.CachedSpeed(c, wanted);
            // Over the internet, measure first how fast the other PC can send here: the picture's speed is fixed when the
            // stream starts, so starting above what the line carries makes it pile up and break off a few minutes later.
            Task.Factory.StartNew(() =>
            {
                bool ok = Sys.TcpOpen(c.Address, Sys.StreamPort, 2000);
                // after a drop the network may need a moment to come back
                for (var wait = Stopwatch.StartNew(); !ok && again && wait.Elapsed.TotalSeconds < 30; ok = Sys.TcpOpen(c.Address, Sys.StreamPort, 2000)) Thread.Sleep(1000);
                int speed = 0;
                if (ok && remote)
                    speed = cachedSpeed >= 0 ? cachedSpeed : ClipSync.MeasureBest(Sys.IsTailscale(c.Address) ? c.Address : Files.TailscaleAddress(c), wanted);
                return Tuple.Create(ok, speed);
            }).ContinueWith(t => Theme.Ui(this, () =>
            {
                Cursor = Cursors.Default;
                int speed = t.Result.Item2;
                if (remote && cachedSpeed < 0 && speed > 0) { policy.Measured(c, speed); c.LineKbps = speed; c.LineAt = DateTime.Now.ToString("o"); Log.Write("line speed to here: " + speed + " kbps"); }
                if (remote && speed == 0 && t.Result.Item1)
                {
                    // Bridge there doesn't answer: the last known speed is a better guess than none (40 Mbps on a 15 Mbps line stutters)
                    speed = c.KnownLine();
                    Log.Write("line speed can't be measured now" + (speed > 0 ? "; using the last one, " + speed + " kbps" : ""));
                }
                if (!t.Result.Item1)
                {
                    HideConnecting();
                    reconnecting = false;
                    if (stats != null && !stats.IsDisposed) stats.Close();
                    if (!Visible) ShowFromTray();
                    MessageBox.Show(this, Loc.F("connect.unreachable", c.Name), "Bridge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                Process p;
                int used;
                int cap = StreamPolicy.StartCap(c, speed);
                var err = Sys.Stream(c.Address, cfg, displayMode, cap, out p, out used);
                streamKbps = used; wantedKbps = wanted;
                speedBack = false;
                if (!again) policy.ProbeMinutes = 3;
                nextProbe = DateTime.Now.AddMinutes(policy.ProbeMinutes);
                lastInStream = DateTime.Now;
                var started = DateTime.Now;
                if (err != null) { HideConnecting(); reconnecting = false; MessageBox.Show(this, err, "Bridge", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
                c.LastUsed = DateTime.Now.ToString("o");
                cfg.Save();
                RebuildList();
                bool wasVisible = Visible || reconnecting;
                reconnecting = false;
                bool sameClipPeer = current == c && clipIp != null;
                current = c; currentMode = Sys.LaunchMode(displayMode, cfg); streamProc = p;
                streamStarted = started; brokenOff = false;
                HideConnectingWhenShown(p);
                fitted = false;
                WatchWindowMode(currentMode == "windowed");
                if (!sameClipPeer) ResolveClip(c);
                if (currentMode == "windowed") FitWindowSoon(0);
                if (cfg.KeepInTray) Hide(); else WindowState = FormWindowState.Minimized;
                if (screen > 0) CheckScreen(c, p, screen);
                if (p != null)
                {
                    p.EnableRaisingEvents = true;
                    p.Exited += delegate
                    {
                        Theme.Ui(this, () =>
                        {
                            if (panel != null && !panel.IsDisposed) panel.Close();
                            if (stats != null && !stats.IsDisposed && !reconnecting) stats.Close();
                            if (reconnecting || streamProc != p) return;
                            streamProc = null;
                            if (AfterStream(c, currentMode, used, started)) return;   // reconnecting on its own
                            // Bring Bridge back when the stream window closes; from the tray, just say it ended.
                            if (wasVisible && !locked && !exiting) ShowFromTray();
                            else if (!exiting) { var mode = currentMode; Notifier.Show(Notes.Disconnected(c.Name, DateTime.Now - started, () => Connect(c, mode))); }
                            Notifier.Flush();
                        });
                    };
                }
            }));
        }

        /// <summary>After a stream closed: StreamPolicy decides about limits. Returns true when a reconnect was started.</summary>
        bool AfterStream(Computer c, string mode, int usedKbps, DateTime started)
        {
            bool dropped = Sys.LastStreamEnd(started) == "drop" && !exiting;
            bool again = policy.Ended(c, dropped, usedKbps, (DateTime.Now - started).TotalMinutes);
            cfg.Save();
            if (!again) return false;
            Notifier.Show(Notes.Dropped(c.KbpsCap / 1000));
            reconnecting = true;
            Connect(c, mode);
            return true;
        }

        void AddComputer(string address, string name, Computer replace = null)
        {
            using (var f = new AddForm(address, name))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                var existing = replace ?? cfg.Computers.FirstOrDefault(x => string.Equals(x.Address, f.Result.Address, StringComparison.OrdinalIgnoreCase));
                if (existing != null) { existing.Address = f.Result.Address; existing.Name = f.Result.Name; }
                else cfg.Computers.Add(f.Result);
                cfg.Save();
                RebuildList();
                Refresh2();
            }
        }

        void ToggleHost()
        {
            if (hostState == null) { Repair(); return; }
            RunElevated(hostState == true ? Elevated.HostOff : Elevated.HostOn, null, null);
        }

        public void ChooseSpeaker()
        {
            using (var f = new SpeakerForm())
            {
                var r = f.ShowDialog(this);
                if (r == DialogResult.OK) RunElevated(Elevated.Sink, f.Chosen, Loc.F("speaker.saved", f.Chosen == "" ? Loc.T("speaker.auto.short") : f.Chosen));
            }
        }

        public void Repair()
        {
            RunElevated(Elevated.Setup, Password, Loc.T("repair.done"), ok => { if (ok) { cfg.SetupLevel = Sys.SetupLevelNeeded; cfg.Save(); } });
        }

        /// <summary>After an update that adds host parts (gamepad driver, audio setting), finish them once and never ask again.</summary>
        void CompleteSetupOnce()
        {
            if (setupTried || locked || Password == null || cfg.SetupLevel >= Sys.SetupLevelNeeded || Sys.Offline) return;
            setupTried = true;
            // sound is fine when Sunshine already uses a virtual speaker that exists here (or Steam's, which it finds itself)
            var eps = Sys.AudioEndpoints();
            var picked = Sys.ConfiguredSpeaker();
            var auto = Sys.GuessVirtual(eps);
            bool audioOk = picked != null ? eps.Contains(picked) && Sys.GuessVirtual(new List<string> { picked }) != null
                                          : auto == null || auto.Contains("Steam Streaming Speakers");
            if (Sys.FindSunshine() != null && Sys.FindMoonlight() != null && Sys.VigemInstalled() && audioOk && Sys.ClipRuleExists())
            {
                cfg.SetupLevel = Sys.SetupLevelNeeded; cfg.Save(); return;   // nothing missing: no prompt at all
            }
            // only adds what is missing; never changes the password and never cuts a stream in progress
            RunElevated(Elevated.Update, null, null, ok => { if (ok) { cfg.SetupLevel = Sys.SetupLevelNeeded; cfg.Save(); } });
        }

        // ---------------- mini panel during a stream
        bool Streaming { get { return streamProc != null && !streamProc.HasExited; } }

        public void ShowPanel()
        {
            if (!Streaming) return;
            if (panel != null && !panel.IsDisposed) { panel.Close(); return; }
            panel = new StreamPanel(this, cfg, MoonlightWindow());
            panel.Show();
            panel.Activate();
        }

        public string PeerIp { get { return clipIp; } }

        /// <summary>Speed limit in force for the current stream (0 = none), for the panel.</summary>
        public int CurrentCap { get { return current != null && Streaming ? Math.Min(current.KbpsCap > 0 ? current.KbpsCap : int.MaxValue, streamKbps) : 0; } }
        public bool HasDropCap { get { return current != null && current.KbpsCap > 0; } }

        /// <summary>The user chose a quality by hand: forget the limit from a drop and measure again.</summary>
        public void ClearCap()
        {
            if (current == null) return;
            policy.ClearCap(current);
            cfg.Save();
        }

        /// <summary>Bridge's simple coloured stream info, top-right. Click it or press the panel button again to hide.</summary>
        public void ToggleStats()
        {
            if (stats != null && !stats.IsDisposed) { stats.Close(); stats = null; FocusStream(); return; }
            if (!Streaming || current == null) return;
            int qi = Math.Max(0, Array.IndexOf(Sys.Profiles, cfg.Quality));
            stats = new StatsForm(current.Address, Theme.QualityShort()[qi] + "  ·  " + (streamKbps / 1000) + " Mbps", MoonlightWindow());
            stats.Show();
            FocusStream();
        }

        IntPtr MoonlightWindow()
        {
            try { streamProc.Refresh(); return streamProc.MainWindowHandle; } catch { return IntPtr.Zero; }
        }

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);

        public bool CurrentModeIsWindow { get { return (currentMode ?? cfg.DisplayMode) == "windowed"; } }

        /// <summary>
        /// Follows the stream window's real mode a few times a second. Whoever switched it (Moonlight's own
        /// Ctrl+Alt+Shift+X, the panel, a changed shortcut), Bridge reacts once: a new window gets a sensible size and
        /// is watched for the stall that a screen-sized window can cause. Where Alt+Tab and the Windows key go is
        /// Moonlight's own business (--capture-system-keys), so nothing is toggled here.
        /// </summary>
        void WatchWindowMode(bool windowed)
        {
            windowMode = new WindowModeTracker(windowed);
            if (modeWatch == null)
            {
                modeWatch = new System.Windows.Forms.Timer { Interval = 300 };
                modeWatch.Tick += delegate
                {
                    if (!Streaming) { modeWatch.Stop(); return; }
                    var mw = MoonlightWindow();
                    if (!windowMode.Feed(WindowModeTracker.IsWindowed(mw))) { RememberWindow(mw); return; }
                    currentMode = windowMode.Windowed ? "windowed" : "fullscreen";
                    Log.Write("stream window is now " + currentMode);
                    // the next stream starts the same way (whoever switched: Ctrl+Alt+Shift+X, the panel, a changed shortcut)
                    if (cfg.DisplayMode != currentMode) { cfg.DisplayMode = currentMode; cfg.Save(); }
                    WatchForStall();
                    if (windowMode.Windowed) FitWindowSoon(0);
                };
            }
            modeWatch.Start();
        }

        void OnOwnKey(string a)
        {
            switch (a)
            {
                case "panel": ShowPanel(); break;
                case "front":   // back in the stream: hand over what was copied here
                    Notifier.HideAll();
                    if (cfg.ClipShare) clip.Push(clipIp);
                    break;
                case "away":    // left the stream (or it closed): bring over what was copied there, without waiting for the next round
                    Notifier.Flush();
                    if (cfg.ClipShare) clip.Poll(clipIp, InStreamIdle, true, true);
                    break;
            }
        }

        void ResolveClip(Computer c)
        {
            clipIp = null;
            Task.Factory.StartNew(() => Files.TailscaleAddress(c)).ContinueWith(t => Theme.Ui(this, () =>
            {
                if (current != c) return;
                clipIp = t.Exception == null ? t.Result : null;
                Log.Write("clipboard peer: " + (clipIp ?? "none (no Tailscale)"));
                clip.StartPeer(clipIp);
                clip.Poll(clipIp, InStreamIdle, cfg.ClipShare, true);
            }));
        }


        public void FocusStream()
        {
            var w = MoonlightWindow();
            if (w != IntPtr.Zero) SetForegroundWindow(w);
        }

        /// <summary>Hands focus back to the stream and presses Moonlight's own Ctrl+Alt+Shift+letter.</summary>
        public void PanelKey(char letter)
        {
            if (panel != null && !panel.IsDisposed) panel.Close();
            FocusStream();
            var t = new System.Windows.Forms.Timer { Interval = 200 };
            t.Tick += delegate { t.Stop(); t.Dispose(); HotkeyEngine.Send(letter); };
            t.Start();
        }

        /// <summary>Restarts the stream with the current settings (quality or audio changed from the panel).</summary>
        /// <param name="byItself">Not asked for by the user: another app may be in front, so no key presses, just close the window.</param>
        public void Reconnect(bool byItself = false)
        {
            if (!Streaming || current == null) return;
            var c = current; var mode = currentMode; var p = streamProc;
            reconnecting = true;
            if (byItself) { try { p.CloseMainWindow(); } catch { } } else PanelKey('Q');
            Task.Factory.StartNew(() => { if (!p.WaitForExit(8000)) try { p.Kill(); } catch { } })
                .ContinueWith(t => Theme.Ui(this, () => Connect(c, mode)));
        }

        bool switchingScreen; int wantedScreen;

        /// <summary>
        /// Another monitor of the other PC, chosen in the panel. It becomes the main one there, and the picture is opened again:
        /// Sunshine looks for the main monitor only when a stream starts, until then it goes on sending the old one.
        /// </summary>
        public void SwitchScreen(int number)
        {
            if (!Streaming || current == null || clipIp == null || switchingScreen || reconnecting) return;
            var ip = clipIp; var c = current; var p = streamProc;
            switchingScreen = true;
            Log.Write("screen " + number + " of " + c.Name + " chosen");
            Task.Factory.StartNew(() =>
            {
                bool ok = ClipSync.SetScreen(ip, number);
                if (!ok) Thread.Sleep(700);   // the panel has just closed, and the stream coming to the front clears notifications
                return ok;
            }).ContinueWith(t => Theme.Ui(this, () =>
            {
                switchingScreen = false;
                if (streamProc != p || !Streaming || reconnecting) return;   // closed meanwhile
                if (t.Exception != null || !t.Result) { Log.Write("screen " + number + ": refused or no answer"); Notifier.Show(Notes.ScreenFailed(c.Name, number)); return; }
                wantedScreen = number;
                Reconnect(true);   // no key presses: the user may have clicked elsewhere in the meantime
            }));
        }

        /// <summary>The picture is open again: says so if it still isn't the chosen monitor.</summary>
        void CheckScreen(Computer c, Process p, int number)
        {
            var ip = clipIp;
            if (ip == null) return;
            Task.Factory.StartNew(() => ClipSync.ScreenArrived(ip, number, () => { try { return streamProc == p && !p.HasExited; } catch { return false; } }))
                .ContinueWith(t => Theme.Ui(this, () => { if (t.Exception == null && !t.Result && streamProc == p) Notifier.Show(Notes.ScreenFailed(c.Name, number)); }));
        }

        /// <summary>
        /// Fullscreen / window from the panel: presses Moonlight's own toggle, nothing else. The window watch
        /// (WatchWindowMode) does the rest once Moonlight has switched, exactly as after the user's own Ctrl+Alt+Shift+X.
        /// </summary>
        public void ToggleWindow()
        {
            if (!Streaming || current == null) return;
            PanelKey('X');
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int index);

        /// <summary>
        /// Moonlight logs "Video decode unit queue overflow" when frames arrive but can't be drawn. If that shows up
        /// right after a mode switch, the instant switch didn't work here: reopen the stream in the chosen mode.
        /// </summary>
        void WatchForStall()
        {
            string log = null; long start = 0;
            try
            {
                var f = new System.IO.DirectoryInfo(System.IO.Path.GetTempPath()).GetFiles("Moonlight-*.log").OrderByDescending(x => x.LastWriteTime).FirstOrDefault();
                if (f != null) { log = f.FullName; start = f.Length; }
            }
            catch { }
            if (log == null) return;
            var proc = streamProc;
            var t = new System.Windows.Forms.Timer { Interval = 3500 };
            t.Tick += delegate
            {
                t.Stop(); t.Dispose();
                if (proc != streamProc || !Streaming) return;
                string added = "";
                try
                {
                    using (var fs = new System.IO.FileStream(log, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete))
                    {
                        if (fs.Length > start) { fs.Seek(start, System.IO.SeekOrigin.Begin); added = new System.IO.StreamReader(fs).ReadToEnd(); }
                    }
                }
                catch { return; }
                int stalls = System.Text.RegularExpressions.Regex.Matches(added, "decode unit queue overflow").Count;
                if (stalls >= 2)
                {
                    Log.Write("stream stalled after mode switch (" + stalls + "x), reopening in " + currentMode);
                    Reconnect();
                }
            };
            t.Start();
        }

        Rectangle lastRect, savedRect;

        /// <summary>Keeps the stream window's size and place once the user has stopped moving it (two equal readings).</summary>
        void RememberWindow(IntPtr w)
        {
            if (w == IntPtr.Zero || !windowMode.Windowed || !fitted || IsIconic(w) || IsZoomed(w)) return;
            RECT r;
            if (!GetWindowRect(w, out r)) return;
            var now = new Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
            if (TooBigForScreen(w, now)) return;   // a window that covers the screen looks like fullscreen: never remember it
            if (now == lastRect && now != savedRect && now.Width >= 320)
            {
                savedRect = now;
                cfg.WindowRect = Sys.RectText(now);
                cfg.Save();
            }
            lastRect = now;
        }
        bool fitted;
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hWnd);

        static bool TooBigForScreen(IntPtr w, Rectangle r) { return Sys.TooBigForScreen(r, Screen.FromHandle(w).WorkingArea); }

        System.Windows.Forms.Timer keepFit;

        /// <summary>
        /// Moonlight resizes its window to the stream resolution when the picture starts (seconds after Bridge's first fit);
        /// on a screen of the same size that window covers the screen and looks like borderless fullscreen. For the first
        /// 30 seconds of a windowed stream, put the window back whenever it grows to the screen's size (not when the user
        /// maximized it on purpose).
        /// </summary>
        void KeepWindowFitted()
        {
            if (keepFit != null) { keepFit.Stop(); keepFit.Dispose(); }
            var started = DateTime.UtcNow;
            keepFit = new System.Windows.Forms.Timer { Interval = 150 };
            keepFit.Tick += delegate
            {
                if (!Streaming || windowMode == null || !windowMode.Windowed || (DateTime.UtcNow - started).TotalSeconds > 30) { keepFit.Stop(); return; }
                var w = MoonlightWindow();
                if (w == IntPtr.Zero || IsIconic(w) || IsZoomed(w)) return;
                RECT r;
                if (!GetWindowRect(w, out r)) return;
                var now = new Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
                if (!TooBigForScreen(w, now)) return;
                int nw, nh, nhz;
                Sys.NativeMode(out nw, out nh, out nhz);
                var scr = Screen.FromHandle(w);
                var place = Sys.WindowPlace(cfg.WindowRect, Screen.AllScreens.Select(x => x.WorkingArea).ToArray(), scr.WorkingArea, nw, nh,
                    SystemInformation.CaptionHeight, SystemInformation.FrameBorderSize.Height);
                SetWindowPos(w, IntPtr.Zero, place.X, place.Y, place.Width, place.Height, 0x0004 /*NOZORDER*/);
                Log.Write("window grew to the screen (" + Sys.RectText(now) + "); put back to " + Sys.RectText(place));
            };
            keepFit.Start();
        }

        void FitWindowSoon(int attempt)
        {
            var t = new System.Windows.Forms.Timer { Interval = 400 };
            t.Tick += delegate
            {
                t.Stop(); t.Dispose();
                var w = MoonlightWindow();
                if (w == IntPtr.Zero) { if (attempt < 20) FitWindowSoon(attempt + 1); return; }
                RECT r;
                if (!GetWindowRect(w, out r)) return;
                var scr = Screen.FromHandle(w);
                // borderless fullscreen has no title bar; a real window has one even when it covers the screen
                bool stillFull = (GetWindowLong(w, -16 /*GWL_STYLE*/) & 0x00C00000 /*WS_CAPTION*/) != 0x00C00000;
                if (stillFull) { if (attempt < 20) FitWindowSoon(attempt + 1); return; }
                int nw, nh, nhz;
                Sys.NativeMode(out nw, out nh, out nhz);
                var place = Sys.WindowPlace(cfg.WindowRect, Screen.AllScreens.Select(x => x.WorkingArea).ToArray(), scr.WorkingArea, nw, nh,
                    SystemInformation.CaptionHeight, SystemInformation.FrameBorderSize.Height);
                SetWindowPos(w, IntPtr.Zero, place.X, place.Y, place.Width, place.Height, 0x0004 /*NOZORDER*/);
                fitted = true;
                KeepWindowFitted();
                Log.Write("fit window " + Sys.RectText(place) + (cfg.WindowRect != null ? " (remembered " + cfg.WindowRect + ")" : ""));
            };
            t.Start();
        }

        /// <summary>Starts a fresh copy (after the language changed) and closes this one; the unlocked password is handed over.</summary>
        public void Restart()
        {
            string hand = null;
            try
            {
                if (Password != null && !locked) hand = Elevated.WriteHandoff(Password);
                Process.Start(new ProcessStartInfo(Application.ExecutablePath,
                    "--restart " + Process.GetCurrentProcess().Id + (hand != null ? " " + Sys.Quote(hand) : "")) { UseShellExecute = false });
            }
            catch (Exception ex) { Log.Write("restart: " + ex.Message); return; }
            ExitApp();
        }

        public void SetupTailscale()
        {
            if (Sys.Offline) return;
            if (Sys.FindTailscale() != null) { OpenTailscale(); return; }
            RunElevated(Elevated.Tailscale, null, null, ok =>
            {
                if (!ok) return;
                OpenTailscale();
            });
        }

        void OpenTailscale()
        {
            var ts = Sys.FindTailscale();
            if (ts == null) return;
            try
            {
                var ipn = Path.Combine(Path.GetDirectoryName(ts), "tailscale-ipn.exe");
                if (File.Exists(ipn)) Process.Start(ipn);
                // "tailscale login" prints the sign-in URL; open it in the browser and let the command finish on its own.
                var p = new Process
                {
                    StartInfo = new ProcessStartInfo(ts, "login") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true },
                    EnableRaisingEvents = true
                };
                bool opened = false;
                DataReceivedEventHandler onLine = (s, e) =>
                {
                    if (opened || e.Data == null) return;
                    var m = System.Text.RegularExpressions.Regex.Match(e.Data, @"https://login\.tailscale\.com/\S+");
                    if (m.Success) { opened = true; try { Process.Start(m.Value); } catch { } }
                };
                p.OutputDataReceived += onLine;
                p.ErrorDataReceived += onLine;
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
            }
            catch { }
            MessageBox.Show(this, Loc.T("ts.howto"), Loc.T("ts.title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void RunElevated(string mode, string pw, string okMessage, Action<bool> after = null)
        {
            if (Sys.Offline) return;
            Enabled = false;
            Task.Factory.StartNew(() => Elevated.Launch(mode, pw)).ContinueWith(t => Theme.Ui(this, () =>
            {
                Enabled = true;
                if (t.Result == -2) MessageBox.Show(this, Loc.T("uac.declined"), "Bridge", MessageBoxButtons.OK, MessageBoxIcon.Information);
                else if (t.Result == 0 && okMessage != null) MessageBox.Show(this, okMessage, "Bridge", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Refresh2();
                if (after != null) after(t.Result == 0);
            }));
        }

        void Lock()
        {
            locked = true;
            Password = null;
            Hide();
            ShowFromTray();
            if (locked && !cfg.KeepInTray) ExitApp();
        }
    }

    static class Program
    {
        /// <summary>Another Bridge.exe asks this one to come forward ("show") or to close for an update ("--quit").</summary>
        public static void ListenForSignals(MainForm main, EventWaitHandle showEvent, EventWaitHandle quitEvent)
        {
            var listener = new Thread(() =>
            {
                var both = new WaitHandle[] { showEvent, quitEvent };
                while (true)
                {
                    int which = WaitHandle.WaitAny(both);
                    try { main.BeginInvoke(which == 0 ? (Action)main.ShowFromTray : main.QuitForUpdate); } catch { return; }
                    if (which == 1) return;
                }
            }) { IsBackground = true };
            listener.Start();
        }

        /// <summary>
        /// The "show" and "quit" signals belong to one installed copy: their names include the exe's folder. So
        /// "Bridge.exe --quit" (what the installer runs from the install folder before an update) reaches only the Bridge
        /// started from that same folder, never another copy on the PC (a test build, a sandbox install, a dev build).
        /// </summary>
        public static string SignalScope(string exeFolder)
        {
            var key = (exeFolder ?? "").TrimEnd('\\', '/').ToLowerInvariant();
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(key))).Replace("-", "").Substring(0, 16);
        }

        static string Scope { get { return SignalScope(Path.GetDirectoryName(Application.ExecutablePath)); } }
        public static string ShowEvent { get { return Sys.AppId + ".Show." + Scope; } }
        public static string QuitEvent { get { return Sys.AppId + ".Quit." + Scope; } }

        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        static string ShowEventName { get { return ShowEvent; } }
        static string QuitEventName { get { return QuitEvent; } }

        /// <summary>
        /// First start on this PC: start with Windows (quietly, in the tray: the Run value carries --tray) and keep running in
        /// the tray when closed (AppConfig's default). Only for a brand-new user; an existing choice is never changed.
        /// Both stay switchable in Settings.
        /// </summary>
        static void FirstRunDefaults()
        {
            if (Sys.Offline) return;
            Sys.AutoStart = true;
            Log.Write("first run: start with Windows on (in the tray)");
        }

        [STAThread]
        static int Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            ServicePointManager.Expect100Continue = false;
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            Theme.Init();
            // The Creaps Installer closes a running Bridge this way before an update (manifest "quitArgs").
            if (args.Contains("--quit"))
            {
                try { EventWaitHandle.OpenExisting(QuitEventName).Set(); } catch { }
                return 0;
            }
#if LOCAL_TESTS
            // before anything reads the settings folder: the test points CREAPS_DATA_DIR at a temp folder first
            if (args.Length > 0 && args[0].StartsWith("--selftest")) return SelfTest.Run(args);
#endif
            Loc.Init(AppConfig.PeekLanguage());
            if (AppConfig.MigratedFrom != null) Log.Write("settings copied from " + AppConfig.MigratedFrom);

            // The password hash needs .NET Framework 4.7.2 (built into Windows 10 1803 and newer).
            if (!Sys.FrameworkOk())
            {
                MessageBox.Show(Loc.T("start.framework"), "Bridge", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }

            if (args.Length > 0 && args[0].StartsWith("--elevated-")) return Elevated.Run(args);
            Updater.Init(AppDomain.CurrentDomain.BaseDirectory);
            bool trayStart = args.Contains("--tray");

            // Restarted by itself (language changed): wait for the old copy to close, take over its unlocked password.
            string handedPw = null;
            int ri = Array.IndexOf(args, "--restart");
            if (ri >= 0 && ri + 1 < args.Length)
            {
                int oldPid;
                if (int.TryParse(args[ri + 1], out oldPid))
                    try { using (var old = Process.GetProcessById(oldPid)) old.WaitForExit(10000); } catch { }
                if (ri + 2 < args.Length) handedPw = Elevated.ReadHandoff(args[ri + 2]);
                trayStart = false;
            }

            // Kopru and Bridge share the Sunshine service, its firewall rule and port 47970: only one may run on a PC.
            // Never close Kopru; just say so and wait until the user has closed it.
            while (Sys.KopruRunning())
            {
                if (MessageBox.Show(Loc.T("start.kopru"), "Bridge", MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning) != DialogResult.Retry)
                    return 0;
            }

            // Leftover from an in-place update.
            try { var old = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "Bridge.old.exe"); if (File.Exists(old)) File.Delete(old); } catch { }

            // Another copy running? Same file: bring it forward. A different (older) file: close it so only this version runs.
            // Only Bridge.exe is looked at; Kopru (Kopru.exe) is never closed.
            var me = Process.GetCurrentProcess();
            foreach (var p in Process.GetProcessesByName("Bridge"))
            {
                if (p.Id == me.Id) continue;
                string path = null;
                try { path = p.MainModule.FileName; } catch { }
                if (path == null) continue;
                bool samePath = string.Equals(path, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase);
                bool olderBuild = false;
                // Same path but started before this file was written = an older version that was replaced in place.
                try { olderBuild = samePath && p.StartTime < File.GetLastWriteTime(Application.ExecutablePath); } catch { }
                if (samePath && !olderBuild)
                {
                    try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
                    return 0;
                }
                try { p.Kill(); p.WaitForExit(3000); Log.Write("closed older copy: " + path); } catch { }
            }

            bool first;
            using (var mutex = new Mutex(true, Sys.AppId, out first))
            using (var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
            using (var quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName))
            {
                if (!first) return 0;
                Application.ThreadException += (s, e) => { Log.Write("ui: " + e.Exception); MessageBox.Show(e.Exception.Message, "Bridge", MessageBoxButtons.OK, MessageBoxIcon.Error); };

                var cfg = AppConfig.Load();
                string pw = null;
                bool locked = true;
                if (cfg != null && handedPw != null && cfg.CheckPassword(handedPw)) { pw = handedPw; locked = false; }
                else if (cfg == null)
                {
                    // No settings file at all (not even Kopru's) = a brand-new user. Looked at before the setup saves one.
                    bool brandNew = !AppConfig.FileExists;
                    using (var s = new SetupForm())
                    {
                        if (s.ShowDialog() != DialogResult.OK) return 0;
                        cfg = s.Result; pw = s.Password; locked = false; trayStart = false;
                    }
                    if (brandNew) FirstRunDefaults();
                }

                var main = new MainForm(cfg, pw, locked);
                var unused = main.Handle;
                ListenForSignals(main, showEvent, quitEvent);

                if (!locked) main.Show();
                else if (!trayStart) main.BeginInvoke((Action)main.FirstUnlock);
                else
                {
                    // Started with Windows: ask for the password right away, on top, so it isn't forgotten in the tray.
                    // Closing it without a password leaves Bridge in the tray (this PC stays reachable either way).
                    var t = new System.Windows.Forms.Timer { Interval = 4000 };
                    t.Tick += delegate { t.Stop(); t.Dispose(); main.ShowFromTray(); };
                    t.Start();
                }
                Application.Run();
                GC.KeepAlive(mutex);
            }
            return 0;
        }
    }
}

