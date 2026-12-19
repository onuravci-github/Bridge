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

        public static int P(int v) { return (int)Math.Round(v * Scale); }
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
            var c = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                BackColor = Input, ForeColor = Text, Font = F(10.5f),
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = P(26)
            };
            c.DrawItem += (s, e) =>
            {
                if (e.Index < 0) return;
                bool sel = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
                using (var b = new SolidBrush(sel ? Accent : Input)) e.Graphics.FillRectangle(b, e.Bounds);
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
    public class SettingsForm : Form
    {
        readonly ComboBox quality, display, audio, keys, language;
        readonly CheckBox gameMouse, autoStart, keepInTray, clipShare, notify, autoUpdate;
        static readonly string[] Languages = { "en", "tr" };
        /// <summary>The language was changed and the user wants Bridge restarted now.</summary>
        public bool RestartWanted;

        public SettingsForm(AppConfig cfg, MainForm main)
        {
            Theme.Style(this, Loc.T("main.settings"), 480, 600);
            Theme.Dialog(this);
            AutoScroll = true;
            var s = new Stack(this, 28, 22, 404);
            s.Add(Theme.Lbl(Loc.T("main.settings"), 16, Theme.Text, FontStyle.Bold), 14);

            s.Add(Theme.Lbl("Language / Dil", 9.5f, Theme.Muted), 4);
            language = s.Add(Theme.Combo(), 14);
            language.Items.Add("English");
            language.Items.Add("T\u00fcrk\u00e7e");   // "Turkish" in Turkish
            language.SelectedIndex = Math.Max(0, Array.IndexOf(Languages, Loc.Lang));

            s.Add(Theme.Lbl(Loc.T("set.picture"), 9.5f, Theme.Muted), 4);
            quality = s.Add(Theme.Combo(), 4);
            foreach (var q in Theme.QualityItems()) quality.Items.Add(q);
            int qi = Array.IndexOf(Sys.Profiles, cfg.Quality);
            quality.SelectedIndex = qi < 0 ? 0 : qi;
            s.Add(Theme.Wrap(Loc.F("set.picture.hint", Hotkeys.Format(Hotkeys.Get(cfg, "panel"))), 8.5f, Theme.Muted, Theme.P(404)), 14);

            s.Add(Theme.Lbl(Loc.T("set.mode"), 9.5f, Theme.Muted), 4);
            display = s.Add(Theme.Combo(), 4);
            display.Items.Add(Loc.T("set.mode.full"));
            display.Items.Add(Loc.T("set.mode.window"));
            display.SelectedIndex = cfg.DisplayMode == "windowed" ? 1 : 0;
            s.Add(Theme.Wrap(Loc.F("set.mode.hint", Hotkeys.Format(Hotkeys.Get(cfg, "fullscreen"))), 8.5f, Theme.Muted, Theme.P(404)), 14);

            s.Add(Theme.Lbl(Loc.T("set.keys"), 9.5f, Theme.Muted), 4);
            keys = s.Add(Theme.Combo(), 4);
            foreach (var n in AppConfig.SystemKeyNames) keys.Items.Add(n);
            keys.SelectedIndex = Math.Max(0, Array.IndexOf(AppConfig.SystemKeyModes, cfg.SystemKeys));
            s.Add(Theme.Wrap(Loc.F("set.keys.hint", Hotkeys.Format(Hotkeys.Get(cfg, "mouse"))), 8.5f, Theme.Muted, Theme.P(404)), 14);

            s.Add(Theme.Lbl(Loc.T("set.audio"), 9.5f, Theme.Muted), 4);
            audio = s.Add(Theme.Combo(), 14);
            audio.Items.Add(Loc.T("set.audio.here"));
            audio.Items.Add(Loc.T("set.audio.both"));
            audio.SelectedIndex = cfg.AudioOnHost ? 1 : 0;

            gameMouse = s.Add(new CheckBox { Text = Loc.T("set.gamemouse"), Checked = cfg.GameMouse, ForeColor = Theme.Text, Height = Theme.P(28) }, 2);
            autoStart = s.Add(new CheckBox { Text = Loc.T("set.autostart"), Checked = Sys.AutoStart, ForeColor = Theme.Text, Height = Theme.P(28) }, 2);
            keepInTray = s.Add(new CheckBox { Text = Loc.T("set.tray"), Checked = cfg.KeepInTray, ForeColor = Theme.Text, Height = Theme.P(28) }, 2);
            clipShare = s.Add(new CheckBox { Text = Loc.T("set.clip"), Checked = cfg.ClipShare, ForeColor = Theme.Text, Height = Theme.P(28) }, 2);
            bool installed = Updater.App != null;   // a dev build has no update check at all
            notify = s.Add(new CheckBox { Text = Loc.T("set.notify"), Checked = !cfg.MuteNotifications, ForeColor = Theme.Text, Height = Theme.P(28) }, installed ? 2 : 16);
            if (installed) autoUpdate = s.Add(new CheckBox { Text = Loc.T("upd.auto"), Checked = !cfg.UpdateCheckOff, ForeColor = Theme.Text, Height = Theme.P(28) }, 16);

            var save = s.Add(Theme.Btn(Loc.T("btn.save")), 22);
            save.Click += delegate
            {
                cfg.Quality = Sys.Profiles[Math.Max(0, quality.SelectedIndex)];
                cfg.DisplayMode = display.SelectedIndex == 1 ? "windowed" : "fullscreen";
                cfg.AudioOnHost = audio.SelectedIndex == 1;
                cfg.SystemKeys = AppConfig.SystemKeyModes[Math.Max(0, keys.SelectedIndex)];
                cfg.GameMouse = gameMouse.Checked;
                cfg.KeepInTray = keepInTray.Checked;
                cfg.ClipShare = clipShare.Checked;
                cfg.MuteNotifications = !notify.Checked;
                if (autoUpdate != null) cfg.UpdateCheckOff = !autoUpdate.Checked;
                if (autoStart.Checked != Sys.AutoStart) Sys.AutoStart = autoStart.Checked;
                var lang = Languages[Math.Max(0, language.SelectedIndex)];
                bool langChanged = lang != Loc.Lang;
                if (langChanged) cfg.Language = lang;
                cfg.Save();
                if (langChanged)
                {
                    // asked in the language just picked
                    var t = Loc.Load(lang);
                    string ask;
                    if (!t.TryGetValue("lang.restart", out ask)) ask = Loc.T("lang.restart");
                    RestartWanted = MessageBox.Show(this, ask, "Bridge", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
                }
                Close();
            };

            s.Add(new Panel { Height = 1, BackColor = Theme.Input }, 16);

            var hk = s.Add(Theme.Btn(Loc.T("set.hotkeys"), false), 10);
            hk.Click += delegate { using (var f = new HotkeyForm(cfg)) if (f.ShowDialog(this) == DialogResult.OK) main.HotkeysChanged(); };

            var snd = s.Add(Theme.Btn(Loc.T("set.speaker"), false), 10);
            snd.Click += delegate { Close(); main.ChooseSpeaker(); };

            var pwBtn = s.Add(Theme.Btn(Loc.T("pwc.title"), false), 10);
            pwBtn.Click += delegate { using (var f = new PasswordForm(cfg)) if (f.ShowDialog(this) == DialogResult.OK) main.Password = f.NewPassword; };

            var ts = Sys.FindTailscale();
            var tsBtn = s.Add(Theme.Btn(ts == null ? Loc.T("set.ts.install") : Loc.T("set.ts.open"), false), 10);
            tsBtn.Click += delegate { main.SetupTailscale(); Close(); };

            var repair = s.Add(Theme.Btn(Loc.T("host.repair"), false), 14);
            repair.Click += delegate { Close(); main.Repair(); };

            if (installed)
            {
                var upd = s.Add(Theme.Btn(Loc.T("upd.check"), false), 6);
                var updText = s.Add(Theme.Wrap("", 9f, Theme.Muted, Theme.P(404)), 8);
                upd.Click += delegate
                {
                    upd.Enabled = false;
                    updText.Text = Loc.T("upd.checking");
                    main.CheckForUpdatesNow(msg => Theme.Ui(this, () => { upd.Enabled = true; updText.Text = msg; }));
                };
            }

            var ver = s.Add(Theme.Lbl(Loc.F("app.version", Sys.Version), 8.5f, Theme.Muted), 0);
            int wanted = ver.Bottom + Theme.P(20);
            ClientSize = new Size(ClientSize.Width, Math.Min(wanted, Screen.PrimaryScreen.WorkingArea.Height - Theme.P(60)));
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
