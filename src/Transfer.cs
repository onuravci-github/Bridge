using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Bridge
{
    /// <summary>
    /// Files go through Tailscale's own file sending (Taildrop): encrypted, only between the user's own devices,
    /// and Tailscale puts them in the other PC's Downloads folder by itself.
    /// </summary>
    public static class Files
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out string path);

        /// <summary>The user's Downloads folder, where Tailscale puts received files.</summary>
        public static string Downloads()
        {
            try
            {
                string p;
                if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out p) == 0 && !string.IsNullOrEmpty(p)) return p;
            }
            catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }

        /// <summary>The other PC's Tailscale address, found by its address or its computer name. Null when it isn't on the user's Tailscale.</summary>
        public static string TailscaleAddress(Computer c)
        {
            var ts = Sys.FindTailscale();
            if (ts == null) return null;
            if (Sys.IsTailscale(c.Address)) return c.Address;
            try
            {
                var json = Sys.RunCapture(ts, "status --json", 6000);
                var root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(json);
                var peers = root.ContainsKey("Peer") ? root["Peer"] as Dictionary<string, object> : null;
                if (peers == null) return null;
                foreach (var p in peers.Values.OfType<Dictionary<string, object>>())
                {
                    var ips = (p.ContainsKey("TailscaleIPs") ? p["TailscaleIPs"] as System.Collections.ArrayList : null) ?? new System.Collections.ArrayList();
                    var v4 = ips.OfType<string>().FirstOrDefault(Sys.IsTailscale);
                    if (v4 == null) continue;
                    var host = p.ContainsKey("HostName") ? p["HostName"] as string : null;
                    var dns = p.ContainsKey("DNSName") ? p["DNSName"] as string : null;
                    var shortDns = string.IsNullOrEmpty(dns) ? null : dns.Split('.')[0];
                    if (string.Equals(host, c.Name, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(shortDns, c.Name, StringComparison.OrdinalIgnoreCase))
                        return v4;
                }
            }
            catch (Exception ex) { Log.Write("tailscale status: " + ex.Message); }
            return null;
        }

        /// <summary>
        /// Sends files and folders (a folder goes as one .zip). Each file is fed to Tailscale through a pipe, so the bytes
        /// written are the bytes sent: that drives the progress bar. Returns null on success, "" when cancelled, else a message.
        /// </summary>
        public static string Send(Computer c, string[] paths, Action<string, long, long> progress, CancellationToken cancel)
        {
            var ts = Sys.FindTailscale();
            if (ts == null) return Loc.T("files.nots");
            var ip = TailscaleAddress(c);
            if (ip == null) return Loc.F("files.notonts", c.Name);

            var temp = new List<string>();
            try
            {
                var send = new List<string>();
                foreach (var p in paths)
                {
                    if (cancel.IsCancellationRequested) return "";
                    if (Directory.Exists(p))
                    {
                        progress(Loc.F("files.zipping", new DirectoryInfo(p).Name), 0, 0);
                        var dir = Path.Combine(Path.GetTempPath(), "Bridge-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                        Directory.CreateDirectory(dir);
                        var zip = Path.Combine(dir, new DirectoryInfo(p).Name + ".zip");
                        ZipFile.CreateFromDirectory(p, zip, CompressionLevel.Fastest, true);
                        temp.Add(dir);
                        send.Add(zip);
                    }
                    else if (File.Exists(p)) send.Add(p);
                }
                if (send.Count == 0) return Loc.T("files.nothing");

                long total = send.Sum(x => new FileInfo(x).Length), done = 0;
                Log.Write("send " + send.Count + " file(s), " + total + " bytes to " + c.Name + " (" + ip + ")");
                foreach (var file in send)
                {
                    var name = Path.GetFileName(file);
                    var psi = new ProcessStartInfo(ts, "file cp --name " + Sys.Quote(name) + " - " + ip + ":")
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true,
                        StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8
                    };
                    using (var proc = Process.Start(psi))
                    {
                        var err = proc.StandardError.ReadToEndAsync();
                        proc.StandardOutput.ReadToEndAsync();
                        try
                        {
                            using (var src = File.OpenRead(file))
                            {
                                var dst = proc.StandardInput.BaseStream;
                                var buf = new byte[64 * 1024];
                                int n;
                                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                                {
                                    if (cancel.IsCancellationRequested) { try { proc.Kill(); } catch { } return ""; }
                                    dst.Write(buf, 0, n);
                                    done += n;
                                    progress(name, done, total);
                                }
                                dst.Flush();
                            }
                        }
                        catch (IOException) { /* Tailscale closed the pipe: the exit code and message below say why */ }
                        try { proc.StandardInput.Close(); } catch { }
                        while (!proc.WaitForExit(200))
                            if (cancel.IsCancellationRequested) { try { proc.Kill(); } catch { } return ""; }
                        if (proc.ExitCode != 0)
                        {
                            var e = (err.Wait(1000) ? err.Result : "").Trim();
                            Log.Write("file cp exit " + proc.ExitCode + ": " + e);
                            return Explain(c, e);
                        }
                    }
                }
                return null;
            }
            catch (Exception ex) { Log.Write("send: " + ex); return Loc.F("files.failed.detail", ex.Message); }
            finally
            {
                foreach (var d in temp) try { Directory.Delete(d, true); } catch { }
            }
        }

        static string Explain(Computer c, string e)
        {
            if (e.Contains("not enabled") || e.Contains("Send Files") || e.Contains("Taildrop"))
                return Loc.T("files.taildropoff");
            if (e.Contains("offline") || e.Contains("no route") || e.Contains("timeout"))
                return Loc.F("files.offline", c.Name);
            return Loc.F("files.failed.detail", e.Length > 300 ? e.Substring(0, 300) : e);
        }
    }

    /// <summary>Small box in the bottom-right corner while files go out: name, bar, speed, time left. Doesn't take focus from the stream.</summary>
    public class TransferForm : Form
    {
        readonly Label title, file, info;
        readonly Panel bar;
        float frac;
        readonly Stopwatch clock = Stopwatch.StartNew();
        long lastShown = -1000;
        public event Action Cancelled;

        protected override bool ShowWithoutActivation { get { return true; } }

        public TransferForm(string target)
        {
            Theme.Style(this, "Bridge", 340, 104);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Theme.Card;
            StartPosition = FormStartPosition.Manual;
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - Theme.P(16), wa.Bottom - Height - Theme.P(16));

            title = Theme.Lbl(Loc.F("files.sending", target), 9.5f, Theme.Text, FontStyle.Bold);
            title.Location = new Point(Theme.P(14), Theme.P(10));
            file = Theme.Lbl("", 9, Theme.Muted);
            file.AutoSize = false; file.AutoEllipsis = true;
            file.SetBounds(Theme.P(14), Theme.P(34), Theme.P(312), Theme.P(18));
            bar = new Panel { BackColor = Theme.Input };
            bar.SetBounds(Theme.P(14), Theme.P(58), Theme.P(312), Theme.P(6));
            bar.Paint += (o, e) =>
            {
                using (var b = new SolidBrush(Theme.Accent))
                    e.Graphics.FillRectangle(b, 0, 0, (int)(bar.Width * Math.Max(0, Math.Min(1, frac))), bar.Height);
            };
            info = Theme.Lbl("", 8.5f, Theme.Muted);
            info.Location = new Point(Theme.P(14), Theme.P(74));
            var close = new Label { Text = "✕", ForeColor = Theme.Muted, Font = Theme.F(10), AutoSize = true, Cursor = Cursors.Hand };
            close.Location = new Point(Theme.P(316), Theme.P(8));
            close.Click += delegate { if (Cancelled != null) Cancelled(); Close(); };
            Controls.AddRange(new Control[] { title, file, bar, info, close });
        }

        static string Fmt(long b)
        {
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0", Loc.Culture) + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0.0", Loc.Culture) + " MB";
            return Math.Max(1, b / 1024) + " KB";
        }

        /// <summary>Thread-safe; repaints at most 6 times a second.</summary>
        public void Report(string name, long done, long total)
        {
            var now = clock.ElapsedMilliseconds;
            if (total > 0 && done < total && now - lastShown < 160) return;
            lastShown = now;
            Theme.Ui(this, () =>
            {
                file.Text = name;
                if (total <= 0) { info.Text = ""; return; }
                frac = (float)done / total;
                bar.Invalidate();
                double secs = clock.Elapsed.TotalSeconds;
                double rate = secs > 0.5 ? done / secs : 0;
                var left = rate > 0 ? TimeSpan.FromSeconds((total - done) / rate) : TimeSpan.Zero;
                info.Text = Fmt(done) + " / " + Fmt(total) +
                    (rate > 0 ? "   ·   " + Loc.F("files.rate", Fmt((long)rate)) + "   ·   " +
                        (left.TotalMinutes >= 1 ? Loc.F("files.left.min", (int)left.TotalMinutes, left.Seconds) : Loc.F("files.left.sec", left.Seconds)) : "");
            });
        }


        /// <summary>null = done, "" = cancelled, else the error to show.</summary>
        public void Finish(string error)
        {
            Theme.Ui(this, () =>
            {
                if (error == "") { Close(); return; }
                if (error == null)
                {
                    frac = 1; bar.Invalidate();
                    title.Text = "✓ " + Loc.T("files.sent");
                    title.ForeColor = Theme.Green;
                    info.Text = Loc.F("files.sent.info", clock.Elapsed.TotalSeconds.ToString("0.0", Loc.Culture));
                    var t = new System.Windows.Forms.Timer { Interval = 4000 };
                    t.Tick += delegate { t.Stop(); t.Dispose(); Close(); };
                    t.Start();
                }
                else
                {
                    title.Text = Loc.T("files.failed");
                    title.ForeColor = Theme.Red;
                    file.Text = error.Replace("\n\n", "  ").Replace("\n", " ");
                    info.Text = "";
                }
            });
        }
    }
    /// <summary>
    /// Shared copy-paste text. Each Bridge (or Kopru) listens on its Tailscale address only (traffic there is already authenticated
    /// as one of the user's own devices). The PC you sit at pushes its clipboard when you go into the stream and pulls
    /// the other PC's clipboard when you leave it, so Ctrl+C on one side and Ctrl+V on the other just work.
    /// </summary>
    public class ClipSync : IDisposable
    {
        public const int Port = 47970;
        const int MaxBytes = 2 * 1024 * 1024;
        readonly Control ui;
        TcpListener listener;
        string boundIp;
        volatile bool stopped;
        readonly System.Threading.Timer rebind;

        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();

        /// <summary>The PC being streamed asks this one to pick files and send them back (requester Tailscale IP, its name).</summary>
        public Action<string, string> PickRequested;
        /// <summary>The other PC says files it sent have arrived here (its name, file names).</summary>
        public Action<string, string[]> FilesArrived;
        /// <summary>Text from the other PC was put on this clipboard (its length), on the UI thread.</summary>
        public Action<int> Pulled;

        public ClipSync(Control ui)
        {
            this.ui = ui;
            rebind = new System.Threading.Timer(_ => EnsureListening(), null, 2000, 30000);
        }

        void EnsureListening()
        {
            if (stopped || Sys.Offline) return;   // self-test: never open the shared port (Kopru may hold it)
            var ip = Sys.LocalIPv4().FirstOrDefault(Sys.IsTailscale);
            if (ip == boundIp && listener != null) return;
            try { if (listener != null) listener.Stop(); } catch { }
            listener = null; boundIp = null;
            if (ip == null) return;
            try
            {
                var l = new TcpListener(IPAddress.Parse(ip), Port);
                l.Start();
                listener = l; boundIp = ip;
                Log.Write("clipboard listening on " + ip + ":" + Port);
                var th = new Thread(() => AcceptLoop(l)) { IsBackground = true, Name = "clip" };
                th.Start();
            }
            catch (Exception ex) { Log.Write("clipboard listen: " + ex.Message); }
        }

        void AcceptLoop(TcpListener l)
        {
            while (!stopped)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); } catch { return; }
                Task.Factory.StartNew(() => Serve(c));
            }
        }

        void Serve(TcpClient c)
        {
            using (c)
            {
                try
                {
                    var remote = ((IPEndPoint)c.Client.RemoteEndPoint).Address.ToString();
                    if (!Sys.IsTailscale(remote)) return;
                    c.ReceiveTimeout = c.SendTimeout = 5000;
                    var s = c.GetStream();
                    var r = new BinaryReader(s, Encoding.UTF8);
                    var w = new BinaryWriter(s, Encoding.UTF8);
                    var cmd = r.ReadString();
                    if (cmd == "PUT")
                    {
                        var text = ReadText(r);
                        if (text != null) OnUi(() => SetClipboard(text));
                        w.Write("OK");
                    }
                    else if (cmd == "PICK")
                    {
                        var from = r.ReadString();
                        w.Write("OK"); w.Flush();
                        if (PickRequested != null) ui.BeginInvoke((Action)(() => PickRequested(remote, from)));
                    }
                    else if (cmd == "GOT")
                    {
                        var from = r.ReadString();
                        int n = Math.Min(r.ReadInt32(), 1000);
                        var names = new string[n];
                        for (int i = 0; i < n; i++) names[i] = r.ReadString();
                        w.Write("OK"); w.Flush();
                        if (FilesArrived != null) ui.BeginInvoke((Action)(() => FilesArrived(from, names)));
                    }
                    else if (cmd == "SCREENS")
                    {
                        var list = Screens.List();
                        w.Write(list.Count);
                        foreach (var m in list) { w.Write(m.Number); w.Write(m.Width); w.Write(m.Height); w.Write(m.Primary); }
                    }
                    else if (cmd == "SCREEN")
                    {
                        int n = r.ReadInt32();
                        w.Write(Screens.SwitchForStream(n) ? "OK" : "ERR");
                    }
                    else if (cmd == "SPEED")
                    {
                        // speed test: send as much as the line takes for 1.5 s, the same direction the picture travels
                        c.SendTimeout = 3000;
                        var buf = new byte[64 * 1024];
                        new Random().NextBytes(buf);
                        var sw = Stopwatch.StartNew();
                        try { while (sw.ElapsedMilliseconds < 1500) s.Write(buf, 0, buf.Length); } catch { }
                        return;
                    }
                    else if (cmd == "GET")
                    {
                        string text = null;
                        OnUi(() => text = GetClipboard());
                        WriteText(w, text ?? "");
                    }
                    w.Flush();
                }
                catch (Exception ex) { Log.Write("clipboard serve: " + ex.Message); }
            }
        }

        void OnUi(Action a)
        {
            try { if (ui.IsHandleCreated && !ui.IsDisposed) ui.Invoke(a); } catch (Exception ex) { Log.Write("clipboard ui: " + ex.Message); }
        }

        static string ReadText(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > MaxBytes) return null;
            return Encoding.UTF8.GetString(r.ReadBytes(n));
        }

        static void WriteText(BinaryWriter w, string text)
        {
            var b = Encoding.UTF8.GetBytes(text);
            if (b.Length > MaxBytes) b = new byte[0];
            w.Write(b.Length);
            w.Write(b);
        }

        // ---- clipboard on the UI thread; other apps can hold it for a moment, so retry
        static string GetClipboard()
        {
            for (int i = 0; i < 5; i++)
            {
                try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
                catch { Thread.Sleep(40); }
            }
            return null;
        }

        void SetClipboard(string text)
        {
            if (string.IsNullOrEmpty(text) || text == GetClipboard()) return;
            for (int i = 0; i < 5; i++)
            {
                try { Clipboard.SetText(text); lastSeq = GetClipboardSequenceNumber(); return; }
                catch { Thread.Sleep(40); }
            }
        }

        // ---- the side you sit at
        uint lastSeq;          // clipboard state last sent to / received from the other PC
        string lastPulled;

        /// <summary>Going into the stream: hand over what was copied here since the last sync.</summary>
        public void Push(string ip)
        {
            if (ip == null) return;
            var seq = GetClipboardSequenceNumber();
            if (seq == lastSeq) return;
            var text = GetClipboard();
            lastSeq = seq;
            if (string.IsNullOrEmpty(text)) return;
            Task.Factory.StartNew(() =>
            {
                try
                {
                    using (var c = Connect(ip))
                    {
                        if (c == null) return;
                        var s = c.GetStream();
                        var w = new BinaryWriter(s, Encoding.UTF8);
                        w.Write("PUT"); WriteText(w, text); w.Flush();
                        new BinaryReader(s, Encoding.UTF8).ReadString();
                    }
                }
                catch (Exception ex) { Log.Write("clipboard push: " + ex.Message); }
            });
        }

        /// <summary>Leaving the stream: bring over what was copied on the other PC.</summary>
        public void Pull(string ip)
        {
            if (ip == null) return;
            Task.Factory.StartNew(() =>
            {
                try
                {
                    using (var c = Connect(ip))
                    {
                        if (c == null) return null;
                        var s = c.GetStream();
                        var w = new BinaryWriter(s, Encoding.UTF8);
                        w.Write("GET"); w.Flush();
                        return ReadText(new BinaryReader(s, Encoding.UTF8));
                    }
                }
                catch (Exception ex) { Log.Write("clipboard pull: " + ex.Message); return null; }
            }).ContinueWith(t =>
            {
                var text = t.Result;
                if (string.IsNullOrEmpty(text) || text == lastPulled) return;
                lastPulled = text;
                OnUi(() => { SetClipboard(text); if (Pulled != null) Pulled(text.Length); });
            });
        }

        /// <summary>
        /// Measures how fast the other PC can send to this one (kbps), 0 if it can't be measured (no Tailscale, or an older Kopru there).
        /// The first 300 ms are skipped: TCP is still speeding up then.
        /// </summary>
        public static int MeasureKbps(string ip)
        {
            if (ip == null) return 0;
            try
            {
                using (var c = Connect(ip))
                {
                    if (c == null) return 0;
                    c.ReceiveTimeout = 2500;
                    var s = c.GetStream();
                    var w = new BinaryWriter(s, Encoding.UTF8);
                    w.Write("SPEED"); w.Flush();
                    var buf = new byte[64 * 1024];
                    var sw = Stopwatch.StartNew();
                    long bytes = 0; double t0 = -1; long b0 = 0;
                    while (sw.ElapsedMilliseconds < 2500)
                    {
                        int n;
                        try { n = s.Read(buf, 0, buf.Length); } catch { break; }
                        if (n <= 0) break;
                        bytes += n;
                        if (t0 < 0 && sw.ElapsedMilliseconds >= 300) { t0 = sw.Elapsed.TotalSeconds; b0 = bytes; }
                    }
                    double secs = sw.Elapsed.TotalSeconds - (t0 < 0 ? 0 : t0);
                    long got = bytes - (t0 < 0 ? 0 : b0);
                    if (secs < 0.4 || got < 64 * 1024) return 0;
                    return (int)(got * 8 / secs / 1000);
                }
            }
            catch (Exception ex) { Log.Write("speed test: " + ex.Message); return 0; }
        }

        /// <summary>Asks the other PC to open its file picker (seen in the stream). False if it has no Bridge / Kopru 3.2+ running.</summary>
        public static bool RequestPick(string ip)
        {
            try
            {
                using (var c = Connect(ip))
                {
                    if (c == null) return false;
                    var s = c.GetStream();
                    var w = new BinaryWriter(s, Encoding.UTF8);
                    w.Write("PICK"); w.Write(Environment.MachineName); w.Flush();
                    return new BinaryReader(s, Encoding.UTF8).ReadString() == "OK";
                }
            }
            catch (Exception ex) { Log.Write("pick request: " + ex.Message); return false; }
        }

        /// <summary>The other PC's monitors (number, width, height, main), or null if its Bridge / Kopru is too old or not reachable.</summary>
        public static List<int[]> GetScreens(string ip)
        {
            try
            {
                using (var c = Connect(ip))
                {
                    if (c == null) return null;
                    var s = c.GetStream();
                    var w = new BinaryWriter(s, Encoding.UTF8);
                    w.Write("SCREENS"); w.Flush();
                    var r = new BinaryReader(s, Encoding.UTF8);
                    int n = Math.Min(r.ReadInt32(), 16);
                    var list = new List<int[]>();
                    for (int i = 0; i < n; i++) list.Add(new[] { r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadBoolean() ? 1 : 0 });
                    return list;
                }
            }
            catch (Exception ex) { Log.Write("screens: " + ex.Message); return null; }
        }

        public static bool SetScreen(string ip, int number)
        {
            try
            {
                using (var c = Connect(ip))
                {
                    if (c == null) return false;
                    var s = c.GetStream();
                    var w = new BinaryWriter(s, Encoding.UTF8);
                    w.Write("SCREEN"); w.Write(number); w.Flush();
                    return new BinaryReader(s, Encoding.UTF8).ReadString() == "OK";
                }
            }
            catch (Exception ex) { Log.Write("set screen: " + ex.Message); return false; }
        }

        /// <summary>Tells the PC that asked for files that they have been sent.</summary>
        public static void TellArrived(string ip, string[] names)
        {
            try
            {
                using (var c = Connect(ip))
                {
                    if (c == null) return;
                    var s = c.GetStream();
                    var w = new BinaryWriter(s, Encoding.UTF8);
                    w.Write("GOT"); w.Write(Environment.MachineName); w.Write(names.Length);
                    foreach (var n in names) w.Write(n);
                    w.Flush();
                    new BinaryReader(s, Encoding.UTF8).ReadString();
                }
            }
            catch (Exception ex) { Log.Write("tell arrived: " + ex.Message); }
        }

        static TcpClient Connect(string ip)
        {
            var c = new TcpClient();
            var ar = c.BeginConnect(ip, Port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(2000) || !c.Connected) { c.Close(); return null; }
            c.EndConnect(ar);
            c.ReceiveTimeout = c.SendTimeout = 5000;
            return c;
        }

        public void Dispose()
        {
            stopped = true;
            rebind.Dispose();
            try { if (listener != null) listener.Stop(); } catch { }
        }
    }
}
