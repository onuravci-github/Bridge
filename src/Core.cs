using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Bridge
{
    /// <summary>The Windows-only part of Sys: the registry, services, devices and Sunshine on this PC. The rest is in Link.cs.</summary>
    public static partial class Sys
    {
        public const int SetupLevelNeeded = 4;  // bump when the elevated setup gains a step existing installs need
        public const string ServiceName = "SunshineService";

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

        /// <summary>True while someone is streaming this PC, from Sunshine's log.</summary>
        public static bool HostSessionActive() { DateTime since; return HostSession(out since); }

        static readonly object hostLogLock = new object();
        static long hostLogLength = -1; static bool hostLogActive; static DateTime hostLogSince; static Point? hostLogPicture;

        /// <summary>Where the monitor that Sunshine is sending right now lies (from the top left of all monitors together), or null: nobody connected, or not known.</summary>
        public static Point? HostPicture()
        {
            DateTime since;
            if (!HostSession(out since)) return null;
            lock (hostLogLock) return hostLogPicture;
        }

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
                            var text = new StreamReader(fs, Encoding.UTF8).ReadToEnd();
                            hostLogActive = SessionInLog(text, out hostLogSince);
                            hostLogPicture = PictureInLog(text);
                            hostLogLength = length;
                        }
                        since = hostLogSince;
                        return hostLogActive;
                    }
            }
            catch { return false; }
        }

        /// <summary>Whether a client is still connected at the end of the log text (several can be at once), and since when.</summary>
        public static bool SessionInLog(string text, out DateTime since) { int from; return SessionInLog(text, out since, out from); }

        /// <summary>
        /// The monitor Sunshine captures in the session at the end of the log text: its place, counted from the top left of all
        /// monitors together. Sunshine writes it each time it opens a monitor, also after the monitors were rearranged. The same
        /// lines before the connection come from its encoder test and don't count.
        /// </summary>
        public static Point? PictureInLog(string text)
        {
            DateTime since; int from;
            if (!SessionInLog(text, out since, out from)) return null;
            Match last = null;
            foreach (Match m in Regex.Matches(text.Substring(from), @"Capture size\s*:\s*\d+x\d+\s+Offset\s*:\s*(-?\d+)x(-?\d+)")) last = m;
            return last == null ? (Point?)null : new Point(int.Parse(last.Groups[1].Value), int.Parse(last.Groups[2].Value));
        }

        /// <param name="from">Where in the text the current session starts.</param>
        static bool SessionInLog(string text, out DateTime since, out int from)
        {
            since = DateTime.Now; from = 0;
            int n = 0;
            foreach (Match m in Regex.Matches(text, @"(?:\[(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)[^\]\n]*\][^\n]*?)?(?:active sessions: (\d+)|CLIENT (CONNECTED|DISCONNECTED))"))
            {
                if (m.Groups[2].Success) { n = Math.Min(n, Math.Max(0, int.Parse(m.Groups[2].Value) - 1)); continue; }   // Sunshine's own count, this one included
                if (m.Groups[3].Value == "DISCONNECTED") { n = Math.Max(0, n - 1); continue; }
                if (n++ > 0) continue;
                from = m.Index;
                DateTime at;
                since = DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out at) ? at : DateTime.Now;
            }
            return n > 0;
        }
    }
}
