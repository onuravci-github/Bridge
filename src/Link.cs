#if MAC
#pragma warning disable SYSLIB0014 // HttpWebRequest: kept so both versions ask Sunshine in exactly the same way
#endif
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Bridge
{
    /// <summary>
    /// The part of Sys both versions share: finding and pairing computers, starting Moonlight, speeds and profiles.
    /// What only one system can do is in Core.cs (Windows) or Mac\MacSys.cs. How computers talk: docs\PROTOCOL.md.
    /// </summary>
    public static partial class Sys
    {
        /// <summary>"0.0.6": read from AssemblyInfo.cs (AssemblyInformationalVersion), so there is one place to bump.</summary>
        public static readonly string Version = ReadVersion();

        static string ReadVersion()
        {
            try
            {
                var a = (System.Reflection.AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                    typeof(Sys).Assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
                if (a != null && !string.IsNullOrEmpty(a.InformationalVersion)) return a.InformationalVersion;
            }
            catch { }
            return "0.0.0";
        }
        public const string AppId = "Creaps.Bridge";   // single-instance mutex, Run value name, installer AppId
        // Wire identifiers shared with Kopru 3.5 (the app Bridge replaces). They stay Turkish-derived on purpose and must
        // NOT be renamed: compatibility with Kopru comes first. Same for ClipRule ("Kopru Pano") and ClipSync.Port (47970).
        public const string SunUser = "kopru";
        // Sunshine's own ports: 47989 answers Moonlight, 47990 is its settings page
#if MAC && LOCAL_TESTS
        public static int StreamPort = 47989, WebPort = 47990;   // the self-test's pretend Sunshine stays away from a real one
#else
        public const int StreamPort = 47989, WebPort = 47990;
#endif

        /// <summary>
        /// Self-test / screenshot mode: no service, firewall, registry, network or elevation calls; sample data instead.
        /// Only the local test build turns it on.
        /// </summary>
        public static bool Offline;

        /// <summary>This PC's name as shown on screen (a neutral sample name in Offline mode).</summary>
        public static string MachineName 
        {
            get
            {
#if MAC
                return Offline ? "MACBOOK" : MacSys.ComputerName;
#else
                return Offline ? "DESKTOP-PC" : Environment.MachineName;
#endif
            }
        }

        public static bool IsLocalAddress(string host)
        {
            IPAddress a;
            if (!IPAddress.TryParse(host, out a)) return !host.Contains("."); // bare PC name = same network
            if (a.AddressFamily != AddressFamily.InterNetwork) return false;
            var b = a.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
        }

        // ---------- network ----------
        public static List<string> LocalIPv4()
        {
            var list = new List<string>();
            if (Offline) return new List<string> { "192.168.1.10", "100.64.10.20" };
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (!IsUp(ni) || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        var s = ua.Address.ToString();
                        if (s.StartsWith("169.254.") || s.StartsWith("127.")) continue;
                        if (!list.Contains(s)) list.Add(s);
                    }
                }
            }
            catch { }
            list.Sort((a, b) => IsTailscale(a).CompareTo(IsTailscale(b)));
            return list;
        }

        static bool IsUp(NetworkInterface ni)
        {
#if MAC
            if (ni.OperationalStatus == OperationalStatus.Unknown) return true;   // tunnels (Tailscale) may not report a state there
#endif
            return ni.OperationalStatus == OperationalStatus.Up;
        }

        public static bool IsTailscale(string ip)
        {
            IPAddress a;
            if (!IPAddress.TryParse(ip, out a) || a.AddressFamily != AddressFamily.InterNetwork) return false;
            var b = a.GetAddressBytes();
#if MAC && LOCAL_TESTS
            if (TestTool != null && b[0] == 127) return true;
#endif
            return b[0] == 100 && b[1] >= 64 && b[1] <= 127;
        }

        public static bool TcpOpen(string host, int port, int ms)
        {
            if (Offline) return host.StartsWith("192.");
            try
            {
                using (var c = new TcpClient())
                {
                    var ar = c.BeginConnect(host, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(ms)) return false;
                    c.EndConnect(ar);
                    return true;
                }
            }
            catch { return false; }
        }

        static string UrlHost(string host)
        {
            return host.Contains(":") && !host.StartsWith("[") ? "[" + host + "]" : host;
        }

        public static string ServerName(string host)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("http://" + UrlHost(host) + ":" + StreamPort + "/serverinfo");
                req.Timeout = 1500; req.ReadWriteTimeout = 1500;
                using (var resp = req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream()))
                {
                    var m = Regex.Match(sr.ReadToEnd(), "<hostname>(.*?)</hostname>", RegexOptions.Singleline);
                    if (m.Success && m.Groups[1].Value.Trim().Length > 0) return WebUtility.HtmlDecode(m.Groups[1].Value.Trim());
                }
            }
            catch { }
            return null;
        }

        public static ApiResult Api(string method, string host, string path, string pw, string json, int ms)
        {
            var r = new ApiResult();
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("https://" + UrlHost(host) + ":" + WebPort + path);
                req.Method = method;
                req.Timeout = ms; req.ReadWriteTimeout = ms;
#if MAC
                req.ServicePoint.Expect100Continue = false;   // on Windows set once for the whole app (Main)
#endif
                req.ServerCertificateValidationCallback = delegate { return true; }; // Sunshine uses its own self-signed cert
                req.Headers["Authorization"] = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(SunUser + ":" + pw));
                req.Accept = "application/json";
                if (json != null)
                {
                    var bytes = Encoding.UTF8.GetBytes(json);
                    req.ContentType = "application/json";
                    req.ContentLength = bytes.Length;
                    using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                }
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream()))
                {
                    r.Status = (int)resp.StatusCode; r.Body = sr.ReadToEnd();
                }
            }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                if (resp != null)
                {
                    r.Status = (int)resp.StatusCode;
                    try { using (var sr = new StreamReader(resp.GetResponseStream())) r.Body = sr.ReadToEnd(); } catch { r.Body = ""; }
                }
                else { r.Status = 0; r.Body = ex.Message; }
            }
            catch (Exception ex) { r.Status = 0; r.Body = ex.Message; }
            if (r.Body == null) r.Body = "";
            return r;
        }

        class Pending { public string Id; public string Address; }

        static List<Pending> ParsePairings(string body)
        {
            var list = new List<Pending>();
            try
            {
                var d = Json.Parse(body) as Dictionary<string, object>;
                if (d == null || !d.ContainsKey("pairings")) return list;
                var arr = d["pairings"] as object[];
                if (arr == null) return list;
                foreach (var o in arr)
                {
                    var p = o as Dictionary<string, object>;
                    if (p == null || !p.ContainsKey("id")) continue;
                    list.Add(new Pending { Id = Convert.ToString(p["id"]), Address = p.ContainsKey("address") ? Convert.ToString(p["address"]) : "" });
                }
            }
            catch { }
            return list;
        }

        static bool StatusTrue(string body)
        {
            return Regex.IsMatch(body ?? "", "\"status\"\\s*:\\s*\"?true", RegexOptions.IgnoreCase);
        }

        static string RandomPin()
        {
            var b = new byte[4];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return (BitConverter.ToUInt32(b, 0) % 10000).ToString("D4");
        }

        /// <summary>Pairs this PC's Moonlight with Sunshine on host. Returns null on success, otherwise an error message.</summary>
        public static string Pair(string host, string pw, Action<string> status)
        {
            if (Offline) return Loc.T("pair.unreachable");
            var ml = FindMoonlight();
            if (ml == null) return Loc.T("err.nomoonlight");

            status(Loc.T("pair.reaching"));
            if (!TcpOpen(host, WebPort, 3000))
                return Loc.T("pair.unreachable");

            var r = Api("GET", host, "/api/pin", pw, null, 8000);
            Log.Write("pair GET /api/pin -> " + r.Status);
            if (r.Status == 401) return Loc.T("pw.wrong");
            if (r.Status == 403) return Loc.T("pair.forbidden");
            if (r.Status == 0) return Loc.F("pair.connerror", r.Body);
            bool newApi = r.Status == 200 && r.Body.Contains("pairings");
            var before = new HashSet<string>(ParsePairings(r.Body).Select(p => p.Id));
            var mine = LocalIPv4();

            string pin = RandomPin();
            string myName = MachineName;

            status(Loc.T("pair.pairing"));
            var proc = Process.Start(new ProcessStartInfo(ml, "pair " + Quote(host) + " --pin " + pin) { UseShellExecute = false });
            bool ok = false;
            string fail = null;
            try
            {
                var sw = Stopwatch.StartNew();
                while (sw.Elapsed.TotalSeconds < 45)
                {
                    if (proc.HasExited)
                    {
                        // exit 0 before we sent the PIN means it was already paired
                        if (proc.ExitCode == 0) ok = true;
                        else fail = Loc.F("pair.mlfail", proc.ExitCode);
                        break;
                    }
                    Thread.Sleep(800);
                    if (newApi)
                    {
                        var pend = ParsePairings(Api("GET", host, "/api/pin", pw, null, 5000).Body).Where(p => !before.Contains(p.Id)).ToList();
                        var pick = pend.FirstOrDefault(p => mine.Any(ip => p.Address.Contains(ip))) ?? pend.FirstOrDefault();
                        if (pick == null) continue;
                        var body = Json.Write(new Dictionary<string, object> { { "pairing_id", pick.Id }, { "pin", pin }, { "name", myName } });
                        var res = Api("POST", host, "/api/pin", pw, body, 40000);
                        Log.Write("pair POST (new) -> " + res.Status + " " + res.Body);
                        if (StatusTrue(res.Body)) ok = true; else fail = Loc.T("pair.rejected");
                        break;
                    }
                    else
                    {
                        var body = Json.Write(new Dictionary<string, object> { { "pin", pin }, { "name", myName } });
                        var res = Api("POST", host, "/api/pin", pw, body, 40000);
                        Log.Write("pair POST (old) -> " + res.Status + " " + res.Body);
                        if (StatusTrue(res.Body)) { ok = true; break; }
                    }
                }
                if (ok) proc.WaitForExit(20000);
            }
            finally
            {
                try { if (!proc.HasExited) proc.Kill(); } catch { }
            }
            if (ok) return null;
            return fail ?? Loc.T("pair.timeout");
        }

        // ---------- streaming ----------
        public static string Stream(string host, AppConfig cfg, string displayMode, int capKbps, out Process proc, out int usedKbps)
        {
            proc = null; usedKbps = 0;
            bool windowed = LaunchMode(displayMode, cfg) == "windowed";  // stream stays at full resolution; Bridge shrinks the window
            if (Offline) return Loc.T("err.nomoonlight");
            var ml = FindMoonlight();
            if (ml == null) return Loc.T("err.nomoonlight");
            int w, h, hz, kbps;
            bool remote = !IsLocalAddress(host);
            PickProfile(cfg.Quality, remote, out w, out h, out hz, out kbps);
            // A stream that froze can leave Moonlight running; only one stream at a time.
            foreach (var old in Process.GetProcessesByName("Moonlight"))
            {
#if MAC && LOCAL_TESTS
                if (TestTool != null) break;   // never the user's own Moonlight
#endif
                try { old.Kill(); old.WaitForExit(3000); Log.Write("closed previous Moonlight " + old.Id); } catch { }
            }
            var a = StreamArgs(host, windowed, w, h, hz, cfg);
            if (capKbps > 0)
            {
                int full = kbps > 0 ? kbps : MoonlightDefaultKbps(w, h, hz);
                if (capKbps < full) kbps = capKbps;
            }
            usedKbps = kbps > 0 ? kbps : MoonlightDefaultKbps(w, h, hz);
            if (kbps > 0) { a.Add("--bitrate"); a.Add(kbps.ToString()); }
            var psi = new ProcessStartInfo(ml, string.Join(" ", a)) { UseShellExecute = false };
            var fake = new List<string>();
#if !MAC
            // Controllers this PC's own Sunshine made for someone streaming in are not real: don't send them along.
            fake = VirtualPadIds();
            if (fake.Count > 0) psi.EnvironmentVariables["SDL_GAMECONTROLLER_IGNORE_DEVICES"] = string.Join(",", fake);
#endif
            Log.Write("stream " + host + " " + cfg.Quality + " " + w + "x" + h + "@" + hz + " " + (windowed ? "windowed" : "fullscreen") + " " + (kbps > 0 ? kbps + "kbps" : "auto") + (remote ? " remote" : " local") + (cfg.AudioOnHost ? " audio-both" : " audio-here") +
                (fake.Count > 0 ? " ignore-pads " + string.Join(",", fake) : ""));
            proc = Process.Start(psi);
            return null;
        }

        /// <summary>The mode a stream starts in: the one asked for (card menu), else the last one used.</summary>
        public static string LaunchMode(string requested, AppConfig cfg)
        {
            var m = requested ?? cfg.DisplayMode;
            return m == "windowed" ? "windowed" : "fullscreen";
        }

        /// <summary>Moonlight's command line for a stream (without the bitrate).</summary>
        public static List<string> StreamArgs(string host, bool windowed, int w, int h, int hz, AppConfig cfg)
        {
            var keys = AppConfig.MoonlightKeys(cfg.SystemKeys);
            return new List<string>
            {
                "stream", Quote(host), Quote("Desktop"),
                "--resolution", w + "x" + h, "--fps", hz.ToString(),
                // "borderless" looks the same as fullscreen but lets Bridge's panel and Alt+Tab sit on top of it;
                // for Moonlight it still counts as fullscreen (SDL_WINDOW_FULLSCREEN_DESKTOP)
                "--display-mode", windowed ? "windowed" : "borderless",
                // Alt+Tab / Windows key: Moonlight decides, from the window mode (never toggled by Bridge);
                // for the split choices it takes both and Bridge's hook keeps one of them here
                "--capture-system-keys", keys,
                cfg.GameMouse ? "--no-absolute-mouse" : "--absolute-mouse",
                cfg.AudioOnHost ? "--audio-on-host" : "--no-audio-on-host",
                "--keep-awake",
                // end the session on the other PC when the stream closes, so its virtual controllers go away with it
                // (otherwise they stay and show up as an extra controller when that PC connects somewhere itself)
                "--quit-after"
            };
        }

        /// <summary>
        /// How the last stream ended, from Moonlight's newest log: "drop" when the connection broke
        /// ("Connection terminated: -1" = nothing arrived for a while, usually more data than the line can carry), else "ok".
        /// </summary>
        public static string LastStreamEnd(DateTime since)
        {
            try
            {
                var f = new DirectoryInfo(MoonlightLogDir).GetFiles("Moonlight-*.log")
                    .Where(x => x.LastWriteTime >= since.AddSeconds(-5)).OrderByDescending(x => x.LastWriteTime).FirstOrDefault();
                if (f == null) return "ok";
                using (var fs = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    fs.Seek(Math.Max(0, fs.Length - 64 * 1024), SeekOrigin.Begin);
                    var text = new StreamReader(fs, Encoding.UTF8).ReadToEnd();
                    var m = Regex.Match(text, @"Connection terminated: (-?\d+)");
                    return m.Success && m.Groups[1].Value != "0" ? "drop" : "ok";
                }
            }
            catch { return "ok"; }
        }

        /// <summary>
        /// True when the line of a running stream broke. Moonlight then stays open with a message until someone presses OK, so
        /// Bridge has to close it before it can reopen the picture. The first seconds don't count: the newest log may still be the
        /// one of the stream before.
        /// </summary>
        public static bool BrokenOff(DateTime started)
        {
            return (DateTime.Now - started).TotalSeconds > 6 && LastStreamEnd(started) == "drop";
        }

