using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Bridge
{
    public class Computer
    {
        public string Name { get; set; }
        public string Address { get; set; }
        public string LastUsed { get; set; }   // ISO 8601
        public bool Favorite { get; set; }
        public int KbpsCap { get; set; }       // speed limit after a stream broke off (0 = none); eased after good sessions, ignored once old
        public string KbpsCapAt { get; set; }  // when it was set (ISO 8601)

        public int LineKbps { get; set; }      // last measured line speed from there to here (0 = never measured)
        public string LineAt { get; set; }     // when (ISO 8601)

        /// <summary>The last measured speed, for when the other PC's Bridge can't answer now; forgotten after a week.</summary>
        public int KnownLine()
        {
            DateTime at;
            if (LineKbps <= 0 || LineAt == null || !DateTime.TryParse(LineAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out at)) return 0;
            return (DateTime.Now - at).TotalDays < 7 ? LineKbps : 0;
        }

        /// <summary>The drop limit if it still counts: for 15 minutes when the line can be measured, else for 2 hours.</summary>
        public int FreshCap(bool measured)
        {
            DateTime at;
            if (KbpsCap <= 0 || KbpsCapAt == null || !DateTime.TryParse(KbpsCapAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out at)) return 0;
            return (DateTime.Now - at).TotalMinutes < (measured ? 15 : 120) ? KbpsCap : 0;
        }

        public DateTime? LastUsedTime
        {
            get
            {
                DateTime d;
                return LastUsed != null && DateTime.TryParse(LastUsed, null, System.Globalization.DateTimeStyles.RoundtripKind, out d) ? d : (DateTime?)null;
            }
        }
    }

    public class AppConfig
    {
        public string PassHash { get; set; }
        public string PassSalt { get; set; }
        public List<Computer> Computers { get; set; }
        public string Quality { get; set; }      // auto | quality | smooth
        public bool GameMouse { get; set; }
        public bool AudioOnHost { get; set; }
        public string DisplayMode { get; set; }  // fullscreen | windowed: the last mode used (Settings, Ctrl+Alt+Shift+X, panel)
        public string WindowRect { get; set; }   // last stream window "x,y,w,h" (screen pixels), null = not known yet
        public int SetupLevel { get; set; }      // last one-time host setup this PC completed
        // Where Alt+Tab and the Windows key go. Moonlight decides it itself (--capture-system-keys), so it is consistent:
        // fullscreen = the other PC in fullscreen, this PC in a window | always = the other PC | never = this PC.
        // alttab = Alt+Tab to the other PC, Windows key here | winthere = the Windows key to the other PC, Alt+Tab here.
        // Moonlight can't split the two, so for those it runs with "always" and Bridge's keyboard hook keeps the
        // other key on this PC (KeyRouter.LocalWin / LocalAltTab).
        // While the mouse is released (Ctrl+Alt+Shift+Z) they always stay on this PC.
        public string SystemKeys { get; set; }
        public static readonly string[] SystemKeyModes = { "fullscreen", "always", "never", "alttab", "winthere" };
        public static string[] SystemKeyNames
        {
            get { return new[] { Loc.T("keys.fullscreen"), Loc.T("keys.always"), Loc.T("keys.never"), Loc.T("keys.alttab"), Loc.T("keys.winthere") }; }
        }

        /// <summary>The value Moonlight gets for --capture-system-keys.</summary>
        public static string MoonlightKeys(string mode)
        {
            if (mode == "alttab" || mode == "winthere") return "always";
            return Array.IndexOf(SystemKeyModes, mode) >= 0 ? mode : "fullscreen";
        }
        // Kopru 3.5's older per-mode choice: only read once, to carry the user's choice over (see Load).
        public string WindowKeys { get; set; }
        public string FullKeys { get; set; }
        public bool KeysChosen { get; set; }

        /// <summary>Kopru's "WindowKeys"/"FullKeys" choice turned into the new setting (its key tricks are gone).</summary>
        public static string SystemKeysFrom(bool chosen, string windowKeys, string fullKeys)
        {
            if (!chosen) return "fullscreen";
            bool fullThere = fullKeys != "local";
            bool windowThere = windowKeys == "remote";
            if (fullThere && windowThere) return "always";
            if (!fullThere && windowKeys == "local") return "never";
            if (fullKeys == windowKeys && (fullKeys == "alttab" || fullKeys == "winthere")) return fullKeys;
            return "fullscreen";
        }
        public bool KeepInTray { get; set; }
        public bool TrayHintShown { get; set; }
        public bool ClipShare { get; set; }     // copy on one PC, paste on the other
        public Dictionary<string, int> Hotkeys { get; set; }  // action -> System.Windows.Forms.Keys value
        public string Language { get; set; }    // "en" | "tr" | null = the Windows language
        public bool MuteNotifications { get; set; }  // Settings > notifications off (missing in older files = on)
        public bool UpdateCheckOff { get; set; }     // Settings > automatic update check off (missing = on)
        public bool HostBadgeOff { get; set; }       // Settings > "show on screen when someone is connected" off (missing = on)
        public string LastUpdateCheck { get; set; }  // last automatic check, ISO 8601 UTC
        public string SkippedVersion { get; set; }   // "Skip this version"

        public AppConfig()
        {
            Computers = new List<Computer>();
            Quality = "auto";
            GameMouse = true;
            DisplayMode = "fullscreen";
            KeepInTray = true;
            ClipShare = true;
            SystemKeys = "fullscreen";
            Hotkeys = new Dictionary<string, int>();
        }

        static string dir;
        /// <summary>Set when this start copied Kopru's settings over (for the log).</summary>
        public static string MigratedFrom;

        /// <summary>
        /// %LOCALAPPDATA%\Creaps\Bridge. On the first start Kopru's folder (%LOCALAPPDATA%\Kopru) is copied there, so the
        /// password and the computer list carry over; the old folder stays as it is. CREAPS_DATA_DIR (tests) overrides it
        /// and then nothing is copied.
        /// </summary>
        public static string Dir
        {
            get
            {
                if (dir != null) return dir;
                var env = Environment.GetEnvironmentVariable("CREAPS_DATA_DIR");
                if (!string.IsNullOrEmpty(env)) return dir = env;
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var d = Path.Combine(local, "Creaps", "Bridge");
                var old = Path.Combine(local, "Kopru");
                if (!File.Exists(Path.Combine(d, "config.json")) && MigrateFrom(old, d)) MigratedFrom = old;
                return dir = d;
            }
        }

        /// <summary>Copies the old settings folder (files and subfolders) without overwriting anything. True when config.json came over.</summary>
        public static bool MigrateFrom(string oldDir, string newDir)
        {
            try
            {
                if (!File.Exists(Path.Combine(oldDir, "config.json"))) return false;
                foreach (var f in Directory.GetFiles(oldDir, "*", SearchOption.AllDirectories))
                {
                    var rel = f.Substring(oldDir.TrimEnd('\\').Length + 1);
                    var to = Path.Combine(newDir, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    if (!File.Exists(to)) File.Copy(f, to);
                }
                return File.Exists(Path.Combine(newDir, "config.json"));
            }
            catch { return false; }
        }

        static string FilePath { get { return Path.Combine(Dir, "config.json"); } }

        /// <summary>True once any settings file exists (Bridge's own, or Kopru's copied over): the user is not new.</summary>
        public static bool FileExists
        {
            get { try { return File.Exists(FilePath); } catch { return false; } }
        }

        /// <summary>The saved language, read before the rest of the settings (null = none saved).</summary>
        public static string PeekLanguage()
        {
            try
            {
                if (!File.Exists(FilePath)) return null;
                var d = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(FilePath)) as Dictionary<string, object>;
                object v;
                return d != null && d.TryGetValue("Language", out v) ? v as string : null;
            }
            catch { return null; }
        }

        public static AppConfig Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return null;
                var c = new JavaScriptSerializer().Deserialize<AppConfig>(File.ReadAllText(FilePath));
                if (c == null || string.IsNullOrEmpty(c.PassHash)) return null;
                if (c.Computers == null) c.Computers = new List<Computer>();
                if (Array.IndexOf(Sys.Profiles, c.Quality) < 0) c.Quality = "auto"; // older versions stored "WxH@FPS"
                if (c.DisplayMode != "windowed") c.DisplayMode = "fullscreen";
                if (c.Hotkeys == null) c.Hotkeys = new Dictionary<string, int>();
                // a file without the field (Kopru 3.5) gets the constructor's default here, so look at the text itself
                if (Array.IndexOf(SystemKeyModes, c.SystemKeys) < 0 || !File.ReadAllText(FilePath).Contains("\"SystemKeys\""))
                {
                    c.SystemKeys = SystemKeysFrom(c.KeysChosen, c.WindowKeys, c.FullKeys);
                    c.WindowKeys = null; c.FullKeys = null; c.KeysChosen = false;
                }
                // KeepInTray was added later; older configs lack the key and should get the default (true).
                if (!File.ReadAllText(FilePath).Contains("\"KeepInTray\"")) c.KeepInTray = true;
                return c;
            }
            catch (Exception ex) { Log.Write("config load: " + ex.Message); return null; }
        }

        public void Save()
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(this));
        }

        public void SetPassword(string pw)
        {
            var salt = new byte[16];
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(salt);
            PassSalt = Convert.ToBase64String(salt);
            PassHash = Hash(pw, salt);
        }

        public bool CheckPassword(string pw)
        {
            if (pw == null) return false;
            var a = Hash(pw, Convert.FromBase64String(PassSalt));
            int diff = a.Length ^ PassHash.Length;
            for (int i = 0; i < Math.Min(a.Length, PassHash.Length); i++) diff |= a[i] ^ PassHash[i];
            return diff == 0;
        }

        static string Hash(string pw, byte[] salt)
        {
            using (var k = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(pw), salt, 150000, HashAlgorithmName.SHA256))
                return Convert.ToBase64String(k.GetBytes(32));
        }

        // Sunshine reads its argv in the ANSI code page, so keep passwords plain ASCII.
        public static string ValidatePassword(string pw)
        {
            if (pw == null || pw.Length < 4) return Loc.T("pw.short");
            foreach (char ch in pw)
                if (ch < 33 || ch > 126) return Loc.T("pw.ascii");
            return null;
        }
    }

    public static class Log
    {
        static readonly object L = new object();
        public static void Write(string s)
        {
            try
            {
                lock (L)
                {
                    Directory.CreateDirectory(AppConfig.Dir);
                    File.AppendAllText(Path.Combine(AppConfig.Dir, "bridge.log"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + s + Environment.NewLine);
                }
            }
            catch { }
        }
    }

    public class Found
    {
        public string Name;
        public string Address;
        public override string ToString() { return Name == Address ? Address : Name + "   (" + Address + ")"; }
    }

    public class ApiResult
    {
        public int Status;
        public string Body;
    }

    public static class Sys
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
        public const int SetupLevelNeeded = 4;  // bump when the elevated setup gains a step existing installs need
        // Wire identifiers shared with Kopru 3.5 (the app Bridge replaces). They stay Turkish-derived on purpose and must
        // NOT be renamed: compatibility with Kopru comes first. Same for ClipRule ("Kopru Pano") and ClipSync.Port (47970).
        public const string SunUser = "kopru";
        public const string ServiceName = "SunshineService";

        /// <summary>
        /// Self-test / screenshot mode: no service, firewall, registry, network or elevation calls; sample data instead.
        /// Only the local test build turns it on.
        /// </summary>
        public static bool Offline;

        /// <summary>This PC's name as shown on screen (a neutral sample name in Offline mode).</summary>
        public static string MachineName { get { return Offline ? "DESKTOP-PC" : Environment.MachineName; } }

        /// <summary>True when Kopru (Kopru.exe, the older app Bridge replaces) runs in this Windows session. Only looks, never closes it.</summary>
        public static bool KopruRunning()
        {
            try
            {
                int session = Process.GetCurrentProcess().SessionId;
                foreach (var p in Process.GetProcessesByName("Kopru"))
                    using (p) if (p.SessionId == session) return true;
            }
            catch { }
            return false;
        }

        /// <summary>.NET Framework 4.7.2 or newer (needed for the password hash). Release key 461808 = 4.7.2.</summary>
        public static bool FrameworkOk()
        {
            try
            {
                using (var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                {
                    var v = k == null ? null : k.GetValue("Release");
                    return v is int && (int)v >= 461808;
                }
            }
            catch { return true; }   // can't read it: let the app try
        }

        static string ProgramFiles
        {
            get { return Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); }
        }

        // ---------- locating installed apps ----------
        static string sunshinePath;   // remembered: the notification poll asks every few seconds

        public static string FindSunshine()
        {
            if (sunshinePath != null && File.Exists(sunshinePath)) return sunshinePath;
            return sunshinePath = FindExe(new[] { Path.Combine(ProgramFiles, "Sunshine", "sunshine.exe") }, "sunshine", "sunshine.exe");
        }

        public static string FindMoonlight()
        {
            return FindExe(new[] { Path.Combine(ProgramFiles, "Moonlight Game Streaming", "Moonlight.exe") }, "moonlight", "Moonlight.exe");
        }

        public static string FindTailscale()
        {
            var p = Path.Combine(ProgramFiles, "Tailscale", "tailscale.exe");
            return File.Exists(p) ? p : null;
        }

        public const string ClipRule = "Kopru Pano";   // same rule as Kopru: one rule for the shared port, whichever app made it

        /// <summary>Firewall rule that lets the user's own Tailscale devices reach the shared-clipboard port.</summary>
        public static bool ClipRuleExists()
        {
            if (Offline) return true;
            try { return RunCapture("netsh", "advfirewall firewall show rule name=\"" + ClipRule + "\"", 8000).Contains(ClipSync.Port.ToString()); }
            catch { return false; }
        }

        static string FindExe(string[] candidates, string displayName, string exe)
        {
            foreach (var c in candidates) if (File.Exists(c)) return c;
            var roots = new List<RegistryKey>();
            try { roots.Add(RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)); } catch { }
            try { roots.Add(RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32)); } catch { }
            try { roots.Add(RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default)); } catch { }
            foreach (var root in roots)
            {
                try
                {
                    using (var un = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (un == null) continue;
                        foreach (var name in un.GetSubKeyNames())
                        {
                            using (var k = un.OpenSubKey(name))
                            {
                                if (k == null) continue;
                                var dn = k.GetValue("DisplayName") as string;
                                if (dn == null || dn.IndexOf(displayName, StringComparison.OrdinalIgnoreCase) < 0) continue;
                                var loc = (k.GetValue("InstallLocation") as string ?? "").Trim('"', ' ');
                                if (loc.Length > 0 && File.Exists(Path.Combine(loc, exe))) return Path.Combine(loc, exe);
                                var icon = (k.GetValue("DisplayIcon") as string ?? "").Split(',')[0].Trim('"', ' ');
                                if (icon.Length > 0)
                                {
                                    var d = Path.GetDirectoryName(icon);
                                    if (d != null && File.Exists(Path.Combine(d, exe))) return Path.Combine(d, exe);
                                }
                            }
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        public static bool VigemInstalled()
        {
            try { return ServiceController.GetDevices().Any(d => string.Equals(d.ServiceName, "ViGEmBus", StringComparison.OrdinalIgnoreCase)); }
            catch { return false; }
        }

        /// <summary>Active playback devices by friendly name (as Sunshine sees them); WMI as a fallback.</summary>
        public static List<string> AudioEndpoints()
        {
            if (Offline) return new List<string> { "Speakers (High Definition Audio)", "CABLE Input (VB-Audio Virtual Cable)" };
            try
            {
                var l = AudioSetup.PlaybackDevices();
                if (l.Count > 0) return l;
            }
            catch (Exception ex) { Log.Write("core audio list: " + ex.Message); }
            var list = new List<string>();
            try
            {
                using (var q = new System.Management.ManagementObjectSearcher("SELECT Name, Status, DeviceID FROM Win32_PnPEntity WHERE PNPClass='AudioEndpoint'"))
                    foreach (System.Management.ManagementObject o in q.Get())
                    {
                        var name = o["Name"] as string;
                        var id = o["DeviceID"] as string ?? "";
                        // {0.0.0.x} = playback (render); {0.0.1.x} = recording (capture)
                        if (name != null && id.Contains("{0.0.0.")) list.Add(name);
                    }
            }
            catch (Exception ex) { Log.Write("audio endpoints: " + ex.Message); }
            return list;
        }

        /// <summary>Best guess for a virtual speaker Sunshine can stream from while the real speakers are muted or unplugged.</summary>
        public static string VirtualSpeaker()
        {
            return GuessVirtual(AudioEndpoints());
        }

        public static string GuessVirtual(List<string> eps)
        {
            return eps.FirstOrDefault(n => n.Contains("Steam Streaming Speakers"))
                // the "(adapter)" part survives a user rename; VB-Audio also ships CABLE-A/B/C/D variants ("CABLE-A Input (VB-Audio Cable A)")
                ?? eps.FirstOrDefault(n => n.IndexOf("VB-Audio Virtual Cable", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? eps.FirstOrDefault(n => n.IndexOf("VB-Audio", StringComparison.OrdinalIgnoreCase) >= 0 && n.IndexOf("Cable", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? eps.FirstOrDefault(n => n.IndexOf("CABLE", StringComparison.OrdinalIgnoreCase) >= 0 && n.IndexOf("Output", StringComparison.OrdinalIgnoreCase) < 0);
        }

        static string SunshineConf()
        {
            var sun = FindSunshine();
            return sun == null ? null : Path.Combine(Path.GetDirectoryName(sun), "config", "sunshine.conf");
        }

        /// <summary>The virtual_sink value in sunshine.conf, or null.</summary>
        public static string ConfiguredSpeaker()
        {
            if (Offline) return null;
            try
            {
                var conf = SunshineConf();
                if (conf == null || !File.Exists(conf)) return null;
                foreach (var l in File.ReadAllLines(conf))
                {
                    var m = Regex.Match(l, @"^\s*virtual_sink\s*=\s*(.+?)\s*$");
                    if (m.Success) return m.Groups[1].Value;
                }
            }
            catch { }
            return null;
        }

        /// <summary>True when Sunshine will stream from a virtual speaker that exists on this PC.</summary>
        public static bool HostAudioReady()
        {
            var eps = AudioEndpoints();
            var set = ConfiguredSpeaker();
            if (set != null) return eps.Contains(set);
            return eps.Any(n => n.Contains("Steam Streaming Speakers")); // Sunshine picks Steam's speaker on its own
        }
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool AutoStart
        {
            get
            {
                if (Offline) return false;
                try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(AppId) != null; }
                catch { return false; }
            }
            set
            {
                if (Offline) return;
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if (value) k.SetValue(AppId, "\"" + System.Windows.Forms.Application.ExecutablePath + "\" --tray");
                        else k.DeleteValue(AppId, false);
                    }
                }
                catch (Exception ex) { Log.Write("autostart: " + ex.Message); }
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

        /// <summary>null = Sunshine service not installed.</summary>
        public static bool? HostRunning()
        {
            if (Offline) return true;
            try
            {
                using (var sc = new ServiceController(ServiceName))
                    return sc.Status == ServiceControllerStatus.Running || sc.Status == ServiceControllerStatus.StartPending;
            }
            catch { return null; }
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
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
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

        public static bool IsTailscale(string ip)
        {
            IPAddress a;
            if (!IPAddress.TryParse(ip, out a) || a.AddressFamily != AddressFamily.InterNetwork) return false;
            var b = a.GetAddressBytes();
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
                var req = (HttpWebRequest)WebRequest.Create("http://" + UrlHost(host) + ":47989/serverinfo");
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
                var req = (HttpWebRequest)WebRequest.Create("https://" + UrlHost(host) + ":47990" + path);
                req.Method = method;
                req.Timeout = ms; req.ReadWriteTimeout = ms;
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
                var d = new JavaScriptSerializer().DeserializeObject(body) as Dictionary<string, object>;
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
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(b);
            return (BitConverter.ToUInt32(b, 0) % 10000).ToString("D4");
        }

        /// <summary>Pairs this PC's Moonlight with Sunshine on host. Returns null on success, otherwise an error message.</summary>
        public static string Pair(string host, string pw, Action<string> status)
        {
            if (Offline) return Loc.T("pair.unreachable");
            var ml = FindMoonlight();
            if (ml == null) return Loc.T("err.nomoonlight");

            status(Loc.T("pair.reaching"));
            if (!TcpOpen(host, 47990, 3000))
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
            string myName = Environment.MachineName;
            var ser = new JavaScriptSerializer();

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
                        var body = ser.Serialize(new Dictionary<string, object> { { "pairing_id", pick.Id }, { "pin", pin }, { "name", myName } });
                        var res = Api("POST", host, "/api/pin", pw, body, 40000);
                        Log.Write("pair POST (new) -> " + res.Status + " " + res.Body);
                        if (StatusTrue(res.Body)) ok = true; else fail = Loc.T("pair.rejected");
                        break;
                    }
                    else
                    {
                        var body = ser.Serialize(new Dictionary<string, object> { { "pin", pin }, { "name", myName } });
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
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplaySettings(string dev, int mode, ref DEVMODE dm);

        public static void NativeMode(out int w, out int h, out int hz)
        {
            w = 1920; h = 1080; hz = 60;
            var dm = new DEVMODE { dmDeviceName = "", dmFormName = "" };
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            if (EnumDisplaySettings(null, -1, ref dm) && dm.dmPelsWidth > 0)
            {
                w = dm.dmPelsWidth; h = dm.dmPelsHeight;
                if (dm.dmDisplayFrequency > 1) hz = dm.dmDisplayFrequency;
            }
        }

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
            // Controllers this PC's own Sunshine made for someone streaming in are not real: don't send them along.
            var fake = VirtualPadIds();
            if (fake.Count > 0) psi.EnvironmentVariables["SDL_GAMECONTROLLER_IGNORE_DEVICES"] = string.Join(",", fake);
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

        /// <summary>
        /// Where a stream window goes: the remembered rectangle if it still sits mostly on one of the screens (size kept,
        /// at least 320x200), else 3/4 of the screen, centred, at the stream's aspect ratio.
        /// </summary>
        public static Rectangle WindowPlace(string saved, Rectangle[] workAreas, Rectangle screen, int streamW, int streamH, int captionH, int frameH)
        {
            var p = (saved ?? "").Split(',');
            int x, y, w, h;
            if (p.Length == 4 && int.TryParse(p[0], out x) && int.TryParse(p[1], out y) && int.TryParse(p[2], out w) && int.TryParse(p[3], out h) && w >= 320 && h >= 200)
            {
                var r = new Rectangle(x, y, w, h);
                foreach (var wa in workAreas)
                {
                    var i = Rectangle.Intersect(wa, r);
                    // at least half of it visible, and smaller than the screen with its title bar on screen (else it would look like fullscreen)
                    if (i.Width * (long)i.Height * 2 >= w * (long)h && w < wa.Width && h < wa.Height && y >= wa.Top) return r;
                }
            }
            int width = screen.Width * 3 / 4;
            int height = width * streamH / Math.Max(1, streamW) + captionH + frameH * 2;
            if (height > screen.Height * 9 / 10) { height = screen.Height * 9 / 10; width = (height - captionH) * streamW / Math.Max(1, streamH); }
            return new Rectangle(screen.Left + (screen.Width - width) / 2, screen.Top + (screen.Height - height) / 2, width, height);
        }

        /// <summary>True when a window reaches the edges of its screen's work area (no room left, or its title bar off screen): it would look like fullscreen.</summary>
        public static bool TooBigForScreen(Rectangle r, Rectangle workArea)
        {
            return r.Width >= workArea.Width || r.Height >= workArea.Height || r.Top < workArea.Top;
        }

        public static string RectText(Rectangle r) { return r.X + "," + r.Y + "," + r.Width + "," + r.Height; }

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

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent, uint devInst, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint devInst, StringBuilder buffer, int len, uint flags);

        /// <summary>"0xVVVV/0xPPPP" of controllers that hang off the ViGEm bus (virtual pads made by Sunshine on this PC).</summary>
        public static List<string> VirtualPadIds()
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var buses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var q = new System.Management.ManagementObjectSearcher("SELECT DeviceID FROM Win32_PnPEntity WHERE Service='ViGEmBus'"))
                    foreach (System.Management.ManagementObject o in q.Get()) buses.Add(o["DeviceID"] as string ?? "");
                if (buses.Count == 0) return ids.ToList();
                using (var q = new System.Management.ManagementObjectSearcher("SELECT DeviceID FROM Win32_PnPEntity WHERE DeviceID LIKE 'USB\\\\VID[_]%'"))
                    foreach (System.Management.ManagementObject o in q.Get())
                    {
                        var id = o["DeviceID"] as string ?? "";
                        uint dev, parent;
                        if (CM_Locate_DevNodeW(out dev, id, 0) != 0 || CM_Get_Parent(out parent, dev, 0) != 0) continue;
                        var sb = new StringBuilder(400);
                        if (CM_Get_Device_IDW(parent, sb, sb.Capacity, 0) != 0 || !buses.Contains(sb.ToString())) continue;
                        var m = Regex.Match(id, @"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
                        if (m.Success) ids.Add("0x" + m.Groups[1].Value.ToUpper() + "/0x" + m.Groups[2].Value.ToUpper());
                    }
            }
            catch (Exception ex) { Log.Write("virtual pads: " + ex.Message); }
            return ids.ToList();
        }

        /// <summary>
        /// How the last stream ended, from Moonlight's newest log: "drop" when the connection broke
        /// ("Connection terminated: -1" = nothing arrived for a while, usually more data than the line can carry), else "ok".
        /// </summary>
        public static string LastStreamEnd(DateTime since)
        {
            try
            {
                var f = new DirectoryInfo(Path.GetTempPath()).GetFiles("Moonlight-*.log")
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

        /// <summary>True while someone is streaming this PC, from Sunshine's log.</summary>
        public static bool HostSessionActive() { DateTime since; return HostSession(out since); }

        static readonly object hostLogLock = new object();
        static long hostLogLength = -1; static bool hostLogActive; static DateTime hostLogSince;

        public static bool HostSession(out DateTime since)
        {
            since = DateTime.Now;
            try
            {
                var sun = FindSunshine();
                if (sun == null) return false;
                var log = Path.Combine(Path.GetDirectoryName(sun), "config", "sunshine.log");
                if (!File.Exists(log)) return false;
                lock (hostLogLock)
                    using (var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        if (fs.Length != hostLogLength)
                        {
                            long length = fs.Length;
                            fs.Seek(Math.Max(0, length - 512 * 1024), SeekOrigin.Begin);
                            hostLogActive = SessionInLog(new StreamReader(fs, Encoding.UTF8).ReadToEnd(), out hostLogSince);
                            hostLogLength = length;
                        }
                        since = hostLogSince;
                        return hostLogActive;
                    }
            }
            catch { return false; }
        }

        /// <summary>Whether a client is still connected at the end of the log text (several can be at once), and since when.</summary>
        public static bool SessionInLog(string text, out DateTime since)
        {
            since = DateTime.Now;
            int n = 0;
            foreach (Match m in Regex.Matches(text, @"(?:\[(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)[^\]\n]*\][^\n]*?)?(?:active sessions: (\d+)|CLIENT (CONNECTED|DISCONNECTED))"))
            {
                if (m.Groups[2].Success) { n = Math.Min(n, Math.Max(0, int.Parse(m.Groups[2].Value) - 1)); continue; }   // Sunshine's own count, this one included
                if (m.Groups[3].Value == "DISCONNECTED") { n = Math.Max(0, n - 1); continue; }
                if (n++ > 0) continue;
                DateTime at;
                since = DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out at) ? at : DateTime.Now;
            }
            return n > 0;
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

            var found = ProbeMany(targets, 47989, 800).AsParallel().WithDegreeOfParallelism(16)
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
            var ts = FindTailscale();
            if (ts == null) return list;
            try
            {
                var json = RunCapture(ts, "status --json", 5000);
                var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as Dictionary<string, object>;
                if (d == null || !d.ContainsKey("Peer")) return list;
                var peers = d["Peer"] as Dictionary<string, object>;
                if (peers == null) return list;
                foreach (var v in peers.Values)
                {
                    var p = v as Dictionary<string, object>;
                    if (p == null) continue;
                    if (p.ContainsKey("Online") && !(p["Online"] is bool && (bool)p["Online"])) continue;
                    var ips = p.ContainsKey("TailscaleIPs") ? p["TailscaleIPs"] as object[] : null;
                    if (ips == null) continue;
                    var v4 = ips.Select(Convert.ToString).FirstOrDefault(s => !s.Contains(":"));
                    if (v4 == null) continue;
                    var name = p.ContainsKey("HostName") ? Convert.ToString(p["HostName"]) : v4;
                    list.Add(new Found { Address = v4, Name = name });
                }
            }
            catch (Exception ex) { Log.Write("tailscale peers: " + ex.Message); }
            return list;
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
            var psi = new ProcessStartInfo(file, args)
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





