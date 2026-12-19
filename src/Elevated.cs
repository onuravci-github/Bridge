using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Bridge
{
    /// <summary>Admin-only work. The normal app relaunches itself with "runas" and one of these modes.</summary>
    public static class Elevated
    {
        public const string Setup = "--elevated-setup";
        public const string HostOn = "--elevated-host-on";
        public const string HostOff = "--elevated-host-off";
        public const string Tailscale = "--elevated-tailscale";
        public const string Sink = "--elevated-sink";
        public const string Update = "--elevated-update";          // after an app update: add what's missing, never cut a stream
        public const string RestartIdle = "--elevated-restart-idle"; // background: restart Sunshine once nobody is streaming

        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Creaps.Bridge-handoff-v1");

        /// <summary>Puts the password in a temp file only this PC can read (DPAPI) for another Bridge process; returns its path.</summary>
        public static string WriteHandoff(string password)
        {
            var hand = Path.Combine(Path.GetTempPath(), "bridge_" + Guid.NewGuid().ToString("N") + ".bin");
            File.WriteAllBytes(hand, ProtectedData.Protect(Encoding.UTF8.GetBytes(password), Entropy, DataProtectionScope.LocalMachine));
            return hand;
        }

        /// <summary>Reads and deletes a handoff file; null if it can't be read.</summary>
        public static string ReadHandoff(string path)
        {
            string pw = null;
            try { pw = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.LocalMachine)); }
            catch (Exception ex) { Log.Write("handoff: " + ex.Message); }
            try { File.Delete(path); } catch { }
            return pw;
        }

        /// <summary>Runs a mode elevated and waits. Returns exit code, or -2 if the UAC prompt was declined.</summary>
        public static int Launch(string mode, string password)
        {
            if (Sys.Offline) return -2;
            string hand = null;
            try
            {
                if (password != null) hand = WriteHandoff(password);
                var psi = new ProcessStartInfo(Application.ExecutablePath, mode + (hand != null ? " " + Sys.Quote(hand) : ""))
                {
                    UseShellExecute = true,
                    Verb = "runas"
                };
                using (var p = Process.Start(psi))
                {
                    p.WaitForExit();
                    return p.ExitCode;
                }
            }
            catch (Win32Exception) { return -2; }
            finally
            {
                if (hand != null) try { File.Delete(hand); } catch { }
            }
        }

        public static int Run(string[] args)
        {
            string mode = args[0];
            string pw = args.Length > 1 ? ReadHandoff(args[1]) : null;

            if (mode == RestartIdle) { RestartWhenIdle(); return 0; }

            var form = new ProgressForm();
            string error = null;
            Action<string> st = form.SetStatus;
            form.Shown += delegate
            {
                Task.Factory.StartNew(() =>
                {
                    try
                    {
                        if (mode == Setup) DoSetup(pw, st, false);
                        else if (mode == Update) DoSetup(null, st, true);
                        else if (mode == HostOn) SetHost(true, st);
                        else if (mode == HostOff) SetHost(false, st);
                        else if (mode == Tailscale) DoTailscale(st);
                        else if (mode == Sink) SetSink(pw, st);
                        else error = Loc.T("el.unknown");
                    }
                    catch (Exception ex) { error = ex.Message; Log.Write("elevated " + mode + ": " + ex); }
                }).ContinueWith(t => form.BeginInvoke((Action)form.Close));
            };
            Application.Run(form);
            if (error != null)
            {
                MessageBox.Show(error, "Bridge", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            return 0;
        }

        static void DoSetup(string pw, Action<string> st, bool update)
        {
            if (!update && string.IsNullOrEmpty(pw)) throw new Exception(Loc.T("el.nopw"));
            bool needRestart = false;

            if (Sys.FindSunshine() == null)
            {
                st(Loc.T("el.sunshine"));
                Install("LizardByte.Sunshine", () => Sys.FindSunshine() != null, () => GithubAsset("LizardByte/Sunshine",
                    n => n.Contains("installer") && (n.EndsWith(".exe") || n.EndsWith(".msi")) && !n.Contains("arm")), "/S", st);
                if (Sys.FindSunshine() == null) throw new Exception(Loc.T("el.sunshine.fail"));
            }

            if (Sys.FindMoonlight() == null)
            {
                st(Loc.T("el.moonlight"));
                Install("MoonlightGameStreamingProject.Moonlight", () => Sys.FindMoonlight() != null, () => GithubAsset("moonlight-stream/moonlight-qt",
                    n => n.StartsWith("moonlightsetup") && n.EndsWith(".exe")), "/install /quiet /norestart", st);
                if (Sys.FindMoonlight() == null) throw new Exception(Loc.T("el.moonlight.fail"));
            }

            if (!Sys.VigemInstalled())
            {
                // Sunshine needs this driver to create a virtual Xbox/PS controller on this PC.
                st(Loc.T("el.vigem"));
                try
                {
                    Install("ViGEm.ViGEmBus", Sys.VigemInstalled,
                        () => "https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe",
                        "/exenoui /qn /norestart", st);
                }
                catch (Exception ex) { Log.Write("vigem: " + ex.Message); }
                if (!Sys.VigemInstalled()) Log.Write("vigem not installed after setup");
                else needRestart = true;   // Sunshine looks for the driver when it starts
            }

            // Sound: automatic. A virtual speaker (Steam's or VB-CABLE) lets the other PC hear everything while this one
            // stays silent; Sunshine switches to it only during the stream and puts the normal speaker back afterwards.
            // A speaker the user picked stays, as long as it still exists and is a virtual one.
            string speaker = null;
            try { speaker = AudioSetup.Ensure(st); }
            catch (Exception ex) { Log.Write("audio setup: " + ex.Message); }
            var picked = Sys.ConfiguredSpeaker();
            var eps = Sys.AudioEndpoints();
            if (picked != null && eps.Contains(picked) && Sys.GuessVirtual(new List<string> { picked }) != null) speaker = picked;
            Log.Write("virtual speaker: " + (speaker ?? "none"));

            st(Loc.T("el.config"));
            var sun = Sys.FindSunshine();
            var dir = Path.GetDirectoryName(sun);
            if (!update)
            {
                StopService();
                int code = Sys.RunWait(sun, "--creds " + Sys.SunUser + " " + Sys.Quote(pw), dir, 60000);
                if (code != 0) Log.Write("creds exit code " + code);
            }

            if (SetConf(Path.Combine(dir, "config", "sunshine.conf"), new Dictionary<string, string>
            {
                { "sunshine_name", Environment.MachineName },
                { "system_tray", "disabled" },
                // Steam's speaker is picked by Sunshine on its own; any other virtual speaker must be named.
                { "virtual_sink", speaker != null && !speaker.Contains("Steam Streaming Speakers") ? speaker : null },
            })) needRestart = true;

            // shared clipboard: only the user's own Tailscale devices (100.64.0.0/10) may reach this port
            Sys.RunWait("netsh", "advfirewall firewall delete rule name=\"" + Sys.ClipRule + "\"", null, 15000);
            Sys.RunWait("netsh", "advfirewall firewall add rule name=\"" + Sys.ClipRule + "\" dir=in action=allow protocol=TCP localport=" +
                ClipSync.Port + " remoteip=100.64.0.0/10 profile=any", null, 15000);

            st(Loc.T("el.service"));
            if (update && needRestart && Sys.HostSessionActive())
            {
                // Someone is streaming this PC right now (maybe the user, doing this very update remotely):
                // restarting Sunshine would cut them off. A background copy restarts it once they disconnect.
                Log.Write("restart deferred: stream in progress");
                Process.Start(new ProcessStartInfo(Application.ExecutablePath, RestartIdle) { UseShellExecute = false });
                return;
            }
            if (update && needRestart) StopService();
            SetHost(true, st);
        }

        /// <summary>Waits (up to a day) until nobody streams this PC, then restarts Sunshine so new settings apply.</summary>
        static void RestartWhenIdle()
        {
            var until = DateTime.Now.AddHours(24);
            while (DateTime.Now < until && Sys.HostSessionActive()) System.Threading.Thread.Sleep(10000);
            System.Threading.Thread.Sleep(3000);
            if (Sys.HostSessionActive()) return;
            Log.Write("deferred restart now");
            StopService();
            try { SetHost(true, s => { }); } catch (Exception ex) { Log.Write("deferred restart: " + ex.Message); }
        }

        /// <summary>Tells Sunshine which playback device to stream from ("" = automatic, i.e. Steam's speaker).</summary>
        static void SetSink(string name, Action<string> st)
        {
            st(Loc.T("el.sound"));
            var sun = Sys.FindSunshine();
            if (sun == null) throw new Exception(Loc.T("el.nosunshine"));
            StopService();
            SetConf(Path.Combine(Path.GetDirectoryName(sun), "config", "sunshine.conf"), new Dictionary<string, string>
            {
                { "virtual_sink", string.IsNullOrEmpty(name) ? null : name },
            });
            Log.Write("virtual_sink set: " + (string.IsNullOrEmpty(name) ? "(auto)" : name));
            SetHost(true, st);
        }

        static void SetHost(bool on, Action<string> st)
        {
            st(on ? Loc.T("el.hoston") : Loc.T("el.hostoff"));
            Sys.RunWait("sc.exe", "config " + Sys.ServiceName + " start= " + (on ? "auto" : "demand"), null, 15000);
            using (var sc = new ServiceController(Sys.ServiceName))
            {
                if (on && sc.Status != ServiceControllerStatus.Running)
                {
                    if (sc.Status == ServiceControllerStatus.Stopped) sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
                }
                else if (!on) StopService();
            }
        }

        static void StopService()
        {
            try
            {
                using (var sc = new ServiceController(Sys.ServiceName))
                {
                    if (sc.Status != ServiceControllerStatus.Stopped && sc.Status != ServiceControllerStatus.StopPending) sc.Stop();
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                }
            }
            catch (Exception ex) { Log.Write("stop service: " + ex.Message); }
        }

        static void DoTailscale(Action<string> st)
        {
            if (Sys.FindTailscale() != null) return;
            st(Loc.T("el.tailscale"));
            Install("tailscale.tailscale", () => Sys.FindTailscale() != null, () => "https://pkgs.tailscale.com/stable/tailscale-setup-latest.exe", "/quiet", st);
            if (Sys.FindTailscale() == null) throw new Exception(Loc.T("el.tailscale.fail"));
        }

        // winget first; if missing or failing, download the official installer.
        static void Install(string wingetId, Func<bool> installed, Func<string> fallbackUrl, string silentArgs, Action<string> st)
        {
            try
            {
                Sys.RunWait("winget", "install -e --id " + wingetId + " --silent --accept-package-agreements --accept-source-agreements --source winget", null, 20 * 60000);
            }
            catch (Exception ex) { Log.Write("winget: " + ex.Message); }

            if (installed()) return;

            st(Loc.T("el.downloading"));
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var url = fallbackUrl();
            if (url == null) throw new Exception(Loc.T("el.noinstaller"));
            var file = Path.Combine(Path.GetTempPath(), "bridge_" + Path.GetFileName(new Uri(url).LocalPath));
            using (var wc = new WebClient())
            {
                wc.Headers["User-Agent"] = "Bridge";
                wc.DownloadFile(url, file);
            }
            st(Loc.T("el.installing"));
            if (file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                Sys.RunWait("msiexec.exe", "/i " + Sys.Quote(file) + " /qn /norestart", null, 20 * 60000);
            else
                Sys.RunWait(file, silentArgs, null, 20 * 60000);
            try { File.Delete(file); } catch { }
        }

        static string GithubAsset(string repo, Func<string, bool> match)
        {
            using (var wc = new WebClient())
            {
                wc.Headers["User-Agent"] = "Bridge";
                var json = wc.DownloadString("https://api.github.com/repos/" + repo + "/releases/latest");
                var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as Dictionary<string, object>;
                var assets = d != null && d.ContainsKey("assets") ? d["assets"] as object[] : null;
                if (assets == null) return null;
                foreach (var o in assets)
                {
                    var a = o as Dictionary<string, object>;
                    if (a == null) continue;
                    var name = Convert.ToString(a["name"]).ToLowerInvariant();
                    if (match(name)) return Convert.ToString(a["browser_download_url"]);
                }
            }
            return null;
        }

        /// <summary>Writes the settings; true when the file actually changed.</summary>
        static bool SetConf(string path, Dictionary<string, string> kv)
        {
            var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
            var before = string.Join("\n", lines);
            foreach (var p in kv)
            {
                int i = lines.FindIndex(l => Regex.IsMatch(l, @"^\s*" + Regex.Escape(p.Key) + @"\s*="));
                if (p.Value == null) { if (i >= 0) lines.RemoveAt(i); continue; }  // null = remove the setting
                var line = p.Key + " = " + p.Value;
                if (i >= 0) lines[i] = line; else lines.Add(line);
            }
            if (string.Join("\n", lines) == before && File.Exists(path)) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllLines(path, lines);
            return true;
        }
    }
}