#if LOCAL_TESTS && !MAC
        public static string TestLogDir;
#endif

        /// <summary>Moonlight writes its logs to the temp folder, on a Mac always to /tmp (its own path.cpp).</summary>
        public static string MoonlightLogDir
        {
            get
            {
#if MAC && LOCAL_TESTS
                if (TestTool != null) return Environment.GetEnvironmentVariable("BRIDGE_TEST_TOOL");
#endif
#if MAC
                if (OperatingSystem.IsMacOS()) return "/tmp";
#endif
#if LOCAL_TESTS && !MAC
                if (TestLogDir != null) return TestLogDir;
#endif
                return Path.GetTempPath();
            }
        }

        // ---------- speed policy (fixed per stream: Moonlight can't change it while the picture runs)
        /// <summary>The speed the chosen quality wants, without any limit.</summary>
        public static int WantedKbps(string quality, bool remote)
        {
            int w, h, hz, kbps;
            PickProfile(quality, remote, out w, out h, out hz, out kbps);
            return kbps > 0 ? kbps : MoonlightDefaultKbps(w, h, hz);
        }

        /// <summary>
        /// The limit after a stream broke off: none for a single drop (a short network cut says nothing about the speed);
        /// three quarters of the speed when it is the second within 10 minutes.
        /// </summary>
        public static int CapAfterDrop(int usedKbps, DateTime? previousDrop, DateTime now)
        {
            if (previousDrop == null || (now - previousDrop.Value).TotalMinutes > 10) return 0;
            return Math.Max(5000, (int)(usedKbps * 0.75));
        }

        /// <summary>True when the measured line carries clearly more than the running stream uses.</summary>
        public static bool SpeedIsBack(int usedKbps, int wantedKbps, int measuredKbps)
        {
            return Math.Min(wantedKbps, measuredKbps * 0.7) >= usedKbps * 1.25;
        }

        // auto = native res 60 FPS; hq = native 60 FPS high bitrate; quality = native res at full Hz (kept id from older versions);
        // fps30 = native res 30 FPS; smooth = 1080p 60 FPS low bitrate
        public static readonly string[] Profiles = { "auto", "hq", "quality", "fps30", "smooth" };

        /// <summary>
        /// Turns the simple choices into resolution / fps / bitrate. kbps 0 = Moonlight picks for the resolution.
        /// Over the internet the other home's upload is the limit, so remote streams use a fixed, lower bitrate.
        /// </summary>
        public static void PickProfile(string profile, bool remote, out int w, out int h, out int hz, out int kbps)
        {
            NativeMode(out w, out h, out hz);
            kbps = 0;
            switch (profile)
            {
                case "smooth":
                    if (h > 1080) { w = (w * 1080 / h) & ~1; h = 1080; }
                    hz = Math.Min(hz, 60);
                    kbps = 10000;
                    break;
                case "quality":
                    if (remote) { hz = Math.Min(hz, 120); kbps = 40000; }
                    break;
                case "hq":
                    hz = Math.Min(hz, 60);
                    kbps = remote ? 40000 : MoonlightDefaultKbps(w, h, hz) * 2;
                    break;
                case "fps30":
                    // same bitrate as 60 FPS spread over half the frames: each frame gets twice the data, so it looks sharper
                    hz = Math.Min(hz, 30);
                    kbps = remote ? 20000 : MoonlightDefaultKbps(w, h, 60);
                    break;
                default:
                    hz = Math.Min(hz, 60);
                    if (remote) kbps = 20000;
                    break;
            }
        }

        /// <summary>Moonlight's own default bitrate formula (streamingpreferences.cpp).</summary>
        public static int MoonlightDefaultKbps(int w, int h, int fps)
        {
            var table = new[] { new[] { 640 * 360, 1 }, new[] { 854 * 480, 2 }, new[] { 1280 * 720, 5 }, new[] { 1920 * 1080, 10 }, new[] { 2560 * 1440, 20 }, new[] { 3840 * 2160, 40 } };
            double px = (double)w * h, res = table[table.Length - 1][1];
            for (int i = 0; i < table.Length; i++)
            {
                if (px <= table[i][0])
                {
                    if (i == 0) { res = table[0][1]; break; }
                    double t = (px - table[i - 1][0]) / (table[i][0] - table[i - 1][0]);
                    res = table[i - 1][1] + t * (table[i][1] - table[i - 1][1]);
                    break;
                }
            }
            double frameFactor = (fps <= 60 ? fps : Math.Sqrt(fps / 60.0) * 60.0) / 30.0;
            return (int)Math.Round(res * frameFactor) * 1000;
        }
        // ---------- discovery ----------
        public static List<Found> Scan()
        {
            if (Offline)
            {
                Thread.Sleep(300);
                return new List<Found> { new Found { Name = "OFFICE-PC", Address = "192.168.1.20" }, new Found { Name = "LIVINGROOM-PC", Address = "100.64.10.30" } };
            }
            var self = LocalIPv4();
            var names = new Dictionary<string, string>();
            var targets = new HashSet<string>();
            foreach (var ip in self)
            {
                if (IsTailscale(ip)) continue;
                var p = ip.Split('.');
                for (int i = 1; i < 255; i++) targets.Add(p[0] + "." + p[1] + "." + p[2] + "." + i);
            }
            foreach (var peer in TailscalePeers())
            {
                targets.Add(peer.Address);
                names[peer.Address] = peer.Name;
            }
            foreach (var ip in self) targets.Remove(ip);

            var found = ProbeMany(targets, StreamPort, 800).AsParallel().WithDegreeOfParallelism(16)
                .Select(ip =>
                {
                    var n = ServerName(ip);
                    if (n == null && names.ContainsKey(ip)) n = names[ip];
                    return new Found { Address = ip, Name = n ?? ip };
                })
                .ToList();
            found.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return found;
        }

        // Fires every connect at once and keeps the ones that answered within ms.
        static List<string> ProbeMany(IEnumerable<string> ips, int port, int ms)
        {
            var pending = new List<Tuple<string, TcpClient, IAsyncResult>>();
            foreach (var ip in ips)
            {
                try
                {
                    var c = new TcpClient();
                    pending.Add(Tuple.Create(ip, c, c.BeginConnect(ip, port, null, null)));
                }
                catch { }
            }
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms && pending.Any(p => !p.Item3.IsCompleted)) Thread.Sleep(50);
            var ok = new List<string>();
            foreach (var p in pending)
            {
                try
                {
                    if (p.Item3.IsCompleted) { p.Item2.EndConnect(p.Item3); ok.Add(p.Item1); }
                }
                catch { }
                try { p.Item2.Close(); } catch { }
            }
            return ok;
        }

        static List<Found> TailscalePeers()
        {
            var list = new List<Found>();
            foreach (var p in TailscaleNodes(5000))
            {
                if (p.ContainsKey("Online") && !(p["Online"] is bool && (bool)p["Online"])) continue;
                var v4 = NodeAddresses(p).FirstOrDefault(s => !s.Contains(":"));
                if (v4 == null) continue;
                list.Add(new Found { Address = v4, Name = p.ContainsKey("HostName") ? Convert.ToString(p["HostName"]) : v4 });
            }
            return list;
        }

        /// <summary>The user's other Tailscale devices ("tailscale status --json"); empty without Tailscale.</summary>
        public static List<Dictionary<string, object>> TailscaleNodes(int ms)
        {
            var list = new List<Dictionary<string, object>>();
            var ts = FindTailscale();
            if (ts == null) return list;
            try
            {
                var d = Json.Parse(RunCapture(ts, "status --json", ms)) as Dictionary<string, object>;
                var peers = d != null && d.ContainsKey("Peer") ? d["Peer"] as Dictionary<string, object> : null;
                if (peers != null) list.AddRange(peers.Values.OfType<Dictionary<string, object>>());
            }
            catch (Exception ex) { Log.Write("tailscale status: " + ex.Message); }
            return list;
        }

        public static IEnumerable<string> NodeAddresses(Dictionary<string, object> node)
        {
            return ((node.ContainsKey("TailscaleIPs") ? node["TailscaleIPs"] as object[] : null) ?? new object[0]).Select(Convert.ToString);
        }

        // ---------- process helpers ----------
        public static string Quote(string s)
        {
            if (s.Length > 0 && s.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return s;
            var sb = new StringBuilder("\"");
            int bs = 0;
            foreach (char ch in s)
            {
                if (ch == '\\') { bs++; continue; }
                if (ch == '"') { sb.Append('\\', bs * 2 + 1); sb.Append('"'); bs = 0; continue; }
                sb.Append('\\', bs); bs = 0; sb.Append(ch);
            }
            sb.Append('\\', bs * 2);
            sb.Append('"');
            return sb.ToString();
        }

        public static int RunWait(string file, string args, string dir, int ms)
        {
            Log.Write("run " + file + " " + (args.Contains("--creds") ? "--creds ***" : args));
            var psi = new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true };
            if (dir != null) psi.WorkingDirectory = dir;
            using (var p = Process.Start(psi))
            {
                if (!p.WaitForExit(ms)) { try { p.Kill(); } catch { } return -1; }
                Log.Write("  exit " + p.ExitCode);
                return p.ExitCode;
            }
        }

        public static string RunCapture(string file, string args, int ms)
        {
            var psi = new ProcessStartInfo(file, args)   // on a Mac TAILSCALE_BE_CLI is set for every child (MacSys.Setup)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
            };
            using (var p = Process.Start(psi))
            {
                var t = p.StandardOutput.ReadToEndAsync();
                if (!p.WaitForExit(ms)) { try { p.Kill(); } catch { } }
                return t.Wait(1000) ? t.Result : "";
            }
        }
    }
}
